namespace OverShell.Core.Settings;

/// <summary>A recovery point owned only by the live process host. Never contains the
/// session descriptor, process environment, integration endpoint or input queue.</summary>
public sealed class HostCheckpoint(string directory) : IDisposable
{
    public const string FileName = "host-checkpoint.json";
    private readonly string _path = Path.Combine(directory, FileName);
    private readonly Lock _gate = new();
    private bool _retired;
    private long _revision;
    private Task _pending = Task.CompletedTask;
    private string? _last;

    public static SessionSnapshot? Latest(string directory, SessionSnapshot? ui)
    {
        var path = Path.Combine(directory, FileName);
        static SessionSnapshot? Read(string file)
        {
            if (!File.Exists(file)) return null;
            var point = SessionSnapshot.Load(file, out _);
            return point is { Version: SessionSnapshot.CurrentVersion } && point.SavedAt != default ? point : null;
        }
        var saved = Read(path) ?? Read(path + ".bak");
        if (saved is null) return ui;
        if (ui is not null && (ui.SavedAt >= saved.SavedAt || ui.CloseReason is not null && ui.StartedAt == saved.StartedAt)) return ui;
        return saved;
    }

    public Task WriteAsync(SessionSnapshot snapshot, Action<string> report)
    {
        lock (_gate)
        {
            if (_retired) return Task.CompletedTask;
            var revision = ++_revision;
            var write = Task.Run(() => Write(snapshot, report, revision));
            _pending = _pending.IsCompleted ? write : Task.WhenAll(_pending, write);
            return write;
        }
    }

    private void Write(SessionSnapshot snapshot, Action<string> report, long revision)
    {
        var temp = _path + "." + Guid.NewGuid().ToString("N");
        try
        {
            var comparable = snapshot.ComparableJson();
            lock (_gate) if (_retired || revision != _revision || _last == comparable) return;
            var data = System.Text.Encoding.UTF8.GetBytes(Jsonc.Serialize(snapshot) + "\n");
            using (var file = File.Create(temp)) { file.Write(data); file.Flush(true); }
            lock (_gate)
            {
                if (_retired || revision != _revision) return;
                if (File.Exists(_path)) File.Replace(temp, _path, _path + ".bak");
                else File.Move(temp, _path);
                _last = comparable;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { report(e.Message); }
        finally { try { File.Delete(temp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { report(e.Message); } }
    }

    /// <summary>Invalidate in-flight replacements immediately. Await cleanup
    /// outside the session manager's control lock before retiring the host.</summary>
    public Task Retire()
    {
        lock (_gate) { _retired = true; return _pending; }
    }

    public void Dispose() => Retire().GetAwaiter().GetResult();
}
