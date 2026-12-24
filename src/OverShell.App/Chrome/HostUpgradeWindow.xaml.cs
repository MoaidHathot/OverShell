using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using OverShell.App.Hosting;

namespace OverShell.App.Chrome;

/// <summary>Lives outside the pool so disconnecting Main cannot interrupt recovery.</summary>
public partial class HostUpgradeWindow : Window
{
    private readonly HostUpgrade _upgrade;
    private readonly CancellationTokenSource _stop = new();
    private HostUpgradePlan? _plan;
    private bool _running, _waiting, _loading;

    internal HostUpgradeWindow(string? pool, bool wait)
    {
        InitializeComponent();
        _upgrade = HostUpgrade.For(pool);
        Scope.Text = $"SESSION HOST    /    {pool ?? "default"}";
        WhenIdle.IsChecked = wait;
        SourceInitialized += (_, _) =>
        {
            WindowChromeInterop.StyleDialog(this);
            WindowWorkArea.Read(this)?.Fit(this);
        };
        Loaded += (_, _) => { Cancel.Focus(); Refresh(); };
        Closed += (_, _) => _stop.Cancel();
    }

    private void RefreshClick(object sender, RoutedEventArgs e) => Refresh();
    private void ModeChanged(object sender, RoutedEventArgs e) => Render();
    private void CancelClick(object sender, RoutedEventArgs e) => Close();
    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_running) Close();
        if (e.Key == Key.F5 && RefreshButton.IsEnabled && RefreshButton.IsVisible) Refresh();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_running) e.Cancel = true;
        base.OnClosing(e);
    }

    private async void Refresh()
    {
        if (_running || _loading || _waiting) return;
        _loading = true;
        Cancel.Content = "Cancel";
        RefreshButton.Content = "Refresh";
        Accept.IsEnabled = RefreshButton.IsEnabled = WhenIdle.IsEnabled = false;
        try
        {
            _plan = await Task.Run(() => _upgrade.InspectAsync(_stop.Token));
            if (!IsVisible) return;
            Render();
            Diagnostics.HerdSelfTest.CaptureHostUpgrade(this, "review");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            _plan = null;
            Count.Text = "";
            Review.Visibility = Accept.Visibility = Visibility.Collapsed;
            Heading.Text = "Host upgrade unavailable";
            Status.Text = "No processes changed.";
            ShowReport(e.Message);
        }
        finally { _loading = false; RefreshButton.IsEnabled = true; }
    }

    private void Render()
    {
        if (_plan is not { } plan) return;
        var source = plan.Host.Health.Version.Split('+')[0];
        var wait = WhenIdle.IsChecked == true;
        Review.Visibility = Accept.Visibility = Visibility.Visible;
        Heading.Text = source == App.DisplayVersion ? $"Restart host {source}" : $"Host {source}   →   {App.DisplayVersion}";
        Count.Text = plan.Summary;
        ShowWorkspaces(plan);
        WhenIdle.IsEnabled = plan.CanSchedule || wait;
        Accept.Content = wait ? "Schedule restart…" : "Restart and restore…";
        Accept.IsEnabled = wait ? plan.CanSchedule : plan.Ready;
        Status.Text = plan.Problems.Count > 0 ? "Resolve the items below and refresh before restarting." :
            !plan.CanSchedule ? (wait ? "Idle detection is incomplete. Uncheck waiting to review an immediate restart." :
                plan.Ready ? "Check each shell and the outbox yourself. Only an immediate restart is available." : "Finish active work and refresh. Some checks need your review.") :
            !plan.Ready ? "Work is still active. You can schedule a restart or come back later." :
            "Ready to save the layout, reopen shells and resume agent conversations by ID.";
    }

    private void ShowWorkspaces(HostUpgradePlan plan)
    {
        Report.Visibility = Visibility.Collapsed;
        Preview.Visibility = Visibility.Visible;
        Notice.Text = string.Join('\n', plan.Problems.Concat(plan.Busy));
        Notice.Visibility = Notice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Spaces.ItemsSource = plan.Host.Instances.OrderBy(w => w.UiPid == null).Select(w => new
        {
            w.Name,
            Location = w.UiPid == null ? "BACKGROUND" : "OPEN",
            Rows = w.Tabs.Select(t => new
            {
                t.Hint, t.Label,
                Target = t.Harness == null ? "Shell" : $"{t.Harness} · {(t.SessionId is { Length: > 12 } id ? "…" + id[^8..] : t.SessionId ?? "no ID")}",
                Activity = t.Harness != null ? t.State : t.AtPrompt switch { true => "At prompt", false => "In use", null => "Check shell" },
                Idle = t.Harness != null ? t.State is "Idle" or "Done" : t.AtPrompt == true,
                Info = $"{t.Label}  ·  PID {t.ProcessId}\n{t.Directory}" + (t.SessionId == null ? "" : $"\n{t.SessionId}"),
            }).ToArray(),
        }).ToArray();
    }

    private void ShowReport(string message)
    {
        Preview.Visibility = QuietChecks.Visibility = Visibility.Collapsed;
        Report.Visibility = Visibility.Visible;
        Details.Text = message;
    }

    private async void AcceptClick(object sender, RoutedEventArgs e)
    {
        if (_plan is not { } reviewed || _running || _waiting || _loading || !Accept.IsEnabled) return;
        var wait = WhenIdle.IsChecked == true;
        var button = wait ? "Schedule restart" : "Restart and restore";
        if (new SessionPrompt(this, wait ? "Restart when idle?" : "End and reopen these terminals?",
            $"{reviewed.Summary}. This ends the processes and restores saved tabs. In-memory work will be lost." +
            (wait ? " Leave this window open. It will restart automatically after three idle checks." :
                !reviewed.CanSchedule ? " Confirm only after checking shell activity, drafts and pending messages yourself." : ""),
            reviewed.Details, button, destructive: true).Ask() != SessionChoice.Proceed || !IsVisible) return;

        Accept.Visibility = Review.Visibility = RefreshButton.Visibility = Visibility.Collapsed;
        Cancel.Focus();
        try
        {
            if (wait)
            {
                _waiting = true;
                Heading.Text = "Waiting for work to finish";
                Cancel.Content = "Cancel restart";
                for (var quiet = 0; quiet < 3;)
                {
                    var now = await Task.Run(() => _upgrade.InspectAsync(_stop.Token));
                    reviewed.RequireSame(now);
                    quiet = now.Ready ? quiet + 1 : 0;
                    if (_plan?.Details != now.Details) ShowWorkspaces(now);
                    QuietChecks.Visibility = Visibility.Visible;
                    QuietChecks.Value = quiet;
                    Status.Text = now.Ready ? $"Idle check {quiet} of 3 · Press Esc to cancel the restart." : "Work is still active. Keep this window open or press Esc to cancel.";
                    if (quiet == 1) Diagnostics.HerdSelfTest.CaptureHostUpgrade(this, "waiting");
                    await Task.Delay(1500, _stop.Token);
                    _plan = now;
                }
            }
            _stop.Token.ThrowIfCancellationRequested();
            _running = true;
            QuietChecks.Visibility = Visibility.Collapsed;
            Cancel.IsEnabled = false;
            Heading.Text = "Upgrading session host…";
            var progress = new Progress<string>(s => { if (_running) Status.Text = s; });
            ShowReport(await Task.Run(() => _upgrade.RunAsync(_plan!, progress)));
            Heading.Text = $"Host {App.DisplayVersion} is ready";
            Status.Text = "Workspace recovery verified.";
            Diagnostics.HerdSelfTest.CaptureHostUpgrade(this, "result");
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Heading.Text = _waiting && !_running ? "Scheduled restart cancelled" : "Restart needs attention";
            Status.Text = _waiting && !_running ? "No terminals were ended. Review the changes before scheduling again." :
                "Check live workspaces and History before retrying.";
            ShowReport(ex.Message);
            if (_waiting && !_running)
            {
                RefreshButton.Content = "Review again";
                RefreshButton.Visibility = Visibility.Visible;
            }
            Diagnostics.HerdSelfTest.CaptureHostUpgrade(this, "interrupted");
        }
        finally
        {
            _running = _waiting = false;
            Cancel.Content = "Close";
            Cancel.IsEnabled = true;
            if (IsVisible) Cancel.Focus();
        }
    }
}
