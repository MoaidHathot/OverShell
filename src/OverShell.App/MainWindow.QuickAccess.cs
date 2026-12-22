using System.Text.Json.Nodes;
using OverShell.Core.Commands;
using OverShell.Core.Extensibility;
using OverShell.Core.Input;
using OverShell.Core.Tabs;

namespace OverShell.App;

public partial class MainWindow
{
    private TabAddressing _addresses = null!;
    private readonly RuntimeBindings _runtimeShortcuts = new();
    private readonly Dictionary<Guid, int> _runtimeHotKeys = [];
    private readonly List<RuntimeBinding> _incomingShortcuts = [];
    internal ITabAddressing Addresses => _addresses;
    internal IReadOnlyList<RuntimeBinding> RuntimeShortcuts => _runtimeShortcuts.Items;

    private void InitializeQuickAccess()
    {
        _addresses = new TabAddressing(() => Tabs.Select(t => new TabIdentity(t.Id, t.Label)).ToArray());
        _addresses.Changed += change =>
        {
            if (_tabsById.TryGetValue(change.TabId, out var tab)) tab.SetAlias(change.Alias);
        };
        _commands.Dispatch = (invocation, run) =>
        {
            if (!HostConnected && !invocation.Id.StartsWith("help.", StringComparison.OrdinalIgnoreCase)) return true;
            if (StagingWindow && invocation.Id != "instance.cancelTransfer") return true;
            var explicitTarget = invocation.Arguments.ContainsKey("target");
            var tab = explicitTarget ? ResolveTarget(invocation)
                : invocation.Context.TabId is { } id ? _tabsById.GetValueOrDefault(id) : null;
            if (tab is null && (explicitTarget || invocation.Context.TabId is not null))
            {
                if (!explicitTarget) ShowStatusMessage("The target tab has closed");
                return true;
            }
            return ForCommandTarget(tab, run);
        };
        _commands.Register("tab.activate", "Activate tab by address", "Tabs", invocation =>
        {
            if (ResolveTarget(invocation) is { } tab)
            {
                ShowPresentationResult(Presentations.ShowNormally(tab.Id));
            }
            return true;
        });
        _commands.Register("tab.alias", "Set tab alias…", "Tabs", invocation =>
        {
            if (ResolveTarget(invocation) is not { } tab) return true;
            if (invocation.Arguments.ContainsKey("alias"))
            {
                if (invocation.Arguments["alias"] is not null && !(invocation.Arguments["alias"] is JsonValue value && value.TryGetValue<string>(out _)))
                    ShowStatusMessage("Alias must be text or null");
                else ShowAliasResult(tab, _addresses.Assign(tab.Id, invocation.Arguments["alias"]?.GetValue<string>()));
            }
            else EditAlias(tab);
            return true;
        }, description: "A short unique address, kept only while this tab is open; empty clears it");
        _commands.Register("tab.shortcut.assign", "Assign tab shortcut…", "Tabs", invocation =>
        {
            if (ResolveTarget(invocation) is { } tab) EditShortcut(tab);
            return true;
        }, description: "An application chord, leader sequence or global hotkey for this live tab");
        _commands.Register("tab.shortcut.remove", "Remove tab shortcuts", "Tabs", invocation =>
        {
            if (ResolveTarget(invocation) is { } tab)
                foreach (var item in RuntimeShortcuts.Where(i => i.TabId == tab.Id).ToArray()) RemoveRuntimeShortcut(item.Id);
            return true;
        });
        _commands.Register("tab.identify", "Show this tab's number and ID", "Tabs", invocation =>
        {
            if (ResolveTarget(invocation) is { } tab)
                ShowStatusMessage($"Tab {DisplayOrder.IndexOf(tab) + 1} · {tab.DisplayLabel} · ID {tab.Id}");
            return true;
        }, description: "Inspect the current tab-order number and stable runtime address when needed");
    }

    internal TerminalTab? ResolveTarget(CommandInvocation invocation)
    {
        TabSelector? selector;
        if (invocation.Arguments.ContainsKey("target"))
        {
            selector = TabSelector.Parse(invocation.Arguments["target"]);
            if (selector is null) { ShowStatusMessage("Target must contain exactly one id, alias or label"); return null; }
        }
        else selector = new TabSelector(Id: invocation.Context.TabId ?? TargetTab?.Id);
        var result = _addresses.Resolve(selector);
        if (result.TabId is { } id && _tabsById.TryGetValue(id, out var tab)) return tab;
        ShowStatusMessage(result.Error ?? "The target tab has closed");
        return null;
    }

    internal bool ExecuteForTab(string command, TerminalTab tab, JsonObject? arguments = null) =>
        ForCommandTarget(tab, () => _commands.TryExecute(command, arguments, new CommandContext(tab.Id, tab.Detached ? tab.Id : null)));

    private async void EditAlias(TerminalTab tab)
    {
        var alias = await _shell.Ui.PromptAsync("Tab alias — empty clears it (this open tab only)", tab.Alias ?? string.Empty);
        if (alias is not null) ShowAliasResult(tab, _addresses.Assign(tab.Id, alias));
    }

    private void ShowAliasResult(TerminalTab tab, TabActionResult result) =>
        ShowStatusMessage(result.Success ? tab.Alias is { } alias ? $"@{alias} → {tab.Label}" : "Tab alias cleared" : result.Error!);

    private async void EditShortcut(TerminalTab tab)
    {
        var actions = new List<PickItem> { new("Activate tab", Tag: "tab.activate") };
        if (_commands.Find("tab.float.toggle") is not null) actions.Add(new("Toggle floating", Tag: "tab.float.toggle"));
        var action = await _shell.Ui.PickAsync("⌨", "Choose a shortcut action", actions);
        if (action?.Tag is not string command || !Tabs.Contains(tab) || !IsVisible) return;
        var scope = await _shell.Ui.PickAsync("⌨", "Choose shortcut scope", [new("In OverShell", Tag: false), new("Global hotkey", "Available from other applications", Tag: true)]);
        if (scope?.Tag is not bool global || !Tabs.Contains(tab) || !IsVisible) return;
        var keys = await _shell.Ui.PromptAsync(global ? "Global shortcut — e.g. ctrl+shift+f9" : "Shortcut — e.g. ctrl+shift+f9 or ctrl+shift+f9 b");
        if (string.IsNullOrWhiteSpace(keys)) return;
        var result = AssignRuntimeShortcut(tab.Id, new Keybinding(keys, command, Arguments: new JsonObject { ["target"] = new JsonObject { ["id"] = tab.Id } }), global);
        ShowStatusMessage(result.Error ?? $"{keys} → {tab.DisplayLabel} (until this tab closes)");
    }

    internal RuntimeBindingResult AssignRuntimeShortcut(string tabId, Keybinding binding, bool global)
    {
        if (!HostConnected || _handoff is not null) return new(null, "Wait for the terminal connection before assigning a shortcut");
        if (!_tabsById.ContainsKey(tabId)) return new(null, "The tab has closed");
        if (binding.Command is null || _commands.Find(binding.Command) is null) return new(null, "Unknown command");
        // The registration is owned by and addresses this ID even after aliases or labels change.
        var args = binding.Arguments?.DeepClone().AsObject() ?? new JsonObject();
        args["target"] = new JsonObject { ["id"] = tabId };
        binding = binding with { Arguments = args };
        var result = _runtimeShortcuts.Add(tabId, binding, _keybindings, global);
        if (result.Registration is not { } registration) return result;
        if (global && RegisterRuntimeHotKey(registration) is { } error)
        {
            _runtimeShortcuts.Remove(registration.Id);
            return new(null, error);
        }
        RefreshRuntimeShortcuts();
        PublishLive();
        return result;
    }

    private string? RegisterRuntimeHotKey(RuntimeBinding item)
    {
        if (!KeyChord.TryParse(item.Binding.Keys, out var chord)) return "Invalid shortcut";
        // Unlike the host-wide summon key, this registration belongs to the
        // live terminal, which may now be in a different named window.
        var (handle, error) = _shell.HotKeys.Register(chord, () =>
        {
            if (_tabsById.TryGetValue(item.TabId, out var target)) ExecuteForTab(item.Binding.Command!, target, item.Binding.Arguments);
        });
        if (handle is not { } id) return error ?? "Windows could not register the shortcut";
        _runtimeHotKeys[item.Id] = id;
        return null;
    }

    private string? ImportShortcuts()
    {
        if (_incomingShortcuts.Count == 0) return null;
        // Reattaching the same workspace retains the normal runtime-over-file priority.
        // A move into another workspace must not shadow its keys.
        return _runtimeShortcuts.Restore(_incomingShortcuts, _incoming ? _keybindings : new KeybindingMap());
    }

    private void ActivateShortcuts()
    {
        if (_incomingShortcuts.Count == 0) return;
        var globals = _incomingShortcuts.Where(i => i.Global).ToArray();
        _incomingShortcuts.Clear();
        RefreshRuntimeShortcuts();
        foreach (var item in globals) RestoreHotKey(item);
    }

    private async void RestoreHotKey(RuntimeBinding item)
    {
        // The old HWND may still own the chord for a moment after the commit.
        // Never bind a removed shortcut or a tab that has moved away again.
        for (var retry = 0; retry <= 20; retry++)
        {
            if (!HostConnected || !IsLoaded || !RuntimeShortcuts.Any(r => r.Id == item.Id) || _runtimeHotKeys.ContainsKey(item.Id)) return;
            if (RegisterRuntimeHotKey(item) is not { } error)
            {
                UpdateShortcutHints();
                return;
            }
            if (retry == 20)
            {
                ShowStatusMessage($"Global shortcut {item.Binding.Keys} unavailable: {error}");
                UpdateShortcutHints();
                return;
            }
            await Task.Delay(150);
        }
    }

    internal bool RemoveRuntimeShortcut(Guid id)
    {
        if (_handoff is not null || !ReleaseShortcut(id)) return false;
        RefreshRuntimeShortcuts();
        PublishLive();
        return true;
    }

    private bool ReleaseShortcut(Guid id)
    {
        if (!_runtimeShortcuts.Remove(id)) return false;
        if (_runtimeHotKeys.Remove(id, out var handle)) _shell.Ui.UnregisterGlobalHotKey(handle);
        return true;
    }

    private void RefreshRuntimeShortcuts()
    {
        LoadKeybindings();
        UpdateShortcutHints();
    }

    private void UpdateShortcutHints()
    {
        foreach (var tab in Tabs)
            tab.SetShortcutHint(string.Join(" · ", RuntimeShortcuts.Where(i => i.TabId == tab.Id).Select(i => i.Binding.Keys +
                (i.Global ? _runtimeHotKeys.ContainsKey(i.Id) ? " (global)" : " (global unavailable)" : ""))));
    }

    private void ForgetQuickAccess(TerminalTab tab)
    {
        _floatingPrompts.Remove(tab.Id);
        _floatPlacements.Remove(tab.Id);
        _addresses.Forget(tab.Id);
        var removed = RuntimeShortcuts.Where(i => i.TabId == tab.Id).ToArray();
        foreach (var item in removed) ReleaseShortcut(item.Id);
        if (removed.Length > 0) RefreshRuntimeShortcuts();
    }
}
