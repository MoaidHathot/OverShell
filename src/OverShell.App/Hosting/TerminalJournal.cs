using System.Text;
using System.Text.RegularExpressions;

namespace OverShell.App.Hosting;

/// <summary>In-memory VT history, in stream order. The session lock also serializes replay/live cutover.</summary>
internal sealed partial class TerminalJournal(int capacity = 4 * 1024 * 1024) : IDisposable
{
    private const int Block = 16384;
    private readonly Queue<string> _blocks = new();
    private readonly StringBuilder _tail = new();
    private int _length;
    private int _capacity = capacity;
    private HistoryArchive? _disk;
    public long DiskBytes => _disk?.Size ?? 0;
    public Func<IEnumerable<string>>? Snapshot()
    {
        if (_length == 0) return null;
        var archive = _disk?.Snapshot();
        var boundary = Boundary();
        var retained = Replay(archive is not null).ToArray();
        if (archive is null) return () => retained;
        return () => archive().DefaultIfEmpty(boundary).Where(text => text.Length != 0).Concat(retained);
    }

    public void Configure(int units, int diskMiB, string directory)
    {
        if ((_disk?.LimitMiB ?? 0) != diskMiB)
        {
            _disk?.Dispose();
            _disk = diskMiB > 0 ? new HistoryArchive(directory, diskMiB) : null;
        }
        _capacity = Math.Max(4, units);
        while (_length > _capacity && _blocks.Count > 0) Retire(_blocks.Dequeue());
        if (_length > _capacity)
        {
            var count = _length - _capacity;
            if (char.IsLowSurrogate(_tail[count])) count++;
            Retire(_tail.ToString(0, count));
            _tail.Remove(0, count);
        }
    }

    public void Dispose() => _disk?.Dispose();
    public long Bytes => (long)Volatile.Read(ref _length) * sizeof(char);
    public bool Trimmed { get; private set; }
    private bool _endsWithEscape;
    private readonly Dictionary<int, char> _modes = new();
    private string _carry = "";

    [GeneratedRegex("\u001b(?:c|\\[\\?([0-9;]{1,96})([hl]))", RegexOptions.NonBacktracking)]
    private static partial Regex ModeChanges { get; }

    // Protocol-1 hosts through 0.12.2 have no explicit trim flag. They send a
    // short, standalone packet of private modes before an evicted VT stream.
    internal static bool IsLegacyCheckpoint(string text)
    {
        if (text.Length > 256 || !text.StartsWith("\u001b[?", StringComparison.Ordinal)) return false;
        var end = 0;
        foreach (var mode in ModeChanges.EnumerateMatches(text))
        {
            if (mode.Index != end || mode.Length == 2) return false;
            end += mode.Length;
        }
        return end == text.Length;
    }

    private void Retire(string block)
    {
        _disk?.Archive(Boundary(), block);
        // Long-lived TUIs turn on alternate screen, paste, focus or mouse reporting
        // only once. Remember the modes at the retained boundary, not at the live end.
        var text = _carry + block;
        foreach (Match match in ModeChanges.Matches(text))
        {
            if (match.Index + match.Length <= _carry.Length) continue;
            if (match.Value == "\u001bc") { _modes.Clear(); continue; }
            foreach (var parameter in match.Groups[1].Value.Split(';'))
                if (int.TryParse(parameter, out var mode) && mode is 1 or 6 or 7 or 12 or 25 or 47 or 1000 or 1002 or 1003 or 1004 or 1006 or 1047 or 1049 or 2004)
                    _modes[mode] = match.Groups[2].Value[0];
        }
        _carry = text[^Math.Min(104, text.Length)..];
        _length -= block.Length;
        Trimmed = true;
    }

    public void Append(string text)
    {
        // RIS is a complete terminal reset. Start a fresh checkpoint instead of
        // replaying a pre-reset screen. A bare ESC can straddle two output reads.
        var reset = text.LastIndexOf("\u001bc", StringComparison.Ordinal);
        if (reset < 0 && text.StartsWith('c') && _endsWithEscape)
        {
            text = "\u001b" + text;
            reset = 0;
        }
        if (text.Length != 0) _endsWithEscape = text[^1] == '\u001b';
        if (reset >= 0)
        {
            _blocks.Clear();
            _tail.Clear();
            _length = 0;
            _carry = "";
            _modes.Clear();
            Trimmed = false;
            _disk?.Reset();
            text = text[reset..];
        }
        var blockSize = Math.Clamp(_capacity / 4, 4, Block);
        if (_tail.Length >= blockSize) { _blocks.Enqueue(_tail.ToString()); _tail.Clear(); }
        var remaining = text.AsSpan();
        while (!remaining.IsEmpty)
        {
            var n = Math.Min(blockSize - _tail.Length, remaining.Length);
            if (n < remaining.Length && char.IsHighSurrogate(remaining[n - 1])) n--;
            _tail.Append(remaining[..n]);
            _length += n;
            remaining = remaining[n..];
            if (!remaining.IsEmpty || _tail.Length >= blockSize)
            {
                _blocks.Enqueue(_tail.ToString());
                _tail.Clear();
            }
        }
        while (_length > _capacity && _blocks.Count > 1)
        {
            Retire(_blocks.Dequeue());
        }
    }

    private string Boundary()
    {
        var modes = string.Concat(_modes.Select(p => $"\u001b[?{p.Key}{p.Value}"));
        // Eviction can split a cursor move, colour or mode change at any
        // character. Complete the CSI with the retained bytes, rather than
        // printing its parameters at the top left (e.g. "9;185;144m").
        var start = _carry.LastIndexOf('\u001b');
        if (start < 0) return modes;
        var escape = _carry.AsSpan(start + 1);
        return escape.IsEmpty || escape[0] == '[' && escape[1..].IndexOfAnyExceptInRange(' ', '?') < 0
            ? modes + _carry[start..] : modes;
    }

    public IEnumerable<string> Replay(bool hasArchive = false)
    {
        if (!hasArchive && Trimmed && Boundary() is { Length: > 0 } boundary) yield return boundary;
        var trimLine = Trimmed && !hasArchive && !_carry.Contains('\u001b');
        foreach (var block in _blocks)
        {
            // Skip an incomplete plain log line, never VT setup for later rows.
            var first = trimLine ? block.AsSpan().IndexOfAny('\n', '\u001b') : -1;
            var start = first >= 0 && block[first] == '\n' ? first + 1 : 0;
            if (start < block.Length) yield return block[start..];
            trimLine = false;
        }
        if (_tail.Length > 0) yield return _tail.ToString();
    }
}
