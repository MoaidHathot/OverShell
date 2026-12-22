using System.IO;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Herd;
using OverShell.Core.Input;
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
        WireComposer(prompt, tab);
        prompt.HideRequested += () => { prompt.Visibility = Visibility.Collapsed; tab.Surface.Focus(); };
    }

    internal IReadOnlyList<Snippet> LoadedSnippets => _snippets;

    private void InitializeDepth()
    {
        InitializeComposer();
        Prompt.HideRequested += () => ShowPromptBar(false);

        _tabStrip.TabMoveRequested += MoveTab;

        _commands.Register("prompt.toggle", "Prompt bar: compose message…", "Prompt", () => ShowPromptBar(CurrentPrompt.Visibility != Visibility.Visible), description: "Compose a message, preview recipients and choose how to deliver it");
        _commands.Register("prompt.broadcast", "Prompt bar: broadcast to all agents", "Prompt", () =>
        {
            CurrentPrompt.SelectedTarget = PromptTarget.Agents;
            CurrentPrompt.SelectedDelivery = _settings.Prompts.Mode;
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
            prompt.RefreshPreview();
            Dispatcher.BeginInvoke(prompt.FocusInput, DispatcherPriority.Input);
        }
        else
        {
            TargetTab?.Surface.Focus();
        }
    }

    /// <summary>Tabs a prompt target resolves to right now.</summary>
    internal IReadOnlyList<TerminalTab> ResolvePromptTargets(PromptTarget target, TerminalTab? owner = null) => target switch
    {
        PromptTarget.Agents => Tabs.Where(t => t.IsAgent && t.AcceptsInput).ToList(),
        PromptTarget.Blocked => Tabs.Where(t => t.State is AgentState.Blocked && t.AcceptsInput).ToList(),
        PromptTarget.Group => (owner ?? TargetTab) is { Group: { } group } ? Tabs.Where(t => t.AcceptsInput && string.Equals(t.Group, group, StringComparison.OrdinalIgnoreCase)).ToList() : (owner ?? TargetTab) is { } lone ? [lone] : [],
        PromptTarget.All => Tabs.Where(t => t.AcceptsInput).ToList(),
        _ => (owner ?? TargetTab) is { } active ? [active] : [],
    };

    /// <summary>The open tabs as the address parser sees them (§12.16).</summary>
    private IReadOnlyList<AddressableTab> AddressableTabs() =>
        DisplayOrder.Select((t, i) => new AddressableTab(t.Id, i, t.Label, t.Group, t.State.ToString(), t.IsAgent, t.AcceptsInput, t.Alias)).ToList();

    internal int SendPrompt(string text, PromptTarget target, IReadOnlyList<string>? attachments = null) =>
        SubmitComposer(new PromptDraft(text, attachments), target, _settings.Prompts.Mode, null, null);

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
