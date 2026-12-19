using OverShell.Core.Settings;
using Xunit;

namespace OverShell.Tests;

public class ChromeRenderingTests
{
    [Fact]
    public void Isolated_stalls_expire_and_repeated_stalls_switch_once_per_session()
    {
        var policy = new ChromeRenderingPolicy();
        policy.Configure(AppSettings.LoadDefaults().Window.ChromeMode);
        Assert.False(policy.Observe(1, 500));
        Assert.False(policy.Observe(2, 200));
        Assert.False(policy.Observe(61000, 105));
        Assert.False(policy.Observe(62000, 20));
        Assert.False(policy.Observe(63000, 250));
        Assert.True(policy.Observe(64000, 200));
        policy.Configure(ChromeRenderMode.Adaptive);
        Assert.True(policy.UseSoftware);
        Assert.False(policy.Observe(65000, 200));
    }

    [Fact]
    public void Explicit_modes_win_and_fast_shows_evict_older_slow_samples()
    {
        var policy = new ChromeRenderingPolicy();
        foreach (var t in new[] { 200, 200, 1, 1, 200 }) Assert.False(policy.Observe(1, t));
        policy.Configure(ChromeRenderMode.Software);
        Assert.True(policy.UseSoftware);
        policy.Configure(ChromeRenderMode.System);
        for (var i = 0; i < 10; i++) Assert.False(policy.Observe(i, 500));
        Assert.False(policy.UseSoftware);
        policy.Configure(ChromeRenderMode.Adaptive);
        Assert.False(policy.Observe(11, 150));
    }
}
