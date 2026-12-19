using System.Diagnostics;
using System.IO.Pipes;
using OverShell.App;
using OverShell.App.Hosting;
using Xunit;

namespace OverShell.Tests;

public sealed class ToolLaunchTests
{
    [Fact]
    public void Private_reply_address_never_becomes_an_instance_option_or_a_link()
    {
        var id = Guid.NewGuid();
        var args = ToolLaunch.Strip(["--attach", "work", "overshell://focus/abc123", $"--detached={id:N}"], out var reply);
        Assert.Equal(id, reply);
        var launch = InstanceLaunch.Parse(args);
        Assert.Equal("work", launch.Name);
        Assert.Equal("overshell://focus/abc123", Assert.Single(launch.Links!));
        Assert.Throws<ArgumentException>(() => InstanceLaunch.Parse(ToolLaunch.Strip(["--detached=anything"], out _)));
    }

    [Fact]
    public async Task A_live_child_can_refuse_a_handoff_with_an_actionable_error()
    {
        var id = Guid.NewGuid();
        using var pipe = ToolLaunch.Listen(id);
        using var current = Process.GetCurrentProcess();
        var launch = ToolLaunch.WaitForStartupAsync(pipe, current, TimeSpan.FromSeconds(5));
        const string reason = "Handoff aborted — the tab set changed";
        await ToolLaunch.ReportAsync(id, reason);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => launch);
        Assert.Equal(reason, failure.Message);
    }

    [Fact]
    public async Task An_early_exit_without_a_receipt_fails_promptly_even_with_exit_zero()
    {
        using var pipe = ToolLaunch.Listen(Guid.NewGuid());
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit 0")
        {
            UseShellExecute = false, CreateNoWindow = true,
        })!;
        var launch = ToolLaunch.WaitForStartupAsync(pipe, child, ToolLaunch.StartupTimeout);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => launch.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("exit 0", failure.Message);
    }

    [Fact]
    public async Task A_child_that_connects_but_stalls_mid_frame_cannot_hold_the_wrapper_open()
    {
        var id = Guid.NewGuid();
        using var pipe = ToolLaunch.Listen(id);
        using var current = Process.GetCurrentProcess();
        using var stalled = new NamedPipeClientStream(".", ToolLaunch.PipeName(id), PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var launch = ToolLaunch.WaitForStartupAsync(pipe, current, TimeSpan.FromSeconds(1));
        await stalled.ConnectAsync(2000);
        await stalled.WriteAsync(new byte[] { 4, 0 }).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => launch.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("--instances", failure.Message);
    }
}
