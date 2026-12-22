using System.Data;
using System.Diagnostics;
using OverShell.App.Blocks;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly Dictionary<int, (TimeSpan Cpu, long Stamp)> _usage = [];

    private DataTable ResourceTable()
    {
        var table = new DataTable("Processes · shared browser memory counted once");
        foreach (var name in new[] { "Block", "Type", "State", "PID", "Resident", "CPU" }) table.Columns.Add(name);
        var seen = new HashSet<int>();
        void Add(string name, string type, string state, int? pid)
        {
            var bytes = "—";
            var cpu = "—";
            if (pid is > 0 && seen.Add(pid.Value))
            {
                try
                {
                    using var process = Process.GetProcessById(pid.Value);
                    var now = Stopwatch.GetTimestamp();
                    var time = process.TotalProcessorTime;
                    bytes = $"{process.WorkingSet64 / 1048576d:N1} MiB";
                    if (_usage.TryGetValue(pid.Value, out var previous) && now > previous.Stamp)
                        cpu = Math.Clamp((time - previous.Cpu).TotalSeconds / Stopwatch.GetElapsedTime(previous.Stamp, now).TotalSeconds / Environment.ProcessorCount, 0, 1).ToString("P1");
                    _usage[pid.Value] = (time, now);
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            table.Rows.Add(name, type, state, pid?.ToString() ?? "—", bytes, cpu);
        }
        Add("OverShell", "UI", "Shared", Environment.ProcessId);
        Add("Session host", "Host", HostConnected ? "Connected" : "Offline", _live.Welcome.Pid);
        foreach (var b in _blocks.Values)
        {
            var state = b.Content is BrowserBlock { Suspended: true } ? "Suspended" : b.Id == CurrentBlock ? "Focused" : b.View.IsVisible ? "Visible" : "Background";
            var pid = b.Terminal?.Session.ProcessId;
            if (b.Content is BrowserBlock web && web.Core is { } core) pid = (int)core.BrowserProcessId;
            Add(b.Title, b.Host, state, pid);
        }
        foreach (var pid in _usage.Keys.Except(seen).ToArray()) _usage.Remove(pid);
        return table;
    }
}
