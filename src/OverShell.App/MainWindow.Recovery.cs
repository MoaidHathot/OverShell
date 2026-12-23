using System.IO;
using System.Windows;
using System.Windows.Controls;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private readonly List<RecoveryNotice> _notices = [];
    private CancellationTokenSource? _recoveryAttempt;
    private bool _attaching;

    private string[] LiveAttachArgs(string name) => [.. _live.Launch.Pool is { } pool ? new[] { "--host", pool } : [],
        "--attach", name, .. _live.Welcome.Generation is { } gen ? new[] { "--expect", gen } : []];

    // Rendering failed repeatedly. Fence terminal input before returning to the
    // dispatcher. Even a workspace configured to terminate on close must detach.
    internal (string Workspace, string[] Arguments)? RetireBrokenRenderer()
    {
        _preserveHost = true;
        foreach (var tab in Tabs) tab.SuppressInput();
        if (!HostConnected || _handoff != null || _sessionEnding || _live.Welcome.Generation is not { Length: > 0 }) return null;
        return (WorkspaceKey, [.. LiveAttachArgs(_live.Name), "--safe-ui"]);
    }

    private void ShowDisconnectedBanner(Panel bars)
    {
        var command = "OverShell " + string.Join(' ', LiveAttachArgs(_live.Name));
        var banner = new RecoveryNotice(_live.Name, command, _live.Launch.Temporary);
        banner.Retry.Click += (_, _) =>
        {
            if (_recoveryAttempt is { } attempt) attempt.Cancel();
            else RecoverConnection(automatic: false);
        };
        banner.Inspect.Click += (_, _) => ShowHub(HubSection.Hosts);
        banner.Copy.Click += (_, _) => CopyRecovery(command);
        banner.Review.Click += (_, _) => ReviewRecovery(Window.GetWindow(banner));
        _notices.Add(banner);
        bars.Children.Insert(0, banner);
        if (Window.GetWindow(bars)?.IsActive == true) banner.Retry.Focus();
    }

    private void RecoveryStatus(string message)
    {
        foreach (var banner in _notices) banner.Update(message, _recoveryAttempt is not null && !_attaching, _attaching);
    }

    private async void CopyRecovery(string command)
    {
        try
        {
            await Input.ClipboardAccess.RetryAsync(() => { Clipboard.SetText(command); return true; });
            RecoveryStatus($"Copied: {command}");
        }
        catch (System.Runtime.InteropServices.ExternalException) { RecoveryStatus($"Clipboard busy. Command: {command}"); }
    }

    // The disconnected UI can inspect saved metadata but cannot run a restore.
    // Copying a distinct cold-start command requires an explicit decision.
    private async void ReviewRecovery(Window owner)
    {
        try
        {
            var snapshot = await Task.Run(() => HostCheckpoint.Latest(AppPaths.StateRoot, SessionSnapshot.Load(AppPaths.SessionFile, out _)));
            if (owner?.IsVisible != true) return;
            if (snapshot is null || snapshot.Tabs.Count == 0) { RecoveryStatus("No saved tabs were found for this workspace."); return; }
            var labels = string.Join('\n', snapshot.Tabs.Select(t => t.Label ?? t.SessionTitle ?? t.TerminalTitle ?? t.ProfileName ?? "Terminal"));
            var command = "OverShell" + (_live.Launch.Pool is { } pool ? $" --host {pool}" : "") + $" --instance {_live.Name}";
            var prompt = new SessionPrompt(owner, $"Saved session · {_live.Name}",
                "This is a disk snapshot. If the original host is gone, starting from disk can launch new shells or resume agents. Check live hosts first.",
                $"Saved {snapshot.SavedAt.ToLocalTime():g} · {snapshot.Tabs.Count} tabs\n{labels}\n\n{command}", "Copy startup command");
            if (prompt.Ask() == SessionChoice.Proceed) CopyRecovery(command);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { RecoveryStatus($"Unable to review saved state: {e.Message}"); }
    }

    private async void RecoverConnection(bool automatic)
    {
        if (_recoveryAttempt is not null || _attaching || !IsVisible) return;
        using var attempt = _recoveryAttempt = new CancellationTokenSource();
        var until = Environment.TickCount64 + 1000L * Math.Clamp(_settings.SessionHost.ReconnectSeconds, 5, 300);
        var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, _live.Launch.Pool);
        var message = "Original live session unavailable. Check hosts or review saved work before starting a new shell.";
        try
        {
            // Never switch generations or use --instance on the reconnect path.
            if (_live.Welcome.Generation is not { } generation)
            {
                message = "This host cannot identify the original session. Inspect hosts before reconnecting.";
                return;
            }
            do
            {
                RecoveryStatus($"Checking the original connection to {_live.Name}… Your last screen is read-only.");
                if (automatic) await Task.Delay(500, attempt.Token);
                if (!IsVisible) return;
                try
                {
                    using var probe = await LiveClient.Open(roots, new(LaunchAction.List), cancellation: attempt.Token);
                    var match = probe.Welcome.Instances?.FirstOrDefault(i => i.Generation == generation);
                    if (match is null || !IsVisible) break;
                    if (match.UiPid == Environment.ProcessId) continue;
                    if (match.UiPid is not null && automatic && match.Tabs.Length > 0) { Disconnect(); return; }
                    attempt.Token.ThrowIfCancellationRequested();
                    _attaching = true;
                    RecoveryStatus($"Reconnecting {match.Tabs.Length} terminals in a new window…");
                    await ToolLaunch.DetachAsync(LiveAttachArgs(match.Name));
                    if (IsVisible) Disconnect();
                    return;
                }
                catch (Exception e) when (e is TimeoutException or IOException or OperationCanceledException && !attempt.IsCancellationRequested) { }
            } while (automatic && Environment.TickCount64 < until);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested) { message = "Retry stopped. No commands have been replayed."; }
        catch (Exception e) when (e is not OutOfMemoryException) { message = $"Could not reconnect: {e.Message}"; }
        finally
        {
            _attaching = false;
            _recoveryAttempt = null;
            if (IsVisible) RecoveryStatus(message);
        }
    }
}
