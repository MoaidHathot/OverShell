using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Plugins;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunPluginsAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")) || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR")))
            throw new InvalidOperationException("Use a private desktop and isolated settings");
        Log("=== selftest (plugins) start ===");
        static void Assert(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
            Log("  PASS  " + message);
        }
        static void Capture(Window target, string name)
        {
            target.UpdateLayout();
            SaveVisual((FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)target.Content), name, target.Background);
        }
        var pid = first.Session.ProcessId;
        var source = Path.Combine(AppPaths.ConfigRoot, "..", "test-receipt");
        Directory.CreateDirectory(Path.Combine(source, "modes"));
        File.WriteAllText(Path.Combine(source, "plugin.jsonc"), """
            {"name":"Test receipt","id":"test-receipt","version":"1.0.0",
             "description":"See the outcome of the latest shell command.",
             "options":{"label":{"type":"string","default":"Exit status"}}}
            """);
        File.WriteAllText(Path.Combine(source, "modes", "receipt.lua"), """
            local s = overshell
            s.command {id='test-receipt', name='Show receipt', keys='<leader>vt',
                       run=function() s.notify(s.plugin.options().label) end}
            s.on('command.finished', function(ctx)
              if ctx.data.command == 'cmd /c exit 14' then
                s.notify(s.plugin.options().label .. ': ' .. ctx.data.exitCode)
              end
            end)
            """);
        var store = PluginStore.For(AppPaths.ConfigRoot);
        Assert(window.Commands.TryExecute("plugins.install"), "palette opens the installer");
        var manager = window.OwnedWindows.OfType<PluginManager>().Single();
        manager.Source.Text = Path.GetFullPath(source);
        FindAll<Button>(manager).Single(b => Equals(b.Content, "Review…")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(await TransferUntilAsync(() => manager.OwnedWindows.OfType<PluginReviewWindow>().Any(r => r.IsLoaded)), "review opens before installation");
        var review = manager.OwnedWindows.OfType<PluginReviewWindow>().Single();
        Assert(!File.Exists(store.Definition("test-receipt")) && review.Code.Text.Contains("command.finished"), "review is passive and shows the hook");
        Capture(review, "plugin-review.png");
        review.Trust.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(await TransferUntilAsync(() => window.Commands.Find("lua.test-receipt") != null), "configuration watcher registers the approved command");
        Capture(manager, "plugins.png");
        manager.Width = manager.MinWidth;
        await Task.Delay(180);
        Capture(manager, "plugins-narrow.png");
        Assert(manager.Toggle.TranslatePoint(new Point(manager.Toggle.ActualWidth, 0), manager).X <= manager.Width, "plugin actions fit a small window");
        manager.Close();
        first.SendText("cmd /c exit 14\r");
        Assert(await TransferUntilAsync(() => window.TxtMessage.Text.Contains("Exit status: 14")), "real shell completion loads Lua on demand and supplies status and command");
        window.Commands.TryExecute("settings.change");
        var picker = window.Palette!;
        ProfileInput(picker).Text = "plugins.test-receipt.label";
        Assert(ProfileRows(picker).Count == 1, "the settings picker lists plugin options");
        ProfileKey(picker, Key.Return);
        await Task.Delay(120);
        picker = window.Palette!;
        ProfileInput(picker).Text = "Build finished";
        ProfileKey(picker, Key.Return);
        Assert(await TransferUntilAsync(() => File.ReadAllText(store.Definition("test-receipt")).Contains("Build finished")), "option edit lands in the plugin declaration");
        await Task.Delay(650);
        window.Commands.TryExecute("lua.test-receipt");
        Assert(await TransferUntilAsync(() => window.TxtMessage.Text.Contains("Build finished")), "new option reaches the live command");
        store.Configure("test-receipt", false);
        Assert(await TransferUntilAsync(() => window.Commands.Find("lua.test-receipt") == null), "disable removes contributions");
        if (Environment.GetEnvironmentVariable("OVERSHELL_CAPTURE_PLUGIN") is { Length: 40 } commit && commit.All(char.IsAsciiHexDigit))
        {
            // Opt-in gallery pass: open the actual public source for review only.
            store.Remove("test-receipt");
            var sample = await store.InstallAsync("github.com/MoaidHathot/OverShell/examples/plugins/test-receipt", commit);
            var gallery = new PluginReviewWindow(window, sample);
            gallery.Show();
            try
            {
                await Task.Delay(200);
                Capture(gallery, "plugin-public.png");
                gallery.Files.SelectedIndex = 1;
                Assert(gallery.Code.Text.Contains("openReport"), "published plugin source is inspectable before installation");
                Capture(gallery, "plugin-source.png");
            }
            finally { gallery.Close(); }
        }
        Assert(first.IsRunning && pid == first.Session.ProcessId, "original process survives installation and removal");
        Log("=== selftest (plugins) result: ALL PASS ===");
    }
}
