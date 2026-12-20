using System.Windows;
using OverShell.Core.Extensibility;

namespace OverShell.App.Chrome;

/// <summary>Share the exact target and confirmation across the picker and Hub.
/// Managing a background workspace is a host operation, never a launch.</summary>
internal static class WorkspaceAction
{
    internal static async Task<(string Message, bool Warning)?> ChangeAsync(Window owner, IInstanceDirectory? directory, string? pool,
        DirectoryInstance workspace, string title, bool end, CancellationToken cancellation)
    {
        // Freeze the scope before showing a modal window. Its nested dispatcher
        // may process a directory refresh while the operator reads the list.
        var request = InstanceRequest.ForWorkspace(pool, workspace, end ? InstanceOperation.Terminate : InstanceOperation.Disconnect);
        if (end)
        {
            var choice = SessionPrompt.ConfirmEnd(owner, $"{pool ?? "default"}/{workspace.Name}", title, workspace.UiPid.HasValue,
                workspace.Tabs.Select(t => (t.Hint, t.Label, t.State, t.ProcessId)).ToArray());
            if (choice == SessionChoice.Cancel || !owner.IsVisible) return null;
            if (choice == SessionChoice.Alternative) request = request with { Operation = InstanceOperation.Disconnect };
        }
        cancellation.ThrowIfCancellationRequested();
        var error = directory is null ? await MainWindow.SendManagementAsync(request, cancellation) : await directory.ManageAsync(request, cancellation);
        if (error is not null) return (error, true);
        var message = request.Operation == InstanceOperation.Disconnect ? $"Hiding {title} · terminals keep running."
            : workspace.UiPid is null ? $"Ended {title}." : $"End requested for {title}.";
        return (message, false);
    }
}
