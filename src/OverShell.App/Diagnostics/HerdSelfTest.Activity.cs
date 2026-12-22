using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Chrome;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task VerifyActivityMotionAsync(MainWindow window, TerminalTab last, Action<bool, string> check)
    {
        var width = window.Width;
        var left = window.Left;
        var scroller = (ScrollViewer)window.Strip.Viewport;
        WorkingArc LastMark() => FindAll<WorkingArc>(scroller).Single(a => a.DataContext == last);
        WorkingArc[] Visible() => FindAll<WorkingArc>(window).Where(a => a.IsVisible).ToArray();
        bool AllMoving() => Visible() is { Length: >= 6 } marks && marks.All(a => a.RenderTransform.HasAnimatedProperties);
        bool AllStopped() => !FindAll<WorkingArc>(window).Any(a => a.RenderTransform.HasAnimatedProperties);

        // Override system resources in this fixture window only. Changing either
        // preference must affect a turn that's already running, without a reload.
        var settings = window.Resources;
        try
        {
            settings[SystemParameters.ClientAreaAnimationKey] = true;
            settings[SystemParameters.HighContrastKey] = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(AllMoving(), "simultaneous working tabs and their Herd rows animate");
            // Measure a steady turn rather than the first layout, JIT and
            // settings-watcher pass that created the fixture.
            await Task.Delay(650);
            var arc = LastMark();
            var symbol = (FrameworkElement)VisualTreeHelper.GetParent(arc);
            var backdrop = (Brush)window.FindResource("Surface.Base");
            var rotation = (RotateTransform)arc.RenderTransform;
            var before = RenderVisual(symbol, backdrop)!;
            var previous = rotation.Angle;
            TimeSpan? start = null;
            var elapsed = 0d;
            var degrees = 0d;
            var pixels = 0;
            // Read the angle and time from the same rendered frame. A wall-clock
            // timeout can observe the previous frame on a throttled desktop.
            void Observe(object? sender, EventArgs e)
            {
                if (degrees >= 360 || e is not RenderingEventArgs frame) return;
                var current = rotation.Angle;
                if (current == previous) return;
                if (start is { } first)
                {
                    degrees += (current - previous + 360) % 360;
                    elapsed = (frame.RenderingTime - first).TotalSeconds;
                }
                else start = frame.RenderingTime;
                previous = current;
            }
            CompositionTarget.Rendering += Observe;
            try
            {
                await Task.Delay(600);
                pixels = CompareBitmaps(before, RenderVisual(symbol, backdrop)!).Differing;
                await TransferUntilAsync(() => degrees >= 360);
            }
            finally { CompositionTarget.Rendering -= Observe; }
            check(pixels > 0 && degrees >= 360 && Math.Abs(degrees - 150 * elapsed) < 18,
                $"the rendered arc moves clockwise at one turn per 2.4 s ({degrees:F1}° in {elapsed:F2} s, {pixels} pixels changed)");

            settings[SystemParameters.ClientAreaAnimationKey] = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(AllStopped() && Visible().Length >= 6, "reduced motion stops every clock while keeping the working arcs");
            settings[SystemParameters.HighContrastKey] = true;
            settings[SystemParameters.ClientAreaAnimationKey] = true;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(AllStopped() && Visible().Length >= 6, "high contrast keeps static working arcs");
            settings[SystemParameters.HighContrastKey] = false;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(AllMoving(), "motion resumes without a new agent event");

            window.WindowState = WindowState.Minimized;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(AllStopped(), "minimizing releases the activity clocks");
            window.WindowState = WindowState.Normal;
            check(await TransferUntilAsync(AllMoving), "restoring resumes the visible working marks");
            window.Left = SystemParameters.VirtualScreenLeft - 2 * width;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(AllStopped(), "moving the window beyond the monitors stops its activity clocks");
            window.Left = left;
            check(await TransferUntilAsync(AllMoving), "moving back on screen resumes visible activity");
            window.Width = window.MinWidth;
            scroller.ScrollToLeftEnd();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            check(scroller.ScrollableWidth > 0 && LastMark().IsVisible && !LastMark().RenderTransform.HasAnimatedProperties,
                "the scrolled-out tab stops even though WPF still reports it visible");
            scroller.ScrollToRightEnd();
            check(await TransferUntilAsync(() => LastMark().RenderTransform.HasAnimatedProperties),
                "scrolling the working tab back into view resumes its arc");
        }
        finally
        {
            window.WindowState = WindowState.Normal;
            window.Left = left;
            window.Width = width;
            settings.Remove(SystemParameters.ClientAreaAnimationKey);
            settings.Remove(SystemParameters.HighContrastKey);
            scroller.ScrollToLeftEnd();
        }
    }

    private static async Task CaptureActivityAsync(MainWindow window)
    {
        var backdrop = (Brush)window.FindResource("Surface.Base");
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 2600)
        {
            SaveVisual(window.Strip, $"working-frame-{clock.ElapsedMilliseconds:D4}.png", backdrop);
            await Task.Delay(24);
        }
    }
}
