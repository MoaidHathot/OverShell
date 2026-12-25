using System.IO;
using System.Security.Cryptography;
using System.Text;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;
using OverShell.Core;

namespace OverShell.App.Hosting;

internal enum LaunchAction { Start, Reuse, NewTab, NewWindow, Upgrade, List, Disconnect, MoveTab, MoveProject, Merge, Attach, Rollback, UpgradeAll, UpgradeHost, RestoreHost }

/// <summary>Names are stable addresses, never paths. Only an unnamed Start allocates a second workspace.</summary>
internal sealed record InstanceLaunch(LaunchAction Action = LaunchAction.Start, string? Name = null, string? Pool = null,
    bool Fresh = false, bool Isolated = false, bool Temporary = false, string? CloneLayout = null, string[]? Links = null,
    string? Destination = null, string? SourceTab = null, string? Expected = null)
{
    public const string Main = "main";
    public bool Independent { get; init; }
    public bool SafeUi { get; init; }
    public bool WhenIdle { get; init; }
    public bool Preview { get; init; }
    public RecoveryCopy? RestoreUpgrade { get; init; }
    public sealed record RecoveryCopy(Guid Id, string Stamp);
    // A private, single-use claim from the source window. Even a host which
    // ignores this field sees a strict attach, never a request to start shells.
    public string? MoveTicket { get; init; }
    public bool ShowShelf { get; init; }
    public Guid[]? ResumeSaved { get; init; }
    public HistoryWindow? ReopenWindow { get; init; }
    public sealed record HistoryWindow(string Workspace, string Reference);

    public static string CheckedName(string value)
    {
        if (value.Length is < 1 or > 64 || !char.IsAsciiLetterOrDigit(value[0]) ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("Use a name with 1–64 letters, digits, - or _, starting with a letter or digit.");
        return value.ToLowerInvariant();
    }

    public static InstanceLaunch Parse(IReadOnlyList<string> args, InstanceSettings? settings = null)
    {
        if (args.Count == 0)
        {
            switch (settings?.OnLaunch?.ToLowerInvariant())
            {
                case "main": return new(Name: Main);
                case "reuse": return new(LaunchAction.Reuse);
                case "new": return new() { Independent = true };
            }
            if (settings?.DefaultInstance is not { Length: > 0 } preferred) return new(Name: Main);
            var pair = preferred.Split('/', 2);
            var poolName = pair.Length == 1 || pair[0].Equals("default", StringComparison.OrdinalIgnoreCase) ? null : CheckedName(pair[0]);
            return new(Name: CheckedName(pair[^1]), Pool: poolName);
        }
        LaunchAction? action = null;
        string? name = null, pool = null, clone = null, destination = null, sourceTab = null, expected = null, ticket = null;
        bool fresh = false, isolated = false, temporary = false, dev = false, safeUi = false;
        var shelf = false;
        bool whenIdle = false, preview = false;
        RecoveryCopy? restoreUpgrade = null;
        Guid[]? resume = null;
        HistoryWindow? window = null;
        var links = new List<string>();
        void Select(LaunchAction value)
        {
            if (action is not null) throw new ArgumentException("Choose just one launch action. See OverShell help.");
            action = value;
        }
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string NameAfter(string? prior) => prior is null && ++i < args.Count ? CheckedName(args[i])
                : throw new ArgumentException($"{arg} needs a single name.");
            switch (arg.ToLowerInvariant())
            {
                case "--instance": name = NameAfter(name); break;
                case "--saved": shelf = true; break;
                case "--reopen-window":
                    if (window != null || i + 2 >= args.Count) throw new ArgumentException("Expected a workspace and history reference");
                    window = new(CheckedName(args[++i]), args[++i]);
                    break;
                case "--resume-saved":
                    if (resume is not null || ++i >= args.Count) throw new ArgumentException("--resume-saved needs one or more saved IDs");
                    var parts = args[i].Split(',');
                    if (parts.Length > 128 || parts.Any(x => !Guid.TryParse(x, out var id) || id == Guid.Empty))
                        throw new ArgumentException("Expected 1–128 comma-separated saved IDs");
                    resume = parts.Select(Guid.Parse).Distinct().ToArray();
                    break;
                case "--attach": Select(LaunchAction.Attach); name = NameAfter(name); break;
                case "--expect": expected = NameAfter(expected); break;
                case "--receive-tabs": ticket = NameAfter(ticket); break;
                case "--host": pool = NameAfter(pool); break;
                case "--dev": dev = true; break;
                case "--clone-layout": clone = NameAfter(clone); break;
                case "--fresh": fresh = true; break;
                case "--isolated": isolated = true; break;
                case "--temporary": temporary = true; isolated = true; break;
                case "--new-instance": Select(LaunchAction.Start); break;
                case "--reuse": Select(LaunchAction.Reuse); break;
                case "--new-tab": Select(LaunchAction.NewTab); break;
                case "--open-directory":
                    if (++i >= args.Count || !Path.IsPathFullyQualified(args[i]) || !Directory.Exists(args[i]))
                        throw new ArgumentException("--open-directory needs an existing absolute directory");
                    var directory = Path.GetFullPath(args[i]);
                    links.Add(ProtocolRequest.NewUrl + "?here=1&cwd=" + Uri.EscapeDataString(directory));
                    break;
                case "--new-window": Select(LaunchAction.NewWindow); break;
                case "--upgrade": Select(LaunchAction.Upgrade); break;
                case "--safe-ui": safeUi = true; break;
                case "--upgrade-all": Select(LaunchAction.UpgradeAll); break;
                case "--upgrade-host": Select(LaunchAction.UpgradeHost); break;
                case "--when-idle": whenIdle = true; break;
                case "--preview": preview = true; break;
                case "--restore-upgrade":
                    if (restoreUpgrade != null || i + 2 >= args.Count || !Guid.TryParseExact(args[++i], "N", out var copy) || copy == Guid.Empty ||
                        args[++i] is not { Length: 64 } stamp || !stamp.All(char.IsAsciiHexDigit))
                        throw new ArgumentException("Invalid host recovery reference");
                    restoreUpgrade = new(copy, stamp);
                    break;
                case "--rollback": Select(LaunchAction.Rollback); name = NameAfter(name); break;
                case "--instances": Select(LaunchAction.List); break;
                case "--disconnect": Select(LaunchAction.Disconnect); break;
                case "--move-tab": Select(LaunchAction.MoveTab); sourceTab = NameAfter(sourceTab); break;
                case "--move-project": Select(LaunchAction.MoveProject); sourceTab = NameAfter(sourceTab); break;
                case "--merge-into": Select(LaunchAction.Merge); destination = NameAfter(destination); break;
                case "--to": destination = NameAfter(destination); break;
                case ApplicationRestart.Marker: break;
                default:
                    if (ProtocolRequest.Parse(arg) is null) throw new ArgumentException($"Unknown option: {arg}. See OverShell help.");
                    links.Add(arg);
                    break;
            }
        }
        if (safeUi && (action is not (LaunchAction.Attach or LaunchAction.Upgrade) || ticket != null || links.Count != 0))
            throw new ArgumentException("Use --safe-ui with --attach NAME or --upgrade --instance NAME.");
        if (action == LaunchAction.UpgradeHost || whenIdle || preview || restoreUpgrade != null)
        {
            if (links.Count != 0 || shelf || resume != null || window != null || dev || temporary || isolated || fresh ||
                clone != null || destination != null || expected != null || ticket != null || sourceTab != null)
                throw new ArgumentException("Host upgrades operate on one whole pool. Use --host POOL to select it.");
            if (action == LaunchAction.UpgradeHost && name == null && restoreUpgrade == null && !(whenIdle && preview))
                return new(LaunchAction.UpgradeHost, Pool: pool) { WhenIdle = whenIdle, Preview = preview };
            if (action == null && name != null && restoreUpgrade != null && !whenIdle && !preview)
                return new(LaunchAction.RestoreHost, name, pool) { RestoreUpgrade = restoreUpgrade };
            throw new ArgumentException("Use --upgrade-host [--host POOL] [--preview | --when-idle]. A host is shared by all its workspaces.");
        }
        if (links.Count == 1 && action is null && ProtocolRequest.Parse(links[0]) is { Action: ProtocolAction.Focus } focus &&
            focus.Query.TryGetValue("live", out var live) && focus.Query.TryGetValue("instance", out var instance))
        {
            name = CheckedName(instance);
            expected = CheckedName(live);
            if (focus.Query.TryGetValue("pool", out var host)) pool = CheckedName(host);
            Select(LaunchAction.Attach);
        }
        if (links.Count > 0 && action != LaunchAction.Attach) Select(LaunchAction.Reuse);
        if (dev)
        {
            if (pool is not null) throw new ArgumentException("Use either --dev or --host.");
            settings ??= new InstanceSettings();
            pool = CheckedName(settings.DevelopmentHost ?? "");
            if (!temporary && action != LaunchAction.List) name ??= CheckedName(settings.DevelopmentName ?? "");
            if (action is null or LaunchAction.Start) isolated = true;
        }
        if (window is not null)
        {
            if (action != null || name != null || shelf || resume != null || isolated || temporary || fresh || dev || clone != null ||
                destination != null || sourceTab != null || expected != null || ticket != null || window.Reference.Length is 0 or > 120)
                throw new ArgumentException("Reopening a window requires an independent workspace");
            return new(Pool: pool) { Independent = true, ReopenWindow = window };
        }
        if ((shelf || resume is not null) && (action is not null || isolated || temporary || clone is not null || fresh || dev || resume is not null && (shelf || name is not null)))
            throw new ArgumentException("Use --saved [--instance NAME] or --resume-saved IDS, optionally with --host POOL");
        if (resume is not null) { action = LaunchAction.Start; fresh = true; }
        if (expected is not null && action is not (LaunchAction.Attach or LaunchAction.Upgrade)) throw new ArgumentException("--expect requires --attach or --upgrade");
        if (ticket is not null && (action != LaunchAction.Attach || expected is null || links.Count != 0 || !Guid.TryParseExact(ticket, "N", out _)))
            throw new ArgumentException("Invalid workspace transfer request");
        if ((fresh || isolated || clone is not null) && action is not (null or LaunchAction.Start) || temporary && name is not null)
            throw new ArgumentException("--fresh, --isolated and --clone-layout need a new instance. --temporary needs an unnamed instance.");
        if (isolated && name == Main) throw new ArgumentException("Choose a name other than main for an isolated instance.");
        if (action is LaunchAction.MoveTab or LaunchAction.MoveProject or LaunchAction.Merge)
        {
            if (name is null || destination is null || destination == name)
                throw new ArgumentException("Moving tabs needs --instance SOURCE and a different destination (--to NAME or --merge-into NAME).");
        }
        else if (destination is not null) throw new ArgumentException("Use --to with --move-tab or --move-project.");
        if (action is null && name is null && !isolated && !fresh && clone is null) name = Main;
        return new(action ?? LaunchAction.Start, name, pool, fresh, isolated, temporary, clone, links.ToArray(), destination, sourceTab, expected)
            { Independent = action == LaunchAction.Start && name is null, MoveTicket = ticket, ShowShelf = shelf, ResumeSaved = resume, SafeUi = safeUi };
    }

    /// <summary>The host calls this under its instance lock. The most recently focused name is first.</summary>
    public string Resolve(IReadOnlyList<string> byRecency, bool mainBusy)
    {
        if (Name is not null) return CheckedName(Name);
        if (Action != LaunchAction.Start && byRecency.Count > 0) return byRecency[0];
        if (!mainBusy && !Independent && !Temporary && !Isolated && CloneLayout is null) return Main;
        // Keep the unique suffix so a stale command never targets a recycled
        // display number. The number is allocated under the live host's lock.
        return (Temporary ? "temp-" : $"window-{WorkspaceIdentity.NextNumber(byRecency)}-") + Guid.NewGuid().ToString("N")[..12];
    }
}

internal sealed partial record InstanceRoots(string BaseState, string? Pool)
{
    public string Root => Pool is null ? BaseState : Path.Combine(BaseState, "hosts", "pool-" + InstanceLaunch.CheckedName(Pool));
    private string NamesFile => Path.Combine(Root, "instance-names.json");
    private Dictionary<string, string> Names()
    {
        if (!File.Exists(NamesFile)) return new(StringComparer.OrdinalIgnoreCase);
        var names = Jsonc.To<Dictionary<string, string>>(Jsonc.ReadFile(NamesFile, out _), out _);
        return names ?? throw new InvalidOperationException("Cannot read instance names. Repair instance-names.json before opening work.");
    }

    public string For(string name)
    {
        name = InstanceLaunch.CheckedName(name);
        return name == InstanceLaunch.Main ? Root : Path.Combine(Root, "instances", "id-" + InstanceLaunch.CheckedName(Names().GetValueOrDefault(name) ?? name));
    }

    // Never move open files: the public address changes but the live lease, logs,
    // config and checkpoints retain their physical directory. Release the old name.
    public void Rename(string original, string next)
    {
        original = InstanceLaunch.CheckedName(original);
        next = InstanceLaunch.CheckedName(next);
        if (original == InstanceLaunch.Main || next == InstanceLaunch.Main) throw new InvalidOperationException("main is reserved");
        if (Directory.Exists(For(next))) throw new InvalidOperationException("That name already has saved work");
        var names = Names();
        names[next] = names.GetValueOrDefault(original) ?? original;
        names[original] = Guid.NewGuid().ToString("N");
        var temp = NamesFile + ".tmp";
        File.WriteAllText(temp, Jsonc.Serialize(names) + "\n");
        File.Move(temp, NamesFile, true);
    }

    public string Pipe(string user, int session, string? testId)
    {
        var scope = $"{user.ToLowerInvariant()}\0{session}\0{Path.TrimEndingDirectorySeparator(Path.GetFullPath(Root)).ToUpperInvariant()}\0{testId}";
        return "overshell-live-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)))[..32];
    }

    public string PipeName
    {
        get
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            return Pipe($"{Environment.UserDomainName}\\{Environment.UserName}", process.SessionId,
                Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE"));
        }
    }

    // Seed only editable data files. No history, live endpoint, macros from a saved workspace or links to another root.
    public string Configuration(string name, string shared, bool isolate)
    {
        var local = Path.Combine(For(name), "instance-config");
        if (Directory.Exists(local)) return local;
        if (!isolate) return shared;
        var stage = local + "." + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var file in new[] { "settings.jsonc", "keybindings.jsonc", "snippets.jsonc", "companions.jsonc" })
            {
                var from = Path.Combine(shared, file);
                if (File.Exists(from)) File.Copy(from, Path.Combine(stage, file));
            }
            foreach (var section in new[] { "agents", "layouts", "palettes", "skins", "workspaces", "apps", "intents", "modes", "sdk" })
            {
                var from = Path.Combine(shared, section);
                if (!Directory.Exists(from) || File.GetAttributes(from).HasFlag(FileAttributes.ReparsePoint)) continue;
                var to = Directory.CreateDirectory(Path.Combine(stage, section));
                foreach (var file in Directory.EnumerateFiles(from))
                    if (!File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint) && (Path.GetExtension(file).ToLowerInvariant() is ".json" or ".jsonc" or ".xaml" ||
                        section is "modes" or "sdk" && file.EndsWith(".lua", StringComparison.OrdinalIgnoreCase)))
                        File.Copy(file, Path.Combine(to.FullName, Path.GetFileName(file)));
                if (section != "modes") continue;
                foreach (var module in Directory.EnumerateDirectories(from))
                {
                    var script = Path.Combine(module, "init.lua");
                    if (File.GetAttributes(module).HasFlag(FileAttributes.ReparsePoint) || !File.Exists(script) || File.GetAttributes(script).HasFlag(FileAttributes.ReparsePoint)) continue;
                    var dest = Directory.CreateDirectory(Path.Combine(to.FullName, Path.GetFileName(module)));
                    File.Copy(script, Path.Combine(dest.FullName, "init.lua"));
                }
            }
            Directory.Move(stage, local);
            return local;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
    }
}
