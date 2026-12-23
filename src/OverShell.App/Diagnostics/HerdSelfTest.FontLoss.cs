using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunFontLossAsync(MainWindow window, TerminalTab first, bool persistent)
    {
        if (OnInputDesktop || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")))
            throw new InvalidOperationException("Font-loss tests require a private desktop and state root.");
        void Check(bool ok, string description) => Log($"  {(ok ? "PASS" : "FAIL")}  {description}");
        Log($"=== selftest ({Mode}) start ===");
        if (persistent)
        {
            // A recovered window is an ordinary fresh UI, never another fault injector.
            Environment.SetEnvironmentVariable("OVERSHELL_SELFTEST", null);
            if (!await TransferUntilAsync(() => File.Exists(Path.Combine(Path.GetTempPath(), "ready-for-font-loss"))))
                throw new InvalidOperationException("The live shell marker was not ready.");
        }
        var pid = first.Session.ProcessId;
        var app = Application.Current;
        var hint = FindAll<TextBlock>(window.Strip).Single(t => t.Name == "TabHint" && t.DataContext == first);
        Check(hint.IsVisible && hint.FontFamily.Source == "Consolas", "tab hints default to an OS font independent of Terminal packages");

        // A private font folder is the WPF equivalent of a versioned app package.
        // Load the regular face, remove the backing files, then require a new face.
        var folder = Directory.CreateTempSubdirectory("overshell-font-");
        try
        {
            foreach (var file in new[] { "consola.ttf", "consolab.ttf", "consolai.ttf", "consolaz.ttf" })
                File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), file), Path.Combine(folder.FullName, file));
            var family = new FontFamily(new Uri(folder.Parent!.FullName + Path.DirectorySeparatorChar), $"./{folder.Name}/#Consolas");
            hint.FontWeight = FontWeights.Normal;
            if (persistent) hint.FontFamily = family; // Deliberately refuse the resource fallback on this one control.
            else app.Resources["Font.Mono"] = family;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var face = new Typeface(hint.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            if (!face.TryGetGlyphTypeface(out var glyph) || !glyph.FontUri.LocalPath.StartsWith(folder.FullName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Could not select the private test face.");
            Check(hint.IsMeasureValid && hint.ActualWidth > 0, "a real tab badge rendered using the private font");
            foreach (var file in folder.GetFiles()) file.Delete();
            Check(folder.GetFiles().Length == 0, "removed only the private copies while the UI was running");
            hint.FontStyle = FontStyles.Italic;
            hint.FontWeight = FontWeights.Bold;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (persistent) throw new InvalidOperationException("Pinned font failure did not retire the renderer.");
        }
        finally { if (folder.Exists) folder.Delete(true); }

        var log = Path.Combine(Path.GetTempPath(), "overshell-crash.log");
        Check(File.Exists(log) && File.ReadAllText(log).Contains("System.IO.FileNotFoundException", StringComparison.Ordinal),
            "a genuine missing font reached DispatcherUnhandledException");
        Check(hint.IsMeasureValid && hint.IsArrangeValid && hint.FontFamily.Source == "Consolas", "the existing badge remeasured with the fallback face");
        var second = window.AddTab(first.Profile, true, userLabel: "Build console");
        Check(await TransferUntilAsync(() => second.AcceptsInput && second.View.IsVisible), "a new terminal can render and take input after recovery");
        window.ActiveTab = first;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(window.ActiveTab == first && first.View.IsVisible && !second.View.IsVisible && first.Session.ProcessId == pid && first.AcceptsInput,
            "switching tabs selects the visible terminal and preserves the original process");
        Check(FindAll<TextBlock>(window.Strip).Count(t => t.Name == "TabHint" && t.IsVisible && t.IsMeasureValid && t.FontFamily.Source == "Consolas") == 2,
            "both the original and new tab badges render with system fonts");
        SaveVisual(window.Strip, "font-recovered.png");
        Log($"=== selftest ({Mode}) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
