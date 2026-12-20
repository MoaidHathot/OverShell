using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Extensibility;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    // Only synthetic rows reach the captures; no session discovery, management
    // or remote presentation can escape this directory fixture.
    private sealed class ChromeInventory : IInstanceDirectory
    {
        private readonly DateTimeOffset _now = DateTimeOffset.Now;
        public string CurrentName => "main";
        public string? CurrentPool => null;
        public TerminalAddress? Presented { get; private set; }
        public bool Reorder { get; set; }
        public bool RecycleArchive { get; set; }
        public void Present(TerminalAddress address, bool floating = false) => Presented = address;
        public InstanceRequest? Managed { get; private set; }
        public Task<string?> ManageAsync(InstanceRequest request, CancellationToken cancellation = default)
        {
            Managed = request;
            return Task.FromResult<string?>(null);
        }

        public Task<IReadOnlyList<DirectoryHost>> InspectAsync(bool allPools = false, CancellationToken cancellation = default)
        {
            DirectoryTab Row(string name, string hint, string label, string state, int minutes, string? harness, string? note)
            {
                var address = new TerminalAddress(null, name, name + "-generation", name + "-" + hint);
                return new(address, hint, label, null, "OverShell", @"D:\Projects\OverShell", harness, state,
                    state is "Blocked" or "Done", state == "Blocked" ? _now.AddMinutes(-minutes) : null, note, 12040)
                    { WorkingSince = state == "Working" ? _now.AddMinutes(-minutes) : null };
            }
            DirectoryInstance Space(string name, int? pid, params DirectoryTab[] tabs) =>
                new(name, name + "-generation", pid, "0.9.0", name == "sandbox", name != "main", tabs, @"D:\Tools\OverShell.exe");
            var health = new HostHealth(14016, "0.9.0", 1, @"D:\Tools\OverShell.exe", _now.AddHours(-76), 90596966, 0, 3, 8, 44223488, 0, null)
                { HistoryLimitBytes = 134217728, Capabilities = new(true, true, true, true), TrayStatus = "registered" };
            var a = Row("main", "1", "Session recovery", "Blocked", Reorder ? 1 : 14, "OpenCode", "Review changes to three files");
            var b = Row("main", "2", "Build and test", "Working", 12, "PowerShell", "Running integration tests");
            var c = Row("main", "3", "Documentation", "Done", 0, "Claude", "Updated the migration guide");
            var d = Row("main", "4", "Shell", "Idle", 0, null, null);
            DirectoryHost host = new(null, health, [Space("main", Environment.ProcessId, a, b, c, d),
                Space("dev", 3408, Row("dev", "1", "Terminal renderer", "Blocked", 4, "Claude", "Choose a rendering strategy"),
                    Row("dev", "2", "Performance traces", "Working", 74, "OpenCode", "Comparing paint times")),
                Space("archive", null, Row("archive", "1", "Watch build", "Error", 0, null, "Build failed")),
                Space("sandbox", 9080, Row("sandbox", "1", "Interactive shell", "Idle", 0, null, null))]);
            if (RecycleArchive)
            {
                const string replacement = "other-generation";
                var spaces = host.Instances.ToArray();
                var tab = spaces[2].Tabs.Single();
                spaces[2] = spaces[2] with { Generation = replacement, Tabs = [tab with { Address = tab.Address with { Generation = replacement } }] };
                host = host with { Instances = spaces };
            }
            return Task.FromResult<IReadOnlyList<DirectoryHost>>([host]);
        }
    }

    // The launcher checks what survived after this real UI process exits.
    private static async Task RememberCloseAsync(MainWindow window, bool end)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR"))) throw new InvalidOperationException("Requires an isolated private desktop");
        var terminal = window.Tabs.Single();
        if (!await TransferUntilAsync(() => terminal.AcceptsInput)) throw new InvalidOperationException("Fixture shell did not start");
        File.WriteAllText(Path.Combine(AppPaths.StateRoot, "fixture.json"), Jsonc.Serialize(new { terminal.Id, terminal.Session.ProcessId }));
        MainWindow.AutoConfirmClose = false;
        window.Close();
        if (!await TransferUntilAsync(() => window.OwnedWindows.OfType<CloseWorkspaceWindow>().Any(p => p.IsVisible)))
            throw new InvalidOperationException("Missing close prompt");
        var dialog = window.OwnedWindows.OfType<CloseWorkspaceWindow>().Single();
        dialog.Remember.IsChecked = true;
        (end ? dialog.EndAction : dialog.HideAction).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static async Task RunWorkspaceChromeAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_CONFIG_DIR"))) throw new InvalidOperationException("Requires an isolated private desktop");
        Log("=== selftest (workspacechrome) start ===");
        var pass = true;
        void Check(bool ok, string what) { pass &= ok; Log($"  {(ok ? "PASS" : "FAIL")}  {what}"); }
        static Task Settle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        static void Press(UIElement element, Key key) => element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(element), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static BitmapSource Capture(Window target, string file, double scale = 1)
        {
            target.UpdateLayout();
            // Render the client presenter. The inner grid already carries its
            // layout offset, so adding its margins would crop the right and bottom.
            var client = (FrameworkElement)VisualTreeHelper.GetParent((FrameworkElement)target.Content);
            var size = new Rect(0, 0, client.ActualWidth, client.ActualHeight);
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                context.DrawRectangle(target.Background, null, size);
                context.DrawRectangle(new VisualBrush(client) { Viewbox = size, ViewboxUnits = BrushMappingMode.Absolute }, null, size);
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            SaveBitmap(bitmap, file + ".png");
            return bitmap;
        }

        var original = File.ReadAllText(AppPaths.SettingsFile);
        var fixture = new ChromeInventory();
        var created = new List<TerminalTab>();
        var originalWidth = window.Width;
        void Configure(string style, string density)
        {
            var options = Jsonc.Parse(original, out _)!.AsObject();
            options["density"] = density;
            options["style"] = style;
            options["palette"] = "rose";
            // RenderTargetBitmap captures WPF drawings, not external composition layers.
            options["dashboard"] = Jsonc.Parse("""{"previewMode":"styled"}""", out _);
            options["instances"] = Jsonc.Parse("""
                {"profiles":{"default/main":{"displayName":"Workbench","icon":"W","color":"#76B5FA","environment":"DEV","pinned":true},
                  "default/dev":{"displayName":"Development","color":"#C4A7E7"}},"refreshMs":60000}
                """, out _);
            File.WriteAllText(AppPaths.SettingsFile, options.ToJsonString());
            window.ReloadConfiguration(all: false, settings: true);
            window.ApplyAppearance();
        }

        try
        {
            Check(window.WorkspaceButton.IsVisible && !window.CornerBadge.IsVisible && !window.WorkspaceTile.IsVisible,
                "plain Main has a single logo without a second monogram");
            foreach (var mode in new[] { "auto", "minimal", "separate", "hidden", "icon", "integrated" })
            {
                var settings = Jsonc.Parse(original, out _)!.AsObject();
                settings["instances"] = Jsonc.Parse("""{"profiles":{"default/main":{"icon":"2","color":"#9CDBB5"}}}""", out _);
                settings["instances"]!["identityStyle"] = mode;
                File.WriteAllText(AppPaths.SettingsFile, settings.ToJsonString());
                window.ReloadConfiguration(all: false, settings: true);
                window.UpdateLayout();
                var compact = mode is "auto" or "icon" or "integrated";
                Check(window.CornerBadge.IsVisible == compact && window.WorkspaceTile.IsVisible == (mode == "separate") &&
                    window.AccentLine.IsVisible == (mode == "minimal") && window.CaptionIcon.IsVisible &&
                    (!compact || window.WorkspaceButton.ActualWidth <= 51), $"{mode} caption identity: {window.WorkspaceButton.ActualWidth:F1} DIP, single logo target");
                if (mode is "integrated" or "minimal" or "separate") SaveVisual(window.TitleBarSurface, $"caption-{mode}.png", (Brush)window.FindResource("Surface.Base"));
            }
            Configure("modern", "comfortable");
            using (var menu = new Hosting.WorkspaceTrayMenu((await fixture.InspectAsync()).Single(), window.CurrentSettings.Instances))
            {
                Check(menu.Items.Count(i => i.Operation is null) == 4 && menu.Items.First().Workspace.Name == "archive",
                    "the native tray menu lists every workspace with background reconnect first");
                Check(menu.Items.Any(i => i.Workspace.Name == "main" && i.Label.StartsWith("Show Workbench", StringComparison.Ordinal)),
                    "the native tray uses the display name but targets the original address");
                Check(menu.Items.Single(i => i.Operation == InstanceOperation.Terminate).Workspace.Name == "archive" &&
                    menu.Items.Count(i => i.Operation == InstanceOperation.Disconnect) == 3,
                    "tray offers disconnect for attached windows and confirmed end only for background workspaces");
            }
            window.Commands.TryExecute("palette.commands");
            var density = window.Palette!;
            ProfileInput(density).Text = ">density adaptive";
            Check(ProfileRows(density).FirstOrDefault()?.Title == "Density: Adaptive", "adaptive density is directly discoverable in the command palette");
            ProfileKey(density, Key.Return);
            Check(await TransferUntilAsync(() => window.CurrentSettings.AdaptiveDensity), "Enter selects adaptive density and applies it live");
            Check(window.HintFor("instances.manage") is not null && window.HintFor("instances.dashboard") is not null && window.HintFor("instance.switch") is not null,
                "workspace commands resolve through the keyboard layer");
            const ModifierKeys hubKeys = ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt;
            Check(window.BoundHubCommand(Key.Space, hubKeys) == "instance.switch" && window.BoundHubCommand(Key.D, hubKeys) == "instances.dashboard" &&
                window.BoundHubCommand(Key.I, hubKeys) == "instances.manage" && window.BoundHubCommand(Key.L, hubKeys) == "shelf.manage" &&
                window.BoundHubCommand(Key.S, hubKeys) is null, "only workspace navigation commands cross into the switcher and Hub");
            var launch = new LaunchPicker(window.CurrentSettings.Instances) { Owner = window };
            launch.Show();
            Check(await TransferUntilAsync(() => launch.OpenButton.IsEnabled) && launch.Search.IsKeyboardFocusWithin,
                "startup picker reads the private host and focuses search");
            launch.Search.Text = "Workbench";
            await Settle();
            Capture(launch, "launch-picker");
            Click(launch.OpenButton);
            Check(launch.Selection is ["--attach", "main", "--expect", { Length: > 0 }], "startup choice is bound to the displayed live generation");
            launch.Close();
            first.UserLabel = "OverShell";
            window.Width = 1180;
            foreach (var label in new[] { "Terminal renderer", "Build and test", "Shell" })
                created.Add(window.AddTab(first.Profile with { CommandLine = "cmd.exe /d /q", Name = "Shell" }, false, userLabel: label));
            Check(await TransferUntilAsync(() => created.All(t => t.IsRunning) && window.WorkspaceName.Text == "Workbench"), "workspace preferences apply to the live caption");
            var originalPid = first.Session.ProcessId;
            SaveVisual(window.TitleBarSurface, "caption-wide.png", (Brush)window.FindResource("Surface.Base"));
            window.Width = 580;
            Check(await TransferUntilAsync(() => window.Strip.IsCrowded && !window.WorkspaceName.IsVisible && window.WorkspaceButton.IsVisible), "adaptive caption keeps the switcher and frees label space");
            SaveVisual(window.TitleBarSurface, "caption-narrow.png", (Brush)window.FindResource("Surface.Base"));
            window.Width = 1180;
            Check(await TransferUntilAsync(() => !window.Strip.IsCrowded && window.WorkspaceName.IsVisible), "wide caption restores the full workspace and tab detail");
            window.Commands.TryExecute("palette.commands");
            var palette = window.Palette!;
            foreach (var (query, expected) in new (string, string)[] { ("new window", "instance.window"), ("create workspace", "instance.new"),
                ("switch workspace", "instance.switch"), ("move tabs", "instance.moveTabs"), ("main window", "instance.main"),
                ("dashboard: all instances", "instances.dashboard"), ("manage hosts and windows", "instances.manage"), ("instance manager", "instances.manage"),
                ("end background workspace", "instances.background"), ("manage hosts", "instances.hosts") })
            {
                ProfileInput(palette).Text = ">" + query;
                Check(ProfileRows(palette).FirstOrDefault()?.Title == window.Commands.Find(expected)?.Title, $"palette search '{query}' leads to {expected}");
            }
            ProfileInput(palette).Text = ">workspace";
            await Settle();
            Capture(palette, "commands");
            Check(ProfileRows(palette).Count > 0 && palette.List.SelectedIndex >= 0, "the workspace commands are searchable from the keyboard");
            ProfileKey(palette, Key.Escape);
            await Settle();

            window.OpenWorkspaceMenu();
            await Settle();
            var appMenu = window.WorkspaceButton.ContextMenu!;
            SaveVisual(appMenu, "workspace-menu.png");
            Check(appMenu.IsOpen && appMenu.Items.OfType<MenuItem>().Any(i => Equals(i.Tag, "instance.terminate")) &&
                appMenu.Items.OfType<MenuItem>().Any(i => Equals(i.Tag, "instances.dashboard")), "one menu exposes both application and current workspace actions");
            appMenu.IsOpen = false;
            await Settle();

            var switcher = new LaunchPicker(window.CurrentSettings.Instances, fixture) { Owner = window };
            switcher.Anchor(window, window.WorkspaceButton);
            switcher.Show();
            await TransferUntilAsync(() => switcher.OpenButton.IsEnabled);
            await Settle();
            Capture(switcher, "switcher");
            Check(switcher.Choices.Items.Cast<LaunchPicker.Choice>().Any(c => c is { Workspace.Name: "archive", Hint: "Reconnect" }) &&
                switcher.HubButton.IsVisible && switcher.MenuButton.IsVisible && !switcher.ShowInTaskbar && switcher.WindowStyle == WindowStyle.None,
                "the quick switcher exposes background work, Hub and the menu in a transient flyout");
            Press(switcher.Search, Key.Escape);
            Check(!switcher.IsVisible && switcher.Picked is null, "Escape from the switcher leaves the workspace untouched");
            var single = new LaunchPicker(window.CurrentSettings.Instances, fixture) { Owner = window };
            single.Show();
            await TransferUntilAsync(() => single.OpenButton.IsEnabled);
            await Settle();
            var switches = FindAll<Button>(single.Choices).Where(b => b is { Name: "SwitchRow", IsVisible: true }).ToArray();
            var attached = switches.First(b => b.DataContext is LaunchPicker.Choice { Workspace.Name: "dev" });
            Click(attached);
            Check(single.Selection is ["--attach", "dev", "--expect", "dev-generation"] && fixture.Managed is null,
                "a quick row switches the clicked workspace without running the adjacent End action");
            var legacyMove = new LaunchPicker(window.CurrentSettings.Instances, fixture, moving: 2) { Owner = window };
            legacyMove.Show();
            await Settle();
            Check(legacyMove.Choices.Items.Count == 3 && legacyMove.Choices.Items.Cast<LaunchPicker.Choice>().All(c => c.Action == LaunchPicker.Operation.Connect) &&
                !FindAll<Button>(legacyMove.Choices).Any(b => b.IsVisible && b.Name is "EndRow" or "SwitchRow"),
                "a move picker offers compatible destinations without switch or end buttons");
            legacyMove.Close();
            window.Commands.TryExecute("instance.moveTabs");
            var select = window.OwnedWindows.OfType<MoveTabsWindow>().Single();
            await Settle();
            Check(select.Rows.IsKeyboardFocusWithin && select.Count.Text == "1 of 4 selected", "move picker starts on the captured tab");
            Press(select, Key.Space);
            Check(!select.Next.IsEnabled, "removing the final selection disables Continue");
            select.Search.Focus();
            select.Search.Text = "Build and test";
            Click(select.SelectShown);
            select.Search.Clear();
            await Settle();
            Check(select.Rows.Items.Count == 4 && select.Count.Text == "1 of 4 selected", "select shown affects only the matching ID and survives clearing the search");
            Capture(select, "move-tabs");
            Press(select, Key.Escape);
            Check(select.Selection is null && window.Tabs.Count == 4, "cancelling the selection sends no move");

            var fleet = new WorkspaceHub(window, fixture) { Owner = window };
            fleet.Open(HubSection.All);
            await Settle();
            Check(fleet.Rows.Items.Count == 8 && fleet.Search.IsKeyboardFocusWithin, "dashboard opens focused with all terminal rows");
            var dark = Capture(fleet, "dashboard-dark");
            Check(fleet.Logo.Source is not null && fleet.Navigation.TranslatePoint(new Point(), fleet.Rail).Y < 80 && fleet.Totals.Text.EndsWith("1 host", StringComparison.Ordinal),
                "the sidebar gives its space to navigation, with a compact logo and a single host");
            foreach (var scale in new[] { 1.25, 1.5, 1.75, 2d })
            {
                var bitmap = Capture(fleet, $"dashboard-{(int)(scale * 100)}", scale);
                Check(Math.Abs(bitmap.PixelWidth - dark.PixelWidth * scale) <= 2, $"dashboard renders at {scale:P0} output scale");
            }
            fleet.Open(HubSection.Background);
            await Settle();
            Check(fleet.Rows.Items.Count == 1 && fleet.WorkspaceKey.Text == "archive" && !fleet.DisconnectWorkspace.IsVisible &&
                fleet.ReconnectWorkspace.IsVisible && fleet.EndWorkspace.IsVisible, "background filter pairs Reconnect with the explicit end action");
            Capture(fleet, "dashboard-background");
            fleet.ChooseView("Cards");
            await Settle();
            Check(!fleet.PreviewButton.IsVisible && FindAll<TerminalPreviewControl>(fleet).All(p => !p.HasDemand) && fixture.Presented is null,
                "background cards show directory metadata without requesting a terminal surface or reconnecting");
            fleet.ChooseView("List");
            fleet.Width = 920;
            await Settle();
            Check(fleet.Navigation.IsVisible && fleet.Inspector.IsVisible && fleet.Rail.ActualWidth < 80 && fleet.Rows.ActualWidth > 370,
                "the icon rail keeps navigation, terminal results and inspector available together on a medium display");
            Capture(fleet, "hub-medium");
            fleet.Width = 452;
            await Settle();
            Check(fleet.OpenAction.Content as string == "Reconnect" && fleet.EndHidden.IsVisible && fleet.EndHidden.Focus(),
                "tiled background results keep End accessible without opening a window or the inspector");
            Capture(fleet, "hub-background-tiled");
            fleet.Width = 1180;
            await Settle();
            void EndFromFleet(bool accept)
            {
                var reviewed = false;
                window.Dispatcher.BeginInvoke(() =>
                {
                    if (fleet.OwnedWindows.OfType<SessionPrompt>().FirstOrDefault() is not { } dialog) return;
                    reviewed = dialog.Details.Text.Contains("default/archive", StringComparison.Ordinal) && dialog.Summary.Text.Contains("1 terminal", StringComparison.Ordinal)
                        && dialog.Cancel.IsDefault && !dialog.Alternative.IsVisible;
                    if (!accept) Capture(dialog, "hub-end-background");
                    if (accept && reviewed) Click(dialog.Proceed); else dialog.Close();
                }, DispatcherPriority.ApplicationIdle);
                Click(fleet.EndWorkspace);
                Check(reviewed, "end confirmation identifies the exact workspace and scope and defaults to cancel");
            }
            EndFromFleet(false);
            Check(fixture.Managed is null, "cancel sends no management operation");
            EndFromFleet(true);
            Check(fixture.Managed is { Operation: InstanceOperation.Terminate, Generation: "archive-generation", Expected.TabIds: ["archive-1"] },
                "confirm ends only the reviewed workspace in the fixture directory");
            fixture.RecycleArchive = true;
            fleet.Refresh();
            fleet.Refresh();
            await Settle();
            Check(fleet.Rows.Items.Count == 1 && fleet.Rows.SelectedIndex == -1 && !fleet.OpenAction.IsEnabled && !fleet.EndWorkspace.IsEnabled,
                "a same-named replacement with the same tab ID never inherits the old selection or actions");
            fixture.RecycleArchive = false;
            Click(fleet.Back);
            fleet.Search.Focus();
            Press(fleet.Search, Key.Down);
            var selected = (TerminalRow)fleet.Rows.SelectedItem;
            Check(selected.Tab.Address.Id == "dev-1", "Down advances from search to the second waiting terminal");
            fixture.Reorder = true;
            Press(fleet.Search, Key.F5);
            await Settle();
            Check(((TerminalRow)fleet.Rows.SelectedItem).Tab.Address == selected.Tab.Address && fleet.Rows.SelectedIndex == 0, "refresh preserves the intended ID when attention order changes");
            window.ApplyAppearance("porcelain");
            await Settle();
            var light = Capture(fleet, "dashboard-light");
            var difference = CompareBitmaps(dark, light);
            Check(difference.Differing > difference.Total / 2, "the open dashboard repaints on a live light palette switch");
            fleet.WaitingFilter.IsChecked = true;
            Click(fleet.WaitingFilter);
            Check(fleet.Rows.Items.Count == 2, "waiting filter excludes ordinary shells and errors");
            fleet.Search.Text = "main:1";
            Check(fleet.Rows.Items.Count == 1 && ((TerminalRow)fleet.Rows.SelectedItem).Tab.Address.Id == "main-1", "qualified search and the state filter intersect");
            fleet.Search.Text = "absent:1234";
            Check(fleet.Rows.Items.Count == 0 && !fleet.OpenAction.IsEnabled && !fleet.FloatAction.IsEnabled, "empty search disables stale actions");
            fleet.Search.Clear();
            fleet.Width = 452;
            await Settle();
            Capture(fleet, "dashboard-tiled");
            Check(fleet.OpenAction.IsVisible && fleet.Rows.ActualHeight > 120 && fleet.OpenAction.Focus(), "narrow dashboard keeps keyboard-accessible actions");
            fleet.Search.Focus();
            Press(fleet.Search, Key.Return);
            Check(fixture.Presented?.Id == "dev-1" && !fleet.IsVisible, "Enter resolves the live ID from the filtered list");

            var link = new WorkspaceHub(window, fixture) { Owner = window };
            link.Open(HubSection.All);
            link.Search.Text = "Workbench";
            Check(link.Rows.Items.Count == 4 && link.Rows.Items.Cast<TerminalRow>().All(t => t.Tab.Address.Instance == "main"),
                "friendly workspace search keeps the full live addresses");
            link.Search.Text = "archive:1";
            Click(link.ManageWorkspace);
            await Settle();
            Check(link.IsVisible && link.Section == HubSection.Workspace && link.Overview.Address.Text.StartsWith("default/archive", StringComparison.Ordinal),
                "Manage drills into the exact selected workspace without opening another manager");
            Press(link, Key.Escape);
            Check(link.Section == HubSection.All && link.Search.Text == "archive:1" && ((TerminalRow)link.Rows.SelectedItem).Tab.Address.Id == "archive-1",
                "Back restores the search and selected live ID in the same Hub");
            link.Open(HubSection.Inbox);
            await Settle();
            Check(link.Rows.Items.Count == 4 && link.Rows.Items.Cast<TerminalRow>().All(t => t.Tab.Waiting || t.Tab.Attention),
                "Inbox shows only requests, errors and unseen results");
            link.Open(HubSection.Hosts);
            await Settle();
            Check(link.HostRows.Items.Count == 1 && link.Overview.Technical.IsVisible && !link.Overview.WorkspaceActions.IsVisible &&
                link.Overview.Details.Text.Contains("14016", StringComparison.Ordinal), "Hosts exposes copyable health for the selected host without workspace actions");
            Capture(link, "hub-hosts");
            link.Search.Text = "absent";
            Check(!link.Overview.IsVisible && !link.OpenAction.IsEnabled, "filtering away the host removes its administrative actions");
            link.Close();

            first.SendText(PreviewFixtureCommand(1));
            Click(window.WorkspaceButton);
            var flyout = window.OwnedWindows.OfType<LaunchPicker>().Single();
            Check(await TransferUntilAsync(() => flyout.HubButton.IsVisible && flyout.Search.IsKeyboardFocused), "the caption opens directly into the keyboard-ready flyout");
            Click(flyout.HubButton);
            Check(await TransferUntilAsync(() => !flyout.IsVisible && window.OwnedWindows.OfType<WorkspaceHub>().Any(w => w.Search.IsKeyboardFocused)),
                "Workspace Hub in the switcher hands keyboard focus to All terminals");
            var hub = window.OwnedWindows.OfType<WorkspaceHub>().Single();
            Check(await TransferUntilAsync(() => hub.Rows.Items.Count == window.Tabs.Count && hub.PreviewButton.IsVisible) && !hub.Preview.HasDemand,
                "a real local inventory has no preview demand until requested");
            Click(hub.PreviewButton);
            Check(await TransferUntilAsync(() => hub.Preview.HasDemand) && first.AcceptsInput && window.Tabs.Contains(hub.Preview.Tab!),
                "a local preview reads the selected surface while its shell retains input");
            Click(hub.InfoButton);
            Check(!hub.Preview.HasDemand && !hub.Inspector.IsVisible, "collapsing the inspector releases the preview");
            hub.ChooseView("Cards");
            Check(await TransferUntilAsync(() => FindAll<TerminalPreviewControl>(hub.Rows).Any(p => p.HasDemand && p.HasDrawing && p.Tab == first)),
                "Cards produces a styled drawing of the visible local terminal");
            Capture(hub, "hub-local-cards");
            hub.ChooseView("Compact");
            await Settle();
            Check(FindAll<TerminalPreviewControl>(hub).All(p => !p.HasDemand), "Compact releases all card demand");
            foreach (var (command, section) in new (string, HubSection)[] { ("instances.inbox", HubSection.Inbox), ("instances.background", HubSection.Background),
                ("instances.manage", HubSection.Workspace), ("instances.hosts", HubSection.Hosts), ("shelf.manage", HubSection.Saved), ("instances.search", HubSection.All) })
            {
                window.Commands.TryExecute(command);
                await Settle();
                Check(hub.Section == section && window.OwnedWindows.OfType<WorkspaceHub>().Single() == hub && hub.IsVisible,
                    $"{command} reuses the original Hub and navigates to {section}");
            }
            hub.Close();
            await Settle();

            Configure("modern", "comfortable");
            window.Commands.TryExecute("instance.closePolicy");
            var policy = window.OwnedWindows.OfType<PaletteWindow>().Single();
            ProfileInput(policy).Text = "ask every time";
            Check(policy.InvokeSelected() && await TransferUntilAsync(() => window.CurrentSettings.Instances.Badge(null, "main").OnWindowClose == "ask"),
                "the close-behavior picker overrides the global setting for this workspace");
            var hostWindow = new WorkspaceHub(window, fixture) { Owner = window };
            hostWindow.Open(HubSection.Workspace, "main-generation");
            var manager = hostWindow.Overview;
            await Settle();
            Check(hostWindow.Rows.Items.Count == 4 && manager.TerminalCount.Text == "4" && manager.HistoryBar.Value is > 0 and < 1, "the Hub shows the pinned workspace, scoped terminals and host budget");
            Capture(hostWindow, "manager-overview");
            hostWindow.Search.Text = "main:3";
            Check(hostWindow.Rows.SelectedItem is TerminalRow { Tab.Address.Id: "main-3" } && hostWindow.OpenAction.IsEnabled,
                "a new workspace search selects its first match even if the previous row fell out of the results");
            hostWindow.Search.Clear();
            manager.TerminalTab.IsChecked = true;
            await Settle();
            Capture(hostWindow, "manager-terminals");
            manager.AppearanceTab.IsChecked = true;
            manager.DisplayInput.Text = "Design systems";
            manager.ScopeInput.Text = "QA";
            manager.ColorInput.Text = "#F6C177";
            hostWindow.Refresh();
            await Settle();
            Check(manager.PreviewName.Text.Contains("Design systems", StringComparison.Ordinal) && manager.Heading.Text == "Workbench", "appearance preview is independent of saved preferences");
            Capture(hostWindow, "manager-appearance");
            Click(manager.SaveAppearance);
            Check(await TransferUntilAsync(() => window.WorkspaceName.Text == "Design systems" && window.WorkspaceScope.Text == "QA" && manager.Heading.Text == "Design systems"),
                "the saved display identity reaches both the open manager and caption live");
            Check(manager.Address.Text.StartsWith("default/main", StringComparison.Ordinal), "the saved display name never changes the workspace address");
            Check(window.CurrentSettings.Instances.Badge(null, "main").OnWindowClose == "ask", "appearance edits preserve the close policy on the same profile");
            manager.AdvancedTab.IsChecked = true;
            await Settle();
            Check(!manager.RenameButton.IsEnabled && manager.EndButton.Focusable, "main cannot be renamed and advanced controls are keyboard accessible");
            Capture(hostWindow, "manager-advanced");
            window.Commands.TryExecute("instance.resetClose");
            Check(await TransferUntilAsync(() => window.CurrentSettings.Instances.Badge(null, "main") is { OnWindowClose: null, DisplayName: "Design systems" }),
                "reset close behavior keeps the rest of the profile intact");
            Configure("classic", "compact");
            window.ApplyAppearance("porcelain");
            hostWindow.Width = 462;
            await Settle();
            Check(hostWindow.Browse.IsVisible && hostWindow.Search.Focus() && !hostWindow.Inspector.IsVisible, "tiled Hub initially shows a searchable list");
            hostWindow.Open(HubSection.Workspace, "archive-generation");
            await Settle();
            Check(hostWindow.Back.IsVisible && manager.ConnectButton.Content as string == "Reconnect" && manager.EndButton.IsVisible && !manager.DisconnectButton.IsEnabled, "the background workspace shows Reconnect and End together");
            Capture(hostWindow, "manager-tiled-light");
            Press(manager.ConnectButton, Key.Escape);
            Check(hostWindow.Search.IsVisible && hostWindow.IsVisible, "Escape returns to the workspace list before closing the narrow Hub");
            hostWindow.Close();
            MainWindow.AutoConfirmClose = false;
            // Simulate another editor holding a non-replaceable settings file.
            using (File.Open(AppPaths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                window.Commands.TryExecute("instance.closePolicy");
                var locked = window.OwnedWindows.OfType<PaletteWindow>().Single();
                ProfileInput(locked).Text = "hide and keep running";
                locked.InvokeSelected();
                Check(await TransferUntilAsync(() => window.TxtMessage.Text.Contains("Could not save close behavior", StringComparison.Ordinal)) &&
                    window.CurrentSettings.Instances.Badge(null, "main").OnWindowClose is null, "a failed policy save leaves the workspace open and its policy unchanged");
            }
            MainWindow.AutoConfirmClose = true;
            if (!window.CurrentSettings.Session.ConfirmTerminate) throw new InvalidOperationException("Expected a confirmation in the fixture");
            _ = window.Dispatcher.BeginInvoke(() => window.Commands.TryExecute("instance.terminate"));
            if (!await TransferUntilAsync(() => window.OwnedWindows.OfType<SessionPrompt>().Any())) throw new InvalidOperationException("No current-workspace confirmation");
            var prompt = window.OwnedWindows.OfType<SessionPrompt>().Single();
            await Settle();
            Check(prompt.Cancel.IsDefault && prompt.Cancel.IsKeyboardFocused && !prompt.Proceed.IsDefault && prompt.Alternative.IsVisible &&
                prompt.Details.Text.Contains("default/main", StringComparison.Ordinal) && prompt.Details.Text.Contains(originalPid.ToString()!, StringComparison.Ordinal),
                "ending this window reviews the live processes, offers Hide instead, and defaults to Cancel");
            Capture(prompt, "terminate-light");
            prompt.Close();
            window.ApplyAppearance("rose");
            var recovery = new RecoveryNotice("main", "OverShell --attach main", false);
            recovery.Update("Your last screen is read-only. Retry to reach the original live session.", false, false);
            window.Bars.Children.Insert(0, recovery);
            await Settle();
            SaveVisual(recovery, "recovery.png");
            Check(recovery.Retry.Focusable && recovery.Review.IsVisible, "the recovery notice separates live retry from disk review");
            window.Bars.Children.Remove(recovery);
            Check(first.Session.ProcessId == originalPid && first.IsRunning, "the original shell survives the full chrome exercise");
        }
        finally
        {
            MainWindow.AutoConfirmClose = true;
            foreach (var dialog in window.OwnedWindows.OfType<Window>().ToArray()) dialog.Close();
            foreach (var tab in created.Where(window.Tabs.Contains)) window.CloseTab(tab);
            window.Width = originalWidth;
            File.WriteAllText(AppPaths.SettingsFile, original);
            window.ReloadConfiguration(all: false, settings: true);
        }
        Log($"=== selftest (workspacechrome) result: {(pass ? "ALL PASS" : "FAILED")} ===");
    }
}
