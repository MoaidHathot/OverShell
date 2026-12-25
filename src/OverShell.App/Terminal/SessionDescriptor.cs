namespace OverShell.App.Terminal;

/// <summary>What kind of thing runs inside a session. Drives which tab template the chrome uses.</summary>
public enum SessionKind
{
    /// <summary>An interactive shell — the ordinary case.</summary>
    Shell,

    /// <summary>A long-running agent (Copilot CLI, OpenCode, Claude Code, …) that OverShell manages.</summary>
    Agent,
}

/// <summary>
/// Everything needed to (re)create a session. Deliberately a plain record: it is what a
/// layout file persists, and what a restart reuses.
/// </summary>
public sealed record SessionDescriptor
{
    /// <summary>Full command line, already environment-expanded.</summary>
    public required string CommandLine { get; init; }

    public bool AllowProgramResume { get; init; }
    // Separate from CommandLine (which is also used by diagnostics and
    // detection). Only the creating UI and the local host receive argv.
    public Core.Agents.ProgramResume? ReviewedProgram { get; init; }

    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Environment overrides applied on top of OverShell's own environment. A null value
    /// removes the variable from the child.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Environment { get; init; } =
        new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Windows Terminal profile this came from, if any.</summary>
    public string? ProfileId { get; init; }

    /// <summary>
    /// Build the child's environment from the registry, as a fresh logon would, instead of
    /// inheriting this process's - what Windows Terminal does for every tab (§12.15).
    /// </summary>
    public bool ReloadEnvironment { get; init; } = true;

    /// <summary>When environment regeneration is off, inherit from the launching window,
    /// not from whichever application happened to start the shared host first.</summary>
    public IReadOnlyDictionary<string, string>? InheritedEnvironment { get; init; }

    /// <summary>VT text the surface paints before the child's first output - a restored tab's previous screen (§12.14). Null for none.</summary>
    public string? Preamble { get; init; }

    public SessionKind Kind { get; init; } = SessionKind.Shell;
}
