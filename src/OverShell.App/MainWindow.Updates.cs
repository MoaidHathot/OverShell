using System.Diagnostics;
using OverShell.App.Hosting;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App;

public partial class MainWindow
{
    private bool _checkingVersions;

    private void RegisterUpdateCommands()
    {
        _commands.Register("updates.check", "Upgrade: Check for updates and release notes…", "Instances", CheckUpdates,
            () => !_checkingVersions, "Browse available UI versions, try a build, pin it or upgrade this host's windows");
        _commands.Register("updates.rollback", "Upgrade: Roll back this window…", "Instances", Rollback);
        _commands.Register("updates.preferred", "Upgrade: Apply pinned version to this UI…", "Instances", ApplyPreferred,
            () => UpdateCatalog.Valid(_settings.Updates.PreferredVersion) && !_checkingVersions);
        _commands.Register("updates.all", "Upgrade: Replace all attached UIs on this host…", "Instances", UpgradeAll);
    }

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
            var action = await _shell.Ui.AskAsync($"OverShell {release.Version} · {release.Source ?? "NuGet.org"} · {Tabs.Count} terminals in {_live.Name}",
                ["Cancel", "Try separately (temporary host)", "Upgrade this UI", "Upgrade all attached UIs on this host", pin ? "Pin this version" : "Clear pin", "View release notes"]);
            if (action == 4)
            {
                ApplySetting(SettingsCatalog.Find("updates.preferredVersion")!, pin ? Core.Jsonc.Serialize(release.Version) : "null");
                return;
            }
            if (action == 5) { OpenLink($"https://github.com/MoaidHathot/OverShell/releases/tag/v{release.Version}"); return; }
            if (action is not (1 or 2 or 3)) return;
            var start = UiUpdates.Package(release, _live.Launch.Pool, action == 2 ? _live.Name : null, _live.Welcome.Generation, action == 3);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start DNX");
            ShowStatusMessage($"Resolving OverShell {release.Version}…");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 && IsVisible) ShowStatusMessage($"DNX exited with code {process.ExitCode}. Current UI retained.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage($"Update check: {e.Message}"); }
        finally { _checkingVersions = false; }
    }

    private async void ApplyPreferred()
    {
        var policy = _settings.Updates;
        if (policy.PreferredVersion is not { } pin || !UpdateCatalog.Valid(pin)) return;
        if (await _shell.Ui.AskAsync($"Apply pinned UI {pin} to {_live.Name}?", ["Cancel", "Apply version"]) != 1) return;
        try
        {
            var source = string.IsNullOrWhiteSpace(policy.LocalFeed) ? null : System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(policy.LocalFeed), Core.AppPaths.ConfigRoot);
            var start = UiUpdates.Package(new(pin, "", source), _live.Launch.Pool, _live.Name, _live.Welcome.Generation, false);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start DNX");
            await process.WaitForExitAsync();
            if (process.ExitCode != 0 && IsVisible) ShowStatusMessage($"DNX exited with code {process.ExitCode}. Current UI retained.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }

    private async void UpgradeAll()
    {
        var host = (await InspectAsync()).SingleOrDefault();
        if (host is null || !IsVisible) return;
        var windows = host.Instances.Where(i => i.UiPid.HasValue).OrderBy(i => i.UiPid == Environment.ProcessId).ToArray();
        if (await _shell.Ui.AskAsync($"Replace {windows.Length} UIs with {App.DisplayVersion}? {host.Health.Terminals} terminals will stay running.", ["Cancel", "Replace UIs"]) != 1) return;
        foreach (var item in windows) ReplaceUI(host, item, false);
    }

    private async void Rollback()
    {
        var host = (await InspectAsync()).SingleOrDefault();
        var item = host?.Instances.FirstOrDefault(i => i.Generation == _live.Welcome.Generation);
        if (host is null || item?.PreviousExecutable is not { } previous) { ShowStatusMessage("No previous UI on this live instance"); return; }
        if (await _shell.Ui.AskAsync($"Switch back to {previous}?", ["Cancel", "Roll back UI"]) == 1) ReplaceUI(host, item, true);
    }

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
