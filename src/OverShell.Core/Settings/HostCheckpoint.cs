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
    private string? _last;

    public static SessionSnapshot? Latest(string directory, SessionSnapshot? ui)
    {
        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) return ui;
        var saved = SessionSnapshot.Load(path, out _) ?? SessionSnapshot.Load(path + ".bak", out _);
        if (saved is null || saved.Version != SessionSnapshot.CurrentVersion || saved.Tabs is null ||
            saved.Tabs.Any(t => t is null) || saved.LayoutOverrides is null || saved.RecentlyClosed is null) return ui;
        if (ui is not null && (ui.SavedAt >= saved.SavedAt || ui.CloseReason is not null && ui.StartedAt == saved.StartedAt)) return ui;
        return saved;
    }

    public Task WriteAsync(SessionSnapshot snapshot, Action<string> report)
    {
        var revision = Interlocked.Increment(ref _revision);
        return Task.Run(() =>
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
        });
    }

    public void Dispose() { lock (_gate) _retired = true; }
}
