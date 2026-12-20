using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Extensibility;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunInteractionsAsync(MainWindow window, TerminalTab first)
    {
        Log("=== selftest (interactions) start ===");
        static int Count(string key, int fallback, int max) => int.TryParse(Environment.GetEnvironmentVariable(key), out var n) ? Math.Clamp(n, 3, max) : fallback;
        var count = Count("OVERSHELL_BENCH_TABS", 12, 50);
        var rounds = Count("OVERSHELL_BENCH_ROUNDS", 20, 100);
        var settings = window.CurrentSettings.Performance with { Enabled = true, WindowSize = 4096 };
        window.Timings.Configure(settings);
        var metrics = window.Shell.Performance!;

        async Task Measure(Interaction kind, Action action)
        {
            var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Done(Interaction measured) { if (measured == kind) next.TrySetResult(); }
            window.Timings.Measured += Done;
            try
            {
                action();
                await next.Task.WaitAsync(TimeSpan.FromSeconds(8));
            }
            catch (TimeoutException) { throw new InvalidOperationException($"No {kind} sample"); }
            finally { window.Timings.Measured -= Done; }
        }

        async Task Exercise()
        {
            var other = window.ActiveTab == first ? window.Tabs[1] : first;
            await Measure(Interaction.TabSwitch, () => window.DispatchChord(other == first ? Key.D1 : Key.D2, ModifierKeys.Alt));
            if (window.ActiveTab != other) throw new InvalidOperationException("Tab did not switch");
            await Measure(Interaction.PaletteOpen, () => window.DispatchChord(Key.P, ModifierKeys.Control | ModifierKeys.Shift));
            var palette = window.Palette!;
            foreach (var query in new[] { ">a", ">about", ">tab" })
                await Measure(Interaction.PaletteFilter, () => ProfileInput(palette).Text = query);
            if (ProfileRows(palette).Count == 0) throw new InvalidOperationException("Filtering returned no commands");
            ProfileKey(palette, Key.Escape);
            await Measure(Interaction.ViewChange, () => window.Commands.TryExecute("view.dashboard"));
            if (!window.Commands.TryExecute("dashboard.focus")) throw new InvalidOperationException("No dashboard cursor");
            await Measure(Interaction.DashboardNavigation, () => window.DispatchChord(Key.Down, ModifierKeys.None));
            window.DispatchChord(Key.Escape, ModifierKeys.None);
            await Measure(Interaction.ViewChange, () => window.Commands.TryExecute("view.terminal"));
            await Measure(Interaction.GlobalDashboard, () => window.Commands.TryExecute("instances.dashboard"));
            var fleet = Application.Current.Windows.OfType<WorkspaceHub>().Single();
            if (fleet.Rows.Items.Count != count) throw new InvalidOperationException("Incomplete global inventory");
            fleet.Close();
            // Windows can refuse foreground activation on a non-input desktop.
            // The next round uses routed commands; drain pending focus events
            // instead of silently spending the full transfer timeout per round.
            window.Activate();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        while (window.Tabs.Count < count) window.AddTab(first.Profile with { CommandLine = "cmd.exe /d /q" }, false);
        if (!await TransferUntilAsync(() => window.Tabs.All(t => t.IsRunning && t.TerminalHwnd != 0)))
            throw new InvalidOperationException("Not all fixture tabs started");
        await Exercise();
        var cold = metrics.Snapshot();
        using var host = Process.GetProcessById((await window.InspectAsync()).Single().Health.ProcessId);
        await Task.Delay(1000);
        var cpu = host.TotalProcessorTime;
        var watch = Stopwatch.StartNew();
        await Task.Delay(5000);
        var idlePercent = 100 * (host.TotalProcessorTime - cpu).TotalMilliseconds / watch.Elapsed.TotalMilliseconds;
        window.Timings.Reset();
        var paletteShows = new List<double>();
        var fleetShows = new List<double>();
        void ShowMeasured(bool palette, double elapsed) => (palette ? paletteShows : fleetShows).Add(elapsed);
        using var ui = Process.GetCurrentProcess();
        var uiCpuStart = ui.TotalProcessorTime;
        var measuredStart = Stopwatch.GetTimestamp();
        ChromeRendering.ShowMeasured += ShowMeasured;
        try { for (var i = 0; i < rounds; i++) await Exercise(); }
        finally { ChromeRendering.ShowMeasured -= ShowMeasured; }
        var uiCpuMsPerRound = (ui.TotalProcessorTime - uiCpuStart).TotalMilliseconds / rounds;
        var elapsedMsPerRound = Stopwatch.GetElapsedTime(measuredStart).TotalMilliseconds / rounds;
        var warm = metrics.Snapshot();
        var measurements = new
        {
            build = App.InformationalVersion, count, rounds, idlePercent, cold, warm,
            rendering = ChromeRendering.Description, uiCpuMsPerRound, elapsedMsPerRound,
            paletteShowMs = paletteShows, dashboardShowMs = fleetShows,
        };
        await File.WriteAllTextAsync(Path.Combine(AppPaths.StateRoot, "interactions.json"), Jsonc.Serialize(measurements) + "\n");
        foreach (var item in warm)
        {
            Log($"  {item.Interaction} work p95={item.Work.P95Ms} frame p95={item.ToFrame.P95Ms} budget={item.BudgetMs} missing={item.MissingFrames}");
            var expected = item.Interaction switch { "ViewChange" => 2 * rounds, "PaletteFilter" => 3 * rounds, "DispatcherDelay" => 1, _ => rounds };
            var valid = item.Work.Count >= expected && item.MissingFrames == 0;
            Log($"  {(valid ? "PASS" : "FAIL")}  {item.Interaction} has {item.Work.Count} complete measurements (minimum {expected})");
        }
        Log($"=== selftest (interactions) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
