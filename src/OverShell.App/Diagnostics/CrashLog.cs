using System.IO;
using System.Reflection;
using System.Text;

namespace OverShell.App.Diagnostics;

/// <summary>Crash reporting must stay cheap even when WPF retries the same layout on every frame.</summary>
internal sealed class CrashLog(string path)
{
    internal const int MaxBytes = 1024 * 1024;
    internal const int MaxSamples = 12;
    private const int WindowMs = 60_000;
    private readonly Lock _gate = new();
    private readonly HashSet<(string Origin, Type Type, int Code, MethodBase? Site)> _seen = [];
    private long _nextWindow, _skipped;

    internal bool Record(string origin, Exception? error, long now)
    {
        if (error is null) return false;
        try
        {
            lock (_gate)
            {
                if (now >= _nextWindow)
                {
                    _seen.Clear();
                    _nextWindow = now + WindowMs;
                }
                var cause = error.GetBaseException();
                // Check the limit before allocating a stack trace or opening the file.
                if (_seen.Count >= MaxSamples || !_seen.Add((origin, cause.GetType(), cause.HResult, cause.TargetSite)))
                {
                    _skipped++;
                    return false;
                }

                var text = error.ToString();
                if (text.Length > 32_768) text = text[..32_768] + "\n[trace truncated]";
                text = text.ReplaceLineEndings("\n");
                var skipped = _skipped == 0 ? "" : $" · {_skipped} repeated or rate-limited errors suppressed";
                var bytes = Encoding.UTF8.GetBytes($"[{DateTimeOffset.Now:O}] {origin} · PID {Environment.ProcessId}{skipped}\n{text}\n\n");
                if (bytes.Length > MaxBytes) return false;

                // Windows denies other writers between the size check and the append.
                // An old, oversized log is recycled without reading or copying it.
                if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) return false;
                using var file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                if (file.Length > MaxBytes - bytes.Length) file.SetLength(0);
                file.Position = file.Length;
                file.Write(bytes);
                _skipped = 0;
                return true;
            }
        }
        catch { return false; } // Best effort. A locked or full disk cannot cause another dispatch failure.
    }
}
