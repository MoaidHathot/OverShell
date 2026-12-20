using System.Windows;
using OverShell.Core.Extensibility;

namespace OverShell.App.Chrome;

/// <summary>Share the exact target and confirmation across the picker and Hub.
/// Managing a background workspace is a host operation, never a launch.</summary>
internal static class WorkspaceAction
{
    internal static async Task<string?> ChangeAsync(Window owner, IInstanceDirectory? directory, string? pool,
        DirectoryInstance workspace, string title, bool end, CancellationToken cancellation)
    {
        if (end)
        {
            var choice = SessionPrompt.ConfirmEnd(owner, pool, workspace, title);
            if (choice == SessionChoice.Cancel || !owner.IsVisible) return null;
            end = choice == SessionChoice.Proceed;
        }
        cancellation.ThrowIfCancellationRequested();
        var request = InstanceRequest.ForWorkspace(pool, workspace, end ? InstanceOperation.Terminate : InstanceOperation.Disconnect);
        var error = directory is null ? await MainWindow.SendManagementAsync(request, cancellation) : await directory.ManageAsync(request, cancellation);
        return error ?? (end ? workspace.UiPid is null ? $"Ended {title}." : $"End requested for {title}." : $"Hiding {title} · terminals keep running.");
    }
}
