using System.Runtime.InteropServices;
using OverShell.App.Chrome;
using OverShell.App.Diagnostics;
using OverShell.App.Hosting;
using Xunit;

namespace OverShell.Tests;

public sealed class RenderRecoveryTests
{
    private sealed class RepeatedFailure : Exception
    {
        public int Formatted { get; private set; }
        public override string ToString() { Formatted++; return "one trace"; }
    }

    [Fact]
    public void A_crash_storm_is_deduplicated_before_formatting_and_reports_the_suppressed_count()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "crash.log");
            var log = new CrashLog(path);
            var error = new RepeatedFailure();
            for (var i = 0; i < 10_000; i++) log.Record("Dispatcher", error, i);
            Assert.Equal(1, error.Formatted);
            Assert.True(log.Record("Dispatcher", error, 60_001));
            Assert.Contains("9999 repeated", File.ReadAllText(path));
            Assert.Equal(2, error.Formatted);
            Assert.True(log.Record("AppDomain", error, 60_002));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Distinct_faults_are_rate_limited_and_oversized_logs_are_recycled_without_growing_a_backup()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "crash.log");
            using (var file = File.Create(path)) file.SetLength(CrashLog.MaxBytes + 1L);
            var log = new CrashLog(path);
            var accepted = 0;
            for (var i = 0; i < 100; i++)
                if (log.Record("Dispatcher", new COMException("error", i), i)) accepted++;
            Assert.Equal(CrashLog.MaxSamples, accepted);
            Assert.StartsWith("[", File.ReadAllText(path));
            var large = new IOException(new string('界', 200_000));
            for (var i = 1; i <= 30; i++)
            {
                Assert.True(log.Record("Dispatcher", large, 60_000L * i));
                Assert.InRange(new FileInfo(path).Length, 1, CrashLog.MaxBytes);
            }
            Assert.Contains("[trace truncated]", File.ReadAllText(path));
            Assert.Single(dir.GetFiles());
            using var held = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.False(log.Record("Dispatcher", new InvalidOperationException(), 1_900_000));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void Only_a_burst_of_rendering_failures_retires_the_window()
    {
        var recovery = new RenderRecovery();
        var threadFailure = new COMException("render thread", unchecked((int)0x88980406));
        Assert.Equal(RenderAction.Retry, recovery.Observe(threadFailure, 100));
        for (var i = 0; i < 20; i++)
            Assert.Equal(RenderAction.Report, recovery.Observe(new FileNotFoundException("not a font"), 200 + i));
        Assert.Equal(RenderAction.Retry, recovery.Observe(threadFailure, 10_000));
        Assert.Equal(RenderAction.Retry, recovery.Observe(threadFailure, 10_050));
        Assert.Equal(RenderAction.RetireWindow, recovery.Observe(threadFailure, 10_100));
    }

    [Fact]
    public void Safe_ui_is_restricted_to_live_actions()
    {
        var attach = InstanceLaunch.Parse(["--host", "lab", "--attach", "dev", "--expect", "reviewed", "--safe-ui"]);
        Assert.Equal((LaunchAction.Attach, "lab", "dev", "reviewed", true), (attach.Action, attach.Pool, attach.Name, attach.Expected, attach.SafeUi));
        Assert.True(InstanceLaunch.Parse(["--safe-ui", "--upgrade", "--instance", "main"]).SafeUi);
        Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(["--instance", "main", "--safe-ui"]));
        Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(["--upgrade-all", "--safe-ui"]));
    }
}
