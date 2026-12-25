using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Commands;
using OverShell.Core.Input;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.App;

/// <summary>
/// Settings from the palette (§12.22): the two files opened in the editor (written from the
/// commented defaults when missing), a picker that changes one value at a time - the catalog's
/// knobs with their current values, then the values each takes - and the help entries that
/// point at the tutorial and the guide. The change lands in <c>settings.jsonc</c> through an
/// edit that keeps the rest of the file (comments included), and the file watcher applies it
/// the way a hand edit is applied: there is one path for a setting to take effect.
/// </summary>
public partial class MainWindow
{
    private const string DocsUrl = "https://github.com/MoaidHathot/OverShell/blob/main/docs/";

    private const string SettingsGlyph = "\uE713"; // gear
    private const string HelpGlyph = "\uE897";     // question in a circle

    /// <summary>What the last palette change asked for, named in the reload's status line so the cause and the effect read as one.</summary>
    private string? _settingChangeNote;
    private AboutWindow? _about;
    private ShortcutMap? _shortcutMap;
    internal bool RegisteredShortcut(Guid id) => _runtimeHotKeys.ContainsKey(id);

    internal AboutWindow? About => _about;

    private void RegisterSettingsAndHelpCommands(CommandRegistry c)
    {
        c.Register("settings.edit", "Open settings.jsonc", "Settings", () => OpenSettingsFile(AppPaths.SettingsFile, "settings.jsonc"),
            description: "In your editor; written from the commented defaults first when it does not exist. Saved changes apply live");
        c.Register("settings.editKeys", "Open keybindings.jsonc", "Settings", () => OpenSettingsFile(AppPaths.KeybindingsFile, "keybindings.jsonc"),
            description: "Key \u2192 command, Windows Terminal's shape; written from the defaults first when it does not exist");
        c.Register("settings.change", "Change a setting\u2026", "Settings", OpenSettingsPicker,
            description: "Pick a setting, then its value; the change is written into settings.jsonc and applied live");

        // One command per knob too, so typing "opacity" in the palette lands on it directly.
        foreach (var knob in SettingsCatalog.Knobs)
        {
            var captured = knob;
            c.Register($"settings.set.{knob.Path}", $"Setting: {knob.Title}", "Settings", () => OpenValuePicker(captured), description: knob.Description);
        }

        c.Register("help.tutorial", "Help: Tutorial", "Help", () => OpenLink("https://moaidhathot.github.io/OverShell/start/"),
            description: "Your first shell, file preview and native Lua panel (opens in the browser)");
        c.Register("help.brewday", "Help: Try the Brewday checkout", "Help", () => OpenLink("https://moaidhathot.github.io/OverShell/brewday/"),
            description: "Watch or run an example of JSONC, Lua and MCP working together");
        c.Register("help.guide", "Help: User guide", "Help", () => OpenLink(DocsUrl + "GUIDE.md"),
            description: "Everything, by topic: settings, keys, agents, integrations, sessions, the control API (opens in the browser)");
        c.Register("help.keys", "Keyboard shortcuts", "Help", OpenShortcutMap,
            description: "Search the live keybinding map, change leaders and configure Alt-free or Vim navigation");
        c.Register("help.about", "Help: About OverShell", "Help", OpenAbout,
            description: "Show and copy the running version, build, executable path, renderer and configuration locations");
    }

    private void WorkspaceMenu_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenWorkspaceMenu();
    }

    internal void OpenWorkspaceMenu()
    {
        var button = WorkspaceButton;
        var menu = WorkspaceMenus.MenuFor(button);
        void Command(string id, string icon, string? label = null)
        {
            if (_commands.Find(id) is not { } command) return;
            label ??= command.Title.StartsWith("Workspace: ", StringComparison.Ordinal) ? command.Title[11..] : command.Title;
            var item = WorkspaceMenus.Add(menu, label, () => _commands.TryExecute(id), HintFor(id), id == "instance.terminate", icon);
            item.IsEnabled = command.IsEnabled;
            item.Tag = id;
        }
        WorkspaceMenus.Add(menu, $"OverShell {App.DisplayVersion}  ·  {WorkspaceTitle}", null);
        WorkspaceMenus.Separate(menu);
        if (HostConnected)
        {
            Command("instance.switch", "\uE8AB");
            Command("instances.dashboard", "\uE80F");
            Command("instances.manage", "\uE790", "Current workspace…");
            Command("shelf.manage", "\uE8A4");
            Command("session.history", "\uE823", "History…");
            Command("tab.reopenClosed", "\uE7A7");
            WorkspaceMenus.Separate(menu);
            if (_live.Name != "main" || _live.Launch.Pool is not null) Command("instance.main", "\uE756");
            Command("instance.window", "\uE710");
            Command("instance.new", "\uE8AC", "Open or create by name…");
            Command("instance.moveTab", "\uE8DE");
            Command("instance.moveTabs", "\uE762");
            Command("shelf.saveTabs", "\uE74E");
            Command("instance.copyAttach", "\uE8C8");
            Command("instance.closePolicy", "\uE9E9", "Close behavior…");
        }
        else Command("instances.hosts", "\uE968");
        WorkspaceMenus.Separate(menu);
        Command("palette.commands", "\uE721", "Command palette…");
        Command("integrations.connect", "\uE71B");
        Command("help.keys", "\uE765", "Keyboard shortcuts…");
        Command("settings.change", SettingsGlyph, "Settings…");
        if (HostConnected) Command("updates.check", "\uE895", "Check for updates…");
        if (HostConnected) Command("updates.host", "\uE777", "Restart host and restore…");
        Command("help.guide", HelpGlyph, "User guide");
        Command("help.about", "\uE946", "About OverShell");
        if (HostConnected)
        {
            WorkspaceMenus.Separate(menu);
            Command("instance.disconnect", "\uE738");
            Command("instance.terminate", "\uE8BB");
        }
        OpenButtonMenu(button, menu);
    }

    private void OpenShortcutMap()
    {
        if (_shortcutMap is { IsVisible: true } existing) { existing.Activate(); existing.Search.Focus(); return; }
        var owner = CommandOwner();
        var focus = Keyboard.FocusedElement;
        var map = _shortcutMap = new ShortcutMap(this, owner);
        TrackInputWindow(map, routeCommands: false);
        map.Closed += (_, _) =>
        {
            _shortcutMap = null;
            if (!owner.IsVisible || _closingBlocks) return;
            WindowChromeInterop.ActivateLocal(owner);
            RefocusOwner(owner, focus);
        };
        ChromeRendering.Show(map);
    }

    private void OpenAbout()
    {
        if (_about is { IsVisible: true } existing)
        {
            existing.Activate();
            return;
        }
        var owner = CommandOwner();
        var focus = Keyboard.FocusedElement;
        var about = _about = new AboutWindow(owner, _settings.Dashboard.EffectiveMode, InstanceDetail);
        TrackInputWindow(about);
        about.Closed += (_, _) =>
        {
            if (ReferenceEquals(_about, about)) _about = null;
            if (about.ReturnFocus && owner.IsVisible)
            {
                owner.Activate();
                RefocusOwner(owner, focus);
            }
        };
        about.Show();
    }

    /// <summary>Opens the file in whatever edits .jsonc here, writing it from the defaults first when it is missing.</summary>
    private void OpenSettingsFile(string path, string resource)
    {
        try
        {
            if (SettingsFiles.WriteDefault(path, resource, "OverShell"))
            {
                ShowStatusMessage($"Wrote {Path.GetFileName(path)} from the defaults; every line equals the default until you change it");
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No editor is associated with .jsonc, or the write failed: the folder is the fallback.
            ShowStatusMessage($"Could not open {Path.GetFileName(path)} ({e.Message}); opening its folder");
            OpenFolder(Path.GetDirectoryName(path) ?? AppPaths.ConfigRoot);
        }
    }

    /// <summary>Writes the built-in defaults as the user's starting point; never over an existing file. Saved edits then reload live.</summary>
    private void InitSettingsFiles()
    {
        IReadOnlyList<string> written;
        try
        {
            written = SettingsFiles.WriteDefaults("OverShell");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowStatusMessage($"Could not write settings: {e.Message}");
            return;
        }

        ShowStatusMessage(written.Count == 0 ? $"Settings files already exist in {AppPaths.ConfigRoot}" : $"Wrote {string.Join(" and ", written)} to {AppPaths.ConfigRoot}");
        OpenFolder(AppPaths.ConfigRoot);
    }

    // ------------------------------------------------------------ the pickers

    /// <summary>Every knob with its current value; choosing one opens its values.</summary>
    private void OpenSettingsPicker()
    {
        if (_palette is { IsVisible: true })
        {
            _palette.Close();
            return;
        }

        var local = SettingsFiles.Snapshot();
        var shared = IsolatedSettings ? SettingsFiles.SharedSnapshot() : local;
        var pluginOptions = PluginOptions();
        _palette = PaletteWindow.Picker(this, SettingsGlyph, "No such setting - the rest is in settings.jsonc (Open settings.jsonc)", query =>
        {
            var items = new List<(int Score, int Order, PaletteItem Item)>();
            var order = 0;
            foreach (var knob in SettingsCatalog.Knobs)
            {
                var snapshot = SharedSetting(knob) ? shared : local;
                var current = knob.DisplayValue(snapshot.Current(knob.Segments));
                var score = FuzzyMatcher.Score(query.Text, knob.Title, knob.Path, knob.Description);
                if (score is null)
                {
                    continue;
                }

                var captured = knob;
                items.Add((score.Value, order++, new PaletteItem
                {
                    Title = knob.Title,
                    Detail = $"{current}{(snapshot.IsUserSet(knob.Segments) ? string.Empty : " (default)")}  \u00B7  {knob.Description}",
                    Hint = knob.Path,
                    Glyph = SettingsGlyph,
                    Keywords = knob.Path,
                    Invoke = () => OpenValuePicker(captured),
                }));
            }

            foreach (var (plugin, knob, value) in pluginOptions)
            {
                if (FuzzyMatcher.Score(query.Text, knob.Title, knob.Path, knob.Description) is not { } score) continue;
                items.Add((score, order++, new PaletteItem
                {
                    Title = knob.Title, Detail = $"{value}  ·  {knob.Description}", Hint = knob.Path, Glyph = SettingsGlyph,
                    Keywords = knob.Path, Invoke = () => OpenValuePicker(knob, plugin, value)
                }));
            }
            return items.OrderByDescending(i => i.Score).ThenBy(i => i.Order).Select(i => i.Item).ToList();
        });
        _palette.Closed += (_, _) => { _palette = null; ActiveTab?.Surface.Focus(); };
    }

    /// <summary>
    /// The values one knob takes, the current one marked; for numbers and text, what is typed
    /// into the box is offered first when it is a value for this setting.
    /// </summary>
    private void OpenValuePicker(SettingKnob knob, string? plugin = null, string? pluginValue = null)
    {
        var owner = CommandOwner();
        knob = ProfileKnob(knob);
        if (_palette is { IsVisible: true })
        {
            _palette.Close();
        }

        var snapshot = SharedSetting(knob) ? SettingsFiles.SharedSnapshot() : SettingsFiles.Snapshot();
        var current = pluginValue ?? knob.DisplayValue(snapshot.Current(knob.Segments));
        void ApplyValue(string json)
        {
            if (plugin == null) ApplySetting(knob, json);
            else SetPluginOption(plugin, knob, json);
        }
        var placement = knob.Path == "tabs.newTabPosition";
        if (placement) current = _settings.Tabs.EffectiveNewTabPosition;
        var hint = knob.Kind switch
        {
            SettingKind.Number => $"type a number{(double.IsFinite(knob.Min) && double.IsFinite(knob.Max) ? $" from {knob.Min:0.##} to {knob.Max:0.##}" : string.Empty)}, or pick one",
            SettingKind.Text => "type a value, or pick one",
            _ => "no such value",
        };
        _palette = PaletteWindow.Picker(owner, SettingsGlyph, $"{knob.Title}: {hint}", query =>
        {
            var choices = knob.Choices.Concat(knob.MoreChoices?.Invoke() ?? []).ToList();
            if (knob.Path == "profiles.defaultProfile") current = knob.DisplayValue(JsoncEdit.ToJson(_settings.Profiles.DefaultProfile));
            var items = new List<PaletteItem>();
            if (knob.JsonForTyped(query.Text) is { } typedJson)
            {
                var typed = knob.DisplayValue(typedJson);
                items.Add(new PaletteItem
                {
                    Title = $"Use {typed}",
                    Detail = $"{knob.Path} = {typedJson}",
                    Hint = string.Equals(typed, current, StringComparison.OrdinalIgnoreCase) ? "current" : null,
                    Glyph = "\uE70F", // pencil
                    Invoke = () => ApplyValue(typedJson),
                });
            }

            foreach (var choice in choices)
            {
                if (FuzzyMatcher.Score(query.Text, choice.Label, choice.Detail ?? string.Empty, placement ? choice.Json : "") is null)
                {
                    continue;
                }

                var isCurrent = string.Equals(knob.DisplayValue(choice.Json), current, StringComparison.OrdinalIgnoreCase) || ProfileChoiceIsCurrent(knob, choice.Json) ||
                    knob.Path == "instances.identityStyle" && current.Equals("icon", StringComparison.OrdinalIgnoreCase) && choice.Json == "\"integrated\"";
                var captured = choice;
                items.Add(new PaletteItem
                {
                    Title = choice.Label,
                    Detail = placement ? (isCurrent ? "Current  ·  " : "") + choice.Detail :
                        string.IsNullOrEmpty(choice.Detail) ? knob.Path : $"{choice.Detail}  \u00B7  {knob.Path}",
                    TabPreview = placement ? PositionPreview(SettingKnob.Display(choice.Json)) : null,
                    Preferred = placement && isCurrent,
                    Hint = !placement && isCurrent ? "current" : null,
                    Glyph = isCurrent ? "\uE73E" : placement ? null : SettingsGlyph,
                    Invoke = () => ApplyValue(captured.Json),
                });
            }

            return items;
        }, literalQuery: true, context: placement ? PlacementLegend() :
            SharedSetting(knob) ? "Shared setting · applies to all hosts using this configuration" :
            knob.Path.StartsWith("profiles.", StringComparison.Ordinal) ? ProfileSourceDescription : null,
            filterHint: placement ? "New tab position  ·  Type to filter" : null);
        if (knob.Path.StartsWith("profiles.", StringComparison.Ordinal)) _palette.ContextSource = () => ProfileSourceDescription;
        _palette.Closed += (_, _) => { _palette = null; RefocusOwner(owner); };
    }

    private string PlacementLegend()
    {
        const string legend = "C is active  ·  B–E are grouped  ·  C and D share a project  ·  + is new";
        return _modes?.PlacementSource is { } source
            ? legend + $"\nLua rule: {Path.GetFileName(source)}  ·  This setting is its fallback."
            : legend;
    }

    private static TabPreviewChip[] PositionPreview(string strategy)
    {
        var cells = "ABCDEF".Select(c => new TabPreviewChip(c.ToString(), Current: c == 'C', Outer: c is 'A' or 'F')).ToList();
        cells.Insert(Core.Tabs.TabPlacement.PreviewIndex(strategy), new("+", Inserted: true));
        return cells.ToArray();
    }

    private static bool SharedSetting(SettingKnob knob) => knob.Path is "notifications.trayIcon" or "instances.onLaunch" or "updates.onNewerLaunch";

    private string? LeaderProblem(SettingKnob knob, string key)
    {
        if (!KeyProfile.IsLeader(key) || !KeyChord.TryParse(key, out var chord)) return "choose a Ctrl chord or function key";
        var profile = _keybindings.Profile;
        if (chord == (knob.Path == "keys.leader" ? profile.Herd : profile.Leader)) return "the other leader already uses this chord";
        if (profile.AltFree && chord.Modifiers.HasFlag(ChordModifiers.Alt)) return "Alt-free mode reserves Alt for your window manager";
        if (_keybindings.TryResolve(chord, out var command)) return $"{chord} already runs {command}";
        if (RuntimeShortcuts.Any(s => s.Global && KeyChord.TryParse(s.Binding.Keys, out var global) && global == chord))
            return "a global tab shortcut uses this chord";
        if (_extensions.Loaded.OfType<Extensions.SummonExtension>().Any(s => s.IsRegistered) &&
            KeyChord.TryParse(_shell.ExtensionSettings<Extensions.SummonExtension.SummonSettings>("summon").Keys, out var summon) && summon == chord)
            return "this chord summons OverShell";
        return null;
    }

    /// <summary>
    /// Writes the value into settings.jsonc. Nothing is applied here: the file watcher reloads
    /// it within half a second exactly as it would a hand edit, and its status line names the
    /// change (<see cref="_settingChangeNote"/>), so what the palette did and what the file
    /// says can never disagree.
    /// </summary>
    internal bool ApplySetting(SettingKnob knob, string json)
    {
        var display = knob.DisplayValue(json);
        if (knob.Path is "keys.leader" or "extensions.herd.mode.leader" && LeaderProblem(knob, SettingKnob.Display(json)) is { } problem)
        {
            ShowStatusMessage($"{knob.Title}: {problem}");
            return false;
        }
        var shared = IsolatedSettings && SharedSetting(knob);
        if (shared && new SessionPrompt(CommandOwner(), "Change the shared setting?",
            "This window is isolated. The setting affects all session hosts using the shared configuration.",
            $"{SettingsFiles.SharedFile}\n{knob.Title}: {display}", "Save shared setting").Ask() != SessionChoice.Proceed) return false;
        string? error;
        var saved = shared ? SettingsFiles.SetShared(knob.Segments, json, "OverShell", out error)
            : SettingsFiles.Set(knob.Segments, json, "OverShell", out error);
        if (!saved)
        {
            ShowStatusMessage($"{knob.Title}: not changed - {error}");
            _trace.Write($"settings: {knob.Path} = {json} not written: {error}");
            return false;
        }

        if (shared)
        {
            ShowStatusMessage($"{knob.Title}: {display} · saved to shared settings");
            return true;
        }
        _settingChangeNote = $"{knob.Title} = {display}";
        _trace.Write($"settings: {knob.Path} = {json} written to {AppPaths.SettingsFile}");
        ShowStatusMessage($"{knob.Title} = {display}  \u00B7  written to settings.jsonc, applying\u2026");
        return true;
    }

    /// <summary>The note for the reload's status line, once.</summary>
    private string? TakeSettingChangeNote()
    {
        var note = _settingChangeNote;
        _settingChangeNote = null;
        return note;
    }

    // ------------------------------------------------------------ first run

    /// <summary>
    /// The first start on this machine - no state, no session, no history yet: a few dim lines
    /// above the first prompt saying how to get around, with the keys as they are bound (a
    /// changed binding shows its own chord), and where the tutorial is. Output into the
    /// terminal, not input: it scrolls away like any text and never reaches the shell (§7.8).
    /// </summary>
    private string? WelcomePreamble()
    {
        if (StartFresh || File.Exists(AppPaths.StateFile) || File.Exists(AppPaths.SessionFile) || SessionHistory.List(AppPaths.StateRoot).Count > 0)
        {
            return null;
        }

        string Key(string command, string fallback) => HintFor(command) ?? fallback;
        var lines = new[]
        {
            "OverShell · A terminal your AI knows how to use.",
            $"  {Key("palette.commands", "Ctrl+Shift+P"),-18} commands - type to search; every feature is in there",
            $"  {Key("tab.new", "Ctrl+Shift+T"),-18} new tab        {Key("palette.tabs", "Ctrl+Shift+Space"),-18} switch tabs",
            $"  {Key("tab.newWithProfile", "Ctrl+Shift+N"),-18} choose a profile - type to search, Enter to open",
            $"  {Key("tab.jumpToAttention", "Ctrl+Shift+J"),-18} jump to the agent that needs you",
            "  Help: Tutorial in the palette opens your first workspace guide.",
            "  Search for Connect your AI to set up your agent's MCP tools.",
        };
        var sb = new System.Text.StringBuilder("\u001b[2m");
        foreach (var line in lines)
        {
            sb.Append(line).Append("\r\n");
        }

        sb.Append("\u001b[0m\u001b[2;3m\u2014 welcome; this note shows on the first start only \u2014\u001b[0m\r\n\r\n");
        _trace.Write("start: first run on this machine - the welcome note goes above the first prompt");
        return sb.ToString();
    }

    /// <summary>For the self-test: the text the welcome note carries, without the escapes.</summary>
    internal static bool LooksLikeWelcome(IEnumerable<string> rows) =>
        rows.Any(r => r.Contains("Help: Tutorial", StringComparison.Ordinal)) && rows.Any(r => r.Contains("this note shows on the first start only", StringComparison.Ordinal));
}
