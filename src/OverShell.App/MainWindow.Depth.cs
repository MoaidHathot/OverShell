using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Herd;
using OverShell.Core.Settings;

namespace OverShell.App;

/// <summary>
/// P2 depth (DESIGN.md §12.11): the prompt bar and snippets, tab groups and drag reorder,
/// the explain panel, skins.
/// </summary>
public partial class MainWindow
{
    private IReadOnlyList<Snippet> _snippets = [];
    private readonly List<string> _snippetCommands = [];
    private ExplainWindow? _explain;

    internal PromptBar PromptBarView => Prompt;
    private PromptBar CurrentPrompt => FloatFor(TargetTab)?.Panel.PromptBar ?? (CommandOwner() is TearOffWindow host ? host.PromptBar : Prompt);
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PromptBar, object> _configuredPrompts = new();

    private void ConfigureTerminalWindow(TearOffWindow host) => ConfigurePrompt(host.Tab, host.PromptBar);

    private void ConfigurePrompt(TerminalTab tab, PromptBar prompt)
    {
        if (_configuredPrompts.TryGetValue(prompt, out _)) return;
        _configuredPrompts.Add(prompt, new object());
        prompt.SendRequested = (draft, target) => ForCommandTarget(tab, () => SendPrompt(draft.Text, target, draft.Files) > 0);
        prompt.RouteDescriber = text => PromptAddress.Describe(PromptAddress.Parse(text, AddressableTabs(), tab.Id));
        prompt.HideRequested += () => { prompt.Visibility = Visibility.Collapsed; tab.Surface.Focus(); };
    }

    internal IReadOnlyList<Snippet> LoadedSnippets => _snippets;

    private void InitializeDepth()
    {
        Prompt.SendRequested = (draft, target) => SendPrompt(draft.Text, target, draft.Files) > 0;
        Prompt.RouteDescriber = text => PromptAddress.Describe(PromptAddress.Parse(text, AddressableTabs(), TargetTab?.Id));
        Prompt.HideRequested += () => ShowPromptBar(false);

        _tabStrip.TabMoveRequested += MoveTab;

        _commands.Register("prompt.toggle", "Prompt bar: show / hide", "Prompt", () => ShowPromptBar(CurrentPrompt.Visibility != Visibility.Visible), description: "Type once, send to the focused tab or every agent");
        _commands.Register("prompt.broadcast", "Prompt bar: broadcast to all agents", "Prompt", () =>
        {
            CurrentPrompt.SelectedTarget = PromptTarget.Agents;
            ShowPromptBar(true);
        });
        _commands.Register("prompt.blocked", "Prompt bar: answer the agents needing you", "Prompt", () =>
        {
            CurrentPrompt.SelectedTarget = PromptTarget.Blocked;
            ShowPromptBar(true);
        }, () => Tabs.Any(t => t.State is AgentState.Blocked));

        _commands.Register("tab.moveToGroup", "Move tab to group…", "Tabs", MoveActiveTabToGroup, () => TargetTab is not null, "Empty name removes the tab from its group");
        _commands.Register("tab.moveLeft", "Move tab left / up", "Tabs", () => { if (TargetTab is { } t) MoveTab(t, Tabs.IndexOf(t) - 1); }, () => TargetTab is { } t && Tabs.IndexOf(t) > 0);
        _commands.Register("tab.moveRight", "Move tab right / down", "Tabs", () => { if (TargetTab is { } t) MoveTab(t, Tabs.IndexOf(t) + 1); }, () => TargetTab is { } t && Tabs.IndexOf(t) < Tabs.Count - 1);

        LoadSnippets();
    }

    // ------------------------------------------------------------- prompt bar

    private void ShowPromptBar(bool show)
    {
        var prompt = CurrentPrompt;
        prompt.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            prompt.SetSnippets(_snippets);
            Dispatcher.BeginInvoke(prompt.FocusInput, DispatcherPriority.Input);
        }
        else
        {
            TargetTab?.Surface.Focus();
        }
    }

    /// <summary>Tabs a prompt target resolves to right now.</summary>
    internal IReadOnlyList<TerminalTab> ResolvePromptTargets(PromptTarget target) => target switch
    {
        PromptTarget.Agents => Tabs.Where(t => t.IsAgent && t.AcceptsInput).ToList(),
        PromptTarget.Blocked => Tabs.Where(t => t.State is AgentState.Blocked && t.AcceptsInput).ToList(),
        PromptTarget.Group => TargetTab is { Group: { } group } ? Tabs.Where(t => t.AcceptsInput && string.Equals(t.Group, group, StringComparison.OrdinalIgnoreCase)).ToList() : TargetTab is { } lone ? [lone] : [],
        PromptTarget.All => Tabs.Where(t => t.AcceptsInput).ToList(),
        _ => TargetTab is { } active ? [active] : [],
    };

    /// <summary>The open tabs as the address parser sees them (§12.16).</summary>
    private IReadOnlyList<AddressableTab> AddressableTabs() =>
        DisplayOrder.Select((t, i) => new AddressableTab(t.Id, i, t.Label, t.Group, t.State.ToString(), t.IsAgent, t.AcceptsInput, t.Alias)).ToList();

    /// <summary>
    /// Types <paramref name="text"/> into every target and presses Enter. Address words at
    /// the front (<c>@3</c>, <c>#group</c>, <c>@label</c>, <c>@blocked</c>; §12.16) choose the
    /// tabs and are not sent; without them the combobox target applies. Multi-line text
    /// goes through <see cref="TerminalTab.Paste"/>, so it arrives bracketed where the
    /// application asked for that and as one block everywhere else.
    /// </summary>
    internal int SendPrompt(string text, PromptTarget target, IReadOnlyList<string>? attachments = null)
    {
        attachments ??= [];
        var missing = attachments.FirstOrDefault(path => !File.Exists(path) && !Directory.Exists(path));
        if (missing is not null)
        {
            ShowStatusMessage($"Attachment is no longer available: {missing}");
            return 0;
        }

        var route = PromptAddress.Parse(text, AddressableTabs(), TargetTab?.Id);
        IReadOnlyList<TerminalTab> targets;
        if (route.Addressed)
        {
            if (route.Unmatched.Count > 0)
            {
                ShowStatusMessage($"No tab matches {string.Join(", ", route.Unmatched)}");
                return 0;
            }

            var ids = route.Targets.Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            targets = Tabs.Where(t => ids.Contains(t.Id) && t.AcceptsInput).ToList();
            text = route.Body;
            if (text.Trim().Length == 0 && attachments.Count == 0)
            {
                ShowStatusMessage("Nothing to send after the address");
                return 0;
            }
        }
        else
        {
            targets = ResolvePromptTargets(target).Where(t => t.AcceptsInput).ToArray();
        }

        if (targets.Count == 0)
        {
            ShowStatusMessage(target == PromptTarget.Active ? "No active tab" : "No tab matches that target");
            return 0;
        }

        // Prepare every target's quoting before any input is sent, so a failed path cannot
        // produce a partial broadcast. Address words were removed before appending files.
        var draft = new Core.Input.PromptDraft(text, attachments);
        List<(TerminalTab Tab, string Text)> deliveries;
        try { deliveries = targets.Select(tab => (tab, draft.Compose(tab.FormatFiles))).ToList(); }
        catch (ArgumentException e) { ShowStatusMessage(e.Message); return 0; }
        foreach (var (tab, payload) in deliveries)
        {
            tab.Paste(payload);
            tab.SendText("\r");
        }

        _trace.Write($"prompt -> {(route.Addressed ? PromptAddress.Describe(route) : target.ToString())} ({targets.Count} tab(s)): {text.ReplaceLineEndings(" ")}");
        if (targets.Count > 1)
        {
            ShowStatusMessage($"Sent to {targets.Count} tabs");
        }

        return targets.Count;
    }

    private void LoadSnippets()
    {
        foreach (var id in _snippetCommands)
        {
            _commands.Remove(id);
        }

        _snippetCommands.Clear();

        var problems = new List<string>();
        _snippets = Snippets.Load(AppPaths.SnippetsFile, problems);
        foreach (var problem in problems)
        {
            _trace.Write($"snippets: {problem}");
        }

        foreach (var snippet in _snippets)
        {
            var id = Snippets.CommandId(snippet.Name);
            if (_commands.Find(id) is not null)
            {
                _trace.Write($"snippets: '{snippet.Name}' collides with command {id}; skipped");
                continue;
            }

            var captured = snippet;
            _commands.Register(id, $"Snippet: {snippet.Name}", "Snippets", () => SendPrompt(captured.Text, PromptTarget.Active), description: snippet.Description ?? Truncate(snippet.Text));
            _snippetCommands.Add(id);
        }

        Prompt.SetSnippets(_snippets);
        foreach (var host in _tearOffs) host.PromptBar.SetSnippets(_snippets);
        foreach (var panel in FloatingPanels) panel.PromptBar.SetSnippets(_snippets);
    }

    private static string Truncate(string s)
    {
        var line = s.ReplaceLineEndings(" ").Trim();
        return line.Length <= 80 ? line : line[..77] + "…";
    }

    // ------------------------------------------------------------- groups & order

    /// <summary>Moves a tab to <paramref name="index"/> in the collection, adopting the group of the tab it displaces.</summary>
    private void MoveTab(TerminalTab tab, int index)
    {
        var from = Tabs.IndexOf(tab);
        if (from < 0)
        {
            return;
        }

        index = Math.Clamp(index, 0, Tabs.Count - 1);
        if (index == from)
        {
            return;
        }

        var displaced = Tabs[index];
        if (displaced.Group != tab.Group)
        {
            // Crossing a group boundary means joining that group; the view regroups live.
            tab.Group = displaced.Group;
        }

        Tabs.Move(from, index);
        _trace.Write($"[{tab.Id}] moved {from} -> {index}{(tab.Group is null ? string.Empty : $" (group '{tab.Group}')")}");
    }

    private void MoveActiveTabToGroup()
    {
        if (TargetTab is not { } tab)
        {
            return;
        }

        _palette?.Close();
        var owner = CommandOwner();
        _palette = PaletteWindow.Prompt(owner, "Group name — empty removes the tab from its group", tab.Group ?? string.Empty, name => SetGroup(tab, name));
        _palette.Closed += (_, _) =>
        {
            _palette = null;
            RefocusOwner(owner);
        };
    }

    /// <summary>Sets the group and moves the tab next to that group's last member, so source order stays the visible order.</summary>
    internal void SetGroup(TerminalTab tab, string? name)
    {
        var group = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        tab.Group = group;

        var others = Tabs.Where(t => !ReferenceEquals(t, tab) && string.Equals(t.Group, group, StringComparison.OrdinalIgnoreCase)).ToList();
        if (others.Count > 0)
        {
            var from = Tabs.IndexOf(tab);
            var last = Tabs.IndexOf(others[^1]);
            var target = from < last ? last : last + 1;
            target = Math.Clamp(target, 0, Tabs.Count - 1);
            if (target != from)
            {
                Tabs.Move(from, target);
            }
        }

        _trace.Write($"[{tab.Id}] group -> {group ?? "(none)"}");
    }

    // ------------------------------------------------------------- explain

    private void OpenExplain()
    {
        if (TargetTab is not { } tab)
        {
            return;
        }

        if (_explain is { IsVisible: true })
        {
            _explain.Close();
            return;
        }

        var owner = CommandOwner();
        _explain = new ExplainWindow(owner, tab);
        _explain.Closed += (_, _) =>
        {
            _explain = null;
            RefocusOwner(owner);
        };
        _explain.Show();
    }

    internal ExplainWindow? Explain => _explain;

    // ------------------------------------------------------------- skins

    private void ApplySkinFromSettings()
    {
        var problem = SkinLoader.Apply(_settings.Skin);
        if (problem is not null)
        {
            _trace.Write($"skin: {problem}");
            ShowStatusMessage(problem);
        }
        else if (_settings.Skin is not null)
        {
            _trace.Write($"skin: applied '{_settings.Skin}'");
        }
    }

    /// <summary>True when keyboard focus sits in a WPF text box (prompt bar, palette): editing chords belong to it.</summary>
    private static bool TextInputHasFocus() => Keyboard.FocusedElement is TextBoxBase;
}
