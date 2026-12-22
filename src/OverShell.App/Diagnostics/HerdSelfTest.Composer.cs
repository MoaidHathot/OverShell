using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Chrome;
using OverShell.Core;
using OverShell.Core.Agents;
using OverShell.Core.Input;
using OverShell.Core.Integrations;
using OverShell.Core.Settings;

namespace OverShell.App.Diagnostics;

internal static partial class HerdSelfTest
{
    private static async Task RunComposerAsync(MainWindow window, TerminalTab first)
    {
        if (OnInputDesktop || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_SELFTEST_INSTANCE")) ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OVERSHELL_STATE_DIR"))) throw new InvalidOperationException("Use a disposable private desktop");
        Log("=== selftest (composer) start ===");
        void Check(bool ok, string text)
        {
            Log($"  {(ok ? "PASS" : "FAIL")}  {text}");
            if (!ok) throw new InvalidOperationException(text);
        }
        static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        static void Press(UIElement element, Key key) => element.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(element), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        static Task Settle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        async Task Capture(FrameworkElement element, string name)
        {
            await Settle();
            element.UpdateLayout();
            SaveVisual(element, "composer-" + name + ".png", (Brush)window.FindResource("Surface.Base"));
        }
        var bar = window.PromptBarView;
        var queue = window.MessageQueue;
        var original = File.ReadAllText(AppPaths.SettingsFile);
        var sequence = 0;
        void Report(TerminalTab tab, AgentState state, string session) => tab.ApplyReport(new IntegrationReport(tab.Id, "fixture", ++sequence,
            state, "fixture", state == AgentState.Blocked ? "Review deployment options" : null, null, session, null, false,
            RequestId: state == AgentState.Blocked ? "review" : null, RequestKind: state == AgentState.Blocked ? "permission" : null));
        string FileAt(string name) => Path.Combine(AppPaths.StateRoot, name + ".txt");
        string Mark(string name) => $"Set-Content -LiteralPath '{FileAt(name).Replace("'", "''")}' -Value 'ok'";
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(AppPaths.StateRoot, "Brewday")).FullName;
            Directory.CreateDirectory(Path.Combine(dir, ".git"));
            var profile = first.Profile with { StartingDirectory = dir };
            var api = window.AddTab(profile, false, userLabel: "Checkout API");
            var ui = window.AddTab(profile, false, userLabel: "Mobile layout");
            var docs = window.AddTab(profile, false, userLabel: "Release notes");
            first.UserLabel = "Project shell";
            await WaitForPromptAsync(api);
            await WaitForPromptAsync(ui);
            await WaitForPromptAsync(docs);
            Report(api, AgentState.Working, "a");
            Report(ui, AgentState.Working, "b");
            Report(docs, AgentState.Blocked, "c");
            window.ShowViewById("herd");
            window.Width = 1100;
            window.ActiveTab = first;
            window.Commands.TryExecute("prompt.toggle");
            Check(await TransferUntilAsync(() => bar.Input.IsKeyboardFocused && bar.SelectedTarget == PromptTarget.Active), "the default target is the active terminal");
            await Capture(bar, "active");
            window.Commands.TryExecute("prompt.broadcast");
            Check(await TransferUntilAsync(() => bar.Input.IsKeyboardFocused) && bar.SelectedTarget == PromptTarget.Agents && bar.SelectedDelivery == DeliveryMode.WhenReady,
                "broadcast opens the focused composer in When ready mode");
            bar.Text = "Review the checkout changes and summarize any missing tests.";
            Check(bar.Route.Text.Contains("3 recipients") && bar.Route.Text.Contains("3 will wait"), "preview agrees with three busy or blocked recipients");
            await Capture(bar, "broadcast");
            Press(bar.Input, Key.F2);
            await Settle();
            var menu = bar.Target.ContextMenu!;
            Check(menu.IsOpen && menu.Items.Count == 5 && menu.Style == window.FindResource("WorkspaceMenu"), "F2 opens the same styled menu as Workspace Hub, with all five audiences");
            await Capture(menu, "targets");
            menu.IsOpen = false;
            await Settle();
            Press(bar.Input, Key.F3);
            await Settle();
            var modes = bar.Delivery.ContextMenu!;
            Check(modes.IsOpen && modes.Items.Count == 4 && modes.Items.OfType<MenuItem>().All(m => m.Style == window.FindResource("WorkspaceMenuItem")), "F3 lists the four delivery modes and their explanations");
            await Capture(modes, "modes");
            modes.IsOpen = false;
            await Settle();
            Press(bar.Input, Key.F6);
            await Settle();
            var preview = bar.Recipients.ContextMenu!;
            Check(preview.Items.Count == 3 && preview.Items.OfType<MenuItem>().Any(i => i.InputGestureText.Contains("Blocked")), "the recipient menu exposes each state and route");
            await Capture(preview, "recipients");
            preview.IsOpen = false;
            await Settle();
            await bar.SendAsync();
            Check(queue.PendingCount == 3 && api.DeliveryHint == "1 pending" && bar.Pending.Text == "3" && bar.Text == "", "busy recipients wait independently and update the sidebar and outbox count");
            var message = queue.Items.Single(m => m.Recipient.TabId == api.Id);
            var other = queue.Items.Single(m => m.Recipient.TabId == ui.Id);
            var blocked = queue.Items.Single(m => m.Recipient.TabId == docs.Id);
            await Capture(window.Sidebar, "herd");
            Press(bar.Input, Key.F4);
            var outbox = window.OwnedWindows.OfType<MessageOutbox>().Single();
            Check(await TransferUntilAsync(() => outbox.Rows.Items.Count == 3), "F4 opens an outbox with one delivery per agent");
            void Select(PromptDelivery item) => outbox.Rows.SelectedItem = outbox.Rows.Items.Cast<MessageOutbox.Row>().Single(r => r.Item == item);
            Select(message);
            await Capture((FrameworkElement)outbox.Content, "outbox");
            Click(outbox.Edit);
            outbox.Editor.Text = "Check that coupons and free shipping work together. Include the failing case.";
            await Capture((FrameworkElement)outbox.Content, "edit");
            Report(api, AgentState.Done, "a");
            queue.Pump(DateTimeOffset.Now);
            Check(message.State == DeliveryState.Editing && api.DeliveryHint != "", "an agent finishing mid-edit cannot receive the old text");
            outbox.Editor.Text = Mark("edited");
            Click(outbox.Save);
            Check(await TransferUntilAsync(() => File.Exists(FileAt("edited"))) && message.State == DeliveryState.Sent && api.DeliveryHint == "", "editing delivers just the replacement to the original live shell");
            Select(other);
            Click(outbox.CancelMessage);
            Check(other.State == DeliveryState.Cancelled, "cancel removes exactly the selected pending delivery");
            Report(docs, AgentState.Idle, "different");
            Check(await TransferUntilAsync(() => blocked.State == DeliveryState.Cancelled && queue.PendingCount == 0), "switching the conversation cancels the old request without typing");
            outbox.Close();
            Check(await TransferUntilAsync(() => bar.Input.IsKeyboardFocused), "closing the outbox returns to the composer");
            bar.SelectedTarget = PromptTarget.Active;
            bar.SelectedDelivery = DeliveryMode.Draft;
            bar.Text = Mark("draft");
            await bar.SendAsync();
            await Settle();
            Check(queue.Items.Last().State == DeliveryState.Drafted && !File.Exists(FileAt("draft")), "Draft leaves the command unsubmitted");
            first.SendText("\r");
            Check(await TransferUntilAsync(() => File.Exists(FileAt("draft"))), "the user's Enter submits the terminal draft");
            bar.SelectedDelivery = DeliveryMode.SendNow;
            bar.Text = "@Mobile " + Mark("now");
            await bar.SendAsync();
            Check(await TransferUntilAsync(() => File.Exists(FileAt("now"))), "Send now overrides Working on a terminal without a native queue");
            Report(ui, AgentState.Blocked, "b");
            bar.Text = "@Mobile " + Mark("unsafe");
            await bar.SendAsync();
            Check(bar.Text.Contains("unsafe") && queue.Items.Last().State == DeliveryState.Failed && !File.Exists(FileAt("unsafe")), "a permission cannot consume Send now and the failed draft stays editable");
            Report(ui, AgentState.Working, "b");
            bar.SelectedDelivery = DeliveryMode.QueueNext;
            bar.Text = "@Mobile Review the responsive layout at phone width.";
            Check(bar.Route.Text.Contains("Wait locally"), "Queue next advertises its fallback before submission");
            window.ApplyAppearance("porcelain");
            window.Width = 530;
            await Capture(bar, "tiled-light");
            Check(bar.Input.ActualWidth > 130 && bar.CloseBar.IsVisible && bar.Outbox.IsVisible && bar.Target.IsVisible, "tiled layout preserves the editor and controls");
            Click(bar.Delivery);
            await Settle();
            await Capture(bar.Delivery.ContextMenu!, "modes-light");
            bar.Delivery.ContextMenu!.IsOpen = false;
            await Settle();
            window.ApplyAppearance("rose");
            window.Width = 1100;
            bar.Text = "@Mobile " + Mark("later");
            await bar.SendAsync();
            Check(queue.PendingCount == 1 && !File.Exists(FileAt("later")), "terminal fallback holds a busy target");
            Report(ui, AgentState.Idle, "b");
            Check(await TransferUntilAsync(() => File.Exists(FileAt("later"))) && queue.PendingCount == 0, "an unchanged conversation receives its pending input when idle");

            var endpoint = window.Endpoint!;
            using var http = new HttpClient();
            http.DefaultRequestHeaders.Authorization = new("Bearer", endpoint.Token);
            var commands = $"{endpoint.BaseUrl}/v1/tabs/{api.Id}/commands";
            await http.GetStringAsync(commands + "?after=0&holdMs=0");
            api.ApplyReport(new IntegrationReport(api.Id, "opencode-ui", ++sequence, AgentState.Working, "opencode", null, null, "native", null, false) { PromptBridge = "v1:local" });
            bar.Text = "@Checkout Confirm keyboard navigation before shipping.";
            await bar.SendAsync();
            var native = queue.Items.Last();
            var command = JsonNode.Parse(await http.GetStringAsync(commands + "?after=0&holdMs=1000"))!["commands"]!.AsArray().Single()!;
            Check(command["kind"]?.ToString() == "prompt.queue" && command["prompt"]?["sessionId"]?.ToString() == "native" && native.State == DeliveryState.Submitting,
                "a live polling integration receives the bound message, not a simulated Enter");
            async Task Receipt(string status)
            {
                using var result = await http.PostAsJsonAsync(endpoint.BaseUrl + "/v1/report", new { tab = api.Id, source = "opencode-ui", metadataOnly = true,
                    promptBridge = "v1:local", promptReceipt = new { id = native.Id, sessionId = "native", status } });
                result.EnsureSuccessStatusCode();
            }
            await Receipt("queued");
            Check(await TransferUntilAsync(() => native.State == DeliveryState.Queued), "the bridge receipt marks the native inbox entry queued");
            await Receipt("delivered");
            Check(await TransferUntilAsync(() => native.State == DeliveryState.Delivered) && api.State == AgentState.Working && api.SessionId == "native", "a delivery receipt does not change the agent state or session");
            Check(window.ApplySetting(SettingsCatalog.Find("prompts.delivery")!, "\"draft\"") && await TransferUntilAsync(() => bar.SelectedDelivery == DeliveryMode.Draft), "the delivery default reloads live");
        }
        finally
        {
            foreach (var w in window.OwnedWindows.OfType<MessageOutbox>().ToArray()) w.Close();
            foreach (var tab in window.Tabs.Where(t => t != first).ToArray()) window.CloseTab(tab);
            File.WriteAllText(AppPaths.SettingsFile, original);
        }
        Log($"=== selftest (composer) result: {(_failed == 0 ? "ALL PASS" : "FAILED")} ===");
    }
}
