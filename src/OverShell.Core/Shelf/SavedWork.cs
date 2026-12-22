using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.Core.Shelf;

public enum RecoveryKind { Conversation, Context, Snapshot, Attention }

/// <summary>Human-readable context, never an instruction to execute.</summary>
public sealed record WorkHandoff(string Summary, string? Completed = null, string? Remaining = null,
    string? Files = null, string? Validation = null, string? Next = null)
{
    public string Display() => string.Join("\n\n", new (string Label, string? Text)[]
    {
        ("Summary", Summary), ("Completed", Completed), ("Remaining", Remaining), ("Files", Files),
        ("Validation", Validation), ("Next step", Next),
    }.Where(x => !string.IsNullOrWhiteSpace(x.Text)).Select(x => $"{x.Label}\n{x.Text}"));
}

public sealed record WorkOutput(Guid Key, string Kind, int Characters, bool Truncated, DateTimeOffset At);
public sealed record CapturedOutput(string Text, string Kind, bool Truncated = false)
{
    // Display only. Drop escape/control sequences' control bytes, trim the
    // oldest content first, and keep valid Unicode at the cut boundary.
    public static CapturedOutput Tail(string raw, string kind, int maximum, bool clipped = false)
    {
        var limit = Math.Clamp(maximum, 1024, 1048576);
        var clean = new string(raw.Where(c => c is '\r' or '\n' or '\t' || !char.IsControl(c)).ToArray()).TrimEnd();
        var offset = Math.Max(0, clean.Length - limit);
        if (offset > 0 && char.IsLowSurrogate(clean[offset])) offset++;
        return new(clean[offset..], kind, clipped || offset > 0);
    }
}
public sealed record SavedSearch(string Name, string Query);
public sealed record ShelfIndex(SavedWork[] Items, SavedSearch[] Searches, int Version = 1);

/// <summary>A durable task, independent of a particular renderer, PID or session-history slot.</summary>
public sealed record SavedWork(Guid Id, string Title, SavedTab Tab, string Workspace, DateTimeOffset SavedAt)
{
    public Guid Revision { get; init; }
    public string? Pool { get; init; }
    public string? Branch { get; init; }
    public string? Note { get; init; }
    public WorkHandoff? Handoff { get; init; }
    public string[] Tags { get; init; } = [];
    public string[] Collections { get; init; } = [];
    public WorkOutput? Output { get; init; }
    public DateTimeOffset? LastOpened { get; init; }
    public bool Pinned { get; init; }
    public bool Archived { get; init; }
    public bool WasOneShot { get; init; }
    public string? LastTabId { get; init; }

    public static string[] Labels(string? text) => (text ?? "").Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Select(x => x.TrimStart('#').Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    // Never store terminal input, environment, extension data or a free-form
    // resume command. Reconstruct the latter only from trusted local rules.
    public static SavedTab Capture(SavedTab source, bool oneShot) => new()
    {
        Id = source.Id, NamingId = source.NamingId, ProfileId = source.ProfileId, ProfileName = source.ProfileName, ControlDenied = source.ControlDenied,
        WorkingDirectory = source.WorkingDirectory, Label = source.Label, Group = source.Group,
        Project = source.Project, SessionTitle = source.SessionTitle, Harness = oneShot ? null : source.Harness,
        SessionId = oneShot ? null : source.SessionId, AgentRunning = !oneShot && source.Harness is not null,
    };

    public static bool ValidSessionId(string? id) => id is { Length: > 0 and <= 256 } && char.IsAsciiLetterOrDigit(id[0]) &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    public ResumePlan Plan(string? profileCommand, AgentRules rules, bool resumeAgents = true)
    {
        if (WasOneShot || Tab.Harness is null || !ValidSessionId(Tab.SessionId)) return ResumePlan.None("no exact agent session");
        return SessionRestore.Plan(Capture(Tab, false), profileCommand, rules, new SessionSettings { ResumeAgents = resumeAgents, ResumeWithoutId = false });
    }

    public bool SameTask(SavedTab other)
    {
        if (Tab.SessionId is not null || other.SessionId is not null)
            return Tab.Harness is not null && Tab.Harness == other.Harness && Tab.SessionId == other.SessionId;
        return Tab.Id is not null && (Tab.Id == other.Id || LastTabId == other.Id);
    }

    public bool Matches(DirectoryTab live)
    {
        if (live.State == "Exited") return false;
        var sameTerminal = live.Address.Id == Tab.Id || live.Address.Id == LastTabId;
        if (Tab.SessionId is not null && live.SessionId is not null)
            return (Tab.Harness == live.Harness || sameTerminal && live.Harness is null) && Tab.SessionId == live.SessionId;
        if (Tab.SessionId is not null && live.SessionId is null && live.HasSessionIdentity) return false;
        if (Tab.SessionId is null && live.SessionId is not null) return false;
        return sameTerminal || Tab.NamingId is not null && Tab.NamingId == live.NamingId && Tab.SessionId is null;
    }

    public SavedWork Validate()
    {
        if (Id == Guid.Empty || string.IsNullOrWhiteSpace(Title) || Title.Length > 240 || Note?.Length > 8192 ||
            Handoff?.Display().Length > 32768 || Tags.Length > 64 || Collections.Length > 64 ||
            Tags.Concat(Collections).Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 80 || s.Contains('"') || s.Any(char.IsControl)))
            throw new ArgumentException("Check the title (1–240 characters), note (8K), handoff (32K) and labels (up to 64, 80 characters each).");
        return this with { Title = Title.Trim(), Tab = Capture(Tab, WasOneShot) };
    }
}
