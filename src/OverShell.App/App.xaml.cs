using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using OverShell.App.Hosting;
using OverShell.Core.Integrations;

namespace OverShell.App;

public partial class App : Application
{
    private static readonly string CrashLogPath =
        Path.Combine(Path.GetTempPath(), "overshell-crash.log");
    private static readonly Diagnostics.CrashLog Crashes = new(CrashLogPath);
    private readonly Chrome.RenderRecovery _renderRecovery = new();
    private (string Workspace, string[] Arguments)? _reconnectUi;
    private bool _retiringRenderer;

    private bool _errorShown;
    private LiveClient? _client;
    private Guid? _launchReply;
    private Task _receipt = Task.CompletedTask;
    private bool _startingWindow, _launchFailed;
    private ShelfStartup? _savedStart;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(nint handle);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    private const uint AttachParentProcess = unchecked((uint)-1);
    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;
    private const uint FileTypeChar = 0x0002;

    protected override async void OnStartup(StartupEventArgs e)
    {
        Environment.SetEnvironmentVariable("OSC7577_TOKEN", null);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Record("AppDomain", args.ExceptionObject as Exception);

        base.OnStartup(e);

        var verb = e.Args.Length > 0 ? e.Args[0].ToLowerInvariant() : string.Empty;
        if (verb == "doctor" || e.Args is ["settings", "validate"] or ["app" or "intent", "explain", _])
        {
            var writer = OpenCliOutput();
            try
            {
                var result = Core.Blocks.WorkspaceDoctor.Inspect(Core.AppPaths.ConfigRoot, e.Args, Environment.CurrentDirectory);
                writer.WriteLine(result.Text);
                writer.Flush();
                Shutdown(result.Ok ? 0 : 1);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { writer.WriteLine(ex.Message); writer.Flush(); Shutdown(2); }
            return;
        }

        // `OverShell integrations …` / `protocol …` / `settings …` / `version` are command-line runs, not a window.
        switch (verb)
        {
            case "--demo":
                try
                {
                    if (e.Args.Length != 1) throw new ArgumentException("Usage: OverShell --demo");
                    var script = Path.Combine(AppContext.BaseDirectory, "examples", "brewday", "start.mjs");
                    if (!File.Exists(script)) throw new FileNotFoundException("Extract the full OverShell package to run the Brewday sample.");
                    var node = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                        .Select(path => path.Trim().Trim('"')).Where(Path.IsPathFullyQualified)
                        .Select(path => Path.Combine(path, "node.exe")).FirstOrDefault(File.Exists);
                    if (node == null || System.Diagnostics.FileVersionInfo.GetVersionInfo(node).ProductMajorPart < 22)
                        throw new InvalidOperationException("The Brewday sample requires Node.js 22 or later on PATH. Watch it at https://moaidhathot.github.io/OverShell/brewday/");
                    var start = new System.Diagnostics.ProcessStartInfo(node) { UseShellExecute = false, CreateNoWindow = true };
                    start.ArgumentList.Add(script);
                    start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "OverShell.exe"));
                    using var demo = System.Diagnostics.Process.Start(start);
                    Shutdown(0);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { LaunchError(ex.Message); }
                return;
            case "--session-host":
                var pool = e.Args.Length == 2 ? InstanceLaunch.CheckedName(e.Args[1]) : null;
                Shutdown(SessionHost.Run(new InstanceRoots(Core.AppPaths.StateRoot, pool)));
                return;
            case "integrations":
                Shutdown(RunIntegrationsCli(e.Args.Skip(1).ToArray()));
                return;
            case "plugin" or "plugins":
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Shutdown(await PluginCommandAsync(e.Args[1..]));
                return;
            case "protocol":
                Shutdown(RunProtocolCli(e.Args.Skip(1).ToArray()));
                return;
            case "explorer":
                var output = OpenCliOutput();
                try
                {
                    if (e.Args.Length > 2) throw new ArgumentException("Use explorer register|unregister|status");
                    output.WriteLine(ExplorerMenu.Apply(e.Args.ElementAtOrDefault(1)?.ToLowerInvariant() ?? "status", Environment.ProcessPath!));
                    Shutdown(0);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { output.WriteLine(ex.Message); Shutdown(2); }
                finally { output.Flush(); }
                return;
            case "settings":
                Shutdown(RunSettingsCli(e.Args.Skip(1).ToArray()));
                return;
            case "palettes" or "palette":
                Shutdown(RunPalettesCli(e.Args.Skip(1).ToArray()));
                return;
            case "version" or "--version" or "-v":
                Shutdown(RunVersionCli());
                return;
            case "mcp":
                try { Shutdown(RunMcpCli(e.Args[1..])); }
                catch (ArgumentException ex) { LaunchError(ex.Message); }
                return;
            case "tabs" or "run" or "wait" or "capture" or "send" or "events":
                Shutdown(RunTerminalCli(e.Args));
                return;
            case "app" or "block" or "open" or "intent" or "mode" or "pick" or "task" or "project":
                Shutdown(RunBlocksCli(e.Args));
                return;
            case "--yazi-block":
                _ = AttachConsole(AttachParentProcess);
                try { Shutdown(Blocks.YaziAdapter.Run(e.Args[1..], ControlEndpoint([])).GetAwaiter().GetResult()); }
                catch (Exception ex) { Console.Error.WriteLine(ex.Message); Shutdown(1); }
                return;
            case "help" or "--help" or "-h" or "-?" or "/?":
                Shutdown(RunHelpCli());
                return;
        }

        var args = ToolLaunch.Strip(e.Args, out _launchReply);
        InstanceLaunch launch;
        try
        {
            var config = (args.Length == 0 || args.Contains("--dev", StringComparer.OrdinalIgnoreCase)) && File.Exists(Core.AppPaths.SettingsFile)
                ? Core.Settings.AppSettings.Load(Core.AppPaths.SettingsFile) : null;
            // Ask before starting the detached-launch timeout. Cancelling this picker
            // must not create a session, restore an agent or launch a second UI.
            if (args.Length == 0)
            {
                if (ResolvePlainLaunch(config ?? Core.Settings.AppSettings.LoadDefaults()) is not { } picked) { CompleteStartup(null); Shutdown(0); return; }
                args = picked;
            }
            launch = InstanceLaunch.Parse(args, config?.Instances);
            if (launch.RestoreUpgrade != null && _launchReply == null)
                throw new InvalidOperationException("Only the host upgrade coordinator can request this restore.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { LaunchError(ex.Message); return; }

        if (launch.Action == LaunchAction.UpgradeHost && launch.Preview)
        {
            try
            {
                var review = await HostUpgrade.For(launch.Pool).InspectAsync(default);
                var output = OpenCliOutput();
                output.WriteLine($"Host {review.Host.Health.Version.Split('+')[0]} → {DisplayVersion} · {launch.Pool ?? "default"} pool · {review.Summary}");
                output.WriteLine(review.Details);
                output.WriteLine(!review.Ready ? "Not ready. No processes changed." : review.CanSchedule
                    ? "Ready for review. No processes changed." : "Manual review required. Scheduling unavailable. No processes changed.");
                output.Flush();
                Shutdown(review.Ready ? 0 : 1);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { LaunchError(ex.Message); }
            return;
        }

        // Only a potential long-lived window needs a twin. Management and batch
        // commands already have short-lived processes and keep their own stdout.
        if (_launchReply is null && launch.Action is not (LaunchAction.List or LaunchAction.Disconnect or LaunchAction.UpgradeAll or LaunchAction.Rollback)
            && launch.Destination is null && (ToolLaunch.ShouldDetach(e.Args) ||
                launch.Action == LaunchAction.UpgradeHost && !e.Args.Contains("--no-detach", StringComparer.OrdinalIgnoreCase)))
        {
            try { ToolLaunch.DetachAsync(args).GetAwaiter().GetResult(); Shutdown(0); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { LaunchError(ex.Message); }
            return;
        }

        // A running session host can predate this UI-only option. Keep the
        // launcher's choice locally rather than relying on a round trip.
        Chrome.ChromeRendering.SafeUi = launch.SafeUi;
        Core.Settings.SessionSnapshot? historyWindow = null;
        try
        {
            var roots = new InstanceRoots(Core.AppPaths.StateRoot, launch.Pool);
            if (launch.Action == LaunchAction.UpgradeHost)
            {
                var settingsFile = Core.AppPaths.SettingsFile;
                BeforeStartup(Core.Settings.AppSettings.Load(File.Exists(settingsFile) ? settingsFile : null), () =>
                {
                    var dialog = new Chrome.HostUpgradeWindow(launch.Pool, launch.WhenIdle);
                    dialog.Loaded += (_, _) => CompleteStartup(null);
                    return dialog.ShowDialog();
                });
                Shutdown(0);
                return;
            }
            if (launch.RestoreUpgrade is { } recovery)
                historyWindow = HostUpgrade.ReadRecovery(roots.For(launch.Name!), recovery.Id);
            if (launch.ReopenWindow is { } request)
            {
                historyWindow = roots.WindowSnapshot(request);
                launch = launch with { ReopenWindow = null };
            }
            if (launch.ResumeSaved is not null)
            {
                _savedStart = new(WindowsShelf.Open(launch.Pool));
                launch = _savedStart.PrepareAsync(launch, roots).GetAwaiter().GetResult();
            }
            if (launch.Action is LaunchAction.UpgradeAll or LaunchAction.Rollback)
            {
                using var snapshot = LiveClient.Open(roots, new(LaunchAction.List), inventory: true).GetAwaiter().GetResult();
                var host = snapshot.Welcome.Directory ?? throw new InvalidOperationException("This host does not support UI replacement history.");
                var targets = host.Instances.Where(i => i.UiPid is not null && (launch.Name is null || i.Name == launch.Name)).ToArray();
                if (targets.Length == 0) throw new InvalidOperationException("No matching attached windows");
                Task.WhenAll(targets.Select(target => UiUpdates.ReplaceAsync(host, target, launch.Action == LaunchAction.Rollback))).GetAwaiter().GetResult();
                Shutdown(0);
                return;
            }
            _client = LiveClient.Open(roots, launch).GetAwaiter().GetResult();
            if (launch.RestoreUpgrade != null && (_client.Welcome is not { Kind: "welcome", Ticket: null } ||
                _client.Welcome.Tabs is { Length: > 0 } || _client.Welcome.Version != InformationalVersion ||
                _client.Launch.RestoreUpgrade != launch.RestoreUpgrade))
                throw new InvalidOperationException("Could not reserve this workspace on the selected host. Check the running windows.");
            if (_client.Welcome.Kind != "welcome")
            {
                if (_client.Welcome.Kind == "list") PrintInstances(_client.Welcome, launch.Pool);
                if (launch.Destination is not null && _client.Welcome.MoveReceipts != true)
                {
                    var output = OpenCliOutput();
                    output.WriteLine("OverShell: Move requested. This host or source UI cannot confirm the outcome. Check --instances.");
                    output.Flush();
                }
                CompleteStartup(null); // The host acknowledged routing to the existing window.
                Shutdown(0);
                return;
            }
            launch = _client.Launch with { ShowShelf = launch.ShowShelf };
            Core.AppPaths.SelectInstance(roots.For(_client.Name), roots.Configuration(_client.Name, Core.AppPaths.ConfigRoot, launch.Isolated));
        }
        catch (TimeoutException) when (launch.Action == LaunchAction.List)
        {
            var output = OpenCliOutput();
            output.WriteLine("No running session host in this pool.");
            if (launch.Pool is null && SingleInstance.LegacyRunning) output.WriteLine(SingleInstance.LegacyMainNotice);
            output.Flush();
            Shutdown(0);
            return;
        }
        // Passive requests never start a host. Without an existing host, its
        // normal legacy Main check cannot run, so diagnose that case here.
        catch (TimeoutException) when (launch.Pool is null && launch.Name is null or InstanceLaunch.Main &&
            launch.Action is LaunchAction.Upgrade or LaunchAction.UpgradeAll or LaunchAction.Attach && SingleInstance.LegacyRunning)
        {
            LaunchError(SingleInstance.LegacyMainNotice);
            return;
        }
        catch (TimeoutException) when (launch.Action == LaunchAction.Attach)
        {
            LaunchError("No running host. --attach only reconnects to live terminals.");
            return;
        }
        catch (TimeoutException)
        {
            var pool = launch.Pool is null ? "the default pool" : $"pool '{launch.Pool}'";
            var list = launch.Pool is null ? "--instances" : $"--host {launch.Pool} --instances";
            LaunchError($"No running host responded in {pool}. Check {list} for live workspaces.");
            return;
        }
        catch (OperationCanceledException)
        {
            LaunchError("Session host did not finish the request in time. Check --instances before retrying.");
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LaunchError(ex.Message);
            return;
        }

        _startingWindow = true;
        if (_client.Welcome.Ticket is not null) Diagnostics.TraceLog.Agents.Write(launch.MoveTicket is null
            ? $"launch: staging UI replacement for {_client.Name}" : $"launch: staging new workspace for {_client.Name}");
        // `--fresh`: start with the default profile and leave the saved session in the
        // history, for when a restore keeps bringing back something unwanted.
        OverShell.App.MainWindow.StartFresh = launch.Fresh || launch.Temporary || launch.CloneLayout is not null;
        if (args.Any(a => a.Equals(ApplicationRestart.Marker, StringComparison.OrdinalIgnoreCase)))
        {
            Diagnostics.TraceLog.Agents.Write("start: restarted by Windows after a restart or sign-out");
        }

        // The skin goes on before the first window exists, so fonts and metrics resolve to
        // it too; later saves only recolour (Chrome/SkinLoader), which needs unfrozen brushes.
        Core.AppPaths.EnsureCreated();

        // One identity for the shell: taskbar grouping, toasts (NativeToast registers this id
        // under HKCU) and the jump list all key on the process's AppUserModelID. Without an
        // explicit one Windows derives it from the exe path, which changes with every tool
        // store version.
        _ = SetCurrentProcessExplicitAppUserModelID(Notifications.NativeToast.AppUserModelId);
        var unfrozen = Chrome.SkinLoader.PrepareThemeForLiveRecolour();
        Diagnostics.TraceLog.Agents.Write($"theme: {unfrozen} brush(es) made recolourable");
        Diagnostics.HerdSelfTest.SeedState();
        // Register script-provided startup apps before restoring the first tab. Compile
        // on a worker while the UI thread initializes the palette and chrome.
        var configRoot = Core.AppPaths.ConfigRoot;
        var plugins = Directory.Exists(Path.Combine(configRoot, "plugins"))
            ? Task.Run(() => Core.Plugins.PluginStore.For(configRoot).Discover()) : null;
        var workspacePackages = Task.Run(() => Core.Modes.WorkspacePackages.Read(configRoot, plugins));
        var settings = Core.Settings.AppSettings.Load(File.Exists(Core.AppPaths.SettingsFile) ? Core.AppPaths.SettingsFile : null);
        Chrome.ChromeRendering.Configure(settings.Window);
        if (Chrome.ChromeRendering.SafeUi) _renderRecovery.UseSystemFonts(this);

        // Palettes, then the style: the style dictionary carries the templates the first window
        // instantiates, and its sizes are what that window's StaticResources resolve to.
        Chrome.ThemeManager.LoadCatalog(plugins == null ? null : await plugins);
        foreach (var problem in Chrome.ThemeManager.Catalog.Problems)
        {
            Diagnostics.TraceLog.Agents.Write($"palettes: {problem}");
        }

        Chrome.StyleManager.Apply(settings);
        Diagnostics.TraceLog.Agents.Write($"theme: {Chrome.ThemeManager.Apply(settings)}; style {Chrome.StyleManager.Current}{(Chrome.StyleManager.Compact ? ", compact" : string.Empty)}");
        if (Chrome.SkinLoader.Apply(settings.Skin) is { } skinProblem)
        {
            Diagnostics.TraceLog.Agents.Write($"skin: {skinProblem}");
        }

        MainWindow window;
        try { window = new MainWindow(_client, await workspacePackages, _savedStart?.Items, historyWindow); }
        catch (Exception ex) when ((_savedStart is not null || historyWindow is not null) && ex is not OutOfMemoryException) { LaunchError(ex.Message); return; }
        MainWindow = window;

        // Sign-out or restart: WPF answers WM_QUERYENDSESSION by *scheduling* Shutdown, and
        // Windows may end the process before that reaches OnClosed. Save here, synchronously,
        // so the file says "sessionEnding" rather than looking like a crash at the next start.
        SessionEnding += (_, _) =>
        {
            window.NoteSessionEnding();
            window.SaveSession(force: true, reason: Core.Settings.SessionCloseReason.SessionEnding);
        };

        if (_client.Welcome.Ticket is not null) window.ReplacementFinished += CompleteStartup;
        window.Loaded += async (_, _) =>
        {
            window.HandleArguments(launch.Links ?? []);
            if (Chrome.ChromeRendering.SafeUi) window.ShowStatusMessage("Safe UI · system fonts and software rendering for this window");
            if (_savedStart is { Items.Length: > 0 } saved)
            {
                try { await saved.CompleteAsync(window); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { window.ShowStatusMessage($"Opened; could not update saved activity: {ex.Message}"); }
            }
            _savedStart?.Dispose();
            if (launch.ShowShelf) window.ShowShelf();
            if (_startingWindow && _client.Welcome.Ticket is null)
                CompleteStartup(window.HostConnected ? null : "Session host disconnected during startup");
        };
        window.Show();
    }

    private string[]? ResolvePlainLaunch(Core.Settings.AppSettings settings)
    {
        var prefs = settings.Instances;
        var requested = InstanceLaunch.Parse([], prefs);
        if (requested.Independent) return ["--new-instance"];
        static Core.Extensibility.DirectoryHost? Inventory(string? pool) =>
            OverShell.App.MainWindow.InventoryAsync(pool, false, CancellationToken.None).GetAwaiter().GetResult().SingleOrDefault();
        var host = Inventory(requested.Pool);
        var selection = PlainLaunch.Route(prefs, host);
        if (selection is null)
        {
            selection = BeforeStartup(settings, () =>
            {
                var picker = new Chrome.LaunchPicker(prefs);
                picker.ShowDialog();
                return picker.Selection;
            });
            if (selection is null) return null;
        }
        var chosen = InstanceLaunch.Parse(selection);
        if (chosen is { Name: InstanceLaunch.Main, Pool: null, Action: LaunchAction.Start } && SingleInstance.LegacyRunning)
            return ["--new-instance"];
        if (chosen.Action != LaunchAction.Attach) return selection;
        if (chosen.Pool != requested.Pool) host = Inventory(chosen.Pool);
        var target = host?.Instances.FirstOrDefault(i => i.Generation == chosen.Expected);
        if (host is null || target is null || !PlainLaunch.Newer(DisplayVersion, target)) return selection;
        var policy = settings.Updates.OnNewerLaunch?.ToLowerInvariant();
        if (policy is not ("keep" or "upgrade" or "separate"))
        {
            var folder = new InstanceRoots(Core.AppPaths.StateRoot, host.Pool).For(target.Name);
            var marker = Path.Combine(folder, ".last-ui-offer");
            var key = $"{target.Generation}/{DisplayVersion}";
            try { if (File.Exists(marker) && File.ReadAllText(marker) == key) return selection; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diagnostics.TraceLog.Agents.Write(ex.Message); }
            policy = BeforeStartup(settings, () =>
            {
                var dialog = new Chrome.NewerWindow(prefs.Badge(host.Pool, target.Name).ListTitle(target.Name), target, host.Health, DisplayVersion);
                dialog.ShowDialog();
                return dialog.Decision;
            });
            if (policy is null) return null;
            if (policy != "upgrade")
            {
                try { File.WriteAllText(marker, key); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Diagnostics.TraceLog.Agents.Write(ex.Message); }
            }
        }
        if (policy == "upgrade")
        {
            // A different launcher could have replaced the renderer while the
            // prompt was open. A live generation survives UI replacement.
            var current = Inventory(host.Pool)?.Instances.FirstOrDefault(i => i.Generation == target.Generation);
            if (current is null || current.UiPid != target.UiPid || !PlainLaunch.Newer(DisplayVersion, current)) return selection;
        }
        return PlainLaunch.Apply(policy, host, target, selection);
    }

    private T BeforeStartup<T>(Core.Settings.AppSettings settings, Func<T> pick)
    {
        var shutdown = ShutdownMode;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        try
        {
            Chrome.SkinLoader.PrepareThemeForLiveRecolour();
            Chrome.ThemeManager.LoadCatalog();
            Chrome.StyleManager.Apply(settings);
            Chrome.ThemeManager.Apply(settings);
            return pick();
        }
        finally { MainWindow = null; ShutdownMode = shutdown; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _savedStart?.Dispose();
        if (_startingWindow) CompleteStartup("Window closed before startup finished");
        if (_launchFailed) e.ApplicationExitCode = 2;
        _client?.Dispose();
        _receipt.GetAwaiter().GetResult(); // a short-lived route/error must finish writing before exit
        base.OnExit(e);
        if (_reconnectUi is { } target) OfferReconnect(target.Workspace, target.Arguments);
    }

    private void LaunchError(string message)
    {
        CompleteStartup(message);
        Shutdown(2);
    }

    // A restore review can legitimately stay open longer than the tool
    // launcher's handshake timeout. The review itself is a visible window.
    internal void ProgramReviewShown()
    {
        if (_startingWindow && _client?.Welcome.Ticket == null) CompleteStartup(null);
    }

    private void CompleteStartup(string? error)
    {
        _startingWindow = false;
        _launchFailed = error is not null;
        if (_launchReply is { } reply)
        {
            _launchReply = null;
            _receipt = ToolLaunch.ReportAsync(reply, error);
        }
        else if (error is not null)
        {
            Diagnostics.TraceLog.Agents.Write("launch: " + error);
            var writer = OpenCliOutput();
            writer.WriteLine("OverShell: " + error);
            writer.Flush();
        }
    }

    private static void PrintInstances(Packet packet, string? pool)
    {
        var writer = OpenCliOutput();
        writer.WriteLine($"Session host {packet.Version} (PID {packet.Pid}, protocol {packet.Protocol})");
        if (pool is null && packet.Instances?.Any(i => i.Name == InstanceLaunch.Main) != true && SingleInstance.LegacyRunning)
            writer.WriteLine(SingleInstance.LegacyMainNotice);
        if (packet.Health is { } h)
            writer.WriteLine($"{h.Executable} · up {DateTimeOffset.Now - h.Started:dd\\.hh\\:mm\\:ss} · {h.Windows} windows · {h.Terminals} terminals · {h.WorkingSetBytes / 1048576} MiB resident · {h.JournalBytes / 1024} KiB history · {h.PendingBytes} bytes queued{(h.CheckpointError is null ? "" : " · checkpoint: " + h.CheckpointError)}");
        foreach (var instance in packet.Instances ?? [])
        {
            var owner = instance.UiPid is { } pid ? $"UI {instance.Version} (PID {pid})" : "disconnected";
            writer.WriteLine($"{instance.Name}  {owner}  {instance.Tabs.Length} tabs{(instance.Temporary ? "  temporary" : instance.Isolated ? "  isolated" : "")}");
            foreach (var tab in instance.Tabs) writer.WriteLine($"  {tab.Id}  PID {tab.ProcessId}  {tab.Status}  {tab.Saved.Label ?? tab.Saved.TerminalTitle ?? tab.Profile.Name}");
        }
        writer.Flush();
    }

    /// <summary>
    /// Where CLI output goes. A GUI process launched from a console has no console of its
    /// own, so the parent's is attached — but AttachConsole replaces the standard handles,
    /// which would lose a redirection like <c>OverShell integrations status &gt; out.txt</c>.
    /// So a redirected handle is used as-is, and the console is attached only otherwise.
    /// </summary>
    private static TextWriter OpenCliOutput()
    {
        var stdout = GetStdHandle(StdOutputHandle);
        if (stdout != 0 && stdout != -1 && GetFileType(stdout) != FileTypeChar)
        {
            var stream = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(stdout, ownsHandle: false), FileAccess.Write);
            return new StreamWriter(stream, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        }

        _ = AttachConsole(AttachParentProcess);
        return Console.Out;
    }

    /// <summary>
    /// <c>integrations status</c> · <c>integrations install &lt;opencode|copilot|claude|all&gt;</c> ·
    /// <c>integrations uninstall &lt;id|all&gt;</c> · <c>integrations show claude</c> (the hook
    /// entries, for adding by hand when settings.json cannot be rewritten).
    /// </summary>
    private static int RunIntegrationsCli(string[] args)
    {
        var out_ = OpenCliOutput();

        try
        {
            var verb = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
            var ids = args.Length > 1 && !args[1].Equals("all", StringComparison.OrdinalIgnoreCase)
                ? [args[1]]
                : IntegrationInstaller.Ids;

            switch (verb)
            {
                case "status":
                    out_.WriteLine();
                    foreach (var id in ids)
                    {
                        Print(out_, IntegrationInstaller.Status(id));
                    }

                    return 0;

                case "install":
                    out_.WriteLine();
                    var refused = false;
                    foreach (var id in ids)
                    {
                        var status = IntegrationInstaller.Install(id);
                        Print(out_, status);
                        refused |= !status.Installed;
                    }

                    out_.WriteLine("  Restart the harness inside an OverShell tab for the integration to load.");
                    return refused ? 1 : 0;

                case "uninstall":
                    out_.WriteLine();
                    foreach (var id in ids)
                    {
                        Print(out_, IntegrationInstaller.Uninstall(id));
                    }

                    return 0;

                case "show":
                    var which = args.Length > 1 ? args[1].ToLowerInvariant() : "claude";
                    if (which is "bash" or "zsh")
                    {
                        out_.Write(Core.EmbeddedResources.Read("integrations/overshell." + which).ReplaceLineEndings("\n"));
                        return 0;
                    }
                    out_.WriteLine();
                    if (which == "codex")
                    {
                        out_.WriteLine($"  Codex CLI: add to {IntegrationInstaller.CodexConfigPath()} (top level, before any [table]):");
                        out_.WriteLine();
                        out_.WriteLine("  " + IntegrationInstaller.CodexNotifyLine());
                        out_.WriteLine();
                        out_.WriteLine($"  and put the script at {IntegrationInstaller.CodexScriptPath()} (`integrations install codex` writes it).");
                        return 0;
                    }

                    out_.WriteLine("  Claude Code: add under \"hooks\" in ~/.claude/settings.json:");
                    out_.WriteLine();
                    var hooks = new System.Text.Json.Nodes.JsonObject();
                    foreach (var eventName in ClaudeHookTranslator.Events)
                    {
                        hooks[eventName] = new System.Text.Json.Nodes.JsonArray(IntegrationInstaller.ClaudeHookGroup(eventName));
                    }

                    out_.WriteLine(hooks.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    return 0;

                default:
                    out_.WriteLine();
                    out_.WriteLine("usage: OverShell integrations status");
                    out_.WriteLine("       OverShell integrations install   <opencode|copilot|claude|codex|shell|all>");
                    out_.WriteLine("       OverShell integrations uninstall <opencode|copilot|claude|codex|shell|all>");
                    out_.WriteLine("       OverShell integrations show      <claude|codex|bash|zsh>");
                    return 2;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            out_.WriteLine();
            out_.WriteLine($"error: {ex.Message}");
            return 1;
        }
        finally
        {
            out_.Flush();
        }
    }

    /// <summary><c>protocol status</c> · <c>protocol register</c> · <c>protocol unregister</c> — the <c>overshell://</c> URL scheme, per user.</summary>
    private static int RunProtocolCli(string[] args)
    {
        var out_ = OpenCliOutput();
        var exe = Environment.ProcessPath ?? string.Empty;

        try
        {
            switch (args.Length > 0 ? args[0].ToLowerInvariant() : "status")
            {
                case "status":
                    out_.WriteLine();
                    out_.WriteLine($"  overshell://  {(ProtocolRegistration.RegisteredCommand() is { } cmd ? cmd : "not registered")}");
                    out_.WriteLine($"  this build    {ProtocolRegistration.ExpectedCommand(exe)}  {(ProtocolRegistration.IsRegistered(exe) ? "(current)" : string.Empty)}");
                    return 0;

                case "register":
                    out_.WriteLine();
                    out_.WriteLine(ProtocolRegistration.Register(exe) ? $"  registered overshell:// -> {exe}" : "  already registered for this executable");
                    return 0;

                case "unregister":
                    out_.WriteLine();
                    out_.WriteLine(ProtocolRegistration.Unregister() ? "  removed overshell://" : "  overshell:// was not registered");
                    return 0;

                default:
                    out_.WriteLine();
                    out_.WriteLine("usage: OverShell protocol status|register|unregister");
                    return 2;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            out_.WriteLine();
            out_.WriteLine($"error: {ex.Message}");
            return 1;
        }
        finally
        {
            out_.Flush();
        }
    }

    /// <summary>
    /// <c>settings path</c> — where configuration and state live and why · <c>settings init</c> —
    /// write starter <c>settings.jsonc</c> / <c>keybindings.jsonc</c> from the built-in defaults
    /// (never over an existing file) · <c>settings open</c> — Explorer on the configuration root.
    /// </summary>
    private static int RunSettingsCli(string[] args)
    {
        var out_ = OpenCliOutput();

        try
        {
            switch (args.Length > 0 ? args[0].ToLowerInvariant() : "path")
            {
                case "path":
                    out_.WriteLine();
                    out_.WriteLine($"  configuration  {Core.AppPaths.ConfigRoot}");
                    out_.WriteLine($"                 from {Describe(Core.AppPaths.Config)}");
                    out_.WriteLine($"  state          {Core.AppPaths.StateRoot}");
                    out_.WriteLine($"                 from {Describe(Core.AppPaths.State)}");
                    out_.WriteLine();
                    foreach (var (name, path) in new[]
                    {
                        ("settings.jsonc", Core.AppPaths.SettingsFile), ("keybindings.jsonc", Core.AppPaths.KeybindingsFile),
                        ("snippets.jsonc", Core.AppPaths.SnippetsFile), ("agents\\", Core.AppPaths.AgentsDir),
                        ("layouts\\", Core.AppPaths.LayoutsDir), ("skins\\", Core.AppPaths.SkinsDir), ("palettes\\", Core.AppPaths.PalettesDir),
                        ("modes\\", Core.AppPaths.ModesDir), ("apps\\", Core.AppPaths.AppsDir), ("intents\\", Core.AppPaths.IntentsDir),
                        ("companions.jsonc", Core.AppPaths.CompanionsFile), ("workspaces\\", Core.AppPaths.WorkspacesDir),
                        ("session.json", Core.AppPaths.SessionFile), ("state.json", Core.AppPaths.StateFile),
                        ("sessions\\", Core.Settings.SessionHistory.Directory(Core.AppPaths.StateRoot)),
                        ("sessions\\autosaves\\", Core.Settings.SessionAutosaves.Directory(Core.AppPaths.StateRoot)),
                    })
                    {
                        var exists = name.EndsWith('\\') ? Directory.Exists(path) : File.Exists(path);
                        out_.WriteLine($"  {name,-21} {(exists ? "present" : "absent ")}  {path}");
                    }

                    out_.WriteLine();
                    out_.WriteLine("  Order: OVERSHELL_CONFIG_DIR, then $XDG_CONFIG_HOME\\overshell, then %APPDATA%\\OverShell");
                    out_.WriteLine("         (state: OVERSHELL_STATE_DIR, $XDG_STATE_HOME\\overshell, %LOCALAPPDATA%\\OverShell).");
                    return 0;

                case "init":
                    out_.WriteLine();
                    Core.AppPaths.EnsureCreated();
                    foreach (var (path, resource) in Core.Settings.SettingsFiles.Defaults)
                    {
                        out_.WriteLine(Core.Settings.SettingsFiles.WriteDefault(path, resource, "`OverShell settings init`") ? $"  written  {path}" : $"  kept     {path}");
                    }

                    out_.WriteLine("  Saved changes apply live while OverShell runs.");
                    return 0;

                case "sdk":
                    out_.WriteLine(Core.Blocks.WorkspaceDoctor.WriteSdk(Core.AppPaths.ConfigRoot));
                    return 0;

                case "example" when args.Length == 1:
                    out_.WriteLine("Install with: overshell settings example <id>");
                    foreach (var example in Core.Blocks.WorkspaceDoctor.Examples)
                        out_.WriteLine($"  {example.Id,-12} {example.Detail}");
                    return 0;

                case "example" when args.Length == 2:
                    out_.WriteLine(Core.Blocks.WorkspaceDoctor.WriteExample(Core.AppPaths.ConfigRoot, args[1]));
                    return 0;

                case "open":
                    Core.AppPaths.EnsureCreated();
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Core.AppPaths.ConfigRoot) { UseShellExecute = true });
                    return 0;

                default:
                    out_.WriteLine();
                    out_.WriteLine("usage: OverShell settings path|init|open|validate|sdk|example [id]");
                    return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException or InvalidOperationException)
        {
            out_.WriteLine();
            out_.WriteLine($"error: {ex.Message}");
            return 1;
        }
        finally
        {
            out_.Flush();
        }

        static string Describe(Core.ResolvedRoot root) => root.Source switch
        {
            Core.PathSource.Override => $"{root.Variable} (explicit override)",
            Core.PathSource.Xdg => $"{root.Variable} + \\overshell",
            _ => root.Variable == "APPDATA"
                ? "%APPDATA%\\OverShell (default; set XDG_CONFIG_HOME or OVERSHELL_CONFIG_DIR to move it)"
                : "%LOCALAPPDATA%\\OverShell (default; set XDG_STATE_HOME or OVERSHELL_STATE_DIR to move it)",
        };
    }

    /// <summary>
    /// <c>palettes list</c> — every palette, where it comes from, which one shows now, and any problem
    /// in a file · <c>palettes new &lt;name&gt; [--from &lt;id&gt;]</c> — a palette file to edit, extending
    /// another, every colour listed and commented out (never over an existing file) ·
    /// <c>palettes path</c> / <c>open</c> — the folder they go in.
    /// </summary>
    private static int RunPalettesCli(string[] args)
    {
        var out_ = OpenCliOutput();
        try
        {
            var directory = Core.AppPaths.PalettesDir;
            var catalog = Core.Appearance.PaletteCatalog.Load(directory);
            var settings = Core.Settings.AppSettings.Load(File.Exists(Core.AppPaths.SettingsFile) ? Core.AppPaths.SettingsFile : null);
            var light = settings.Theme?.ToLowerInvariant() switch
            {
                "light" => true,
                "dark" => false,
                _ => Chrome.SystemTheme.AppsUseLightTheme(),
            };
            var showing = catalog.Resolve(settings.PaletteChoice.For(light), light, out var missing);

            switch (args.Length > 0 ? args[0].ToLowerInvariant() : "list")
            {
                case "list":
                    out_.WriteLine();
                    foreach (var palette in catalog.All)
                    {
                        var origin = palette.IsBuiltIn ? "built-in" : palette.ReplacesBuiltIn ? "your version" : "yours";
                        out_.WriteLine($"  {(palette.Id == showing.Id ? "*" : " ")} {palette.Id,-16} {(palette.IsLight ? "light" : "dark"),-6} {origin,-13} {palette.Name}{(string.IsNullOrEmpty(palette.Description) ? string.Empty : " - " + palette.Description)}");
                    }

                    out_.WriteLine();
                    var choice = settings.PaletteChoice;
                    out_.WriteLine(choice.Single
                        ? $"  * showing: {showing.Id} (\"palette\": \"{choice.Dark}\" for both modes)"
                        : $"  * showing: {showing.Id} - the {(light ? "light" : "dark")} side of \"palette\": {{ \"dark\": \"{choice.Dark}\", \"light\": \"{choice.Light}\" }} (\"theme\": \"{settings.Theme}\")");
                    if (missing is not null)
                    {
                        out_.WriteLine($"  ! {missing}");
                    }

                    out_.WriteLine($"  yours: {directory} - one .jsonc each; a built-in's name replaces it. OverShell palettes new <name> writes one.");
                    foreach (var problem in catalog.Problems)
                    {
                        out_.WriteLine($"  ! {problem}");
                    }

                    return catalog.Problems.Count > 0 ? 1 : 0;

                case "new":
                    var rest = args.Skip(1).ToList();
                    var fromAt = rest.FindIndex(a => a.Equals("--from", StringComparison.OrdinalIgnoreCase));
                    var fromId = fromAt >= 0 && fromAt + 1 < rest.Count ? rest[fromAt + 1] : null;
                    if (fromAt >= 0)
                    {
                        rest.RemoveRange(fromAt, Math.Min(2, rest.Count - fromAt));
                    }

                    var name = string.Join(' ', rest).Trim();
                    if (name.EndsWith(".jsonc", StringComparison.OrdinalIgnoreCase))
                    {
                        name = name[..^".jsonc".Length];
                    }

                    var id = Core.Appearance.PaletteCatalog.NormalizeId(name);
                    if (id.Length == 0 || id.IndexOfAny([.. Path.GetInvalidFileNameChars(), '.']) >= 0 || (fromAt >= 0 && fromId is null))
                    {
                        out_.WriteLine();
                        out_.WriteLine("usage: OverShell palettes new <name> [--from <palette>]");
                        out_.WriteLine("       <name> becomes palettes\\<name>.jsonc; --from is where it starts (default: the palette showing now).");
                        return 2;
                    }

                    // A built-in's name makes the file that built-in's replacement: it extends the original
                    // and keeps its name. Any other name is a palette of its own, named as typed.
                    var replaces = catalog.Find(id) is { IsBuiltIn: true };
                    var from = replaces ? catalog.Find(id) : fromId is null ? showing : catalog.Find(fromId);
                    if (from is null)
                    {
                        out_.WriteLine();
                        out_.WriteLine($"error: no palette '{fromId}' to start from (OverShell palettes list shows them)");
                        return 1;
                    }

                    var display = replaces ? null : name.Contains(' ') || name.Any(char.IsUpper) ? name : Core.Appearance.PaletteCatalog.NameFor(id);
                    var (path, written) = Core.Appearance.PaletteFiles.Write(directory, id, from, from.Id, display);
                    out_.WriteLine();
                    if (!written)
                    {
                        out_.WriteLine($"  kept     {path} (it exists; edit it, or choose another name)");
                        return 1;
                    }

                    out_.WriteLine($"  written  {path}");
                    out_.WriteLine(replaces
                        ? $"           your version of {from.Name}: it replaces the built-in wherever \"{id}\" is named."
                        : $"           starts from {from.Name}; every colour is listed, commented out - uncomment what you change.");
                    out_.WriteLine($"  Use it:  \"palette\": \"{id}\" in settings.jsonc, or Palette: {display ?? from.Name} in the command palette.");
                    out_.WriteLine("  Saved changes apply live while OverShell runs.");
                    return 0;

                case "path":
                    Directory.CreateDirectory(directory);
                    out_.WriteLine(directory);
                    return 0;

                case "open":
                    Directory.CreateDirectory(directory);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory) { UseShellExecute = true });
                    return 0;

                default:
                    out_.WriteLine();
                    out_.WriteLine("usage: OverShell palettes list|new <name> [--from <palette>]|path|open");
                    return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            out_.WriteLine();
            out_.WriteLine($"error: {ex.Message}");
            return 1;
        }
        finally
        {
            out_.Flush();
        }
    }

    internal static string InformationalVersion
    {
        get
        {
            var assembly = typeof(App).Assembly;
            return assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString() ?? "?";
        }
    }

    internal static string DisplayVersion => InformationalVersion.Split('+')[0];

    private static int RunVersionCli()
    {
        var out_ = OpenCliOutput();
        out_.WriteLine($"OverShell {InformationalVersion}");
        out_.WriteLine(Environment.ProcessPath);
        out_.Flush();
        return 0;
    }

    /// <summary>
    /// <c>OverShell mcp</c> (§12.18): an MCP server over this process's stdin/stdout, for an MCP
    /// host that spawned it with pipes. Every tool call goes to the running window through
    /// endpoint.json. Run from a console by hand - no pipes - it explains itself and leaves.
    /// </summary>
    private static int RunMcpCli(string[] arguments)
    {
        var inherited = ControlEndpoint(arguments, out var workspace, out var pool);
        return ServeMcp(inherited, workspace, pool);
    }

    private static int RunTerminalCli(string[] arguments)
    {
        var writer = OpenCliOutput();
        using var stop = new CancellationTokenSource();
        void Cancel(object? sender, ConsoleCancelEventArgs e) { e.Cancel = true; stop.Cancel(); }
        try
        {
            var request = TerminalCli.Parse(arguments);
            var inherited = ControlEndpoint(request.Target);
            Console.CancelKeyPress += Cancel;
            var client = McpServer.HttpTransport(() => inherited ?? EndpointInfo.Read(Core.AppPaths.EndpointFile));
            return request.ExecuteAsync(client, writer, stop.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return 130; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            writer.WriteLine(new System.Text.Json.Nodes.JsonObject { ["error"] = ex.Message }.ToJsonString());
            return ex is ArgumentException ? 2 : 1;
        }
        finally { Console.CancelKeyPress -= Cancel; writer.Flush(); }
    }

    private static int RunBlocksCli(string[] arguments)
    {
        var writer = OpenCliOutput();
        try
        {
            var options = new List<string>();
            var command = new List<string>();
            for (var i = 0; i < arguments.Length; i++)
            {
                if (arguments[i] is "--instance" or "--host" && i + 1 < arguments.Length) { options.Add(arguments[i]); options.Add(arguments[++i]); }
                else command.Add(arguments[i]);
            }
            var (operation, args) = BlockClient.Parse(command.ToArray(), Environment.CurrentDirectory);
            var endpoint = ControlEndpoint(options.ToArray()) ?? EndpointInfo.Read(Core.AppPaths.EndpointFile)
                ?? throw new InvalidOperationException("Open OverShell with endpoint.control enabled first.");
            var response = BlockClient.Send(endpoint, operation, args).GetAwaiter().GetResult();
            if (operation == "pick" && response["cancelled"]?.GetValue<bool>() == true)
            {
                if (args["json"] != null) writer.WriteLine(response.ToJsonString());
                return 3;
            }
            if (operation == "pick" && args["json"] is null && response["paths"] is System.Text.Json.Nodes.JsonArray paths)
                foreach (var path in paths) writer.WriteLine(path?.ToString());
            else writer.WriteLine(response.ToJsonString());
            return response["error"] is null ? 0 : 1;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { writer.WriteLine(e.Message); return 2; }
        finally { writer.Flush(); }
    }

    private static EndpointInfo? ControlEndpoint(string[] arguments) => ControlEndpoint(arguments, out _, out _);

    private static EndpointInfo? ControlEndpoint(string[] arguments, out string workspace, out string? pool)
    {
        // A child retains its terminal's stable relay even when the terminal moves.
        // Outside a tab, explicitly select a workspace or use the main endpoint file.
        EndpointInfo? inherited = null;
        pool = null;
        workspace = InstanceLaunch.Main;
        if (arguments.Length > 0)
        {
            var target = InstanceLaunch.Parse(arguments);
            if (target.Action != LaunchAction.Start || target.Isolated || target.Fresh || target.CloneLayout is not null)
                throw new ArgumentException("Select a workspace with --instance NAME and --host POOL");
            var roots = new InstanceRoots(Core.AppPaths.StateRoot, target.Pool);
            pool = target.Pool;
            workspace = target.Name ?? InstanceLaunch.Main;
            Core.AppPaths.SelectInstance(roots.For(workspace), roots.Configuration(workspace, Core.AppPaths.ConfigRoot, false));
        }
        else if (Environment.GetEnvironmentVariable("OVERSHELL_TAB_ID") is { Length: > 0 } &&
            Uri.TryCreate(Environment.GetEnvironmentVariable("OVERSHELL_ENDPOINT"), UriKind.Absolute, out var url) &&
            url.Scheme == "http" && url.Host == "127.0.0.1" && Environment.GetEnvironmentVariable("OVERSHELL_TOKEN") is { Length: > 0 } token)
            inherited = EndpointInfo.Current(url.GetLeftPart(UriPartial.Authority), token);
        return inherited;
    }

    private static int ServeMcp(EndpointInfo? inherited, string workspace, string? pool)
    {
        var stdin = GetStdHandle(StdInputHandle);
        if (stdin == 0 || stdin == -1 || GetFileType(stdin) == FileTypeChar)
        {
            var out_ = OpenCliOutput();
            out_.WriteLine("OverShell mcp speaks the Model Context Protocol over stdin/stdout; it is started by an MCP host, not by hand.");
            out_.WriteLine("Add to the host's MCP servers, e.g. { \"overshell\": { \"command\": \"" + (Environment.ProcessPath ?? "OverShell.exe").Replace("\\", "\\\\") + "\", \"args\": [\"mcp\"] } }");
            out_.WriteLine("The window must be running (it writes " + Core.AppPaths.EndpointFile + "); tools: overshell_list_tabs, overshell_read_screen, overshell_send, overshell_reply, overshell_spawn, overshell_wait, overshell_close.");
            out_.Flush();
            return 2;
        }

        WorkControl? Offline()
        {
            // Never redirect an inherited, moving terminal to the user's Main library.
            if (inherited is not null) return null;
            var settings = Core.Settings.AppSettings.Load(Core.AppPaths.SettingsFile);
            if (!settings.Endpoint.Control || settings.HasLoadError) return null;
            var isolated = Directory.Exists(Path.Combine(Core.AppPaths.StateRoot, "instance-config"));
            return new(WindowsShelf.Open(pool, isolated ? Core.AppPaths.StateRoot : null), new(settings.Shelf, workspace, isolated, false));
        }
        var server = McpServer.OverHttp(() => inherited ?? EndpointInfo.Read(Core.AppPaths.EndpointFile), InformationalVersion, Offline);
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        return server.RunAsync(input, output, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static int RunHelpCli()
    {
        var out_ = OpenCliOutput();
        out_.WriteLine();
        out_.WriteLine("OverShell · A terminal your AI knows how to use.");
        out_.WriteLine("  In the command palette, choose Connect your AI to set up MCP tools.");
        out_.WriteLine("  OverShell --demo                            try a local checkout with JSONC, Lua and MCP (Node.js 22+)");
        out_.WriteLine("  overshell tabs | capture TAB [--text] | events [--after N] [--follow]");
        out_.WriteLine("  overshell run TAB [--timeout SEC] -- \"COMMAND\" | send TAB [--no-enter] -- \"TEXT\"");
        out_.WriteLine("  overshell wait TAB [--prompt | --states Blocked,Done,Error | --run ID] [--timeout SEC]");
        out_.WriteLine("  Terminal commands accept --instance NAME and --host POOL. Wait with runId after a timeout; never resubmit automatically.");
        out_.WriteLine("  overshell app list | app open|toggle|new ID [--cwd PATH] [--float|--tab|--right|--below|--detached]");
        out_.WriteLine("  New tabs: --position start|beforeCurrent|afterCurrent|groupStart|groupEnd|projectEnd|end or --before-tab ID / --after-tab ID");
        out_.WriteLine("  overshell intent list | intent describe ID | open INTENT [--url URL|--path PATH|--input JSON|--content FILE] [--companion KEY] [--background]");
        out_.WriteLine("  overshell block list | block ACTION [--id BLOCK] [--to BLOCK] [--size 45%] [--instance NAME]");
        out_.WriteLine("  overshell block viewport --id BLOCK --width 390 --height 844 | block html.update --id BLOCK --html TEXT");
        out_.WriteLine("  overshell open PATH[:LINE[:COLUMN]]|URL [--right] | pick files [--multiple] [--json]");
        out_.WriteLine("  overshell mode list | mode ID [--input JSON] [--url URL] [--tests REPORT] [--plan TEXT] [--before PNG --after PNG]");
        out_.WriteLine("  overshell mode ID --hide|--show|--toggle [--source BLOCK]");
        out_.WriteLine("  overshell task list|ID | project list|WORKSPACE [--cwd PATH]");
        out_.WriteLine("  overshell doctor [apps|intents|modes] | settings validate | app explain ID | intent explain ID");
        out_.WriteLine();
        out_.WriteLine("  OverShell                                   open, focus or reconnect your preferred workspace or Main");
        out_.WriteLine("  OverShell --new-instance                    open an independent workspace in a new window");
        out_.WriteLine("  OverShell --instance NAME                   open, focus or reconnect a named instance");
        out_.WriteLine("  OverShell --attach NAME                     reconnect only if live; never launch or restore shells");
        out_.WriteLine("    --safe-ui                                 system fonts, no skin and software chrome for --attach or --upgrade");
        out_.WriteLine("  OverShell --dev                             development pool, named instance and isolated config");
        out_.WriteLine("  OverShell --reuse                           focus the most recent instance or launch one");
        out_.WriteLine("  OverShell --new-tab | --new-window          new tab or separate terminal window in an existing UI");
        out_.WriteLine("  OverShell --open-directory PATH             open a tab in an absolute directory");
        out_.WriteLine("  overshell explorer status|register|unregister  Open in OverShell for this user");
        out_.WriteLine("  OverShell --saved [--instance NAME]         open Saved for later");
        out_.WriteLine("  OverShell --resume-saved ID[,ID...]         reopen saved tasks in a fresh window or focus a live tab");
        out_.WriteLine("  OverShell --instances                       list live instances, host/UI versions, tab IDs and PIDs");
        out_.WriteLine("  OverShell --disconnect [--instance NAME]    close the UI and keep all terminals running");
        out_.WriteLine("  OverShell --upgrade [--instance NAME]       replace a compatible UI on an existing session host (0.9.0+)");
        out_.WriteLine("  OverShell --upgrade-all                     replace every attached UI on the selected host");
        out_.WriteLine("  OverShell --upgrade-host [--host POOL]      review restarting a whole host and reopening its saved workspaces");
        out_.WriteLine("    --preview                                 check readiness only; no windows or processes are changed");
        out_.WriteLine("    --when-idle                               review and schedule the restart when work finishes");
        out_.WriteLine("  OverShell --rollback NAME                   return to the previous live UI executable");
        out_.WriteLine("  OverShell --instance SRC --move-tab ID --to DEST      move one running terminal");
        out_.WriteLine("  OverShell --instance SRC --move-project ID --to DEST  move the project containing this tab");
        out_.WriteLine("  OverShell --instance SRC --merge-into DEST            move all tabs to another open instance");
        out_.WriteLine("  OverShell --temporary [--clone-layout SRC] disposable state and settings; optionally copy a layout");
        out_.WriteLine("  OverShell --instance NAME --isolated        seed private settings on first use");
        out_.WriteLine("  Add --host POOL for an independent host and state. DNX example: dnx OverShell -- --instance dev");
        out_.WriteLine("  OverShell --fresh                           open without restoring the last session (it stays in the history)");
        out_.WriteLine("  OverShell overshell://focus/<tabId>         focus a tab in the running window (also view/<id>, new?profile=&cwd=)");
        out_.WriteLine("  OverShell settings path|init|open|sdk       configuration, starter files, offline JSON schemas and Lua types");
        out_.WriteLine("  OverShell settings example [id]             list or install an editable Lua example in modes/");
        out_.WriteLine("  OverShell plugin list|sync|update [ID]      inspect, restore from the lock or review updates");
        out_.WriteLine("  OverShell plugin install SOURCE [--version REF] [--preview]   GitHub or local folder");
        out_.WriteLine("  OverShell plugin enable|disable|rollback|remove ID");
        out_.WriteLine("  OverShell palettes list                     every palette, built in and yours, and which one shows");
        out_.WriteLine("  OverShell palettes new <name> [--from <id>] a palette file of yours to edit, every colour listed; applies live");
        out_.WriteLine("  OverShell palettes path|open                where your palettes go");
        out_.WriteLine("  OverShell integrations status");
        out_.WriteLine("  OverShell integrations install   <opencode|copilot|claude|codex|shell|all>");
        out_.WriteLine("  OverShell integrations uninstall <opencode|copilot|claude|codex|shell|all>");
        out_.WriteLine("  OverShell integrations show      <claude|codex|bash|zsh>");
        out_.WriteLine("  OverShell protocol status|register|unregister");
        out_.WriteLine("  OverShell mcp [--instance NAME]             MCP over stdio; defaults to the calling tab's window or main");
        out_.WriteLine("  OverShell version");
        out_.WriteLine();
        out_.WriteLine("  Tutorial: https://moaidhathot.github.io/OverShell/start/");
        out_.WriteLine("  Guide:    https://github.com/MoaidHathot/OverShell/blob/main/docs/GUIDE.md");
        out_.Flush();
        return 0;
    }

    private static void Print(TextWriter out_, IntegrationStatus s) =>
        out_.WriteLine($"  {s.Id,-9} {(s.Installed ? s.Current ? "installed  " : "outdated   " : "absent     ")} {s.Path}{(s.HarnessFound ? string.Empty : "   (harness not on PATH)")}{(s.Note is null ? string.Empty : $"{Environment.NewLine}            {s.Note}")}");

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        var recorded = Record("Dispatcher", e.Exception);
        if (_retiringRenderer || Dispatcher.HasShutdownStarted) return;
        if (_launchReply is not null || _startingWindow)
        {
            // Do not leave the launcher waiting on a modal dialog or terminate
            // existing sessions if initialization failed partway through.
            _client?.Dispose();
            LaunchError($"Window startup failed: {e.Exception.Message}");
            return;
        }

        switch (_renderRecovery.Observe(e.Exception, Environment.TickCount64))
        {
            case Chrome.RenderAction.UseSystemFonts:
                // Unwind the failed measure, then run before WPF's next render.
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
                {
                    if (_retiringRenderer) return;
                    _renderRecovery.UseSystemFonts(this);
                    if (MainWindow is MainWindow window) window.ShowStatusMessage("An interface font became unavailable. Switched to system fonts.");
                });
                return;
            case Chrome.RenderAction.Retry:
                return;
            case Chrome.RenderAction.RetireWindow when MainWindow is MainWindow broken:
                _retiringRenderer = true;
                try { _reconnectUi = broken.RetireBrokenRenderer(); }
                finally { Shutdown(2); }
                return;
        }

        if (_errorShown) return;
        _errorShown = true;

        MessageBox.Show(
            $"{e.Exception.GetType().Name}: {e.Exception.Message}\n\n"
          + (recorded ? $"Details written to:\n{CrashLogPath}\n\n" : "")
          + "Further errors will be logged silently. Repeated errors are limited.",
            "OverShell",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }

    private static bool Record(string origin, Exception? exception) => Crashes.Record(origin, exception, Environment.TickCount64);

    // Use a native prompt only after closing the failed WPF surfaces and
    // releasing the controller. No nested layout loop or automatic relaunch.
    private static void OfferReconnect(string name, string[] args)
    {
        if (MessageBox.Show($"The window for '{name}' stopped drawing. OverShell disconnected it to keep your terminals running.\n\n" +
            "Reconnect in a new window with system fonts and software rendering? Choose No to leave the workspace in the background.",
            "Reconnect workspace — OverShell", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            ToolLaunch.DetachAsync(args).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            MessageBox.Show($"{ex.Message}\n\nCheck --instances before retrying. Live reconnect command:\nOverShell {string.Join(' ', args)}",
                "Reconnect needs attention — OverShell", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
