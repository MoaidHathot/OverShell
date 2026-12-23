using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Brief pulse duration retained for existing XAML skins. Built-in indicators use <see cref="WorkingArc"/>.</summary>
public static class ChromeMotion
{
    public static Duration Activity => new(SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast
        ? TimeSpan.FromMilliseconds(140) : TimeSpan.Zero);
}

/// <summary>WPF's render channel is shared by the owner and its windows. A slow
/// SyncFlush in Window.Show can block input even before the new HWND activates.</summary>
internal static class ChromeRendering
{
    private static readonly ChromeRenderingPolicy Policy = new();
    internal static bool SafeUi { get; set; }
    internal static event Action<bool, double>? ShowMeasured;
    internal static string Description => $"{Policy.Mode} ({RenderOptions.ProcessRenderMode}, tier {RenderCapability.Tier >> 16})";

    public static void Configure(WindowSettings settings)
    {
        Policy.Configure(settings.ChromeMode);
        Apply();
    }

    private static void Apply()
    {
        var desired = SafeUi || Policy.UseSoftware ? RenderMode.SoftwareOnly : RenderMode.Default;
        if (RenderOptions.ProcessRenderMode != desired) RenderOptions.ProcessRenderMode = desired;
    }

    public static void Show(Window window)
    {
        // Don't charge command matching, cross-pool discovery or the user's time
        // in a picker to the renderer. No focus changes or replacement windows.
        var start = Stopwatch.GetTimestamp();
        window.Show();
        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        ShowMeasured?.Invoke(window is PaletteWindow, elapsed);
        if (!Policy.Observe(Environment.TickCount64, elapsed)) return;
        // Avoid resetting composition reentrantly inside Show. Apply reads the
        // latest policy in case a settings edit was queued at the same time.
        window.Dispatcher.InvokeAsync(() =>
        {
            Apply();
            Diagnostics.TraceLog.Agents.Write($"Repeated slow window openings; WPF rendering: {Description}");
        }, DispatcherPriority.Background);
    }
}
