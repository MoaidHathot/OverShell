using System.IO;
using OverShell.App.Agents;
using OverShell.Config;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using OverShell.Core.Tabs;

namespace OverShell.App.Hosting;

/// <summary>Consent covers particular processes and conversations, not reusable workspace names.</summary>
internal sealed record HostUpgradePlan(DirectoryHost Host, IReadOnlyList<string> Problems, IReadOnlyList<string> Busy,
    IReadOnlyDictionary<string, SessionSnapshot> Sessions)
{
    internal IReadOnlyList<string> ManualChecks { get; init; } = [];
    internal IReadOnlyDictionary<string, string> LaunchKeys { get; init; } = new Dictionary<string, string>();
    internal bool Ready => Problems.Count == 0 && Busy.Count == 0;
    internal bool CanSchedule => Problems.Count == 0 && ManualChecks.Count == 0;
    internal int Agents => Host.Instances.Sum(w => w.Tabs.Count(t => t.Harness != null));
    internal static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? "" : "s")}";
    internal string Summary => $"{Count(Host.Instances.Count, "workspace")} · {Count(Host.Health.Terminals, "terminal")} · {Count(Agents, "agent")}";
    internal string Details => string.Join("\n\n", new[] { string.Join('\n', Problems.Concat(Busy).Concat(ManualChecks)) }
        .Concat(Host.Instances.Select(w => $"{w.Name}  /  {(w.UiPid == null ? "Background" : "Open")}\n" +
            string.Join('\n', w.Tabs.Select(t => $"  {t.Hint}   {t.Label}  ·  {Describe(t)}"))))
        .Where(text => text.Length > 0));

    private static string Describe(DirectoryTab tab) => tab.Harness is { } agent
        ? $"{agent}  ·  {tab.State}" + (tab.SessionId is { Length: > 0 } id ? $"  ·  {(id.Length > 12 ? "…" + id[^8..] : id)}" : "")
        : tab.AtPrompt switch { true => "At prompt", false => "Awaiting prompt", null => "Shell · check manually" };

    internal void RequireSame(HostUpgradePlan current, bool detached = false, IReadOnlySet<string>? ended = null)
    {
        RequireSame(current.Host, detached, ended);
        if (current.Problems.Count != 0) throw new InvalidOperationException(string.Join('\n', current.Problems));
        if (current.ManualChecks.Except(ManualChecks).Any() || current.Host.Instances.Any(w =>
                !LaunchKeys.TryGetValue(w.Name, out var key) || key != current.LaunchKeys.GetValueOrDefault(w.Name)))
            throw new InvalidOperationException("The restore settings, profiles or activity checks changed. Review again.");
    }

    internal void RequireSame(DirectoryHost current, bool detached = false, IReadOnlySet<string>? ended = null)
    {
        var remaining = Host.Instances.Where(w => ended?.Contains(w.Generation) != true).ToArray();
        if (current.Pool != Host.Pool || current.Health.ProcessId != Host.Health.ProcessId || current.Health.Started != Host.Health.Started ||
            remaining.Length != current.Instances.Count || remaining.Sum(w => w.Tabs.Count) != current.Health.Terminals)
            throw new InvalidOperationException("The session host or its workspaces changed. Review again.");
        foreach (var space in remaining)
        {
            var now = current.Instances.SingleOrDefault(w => w.Generation == space.Generation);
            if (now == null || now.Name != space.Name || now.UiPid != (detached ? null : space.UiPid) || now.Temporary != space.Temporary ||
                !detached && now.Version != space.Version ||
                now.Isolated != space.Isolated || now.Parked != space.Parked || now.Tabs.Count != space.Tabs.Count ||
                space.Tabs.Any(t => !now.Tabs.Any(n => n.Address == t.Address && n.ProcessId == t.ProcessId && n.NamingId == t.NamingId &&
                    n.Harness == t.Harness && n.SessionId == t.SessionId && n.Directory == t.Directory && n.ControlDenied == t.ControlDenied)))
                throw new InvalidOperationException($"{space.Name} changed since review. Check its tabs and conversations again.");
        }
    }
}

internal sealed partial class HostUpgrade(InstanceRoots roots, string configRoot)
{
    internal const string MinimumSource = "0.12.4";
    // Earlier hosts can be inspected and retired, but their launchers do not
    // implement --upgrade-host. Do not offer those builds as restart targets.
    internal static bool SupportsRestart(string version) => UpdateCatalog.Valid(version) && UpdateCatalog.Compare(version, "0.13.0") >= 0;

    internal static HostUpgrade For(string? pool) => new(new(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, pool),
        AppPaths.ResolveConfigRoot(Environment.GetEnvironmentVariable).Path);

    private async Task<DirectoryHost> Inventory(CancellationToken token)
    {
        using var probe = await LiveClient.Open(roots, new(LaunchAction.List), inventory: true, cancellation: token);
        return probe.Welcome.Directory ?? throw new InvalidOperationException("This host cannot report its workspaces.");
    }

    internal static void CheckVersion(HostHealth health, string target)
    {
        var source = health.Version.Split('+')[0];
        if (health.Protocol != LiveProtocol.Major || !UpdateCatalog.Valid(source) || UpdateCatalog.Compare(source, MinimumSource) < 0 ||
            health.Capabilities is not { SavedTerminals: true })
            throw new InvalidOperationException($"Host upgrade requires a compatible {MinimumSource} or newer host. Save your work, end the workspaces when ready and reopen normally.");
        if (!UpdateCatalog.Valid(target) || UpdateCatalog.Compare(target, source) < 0)
            throw new InvalidOperationException("Choose a build at least as new as the running host.");
    }

    internal async Task<HostUpgradePlan> InspectAsync(CancellationToken token, bool retiring = false)
    {
        DirectoryHost host;
        try { host = await Inventory(token); }
        catch (TimeoutException) { throw new InvalidOperationException($"No session host responded in the {roots.Pool ?? "default"} pool."); }
        CheckVersion(host.Health, App.DisplayVersion);
        if (host.Health.Retiring != retiring) throw new InvalidOperationException(retiring
            ? "The reservation on this host was cancelled." : "This host is already retiring. Check Workspace Hub → Hosts.");
        using var list = await LiveClient.Open(roots, new(LaunchAction.List), cancellation: token);
        if (host.Pool != roots.Pool || list.Welcome.Pid != host.Health.ProcessId || list.Welcome.Instances is not { } spaces ||
            host.Instances.Count == 0 || host.Instances.Count != spaces.Length || host.Health.Terminals != host.Instances.Sum(w => w.Tabs.Count))
            throw new InvalidOperationException("The workspace inventory is changing or empty. Refresh to try again.");

        var errors = new List<string>();
        var busy = new List<string>();
        var manual = new List<string>();
        var sessions = new Dictionary<string, SessionSnapshot>();
        var keys = new Dictionary<string, string>();
        var seen = new HashSet<(string, string)>();
        var catalogs = new Dictionary<string, (AppSettings Settings, ProfileCatalog Profiles, AgentRules Rules)>(StringComparer.OrdinalIgnoreCase);
        if (host.Health.CheckpointError is { } error) errors.Add($"Host checkpoint: {error}");
        foreach (var space in host.Instances)
        {
            token.ThrowIfCancellationRequested();
            var info = spaces.SingleOrDefault(w => w.Generation == space.Generation);
            if (info == null || info.Name != space.Name || info.UiPid != space.UiPid || info.Tabs.Length != space.Tabs.Count ||
                info.Isolated != space.Isolated || info.Temporary != space.Temporary || !info.Tabs.Select(t => t.Id).ToHashSet().SetEquals(space.Tabs.Select(t => t.Address.Id)))
                throw new InvalidOperationException("Workspace changed during review.");
            if (space.Version?.Split('+')[0] is { } version && (!UpdateCatalog.Valid(version) || UpdateCatalog.Compare(version, App.DisplayVersion) > 0))
                errors.Add($"{space.Name}: choose a build at least as new as this window.");
            if (space.Temporary || space.Parked || space.Tabs.Count == 0)
            {
                errors.Add(space.Parked ? $"{space.Name}: collect parked terminals before restarting." :
                    $"{space.Name}: close this {(space.Temporary ? "temporary" : "empty")} workspace before restarting.");
                continue;
            }

            var dir = roots.For(space.Name);
            var config = roots.Configuration(space.Name, configRoot, false);
            if (space.Isolated != Directory.Exists(Path.Combine(dir, "instance-config")))
                throw new InvalidOperationException($"{space.Name}: the configuration location changed.");
            if (!catalogs.TryGetValue(config, out var catalog))
            {
                var loaded = ReadSettings(config);
                catalog = (loaded, ProfileCatalog.Load(loaded.Profiles, config), AgentRules.Load(Path.Combine(config, "agents")));
                catalogs.Add(config, catalog);
            }
            var (settings, profiles, rules) = catalog;
            if (profiles.SettingsError != null) errors.Add($"{space.Name}: repair the profile source before restarting.");
            if (rules.Problems.Count > 0) errors.Add($"{space.Name}: fix invalid agent rules before restarting.");
            var snapshot = SessionSnapshot.Load(Path.Combine(dir, "session.json"), out _);
            if (space.UiPid == null) snapshot = HostCheckpoint.Latest(dir, snapshot);
            if (snapshot is not { Version: SessionSnapshot.CurrentVersion } || snapshot.Tabs.Count != space.Tabs.Count ||
                snapshot.Tabs.Select(t => t.NamingId).Distinct(StringComparer.OrdinalIgnoreCase).Count() != snapshot.Tabs.Count ||
                !snapshot.Tabs.Select(t => t.Id).ToHashSet().SetEquals(space.Tabs.Select(t => t.Address.Id)))
            {
                errors.Add($"{space.Name}: not all terminals have matching restore data. Keep scratch tabs and save the session first.");
                continue;
            }
            if (info.Tabs.Any(t => t.UnsentDraft)) busy.Add($"{space.Name}: save or clear unsent drafts.");
            if (info.Tabs.Any(t => t.PendingDelivery == null)) manual.Add($"{space.Name}: check drafts and the outbox manually.");
            var targets = new List<LaunchTarget>();
            foreach (var tab in space.Tabs)
            {
                var key = $"{space.Name} · {tab.Hint}";
                var row = info.Tabs.Single(t => t.Id == tab.Address.Id);
                var saved = snapshot.Tabs.Single(t => t.Id == tab.Address.Id);
                if (row.OneShot || row.Controlled || tab.ControlDenied || row.ControlDenied || row.Saved.Lifetime is { Restore: false } or { Scratch: true } or { History: false })
                    errors.Add($"{key}: a scratch, controlled or one-shot terminal requires attention first.");
                if (tab.ProcessId is not > 0 || tab.ProcessId != row.ProcessId || tab.State == "Exited" || row.Saved.ProfileId != saved.ProfileId ||
                    !tab.HasSessionIdentity || tab.NamingId != saved.NamingId || tab.Harness != saved.Harness ||
                    tab.SessionId != saved.SessionId || !string.Equals(tab.Directory, saved.WorkingDirectory, StringComparison.OrdinalIgnoreCase))
                    errors.Add($"{key}: the process or saved session changed. Save and review again.");
                if (tab.Harness is { } harness && tab.SessionId is { } id && !seen.Add((harness.ToLowerInvariant(), id)))
                    errors.Add($"{key}: another tab would resume the same conversation.");
                if (tab.Harness != null && tab.SessionReported == false) errors.Add($"{key}: waiting for the integration to confirm this conversation.");
                if (tab.Harness == null && tab.AtPrompt == null) manual.Add($"{key}: confirm that the shell is idle.");
                if (row.PendingDelivery == true) busy.Add($"{key}: finish or cancel pending messages.");
                if (tab.State is "Blocked" or "Error" || tab.Harness != null && tab.State is not ("Idle" or "Done" or "Working"))
                    busy.Add($"{key}: review this agent before restarting.");
                else if (tab.Harness == null && tab.AtPrompt == false)
                    busy.Add($"{key}: waiting for the shell prompt. Check for unfinished input.");
                else if (tab.State == "Working")
                    busy.Add($"{key}: waiting for work to finish.");
                if (tab.ProcessId is > 0 and var pid)
                {
                    var children = ProcessTree.DescendantEntries(pid, out var complete);
                    var job = children.FirstOrDefault(p => p.Pid != Environment.ProcessId &&
                        (tab.Harness == null || rules.DetectFromProcess(p.Image) != tab.Harness));
                    if (!complete) errors.Add($"{key}: unable to verify the process tree.");
                    else if (job.Pid != 0) busy.Add($"{key}: {job.Image} (PID {job.Pid}) is still running.");
                    else if (rules.Find(tab.Harness) is { Detect.Process.Length: > 0 } rule &&
                        !children.Any(p => rules.DetectFromProcess(p.Image) == rule.Id) && rules.DetectFromCommandline(row.Profile.CommandLine) != rule.Id)
                        errors.Add($"{key}: cannot find the reported agent process.");
                }
                try
                {
                    var target = ValidateTab(saved, profiles, rules, settings.Session);
                    var actual = Environment.ExpandEnvironmentVariables(row.Profile.CommandLine ?? "");
                    if (row.Profile.Id != target.Profile || actual != target.Command &&
                        !(target.Resume is { Mode: ResumeMode.Relaunch } resume && actual == resume.Command))
                        errors.Add($"{key}: the profile command changed. Reopen with the original profile first.");
                    targets.Add(target);
                }
                catch (InvalidOperationException e) { errors.Add($"{key}: {e.Message}"); }
            }
            keys[space.Name] = LaunchKey(targets, settings);
            sessions[space.Name] = snapshot;
        }
        return new(host, errors, busy, sessions) { ManualChecks = manual, LaunchKeys = keys };
    }

    private static AppSettings ReadSettings(string config)
    {
        var file = Path.Combine(config, "settings.jsonc");
        var settings = AppSettings.Load(File.Exists(file) ? file : null);
        if (settings.HasLoadError || !settings.Session.Restore)
            throw new InvalidOperationException("A workspace has invalid settings or session.restore is disabled.");
        return settings;
    }

    internal sealed record LaunchTarget(string NamingId, string Profile, string Command, ResumePlan? Resume);

    // A cold restore executes the configured profile again. Recognising only
    // the executable would also accept e.g. bash -lc, cmd /k or pwsh -File.
    private static bool Interactive(string program, string[] args)
    {
        if (!ShellCwdTarget.IsShell(program)) return false;
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i].Trim('"').ToLowerInvariant();
            if (ShellCwdTarget.IsPowerShell(program))
            {
                if (arg is "-nologo" or "-nol" or "-noprofile" or "-nop" or "-noexit" or "-noe" or "-login" or "-l") continue;
                if (arg is "-executionpolicy" or "-ep" && ++i < args.Length && args[i].Trim('"').ToLowerInvariant() is
                    "allsigned" or "bypass" or "default" or "remotesigned" or "restricted" or "undefined" or "unrestricted") continue;
            }
            else if (program == "cmd" && arg is "/d" or "/q" or "/a" or "/u" or "/v:on" or "/v:off" or "/e:on" or "/e:off") continue;
            else if (program is "sh" or "bash" or "zsh" or "fish" && arg is "-i" or "-l" or "-il" or "-li" or "--login" or "--noprofile" or "--norc") continue;
            return false;
        }
        return true;
    }

    internal static LaunchTarget ValidateTab(SavedTab tab, ProfileCatalog profiles, AgentRules rules, SessionSettings settings)
    {
        if (tab.ProgramTicket != null) throw new InvalidOperationException("A program needs an interactive resume review. Finish it before restarting the host.");
        if (tab.Lifetime is { Restore: false } or { Scratch: true } or { History: false } || tab.ControlDenied || !TabLabels.IsNamingId(tab.NamingId) ||
            string.IsNullOrWhiteSpace(tab.ProfileId) && string.IsNullOrWhiteSpace(tab.ProfileName))
            throw new InvalidOperationException("This tab cannot be restored automatically.");
        if (tab.WorkingDirectory is not { Length: > 0 } cwd || !Path.IsPathFullyQualified(cwd) || !Directory.Exists(cwd))
            throw new InvalidOperationException("The working directory is unavailable.");
        var profile = profiles.ResolveRestoredProfile(tab.ProfileId, tab.ProfileName, out var note);
        if (profile is not { IsLaunchable: true } || note != null || !string.IsNullOrWhiteSpace(tab.ProfileId) && profiles.FindById(tab.ProfileId) != profile)
            throw new InvalidOperationException("The original profile is unavailable.");
        var command = Environment.ExpandEnvironmentVariables(profile.CommandLine!);
        var program = ShellLaunch.ProgramFromCommandLine(command);
        var args = ShellLaunch.ProgramArguments(command);
        var interactive = Interactive(program, args);
        if (ShellCwdTarget.IsShell(program) && !interactive)
            throw new InvalidOperationException("This profile has command or non-interactive arguments. Reopen it manually.");
        if (tab.Harness == null && !tab.AgentRunning)
        {
            if (tab.SessionId != null || !interactive || rules.DetectFromCommandline(command) != null)
                throw new InvalidOperationException("The original program is not an ordinary shell.");
            return new(tab.NamingId!, profile.Id, command, null);
        }
        if (!tab.AgentRunning || tab.SessionId is not { Length: > 0 and <= 256 } id || !char.IsAsciiLetterOrDigit(id[0]) ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) ||
            rules.Find(tab.Harness)?.ResumeCommand?.Contains(SessionRestore.SessionIdPlaceholder, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("No exact conversation resume target. Check the agent integration.");
        // Do not trust a saved free-form command or fall back to the most recent conversation.
        var plan = SessionRestore.Plan(tab with { ResumeCommand = null }, command, rules, settings);
        if (plan.Mode == ResumeMode.None || plan.UsesMostRecent || plan.Mode == ResumeMode.Typed && !interactive)
            throw new InvalidOperationException($"Cannot resume this agent safely: {plan.Reason}.");
        if (plan.Mode == ResumeMode.Relaunch && (args.Length != 0 || interactive))
            throw new InvalidOperationException("The agent profile already includes arguments. Use a plain profile for exact resume.");
        return new(tab.NamingId!, profile.Id, command, plan);
    }
}
