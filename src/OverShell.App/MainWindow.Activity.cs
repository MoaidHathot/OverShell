using OverShell.App.Chrome;
using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly ClientActivity _inputActivity = new();
    internal ClientActivityWindow? ActivityWindow { get; private set; }

    private void RecordEvent(TerminalTab tab, string kind, int? code = null, long? duration = null)
    {
        if (_endpoint?.Control is not { } control || _replayingReport || _superseded || _staged.Contains(tab) ||
            !_blocks.TryGetValue(tab.Id, out var block) || !Controllable(block)) return;
        control.Events.Publish(tab.Id, kind, tab.State.ToString(), code, duration);
    }

    private void RecordInput(TerminalTab tab, InputRequest request) => RecordClientAction(tab,
        request.WaitSeconds != null ? "Run" : request.Enter ? "Send" : "Type", request.Client, request.Controller, request.Text);

    private void RecordClientAction(ITab source, string action, string? client, Guid controller, string text)
    {
        if (source is not TerminalTab tab) return;
        RecordEvent(tab, "client." + action.ToLowerInvariant());
        if (!_settings.Endpoint.RecordActivity) return;
        _inputActivity.Add(tab.DisplayLabel, action, client, controller, text);
        ActivityWindow?.Refresh();
    }

    private void ClearClientActivity()
    {
        _inputActivity.Clear();
        ActivityWindow?.Refresh();
    }

    private void ShowClientActivity()
    {
        if (ActivityWindow is { IsVisible: true } open) { open.Activate(); return; }
        if (!_settings.Endpoint.RecordActivity) { ShowStatusMessage("Enable ‘Keep AI and client activity’ to see future actions"); return; }
        var owner = CommandOwner();
        var view = ActivityWindow = new ClientActivityWindow(owner, _inputActivity);
        view.Closed += (_, _) => { ActivityWindow = null; if (!_closingBlocks && owner.IsVisible) RefocusOwner(owner); };
        ChromeRendering.Show(view);
    }
}
