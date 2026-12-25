using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Plugins;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private PluginSet _plugins;
    private PluginManager? _pluginManager;
    private readonly PluginStore _pluginStore = PluginStore.For(AppPaths.ConfigRoot);

    private static bool PluginPath(string path) => path.Equals(Path.Combine(AppPaths.ConfigRoot, "plugins.lock.json"), StringComparison.OrdinalIgnoreCase) ||
        (Path.GetDirectoryName(path)?.Equals(Path.Combine(AppPaths.ConfigRoot, "plugins"), StringComparison.OrdinalIgnoreCase) == true &&
        path.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase));

    private void InitializePlugins()
    {
        _commands.Register("plugins.manage", "Manage plugins…", "Plugins", () => ManagePlugins(), description: "Review, update, disable, roll back or remove a package");
        _commands.Register("plugins.install", "Install a plugin…", "Plugins", () => ManagePlugins(install: true), description: "From a GitHub repository or local folder");
        _commands.Register("plugins.folder", "Open plugin declarations", "Plugins", () =>
        {
            var folder = Directory.CreateDirectory(Path.Combine(AppPaths.ConfigRoot, "plugins"));
            OpenFolder(folder.FullName);
        });
        Loaded += (_, _) => NotifyPlugins();
    }

    private void NotifyPlugins()
    {
        if (_closingBlocks || _handoff != null) return;
        PluginNotice.Visibility = Visibility.Collapsed;
        if (_pluginManager != null) return;
        if (_plugins.All.FirstOrDefault(p => p.Problem != null) is { } bad)
            ShowStatusMessage($"{bad.Id}: {bad.Problem}  ·  Manage plugins…");
        else if (_plugins.All.Count(p => p.Status == "Needs review") is > 0 and var count && !_dismissedPlugins)
        {
            PluginNoticeText.Text = $"{count} plugin{(count == 1 ? " needs" : "s need")} your review before installation.";
            PluginNotice.Visibility = Visibility.Visible;
        }
    }

    private bool _dismissedPlugins;
    private void DismissPlugins(object sender, RoutedEventArgs e) { _dismissedPlugins = true; PluginNotice.Visibility = Visibility.Collapsed; }
    private void ReviewPlugins(object sender, RoutedEventArgs e) => ManagePlugins(_plugins.All.FirstOrDefault(p => p.Status == "Needs review")?.Id);

    private void UpdatePlugins(PluginSet next)
    {
        var previous = _plugins;
        _plugins = next;
        bool Changed(string section) => !next.Contributions(section).SequenceEqual(previous.Contributions(section));
        var palettes = Changed("palettes"); var agents = Changed("agents"); var layouts = Changed("layouts");
        if (palettes || agents || layouts) ReloadConfiguration(false, agents: agents, palettes: palettes, layouts: layouts);
        _pluginManager?.Refresh(next);
        NotifyPlugins();
    }

    private void ManagePlugins(string? select = null, bool install = false)
    {
        PluginNotice.Visibility = Visibility.Collapsed;
        if (_pluginManager is { } active) { active.Activate(); return; }
        var owner = CommandOwner();
        var focus = Keyboard.FocusedElement;
        var dialog = _pluginManager = new PluginManager(owner, _pluginStore, _plugins, select, install);
        dialog.Closed += (_, _) => { _pluginManager = null; RefocusOwner(owner, focus); };
        dialog.Show();
    }

    private (string Plugin, SettingKnob Knob, string Value)[] PluginOptions()
    {
        var list = new List<(string, SettingKnob, string)>();
        foreach (var plugin in _plugins.Active)
        {
            var package = plugin.Package!;
            var manifest = package.Manifest();
            if (manifest.Options == null) continue;
            var values = package.Options(plugin.Spec!);
            foreach (var (key, field) in manifest.Options)
            {
                var kind = field.Type == "boolean" ? SettingKind.Toggle : SettingKind.Text;
                var knob = new SettingKnob($"plugins.{plugin.Id}.{key}", $"{manifest.Name}: {field.Label ?? key}", field.Description ?? field.Type,
                    kind, kind == SettingKind.Toggle ? [new("true", "On"), new("false", "Off")] : field.Default is { } d ? [new(d.ToJsonString(), "Default · " + d)] : [])
                {
                    Segments = ["options", key],
                    Validate = s => field.Type switch
                    {
                        "integer" => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? JsoncEdit.ToJson(n) : null,
                        "number" => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d.ToString("R", CultureInfo.InvariantCulture) : null,
                        _ => JsoncEdit.ToJson(s)
                    }
                };
                list.Add((plugin.Id, knob, knob.DisplayValue(values[key])));
            }
        }
        return [.. list];
    }

    private async void SetPluginOption(string plugin, SettingKnob knob, string json)
    {
        try
        {
            await Task.Run(() => _pluginStore.SetOption(plugin, knob.Segments[1], json));
            ShowStatusMessage($"{knob.Title}  ·  {knob.DisplayValue(json)}");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }
}
