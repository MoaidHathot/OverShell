using System.Text.Json.Nodes;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;

namespace OverShell.Core.Integrations;

public enum ControlStatus
{
    Ok,
    NotFound,
    Refused,
    BadRequest,
    Disconnected,
}

/// <summary>What a control call came to: Ok, or why not - the HTTP layer picks the status code.</summary>
public sealed record ControlResult(ControlStatus Status, string? Message = null)
{
    public JsonObject? Data { get; init; }
    public static readonly ControlResult Ok = new(ControlStatus.Ok);
    public static readonly ControlResult Disconnected = new(ControlStatus.Disconnected, "Session host disconnected. Reconnect before sending commands.");

    public static ControlResult NotFound(string key) => new(ControlStatus.NotFound, $"no tab '{key}'");

    public static ControlResult Refused(string why) => new(ControlStatus.Refused, why);

    public static ControlResult BadRequest(string why) => new(ControlStatus.BadRequest, why);
}

public sealed record InputRequest(string Text, bool Enter, Guid Controller, int? WaitSeconds = null)
{
    public string? Client { get; init; }
}

/// <summary>
/// The control API's meaning (DESIGN.md §12.18), on the extensibility surface alone: list and
/// describe tabs, read a screen, send text, answer or reply, open a tab, wait for a state,
/// close. The HTTP routes and the MCP tools are two spellings of this one class, and anything
/// an extension can do in-process is what a caller gets over the wire - no more.
/// <para>
/// Everything touches the UI through <see cref="IShell.Post"/>, so callers can live on any
/// thread. A tab is named by its id or, when that is unique, its label.
/// </para>
/// </summary>
public sealed class ShellControl
{
    /// <summary>Longest a wait call is held; a caller that wants longer calls again.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(120);

    /// <summary>How long a screen read gives the terminal to answer a fresh request before the rows are taken as they are.</summary>
    private static readonly TimeSpan ScreenSettle = TimeSpan.FromMilliseconds(350);

    private readonly IShell _shell;
    public Func<ITab, InputRequest, CancellationToken, Task<ControlResult>>? ReviewInput { get; init; }
    public Action<ITab, Guid>? Created { get; init; }
    public Func<ITab, bool>? CanClose { get; init; }
    public Action<ITab, string, string?, Guid, string>? Activity { get; init; }
    public CommandRuns Runs { get; } = new();
    public TerminalEvents Events { get; } = new();
    public bool IsConnected => _shell.IsConnected;

    public ShellControl(IShell shell)
    {
        _shell = shell;
    }

    public Task<JsonObject> BlocksAsync(string operation, JsonObject args, CancellationToken token = default) => OnUiAsync(() =>
        _shell.Blocks?.ExecuteAsync(operation, args, controlled: true, token) ?? Task.FromResult(new JsonObject { ["error"] = "This host does not support blocks" })).Unwrap();

    /// <summary>A tab by id, else by a label only one tab carries (case-insensitive); null when neither.</summary>
    public static ITab? Resolve(IShell shell, string key)
    {
        var tab = Lookup(shell, key);
        return tab is not null && shell.Blocks?.AllowsTerminalControl(tab.Id) != false ? tab : null;
    }

    private static ITab? Lookup(IShell shell, string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        if (key.StartsWith("alias:", StringComparison.OrdinalIgnoreCase))
            return shell.Addresses.Resolve(new Tabs.TabSelector(Alias: key[6..])).TabId is { } aliasId ? shell.Find(aliasId) : null;

        if (shell.Find(key) is { } byId)
        {
            return byId;
        }

        if (shell.Addresses.Resolve(new Tabs.TabSelector(Alias: key)).TabId is { } address) return shell.Find(address);

        var byLabel = shell.Tabs.Where(t => string.Equals(t.Label, key, StringComparison.OrdinalIgnoreCase)).ToList();
        return byLabel.Count == 1 ? byLabel[0] : null;
    }

    /// <summary>A tab as the API describes it: identity, state and the ways back in.</summary>
    public static JsonObject Describe(ITab t) => new()
    {
        ["id"] = t.Id,
        ["label"] = t.Label,
        ["alias"] = t.Alias,
        ["shortcutHint"] = t.ShortcutHint,
        ["title"] = t.Title,
        ["harness"] = t.Harness,
        ["isAgent"] = t.IsAgent,
        ["isConnected"] = t.IsConnected,
        ["state"] = t.IsConnected ? t.State.ToString() : "Disconnected",
        ["unread"] = t.Unread,
        ["needsAttention"] = t.NeedsAttention,
        ["attentionSince"] = t.AttentionSince?.ToString("o"),
        ["lastActivity"] = t.LastActivity?.ToString("o"),
        ["cwd"] = t.WorkingDirectory,
        ["project"] = t.Project,
        ["group"] = t.Group,
        ["isRunning"] = t.IsRunning,
        ["acceptsInput"] = t.AcceptsInput,
        ["promptReady"] = t.PromptReady,
        ["isActive"] = t.IsActive,
        ["isFocused"] = t.IsFocused,
        ["fontSize"] = t.FontSize,
        ["defaultFontSize"] = t.DefaultFontSize,
        ["floating"] = t.Floating,
        ["detached"] = t.Detached,
        ["scratch"] = t.Lifetime.Scratch,
        ["restore"] = t.Lifetime.Restore,
        ["history"] = t.Lifetime.History,
        ["onExit"] = t.Lifetime.OnExit.ToString(),
        ["isOneShot"] = t.IsOneShot,
        ["exitCode"] = t.ExitCode,
        ["explain"] = t.Explain,
        ["summary"] = t.Summary,
        ["sessionId"] = t.SessionId,
        ["sessionTitle"] = t.SessionTitle,
        ["replyChannel"] = t.ReplyChannel.ToString(),
        ["request"] = t.AcceptsInput && t.OpenRequest is { } r
            ? new JsonObject { ["id"] = r.Id, ["kind"] = r.Kind, ["title"] = r.Title, ["at"] = r.At.ToString("o") }
            : null,
    };

    public Task<JsonArray> ListAsync() => OnUiAsync(() =>
    {
        var array = new JsonArray();
        foreach (var tab in _shell.DisplayOrder)
        {
            if (_shell.Blocks?.AllowsTerminalControl(tab.Id) == false) continue;
            array.Add(Describe(tab));
        }

        return array;
    });

    public Task<JsonObject?> DescribeAsync(string key) => OnUiAsync(() => Resolve(_shell, key) is { } t ? Describe(t) : null);

    internal async Task<ControlResult> ResultAsync(string key, string run, Guid controller, int timeout, CancellationToken stop)
    {
        var id = await OnUiAsync(() => Resolve(_shell, key)?.Id).ConfigureAwait(false);
        if (id == null) return ControlResult.NotFound(key);
        var result = await Runs.WaitAsync(id, run, controller, TimeSpan.FromSeconds(timeout), stop).ConfigureAwait(false);
        return await OnUiAsync(() => IsConnected && Resolve(_shell, id)?.Id == id ? result : ControlResult.Disconnected).ConfigureAwait(false);
    }

    /// <summary>The viewport, oldest row first, after asking the terminal for a fresh copy.</summary>
    public async Task<JsonObject?> ScreenAsync(string key)
    {
        var requested = await OnUiAsync(() =>
        {
            var tab = Resolve(_shell, key);
            tab?.RequestScreen();
            return tab?.Id;
        }).ConfigureAwait(false);
        if (requested is null)
        {
            return null;
        }

        await Task.Delay(ScreenSettle).ConfigureAwait(false);
        return await OnUiAsync(() =>
        {
            if (_shell.Find(requested) is not { } tab || _shell.Blocks?.AllowsTerminalControl(requested) == false)
            {
                return null;
            }

            var rows = new JsonArray();
            foreach (var row in tab.ScreenRows)
            {
                rows.Add(row.TrimEnd());
            }

            return new JsonObject
            {
                ["id"] = tab.Id,
                ["state"] = tab.State.ToString(),
                ["rows"] = rows,
                ["text"] = string.Join('\n', tab.ScreenRows.Select(r => r.TrimEnd())).TrimEnd('\n'),
            };
        }).ConfigureAwait(false);
    }

    private static ControlResult? InputError(ITab tab) => !tab.IsConnected ? ControlResult.Disconnected :
        !tab.IsRunning ? ControlResult.Refused("the tab's process has exited") :
        !tab.AcceptsInput ? ControlResult.Refused("This window does not own terminal input. Check the transfer status.") : null;

    public static Guid Controller(JsonObject? body) => Guid.TryParseExact(Str(body, "_controller"), "N", out var id) ? id : Guid.Empty;

    internal Task<ControlResult> InputAsync(string key, InputRequest request, CancellationToken cancel)
    {
        if (ReviewInput is null) return request.WaitSeconds.HasValue ? Task.FromResult(ControlResult.Refused("No command tracker")) : SendDirectAsync(key, request.Text, request.Enter);
        return OnUiAsync(() =>
        {
            if (Resolve(_shell, key) is not { } tab) return Task.FromResult(ControlResult.NotFound(key));
            if (InputError(tab) is { } error) return Task.FromResult(error);
            return ReviewInput(tab, request, cancel);
        }).Unwrap();
    }

    /// <summary>Types <paramref name="text"/> into the tab, with Enter when asked; the text itself goes through the paste path so brackets and newlines arrive whole.</summary>
    public Task<ControlResult> SendAsync(string key, string text, bool enter) => InputAsync(key, new(text, enter, Guid.Empty), default);

    private Task<ControlResult> SendDirectAsync(string key, string text, bool enter) => OnUiAsync(() =>
    {
        if (Resolve(_shell, key) is not { } tab)
        {
            return ControlResult.NotFound(key);
        }

        if (InputError(tab) is { } error) return error;

        if (text.Length > 0)
        {
            tab.Paste(text);
        }

        if (enter)
        {
            tab.SendText("\r");
        }

        if (InputError(tab) is { } lost) return lost;
        _shell.Trace($"[{tab.Id}] control: sent {text.Length} char(s){(enter ? " + Enter" : string.Empty)}");
        return ControlResult.Ok;
    });

    /// <summary>
    /// Approve or deny the open request (<paramref name="answer"/> = approve | deny), else free
    /// text as the reply - each the way <see cref="ITab.Answer"/> / <see cref="ITab.Reply"/> do it
    /// (§12.17): the integration's own API when it listens, the rule file's keys, typed text.
    /// </summary>
    public Task<ControlResult> ReplyAsync(string key, string? answer, string? text) => ReplyAsync(key, answer, text, null, default);

    internal Task<ControlResult> ReplyAsync(string key, string? answer, string? text, string? client, Guid controller) => OnUiAsync(() =>
    {
        if (Resolve(_shell, key) is not { } tab)
        {
            return ControlResult.NotFound(key);
        }

        if (InputError(tab) is { } error) return error;
        if (!tab.IsAgent)
        {
            return ControlResult.Refused("the tab is not running an agent");
        }
        if (tab.ReplyChannel == ReplyChannel.None) return ControlResult.Refused("No live reply channel. Respond in the terminal.");

        if (answer is not null)
        {
            var approve = answer.Equals("approve", StringComparison.OrdinalIgnoreCase) || answer.Equals("yes", StringComparison.OrdinalIgnoreCase) || answer.Equals("y", StringComparison.OrdinalIgnoreCase);
            var deny = answer.Equals("deny", StringComparison.OrdinalIgnoreCase) || answer.Equals("no", StringComparison.OrdinalIgnoreCase) || answer.Equals("n", StringComparison.OrdinalIgnoreCase);
            if (!approve && !deny)
            {
                return ControlResult.BadRequest("\"answer\" is approve or deny");
            }

            if (!tab.Answer(approve))
            {
                if (InputError(tab) is { } denied) return denied;
                return ControlResult.Refused($"{tab.Label} has no yes/no channel (reply channel {tab.ReplyChannel}); send text instead");
            }

            if (!tab.IsConnected) return ControlResult.Disconnected;
            Activity?.Invoke(tab, "Reply", client, controller, approve ? "Approve" : "Deny");
            _shell.Trace($"[{tab.Id}] control: {(approve ? "approved" : "denied")} via {tab.ReplyChannel}");
            return ControlResult.Ok;
        }

        if (string.IsNullOrEmpty(text))
        {
            return ControlResult.BadRequest("\"answer\" (approve | deny) or \"text\" is required");
        }

        tab.Reply(text);
        if (InputError(tab) is { } lost) return lost;
        Activity?.Invoke(tab, "Reply", client, controller, text);
        _shell.Trace($"[{tab.Id}] control: replied via {tab.ReplyChannel}");
        return ControlResult.Ok;
    });

    /// <summary>
    /// Opens a tab from a request body: <c>profile</c>, <c>cwd</c>, <c>label</c>, <c>group</c>,
    /// <c>command</c> (typed at the shell prompt), <c>prompt</c> (the agent's first prompt),
    /// <c>activate</c>; or <c>harness</c> (opencode, copilot, ...) for the rule file's launch
    /// command. Null when no profile could be launched.
    /// </summary>
    public Task<(JsonObject? Tab, ControlResult Result)> OpenAsync(JsonObject body) => OnUiAsync(() =>
    {
        if (!IsConnected) return (null, ControlResult.Disconnected);
        var request = Tabs.TabRequestParser.Parse(body, out var parseError);
        if (request is null) return ((JsonObject?)null, ControlResult.BadRequest(parseError!));
        var command = Str(body, "command");
        if (Str(body, "harness") is { Length: > 0 } harness)
        {
            var rules = _shell.AgentRules.FirstOrDefault(r => r.Id.Equals(harness, StringComparison.OrdinalIgnoreCase));
            if (rules is null)
            {
                return ((JsonObject?)null, ControlResult.BadRequest($"no agent rules for harness '{harness}'; known: {string.Join(", ", _shell.AgentRules.Select(r => r.Id))}"));
            }

            if (string.IsNullOrWhiteSpace(rules.Launch))
            {
                return (null, ControlResult.Refused($"the rules for '{harness}' name no launch command"));
            }

            command = string.IsNullOrWhiteSpace(command) ? rules.Launch : $"{rules.Launch} {command}";
        }

        if ((request.Position?.After ?? request.Position?.Before) is { } anchor &&
            (_shell.Find(anchor) is null || _shell.Blocks?.AllowsTerminalControl(anchor) == false))
            return (null, ControlResult.BadRequest("The tab placement anchor is unavailable"));
        request = request with { Command = command, Controlled = true };
        var tab = _shell.OpenTab(request, out var error);
        if (tab is null)
        {
            return (null, ControlResult.Refused(error ?? "no launchable profile"));
        }

        var controller = Controller(body);
        if (controller != Guid.Empty) Created?.Invoke(tab, controller);
        Activity?.Invoke(tab, "Open", Str(body, "_client"), controller, command ?? request.Process?.Executable ?? "New terminal");
        _shell.Trace($"[{tab.Id}] control: opened{(command is null ? string.Empty : " with command")}{(request.Prompt is null ? string.Empty : " and a first prompt")}");
        return (Describe(tab), ControlResult.Ok);
    });

    /// <summary>
    /// Holds until the tab's state is one of <paramref name="states"/> (default: anything but
    /// Working and Unknown - the agent stopped for some reason), the tab closes, or
    /// <paramref name="timeout"/> passes. Polls the UI thread four times a second; the answer
    /// says which of the three it was.
    /// </summary>
    public Task<JsonObject> WaitAsync(string key, IReadOnlyCollection<AgentState>? states, TimeSpan timeout, CancellationToken cancellation) =>
        WaitAsync(key, states, timeout, cancellation, false);

    internal async Task<JsonObject> WaitAsync(string key, IReadOnlyCollection<AgentState>? states, TimeSpan timeout, CancellationToken cancellation, bool prompt)
    {
        var resolvedId = await OnUiAsync(() => Resolve(_shell, key)?.Id).ConfigureAwait(false);
        var wanted = states is { Count: > 0 }
            ? new HashSet<AgentState>(states)
            : [AgentState.Idle, AgentState.Done, AgentState.Blocked, AgentState.Error, AgentState.Exited];
        if (timeout > MaxWait)
        {
            timeout = MaxWait;
        }

        var started = DateTimeOffset.UtcNow;
        var deadline = started + timeout;
        while (true)
        {
            var (found, id, state, connected, ready) = await OnUiAsync(() =>
            {
                var tab = resolvedId is null || _shell.Blocks?.AllowsTerminalControl(resolvedId) == false ? null : _shell.Find(resolvedId);
                return tab is null ? (false, (string?)null, AgentState.Unknown, IsConnected, false) : (true, tab.Id, tab.State, tab.IsConnected, tab.PromptReady);
            }).ConfigureAwait(false);

            if (!connected) return new JsonObject { ["id"] = resolvedId ?? key, ["state"] = "Disconnected", ["isConnected"] = false, ["closed"] = false, ["timedOut"] = false };

            if (!found)
            {
                return new JsonObject { ["id"] = id ?? resolvedId ?? key, ["state"] = "Closed", ["closed"] = true, ["timedOut"] = false, ["waitedMs"] = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds };
            }

            if (prompt ? ready || state == AgentState.Exited : wanted.Contains(state))
            {
                return new JsonObject { ["id"] = id, ["state"] = state.ToString(), ["promptReady"] = ready, ["closed"] = false, ["timedOut"] = false, ["waitedMs"] = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds };
            }

            if (DateTimeOffset.UtcNow >= deadline || cancellation.IsCancellationRequested)
            {
                return new JsonObject { ["id"] = id, ["state"] = state.ToString(), ["closed"] = false, ["timedOut"] = true, ["waitedMs"] = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds };
            }

            try
            {
                await Task.Delay(250, cancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Reported on the next pass as a timeout rather than thrown at the HTTP layer.
            }
        }
    }

    /// <summary>Closes the tab - never the last one: that closes the window, and a remote caller does not get to do that.</summary>
    public Task<ControlResult> CloseAsync(string key) => OnUiAsync(() =>
    {
        if (Resolve(_shell, key) is not { } tab)
        {
            return ControlBlock(key, "close");
        }

        if (_shell.Tabs.Count <= 1)
        {
            return ControlResult.Refused("not the last tab: closing it would close the window");
        }

        if (CanClose?.Invoke(tab) == false) return ControlResult.Refused("This terminal has work to review. Close it in OverShell.");
        _shell.Trace($"[{tab.Id}] control: closed");
        _shell.Close(tab);
        return ControlResult.Ok;
    });

    public Task<ControlResult> AliasAsync(string key, string? alias) => OnUiAsync(() =>
    {
        if (Resolve(_shell, key) is not { } tab) return ControlResult.NotFound(key);
        var result = _shell.Addresses.Assign(tab.Id, alias);
        return result.Success ? ControlResult.Ok : ControlResult.Refused(result.Error!);
    });

    private ControlResult ControlBlock(string key, string action, JsonObject? options = null)
    {
        if (_shell.Blocks is not { } blocks || blocks.Execute("list", new() { ["summary"] = true }, controlled: true)["blocks"] is not JsonArray listed ||
            !listed.Any(b => b?["id"]?.ToString() == key)) return ControlResult.NotFound(key);
        var args = options?.DeepClone().AsObject() ?? new();
        args["block"] = key;
        args["action"] = action;
        var result = blocks.Execute("manage", args, controlled: true);
        return result["error"] is { } problem ? ControlResult.Refused(problem.ToString()) : ControlResult.Ok;
    }

    public Task<ControlResult> PresentAsync(string key, string mode, JsonObject? options = null) => OnUiAsync(() =>
    {
        var tab = Resolve(_shell, key);
        if (mode is "split" or "beside" or "detached" or "pin" or "promote")
            return ControlBlock(tab?.Id ?? key, mode switch { "split" or "beside" => "move", "detached" => "detach", _ => mode }, options);
        if (tab is null)
        {
            var action = mode switch { "floating" => "float", "regular" => "show", "toggle" or "hide" => mode, _ => null };
            return action is null ? ControlResult.BadRequest("Unknown presentation") : ControlBlock(key, action, options);
        }
        var result = mode.ToLowerInvariant() switch
        {
            "floating" => _shell.Presentations.ShowFloating(tab.Id),
            "toggle" => _shell.Presentations.ToggleFloating(tab.Id),
            "hide" => _shell.Presentations.HideFloating(tab.Id),
            "regular" => _shell.Presentations.ShowNormally(tab.Id),
            _ => null,
        };
        return result is null ? ControlResult.BadRequest("mode is floating, toggle, hide or regular")
            : result.Success ? ControlResult.Ok : ControlResult.Refused(result.Error!);
    });

    public Task<ControlResult> ReturnAsync() => OnUiAsync(() =>
        _shell.Navigation.Return() ? ControlResult.Ok : ControlResult.Refused("No return location"));

    public Task<ControlResult> LifetimeAsync(string key, JsonObject body) => OnUiAsync(() =>
    {
        if (Resolve(_shell, key) is not { } tab) return ControlResult.NotFound(key);
        var parsed = Tabs.TabRequestParser.Parse(body, out var error);
        if (parsed is null) return ControlResult.BadRequest(error!);
        var lifetime = tab.Lifetime with
        {
            Scratch = Bool(body, "scratch") ?? tab.Lifetime.Scratch,
            Restore = parsed.Restore ?? tab.Lifetime.Restore,
            History = parsed.History ?? tab.Lifetime.History,
            OnExit = parsed.OnExit ?? tab.Lifetime.OnExit,
        };
        var result = _shell.SetLifetime(tab.Id, lifetime);
        return result.Success ? ControlResult.Ok : ControlResult.Refused(result.Error!);
    });

    public Task<(JsonObject? Binding, ControlResult Result)> ShortcutAsync(string key, JsonObject body) => OnUiAsync(() =>
    {
        if (Resolve(_shell, key) is not { } tab) return ((JsonObject?)null, ControlResult.NotFound(key));
        if (Bool(body, "remove") == true)
        {
            foreach (var binding in _shell.Keys.Runtime.Where(b => b.TabId == tab.Id).ToArray()) _shell.Keys.Remove(binding.Id);
            return (new JsonObject { ["ok"] = true }, ControlResult.Ok);
        }
        var action = Str(body, "action") ?? "tab.activate";
        if (action is not ("tab.activate" or "tab.float.toggle" or "tab.float.show" or "tab.float.hide" or "tab.present.normal"))
            return (null, ControlResult.BadRequest("action must be a tab activation or floating command"));
        if (Str(body, "keys") is not { Length: > 0 } keys) return (null, ControlResult.BadRequest("keys is required"));
        var result = _shell.Keys.Assign(tab.Id, new Input.Keybinding(keys, action), Bool(body, "global") ?? false);
        return result.Registration is { } r
            ? (new JsonObject { ["id"] = r.Id.ToString(), ["tabId"] = r.TabId, ["keys"] = r.Binding.Keys, ["global"] = r.Global }, ControlResult.Ok)
            : (null, ControlResult.Refused(result.Error ?? "Could not assign shortcut"));
    });

    /// <summary>The states a comma-separated list names; unknown names are ignored, so "idle,done,blocked" and "Idle, Done" both work.</summary>
    public static IReadOnlyCollection<AgentState> ParseStates(string? list)
    {
        var states = new List<AgentState>();
        foreach (var name in (list ?? string.Empty).Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<AgentState>(name, ignoreCase: true, out var state))
            {
                states.Add(state);
            }
        }

        return states;
    }

    /// <summary>A string field, or the text of a number or boolean; null when absent or not a value.</summary>
    public static string? Str(JsonObject? body, string name) =>
        body?[name] is JsonValue value ? value.ToString() : null;

    /// <summary>A boolean field, taking "true"/"false" strings as well; null when absent or unreadable.</summary>
    public static bool? Bool(JsonObject? body, string name)
    {
        if (body?[name] is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        return bool.TryParse(value.ToString(), out flag) ? flag : null;
    }

    private Task<T> OnUiAsync<T>(Func<T> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _shell.Post(() =>
        {
            try
            {
                completion.SetResult(work());
            }
            catch (Exception e)
            {
                completion.SetException(e);
            }
        });
        return completion.Task;
    }
}
