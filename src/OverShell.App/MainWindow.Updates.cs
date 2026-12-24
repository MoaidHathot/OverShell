using System.Windows;
using OverShell.App.Chrome;
using OverShell.App.Hosting;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private bool _checkingVersions;

    internal bool ConfirmUpgrade(Window owner, DirectoryHost host, DirectoryInstance[] windows, string version)
    {
        if (windows.Length == 0 || host.Health.Protocol != LiveProtocol.Major)
        {
            ShowStatusMessage(windows.Length == 0 ? "No matching windows" : UiUpdates.Capabilities(host.Health));
            return false;
        }
        var current = string.Join("\n", windows.Select(w => $"{w.Name} · {w.Version?.Split('+')[0] ?? "detached"} · {w.Tabs.Count} tabs"));
        var details = $"{current}\n\nNew UI   {version}\nHost     {host.Health.Version.Split('+')[0]} · protocol {host.Health.Protocol}\n\n{UiUpdates.Capabilities(host.Health)}";
        var title = windows.Length == 1 ? $"Replace UI for {windows[0].Name}?" : $"Replace {windows.Length} windows?";
        var note = "The host keeps your processes running. Input switches only after the new terminal surfaces are ready.";
        if (windows.Length > 1) note += " Each window switches independently.";
        return new SessionPrompt(owner, title, note, details, "Replace UI").Ask() == SessionChoice.Proceed;
    }

    private void RegisterUpdateCommands()
    {
        _commands.Register("updates.check", "Upgrade: Check for updates and release notes…", "Workspaces", CheckUpdates,
            () => !_checkingVersions, "Browse available UI versions, try a build, pin it or upgrade this host's windows");
        _commands.Register("updates.rollback", "Upgrade: Roll back this window…", "Workspaces", Rollback);
        _commands.Register("updates.preferred", "Upgrade: Apply pinned version to this UI…", "Workspaces", ApplyPreferred,
            () => UpdateCatalog.Valid(_settings.Updates.PreferredVersion) && !_checkingVersions);
        _commands.Register("updates.all", "Upgrade: Replace all attached UIs on this host…", "Workspaces", UpgradeAll);
        _commands.Register("updates.host", "Upgrade: Restart session host and restore workspaces…", "Workspaces",
            () => StartInPool(_live.Launch.Pool, "--upgrade-host"), () => HostConnected && _handoff == null,
            "Review the whole pool. Starts new processes and resumes eligible conversations by ID.");
    }

    private void UpgradeHost_Click(object sender, RoutedEventArgs e) => _commands.TryExecute("updates.host");

    internal async void CheckUpdates()
    {
        if (_checkingVersions) return;
        _checkingVersions = true;
        try
        {
            var policy = _settings.Updates;
            ShowStatusMessage("Reading available OverShell versions…");
            var releases = await UpdateCatalog.DiscoverAsync(policy);
            if (!IsVisible) return;
            if (releases.Count == 0) { ShowStatusMessage("No matching UI packages were found"); return; }
            var items = releases.OrderByDescending(r => r.Version == policy.PreferredVersion).Select(r => new PickItem(
                $"OverShell {r.Version}", $"Running UI {App.DisplayVersion} · host {_live.Welcome.Version?.Split('+')[0]} · protocol {_live.Welcome.Protocol}",
                r.Version == policy.PreferredVersion ? "pinned" : r.Version == App.DisplayVersion ? "current" :
                    UpdateCatalog.Valid(App.DisplayVersion) && UpdateCatalog.Compare(r.Version, App.DisplayVersion) > 0 ? "newer" : null,
                Preview: () => r.Notes, Tag: r)).ToList();
            var selection = await _shell.Ui.PickAsync("↑", "No matching versions", items);
            if (selection?.Tag is not UiRelease release || !IsVisible) return;
            var pin = policy.PreferredVersion != release.Version;
            var choices = new List<string> { "Cancel", "Try separately (temporary host)", "Upgrade this UI", "Upgrade all attached UIs on this host",
                pin ? "Pin this version" : "Clear pin", "View release notes" };
            if (HostUpgrade.SupportsRestart(release.Version)) choices.Add("Restart host and restore workspaces…");
            var action = await _shell.Ui.AskAsync($"OverShell {release.Version} · {release.Source ?? "NuGet.org"} · {Tabs.Count} terminals in {_live.Name}", choices);
            if (action == 4)
            {
                ApplySetting(SettingsCatalog.Find("updates.preferredVersion")!, pin ? Core.Jsonc.Serialize(release.Version) : "null");
                return;
            }
            if (action == 5) { OpenLink($"https://github.com/MoaidHathot/OverShell/releases/tag/v{release.Version}"); return; }
            if (action == 6)
            {
                var start = UiUpdates.Package(release, _live.Launch.Pool, null, null, false, restartHost: true);
                ShowStatusMessage($"Opening host upgrade review for OverShell {release.Version}…");
                var problem = await UiUpdates.RunPackageAsync(start);
                if (IsVisible && problem != null) ShowStatusMessage(problem);
                return;
            }
            if (action is not (1 or 2 or 3)) return;
            await LaunchVersionAsync(release, action == 2 ? _live.Name : null, action == 3);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage($"Update check: {e.Message}"); }
        finally { _checkingVersions = false; }
    }

    private async void ApplyPreferred()
    {
        if (_checkingVersions) return;
        var policy = _settings.Updates;
        if (policy.PreferredVersion is not { } pin || !UpdateCatalog.Valid(pin)) return;
        _checkingVersions = true;
        try
        {
            var source = string.IsNullOrWhiteSpace(policy.LocalFeed) ? null : System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(policy.LocalFeed), Core.AppPaths.ConfigRoot);
            await LaunchVersionAsync(new(pin, "", source), _live.Name, false);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
        finally { _checkingVersions = false; }
    }

    private async Task LaunchVersionAsync(UiRelease release, string? instance, bool all)
    {
        if (instance is not null || all)
        {
            var host = (await InspectAsync()).SingleOrDefault();
            if (!IsVisible || !HostConnected) return;
            if (host is null) { ShowStatusMessage("Cannot verify the current session host"); return; }
            var windows = host.Instances.Where(i => i.UiPid.HasValue && (all || i.Generation == _live.Welcome.Generation)).ToArray();
            if (!ConfirmUpgrade(CommandOwner(), host, windows, release.Version)) return;
        }
        var start = UiUpdates.Package(release, _live.Launch.Pool, instance, _live.Welcome.Generation, all);
        ShowStatusMessage($"Resolving OverShell {release.Version}…");
        var error = await UiUpdates.RunPackageAsync(start);
        if (IsVisible && HostConnected) ShowStatusMessage(error ?? $"DNX completed the OverShell {release.Version} launch request");
    }

    private async void UpgradeAll()
    {
        var host = (await InspectAsync()).SingleOrDefault();
        if (host is null || !IsVisible) return;
        var windows = host.Instances.Where(i => i.UiPid.HasValue).OrderBy(i => i.UiPid == Environment.ProcessId).ToArray();
        if (!ConfirmUpgrade(CommandOwner(), host, windows, App.DisplayVersion)) return;
        foreach (var item in windows) ReplaceUI(host, item, false);
    }

    private async void Rollback()
    {
        var host = (await InspectAsync()).SingleOrDefault();
        var item = host?.Instances.FirstOrDefault(i => i.Generation == _live.Welcome.Generation);
        if (host is null || item?.PreviousExecutable is not { } previous) { ShowStatusMessage("No previous UI on this live instance"); return; }
        if (new SessionPrompt(CommandOwner(), $"Roll back {item.Name}?", "Keep the live terminals and use the previous UI.", previous, "Roll back UI").Ask() == SessionChoice.Proceed)
            ReplaceUI(host, item, true);
    }

    private void Rollback_Click(object sender, RoutedEventArgs e) => Rollback();

    internal async void ReplaceUI(DirectoryHost host, DirectoryInstance instance, bool rollback)
    {
        try
        {
            ShowStatusMessage($"Replacing {instance.Name} · waiting for live terminals…");
            await UiUpdates.ReplaceAsync(host, instance, rollback);
            if (IsVisible) ShowStatusMessage($"{instance.Name} · UI replaced");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (IsVisible) ShowStatusMessage(e.Message); }
    }
}
