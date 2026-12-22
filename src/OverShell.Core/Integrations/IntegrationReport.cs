using System.Text.Json;
using System.Text.Json.Nodes;
using OverShell.Core.Agents;

namespace OverShell.Core.Integrations;

public sealed record PromptReceipt(string Id, string SessionId, string Status);

/// <summary>What a harness integration tells OverShell about one tab.</summary>
/// <param name="RequestId">For a blocked report: the harness's id of the permission or question, so a reply can name it (§12.17). Wire: <c>"requestId"</c>, <c>"requestKind": "permission" | "question"</c>.</param>
/// <param name="Advisory">
/// A one-shot report that carries no continuing authority: the detector keeps deciding,
/// this only marks the moment (Codex's <c>notify</c> fires once per turn and never says
/// "working"). Wire: <c>"advisory": true</c>.
/// </param>
public sealed record IntegrationReport(
    string TabId,
    string Source,
    long? Seq,
    AgentState State,
    string? Harness,
    string? Message,
    string? Summary,
    string? SessionId,
    string? ResumeCommand,
    bool Release,
    bool Advisory = false,
    string? RequestId = null,
    string? RequestKind = null,
    string? SessionTitle = null,
    bool SessionKnown = false,
    bool MetadataOnly = false,
    string? WorkingDirectory = null)
{
    public string? PromptBridge { get; init; }
    public PromptReceipt? Receipt { get; init; }

    /// <summary>The wire shape of <c>POST /v1/report</c>.</summary>
    public static IntegrationReport? Parse(string tabId, JsonNode? body, out string? error)
    {
        error = null;
        if (body is not JsonObject o)
        {
            error = "body must be a JSON object";
            return null;
        }

        var tab = Str(o, "tab") ?? tabId;
        var source = Str(o, "source");
        if (string.IsNullOrWhiteSpace(tab) || string.IsNullOrWhiteSpace(source))
        {
            error = "\"tab\" and \"source\" are required";
            return null;
        }

        var stateText = Str(o, "state") ?? "unknown";
        if (!TryParseState(stateText, out var state))
        {
            error = $"unknown state '{stateText}'";
            return null;
        }

        long? seq = o["seq"] is JsonValue sv && sv.TryGetValue<long>(out var s) ? s : null;
        var session = o["session"] as JsonObject;
        if (o["session"] is not null && session is null)
        {
            error = "session must be an object";
            return null;
        }
        foreach (var (value, name) in new[] { (session?["id"], "session.id"), (session?["title"], "session.title"), (o["sessionId"], "sessionId"), (o["sessionTitle"], "sessionTitle") })
        {
            if (value is not null && (value is not JsonValue text || !text.TryGetValue<string>(out _)))
            {
                error = $"{name} must be a string or null";
                return null;
            }
        }
        var advisory = o["advisory"] is JsonValue av && av.TryGetValue<bool>(out var a) && a;
        var metadataOnly = o["metadataOnly"] is JsonValue mv && mv.TryGetValue<bool>(out var m) && m;
        var bridge = source == "opencode-ui" && Str(o, "promptBridge") is { Length: > 0 and <= 120 } key && key.StartsWith("v1:", StringComparison.Ordinal) ? key : null;
        if (o["promptReceipt"] != null)
        {
            if (bridge == null || o["promptReceipt"] is not JsonObject receipt || Str(receipt, "id") is not { Length: > 0 and <= 120 } id ||
                Str(receipt, "sessionId") is not { Length: > 0 } sessionId || Str(receipt, "status") is not ("queued" or "delivered" or "cancelled" or "rejected" or "stale" or "unknown"))
            {
                error = "Invalid composer receipt";
                return null;
            }
            return new IntegrationReport(tab, source, null, AgentState.Unknown, null, null, null, null, null, false, MetadataOnly: true)
                { PromptBridge = bridge, Receipt = new(id, sessionId, Str(receipt, "status")!) };
        }
        var sessionKnown = session?.ContainsKey("id") == true || o.ContainsKey("sessionId");
        var titleObject = session?.ContainsKey("title") == true ? session : o;
        var titleKey = ReferenceEquals(titleObject, session) ? "title" : "sessionTitle";
        var sessionTitle = titleObject.ContainsKey(titleKey)
            ? titleObject[titleKey] is null ? string.Empty : Str(titleObject, titleKey)
            : null;

        return new IntegrationReport(
            tab,
            source,
            seq,
            state,
            Str(o, "harness"),
            Str(o, "message"),
            Str(o, "summary"),
            session is null ? Str(o, "sessionId") : Str(session, "id"),
            session is null ? null : Str(session, "resumeCommand"),
            Release: !metadataOnly && state == AgentState.Exited,
            Advisory: advisory,
            RequestId: Str(o, "requestId"),
            RequestKind: Str(o, "requestKind"),
            SessionTitle: sessionTitle,
            SessionKnown: sessionKnown,
            MetadataOnly: metadataOnly,
            WorkingDirectory: Str(o, "cwd")) { PromptBridge = bridge };
    }

    public static bool TryParseState(string text, out AgentState state)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "idle": state = AgentState.Idle; return true;
            case "working" or "busy": state = AgentState.Working; return true;
            case "blocked" or "waiting" or "permission" or "question": state = AgentState.Blocked; return true;
            case "done" or "complete" or "completed": state = AgentState.Done; return true;
            case "error" or "failed": state = AgentState.Error; return true;
            case "exited" or "ended" or "released": state = AgentState.Exited; return true;
            case "unknown": state = AgentState.Unknown; return true;
            default: state = AgentState.Unknown; return false;
        }
    }

    private static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}

/// <summary>
/// Turns a raw GitHub Copilot CLI hook payload into a report. The event name comes from
/// the URL the hook file posts to, so the payload's own shape (camelCase or the
/// VS Code-compatible snake_case) does not matter.
/// </summary>
public static class CopilotHookTranslator
{
    public const string Source = "copilot-hooks";

    /// <summary>The hook events OverShell subscribes to. Tool events are left alone: they would add latency to every tool call.</summary>
    public static readonly string[] Events =
    [
        "sessionStart", "sessionEnd", "userPromptSubmitted", "agentStop", "notification", "errorOccurred",
    ];

    public static IntegrationReport? Translate(string tabId, string eventName, JsonNode? payload)
    {
        var o = payload as JsonObject;
        var sessionId = Str(o, "sessionId") ?? Str(o, "session_id");
        var seq = o?["timestamp"] is JsonValue tv && tv.TryGetValue<long>(out var ts) ? ts : (long?)null;

        switch (eventName.ToLowerInvariant())
        {
            case "sessionstart":
                return Make(tabId, seq, AgentState.Idle, "session started", null, sessionId);

            case "userpromptsubmitted":
                var prompt = Str(o, "prompt");
                return Make(tabId, seq, AgentState.Working, "prompt submitted", Trim(prompt), sessionId);

            case "agentstop":
            case "stop":
                return Make(tabId, seq, AgentState.Idle, "turn finished", null, sessionId);

            case "notification":
                var type = Str(o, "notification_type") ?? Str(o, "notificationType") ?? string.Empty;
                var message = Str(o, "message");
                return type switch
                {
                    "permission_prompt" => Make(tabId, seq, AgentState.Blocked, message ?? "Permission needed", null, sessionId),
                    "elicitation_dialog" => Make(tabId, seq, AgentState.Blocked, message ?? "Copilot is asking a question", null, sessionId),
                    "agent_completed" or "agent_idle" => Make(tabId, seq, AgentState.Idle, message ?? "turn finished", null, sessionId),
                    _ => null,
                };

            case "erroroccurred":
                var recoverable = o?["recoverable"] is JsonValue rv && rv.TryGetValue<bool>(out var r) && r;
                if (recoverable)
                {
                    return null;
                }

                var errorMessage = o?["error"] is JsonObject eo ? Str(eo, "message") : Str(o, "error");
                return Make(tabId, seq, AgentState.Error, errorMessage ?? "error", null, sessionId);

            case "sessionend":
                return Make(tabId, seq, AgentState.Exited, Str(o, "reason") ?? "session ended", null, sessionId);

            default:
                return null;
        }
    }

    private static IntegrationReport Make(string tabId, long? seq, AgentState state, string message, string? summary, string? sessionId) =>
        new(tabId, Source, seq, state, "copilot", message, summary, sessionId, null, state == AgentState.Exited);

    private static string? Str(JsonObject? o, string name) =>
        o?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? Trim(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        var line = s.ReplaceLineEndings(" ").Trim();
        return line.Length <= 120 ? line : line[..117] + "…";
    }
}

/// <summary>
/// Turns a Claude Code hook payload into a report. The event name rides in the URL the
/// hook file posts to; the payload is what Claude puts on the hook's stdin
/// (<c>session_id</c>, <c>cwd</c>, <c>hook_event_name</c>, and per event <c>message</c>,
/// <c>notification_type</c>, <c>reason</c>, <c>prompt</c>). Unverified against a live
/// Claude Code on the reference machine (not installed); shapes follow the hooks reference.
/// </summary>
public static class ClaudeHookTranslator
{
    public const string Source = "claude-hooks";

    /// <summary>The hook events OverShell subscribes to; tool events are left alone.</summary>
    public static readonly string[] Events =
    [
        "SessionStart", "SessionEnd", "UserPromptSubmit", "Stop", "StopFailure", "Notification",
    ];

    public static IntegrationReport? Translate(string tabId, string eventName, JsonNode? payload)
    {
        var o = payload as JsonObject;
        var sessionId = Str(o, "session_id") ?? Str(o, "sessionId");

        switch (eventName.ToLowerInvariant())
        {
            case "sessionstart":
                return Make(tabId, AgentState.Idle, "session started", null, sessionId);

            case "userpromptsubmit":
                return Make(tabId, AgentState.Working, "prompt submitted", Trim(Str(o, "prompt")), sessionId);

            case "stop":
                return Make(tabId, AgentState.Idle, "turn finished", null, sessionId);

            case "stopfailure":
                return Make(tabId, AgentState.Error, Str(o, "error") ?? Str(o, "message") ?? "turn failed", null, sessionId);

            case "notification":
                var type = Str(o, "notification_type") ?? string.Empty;
                var message = Str(o, "message");
                return type switch
                {
                    "permission_prompt" => Make(tabId, AgentState.Blocked, message ?? "Claude needs your permission", null, sessionId),
                    "elicitation_dialog" => Make(tabId, AgentState.Blocked, message ?? "Claude is asking a question", null, sessionId),
                    "idle_prompt" => Make(tabId, AgentState.Idle, message ?? "waiting for your input", null, sessionId),
                    _ => null,
                };

            case "sessionend":
                return Make(tabId, AgentState.Exited, Str(o, "reason") ?? "session ended", null, sessionId);

            default:
                return null;
        }
    }

    // Claude gives no sequence number; time of arrival orders reports, so seq stays null.
    private static IntegrationReport Make(string tabId, AgentState state, string message, string? summary, string? sessionId) =>
        new(tabId, Source, null, state, "claude", message, summary, sessionId, null, state == AgentState.Exited);

    private static string? Str(JsonObject? o, string name) =>
        o?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? Trim(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        var line = s.ReplaceLineEndings(" ").Trim();
        return line.Length <= 120 ? line : line[..117] + "…";
    }
}

/// <summary>
/// Turns the JSON Codex CLI's <c>notify</c> hook appends to its command line into a
/// report. Codex fires it for <c>agent-turn-complete</c> only and never says "working", so
/// the report is <em>advisory</em>: the detector keeps deciding; this marks the turn's end,
/// records the thread id for <c>codex resume</c>, and carries the last assistant message
/// as the summary. Wire names are kebab-case (<c>thread-id</c>, <c>last-assistant-message</c>).
/// </summary>
public static class CodexNotifyTranslator
{
    public const string Source = "codex-notify";

    public static IntegrationReport? Translate(string tabId, JsonNode? payload)
    {
        if (payload is not JsonObject o)
        {
            return null;
        }

        var type = Str(o, "type") ?? string.Empty;
        var threadId = Str(o, "thread-id") ?? Str(o, "thread_id");
        var last = Str(o, "last-assistant-message") ?? Str(o, "last_assistant_message");

        return type switch
        {
            "agent-turn-complete" => new IntegrationReport(
                tabId, Source, null, AgentState.Idle, "codex", "turn finished", Trim(last), threadId,
                threadId is null ? null : $"codex resume {threadId}", Release: false, Advisory: true),
            _ => null,
        };
    }

    private static string? Str(JsonObject o, string name) =>
        o[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string? Trim(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        var line = s.ReplaceLineEndings(" ").Trim();
        return line.Length <= 120 ? line : line[..117] + "…";
    }
}
