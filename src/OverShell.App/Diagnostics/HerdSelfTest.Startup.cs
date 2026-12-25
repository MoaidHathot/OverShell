using System.Diagnostics;
using System.Text.Json;
using OverShell.App.Terminal;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    // This observer exists only in the launch fixtures. Capture at the event,
    // not after a slow dispatcher poll. First paint and first prompt can race.
    private static int _tabMs, _renderMs, _startedMs, _outputMs, _promptMs, _benchCommands;

    private static void ObserveStartup(MainWindow window, TerminalTab tab)
    {
        using var process = Process.GetCurrentProcess();
        var origin = process.StartTime.ToUniversalTime();
        int Elapsed() => (int)(DateTime.UtcNow - origin).TotalMilliseconds;
        _tabMs = Elapsed();
        if (Mode == "startup") _benchCommands = window.Commands.All.Count(c => c.Id.StartsWith("lua.bench", StringComparison.Ordinal));
        window.ContentRendered += (_, _) => Interlocked.CompareExchange(ref _renderMs, Elapsed(), 0);
        tab.Session.Started += (_, _) => _startedMs = Elapsed();
        var marks = new TerminalStreamState();
        marks.Signal += signal =>
        {
            if (signal is { Kind: TerminalSignalKind.PromptMark, Mark: 'B' })
                Interlocked.CompareExchange(ref _promptMs, Elapsed(), 0);
        };
        void Observe(object? sender, string data)
        {
            Interlocked.CompareExchange(ref _outputMs, Elapsed(), 0);
            marks.Observe(data);
            if (_promptMs != 0) tab.Session.OutputReceived -= Observe;
        }
        tab.Session.OutputReceived += Observe;
    }

    private static void LogStartup() => Log("startup: " + JsonSerializer.Serialize(new
    {
        tabMs = _tabMs, contentRenderedMs = _renderMs, childMs = _startedMs, outputMs = _outputMs, promptMs = _promptMs,
        benchCommands = _benchCommands
    }));

    private static async Task RunStartupAsync(TerminalTab first)
    {
        var timer = Stopwatch.StartNew();
        while ((!first.ShellCommands.Ready || _renderMs == 0) && timer.Elapsed.TotalSeconds < 60 && (!first.HasStarted || first.IsRunning))
            await Task.Delay(25);
        LogStartup();
        // The control has its own command, no hook and no added profile.
        var plain = first.Profile.Name == "Plain PowerShell control";
        var ok = _startedMs > 0 && _promptMs > 0 && _renderMs > 0 && first.ShellCommands.Ready &&
            (plain ? !first.ShellIntegration.Injected : first.ShellIntegration.Injected && first.AnnouncesDirectory);
        Log($"  {(ok ? "PASS" : "FAIL")}  {(plain ? "plain PowerShell control" : "integrated PowerShell")} rendered and ready");
        Log($"=== selftest (startup) result: {(ok ? "ALL PASS" : "FAILED")} ===");
    }
}
