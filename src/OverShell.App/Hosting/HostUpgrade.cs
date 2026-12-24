using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OverShell.Config;
using OverShell.Core.Agents;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

/// <summary>Runs in a separate GUI process. It owns no terminal in the host it replaces.</summary>
internal sealed partial class HostUpgrade
{
    // Freeze what will actually execute at confirmation time. Presentation may
    // change while waiting, but switching profiles or resume rules revokes consent.
    private static string Digest(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static string LaunchKey(IEnumerable<LaunchTarget> targets, AppSettings settings) => Digest(JsonSerializer.Serialize(new
    {
        targets = targets.OrderBy(t => t.NamingId, StringComparer.Ordinal),
        settings.Session.RestoreWindows, settings.Detection.InjectShellIntegration, settings.Compatibility.ReloadEnvironmentVariables,
    }));

    private static string Stamp(SessionSnapshot snapshot, string key) => Digest(key + snapshot.ComparableJson());

    internal static ResumePlan[] RestorePlans(SessionSnapshot snapshot, string expected, ProfileCatalog profiles, AgentRules rules, AppSettings settings)
    {
        if (!settings.Session.Restore || settings.HasLoadError || profiles.SettingsError != null || rules.Problems.Count != 0)
            throw new InvalidOperationException("Restore settings changed during upgrade.");
        var launches = snapshot.Tabs.Select(t => ValidateTab(t, profiles, rules, settings.Session)).ToArray();
        if (Stamp(snapshot, LaunchKey(launches, settings)) != expected)
            throw new InvalidOperationException("The recovery copy, profile or resume rules changed. Check History.");
        return launches.Select(t => t.Resume ?? ResumePlan.None("no agent was running")).ToArray();
    }

    // Use the existing bounded History store. A reference is a random name in
    // one workspace, never a command line or a path supplied by the caller.
    private static string RecoveryPath(string directory, Guid id) =>
        Path.Combine(SessionHistory.Directory(directory), $"host-upgrade-{id:N}.json");

    internal static SessionSnapshot ReadRecovery(string directory, Guid id)
    {
        var path = RecoveryPath(directory, id);
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
            File.GetAttributes(SessionHistory.Directory(directory)).HasFlag(FileAttributes.ReparsePoint) ||
            SessionSnapshot.Load(path, out _) is not { Version: SessionSnapshot.CurrentVersion, Tabs.Count: > 0,
                CloseReason: SessionCloseReason.Closed } copy || copy.Tabs.Concat(copy.RecentlyClosed).Any(t => t.ResumeCommand != null || t.Pending != null))
            throw new InvalidOperationException("The verified host upgrade snapshot is unavailable. Review History before retrying.");
        return copy;
    }

    internal static string WriteRecovery(string directory, Guid id, SessionSnapshot source, string key)
    {
        if (Directory.CreateDirectory(SessionHistory.Directory(directory)).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The recovery directory must not be a link.");
        static SavedTab Clean(SavedTab tab) => tab with { ResumeCommand = null, Pending = null };
        var copy = new SessionSnapshot
        {
            SavedAt = DateTimeOffset.Now, StartedAt = source.StartedAt, CloseReason = SessionCloseReason.Closed,
            View = source.View, ActiveIndex = source.ActiveIndex, Window = source.Window,
            Tabs = source.Tabs.Select(Clean).ToList(),
            Blocks = source.Blocks, LayoutOverrides = source.LayoutOverrides, RecentlyClosed = source.RecentlyClosed.Select(Clean).ToList(),
        };
        var path = RecoveryPath(directory, id);
        if (!copy.Save(path, out var error)) throw new IOException($"Could not save {path}: {error}");
        using (var file = File.Open(path, FileMode.Open, FileAccess.Write, FileShare.Read)) file.Flush(true);
        if (ReadRecovery(directory, id).ComparableJson() != copy.ComparableJson())
            throw new IOException($"Failed to verify {path}");
        return Stamp(copy, key);
    }

    private async Task Manage(DirectoryInstance space, InstanceOperation operation)
    {
        var request = InstanceRequest.ForWorkspace(roots.Pool, space, operation) with
        {
            HostUpgrade = operation is InstanceOperation.Terminate or InstanceOperation.Disconnect
                ? space.Tabs.Select(InstanceRequest.RestartTarget.For).ToArray() : null,
        };
        using var client = await LiveClient.Open(roots, new(LaunchAction.List), management: request);
    }

    private Task Launch(params string[] args) => ToolLaunch.DetachAsync(roots.Pool is null ? args : ["--host", roots.Pool, .. args]);

    private async Task<DirectoryHost> WaitUntil(Func<DirectoryHost, bool> ready, string failure, int seconds = 15)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            while (true)
            {
                var host = await Inventory(timeout.Token);
                if (ready(host)) return host;
                await Task.Delay(200, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { throw new TimeoutException(failure); }
    }

    private async Task RecoverAttachedAsync(HostUpgradePlan plan, List<string> notes)
    {
        var current = await Inventory(default);
        if (current.Health.ProcessId != plan.Host.Health.ProcessId || current.Health.Started != plan.Host.Health.Started) return;
        if (current.Health.Retiring && current.Instances.FirstOrDefault() is { } any)
        {
            try { await Manage(any, InstanceOperation.CancelRetirement); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { notes.Add($"Cancel retirement in Hosts: {ex.Message}"); }
        }
        foreach (var original in plan.Host.Instances.Where(i => i.UiPid != null))
        {
            if (current.Instances.FirstOrDefault(i => i.Generation == original.Generation && i.UiPid == null) is { } live)
            {
                try
                {
                    await Launch("--attach", live.Name, "--expect", live.Generation);
                    notes.Add($"{live.Name}: reconnected to the original processes.");
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { notes.Add($"Reconnect {live.Name} from Background: {ex.Message}"); }
            }
        }
    }

    private static void RequireReady(HostUpgradePlan plan)
    {
        if (!plan.Ready) throw new InvalidOperationException(string.Join("\n", plan.Problems.Concat(plan.Busy)));
    }

    internal async Task<string> RunAsync(HostUpgradePlan reviewed, IProgress<string> status)
    {
        RequireReady(reviewed);
        var source = reviewed.Host;
        var windows = source.Instances;
        var ticket = Guid.NewGuid();
        var notes = new List<string>();
        var ended = new HashSet<string>();
        var stamps = new Dictionary<string, string>();
        DirectoryInstance? stopping = null;
        var reserved = false;
        // Exclusive across coordinators, including two confirmations of the same preview.
        using var lease = new FileStream(Path.Combine(roots.Root, ".host-upgrade.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        using var previous = Process.GetProcessById(source.Health.ProcessId);
        _ = previous.Handle;
        try
        {
            status.Report("Checking the reviewed terminals and saving recovery copies…");
            var plan = await InspectAsync(default);
            reviewed.RequireSame(plan);
            RequireReady(plan);
            foreach (var w in windows) WriteRecovery(roots.For(w.Name), ticket, plan.Sessions[w.Name], plan.LaunchKeys[w.Name]);

            await Manage(windows[0], InstanceOperation.Retire);
            reserved = true;
            status.Report("Releasing windows. Terminals are still running…");
            foreach (var item in windows.Where(w => w.UiPid != null))
            {
                await Manage(item, InstanceOperation.Disconnect);
                await WaitUntil(h => h.Instances.Any(i => i.Generation == item.Generation && i.UiPid == null),
                    $"{item.Name} did not disconnect. Check for a save error, unsent drafts or pending work.");
            }

            // Only now do we have the final layouts. A changed generation,
            // controller, conversation, job or tab set invalidates consent.
            var final = await InspectAsync(default, retiring: true);
            reviewed.RequireSame(final, detached: true);
            RequireReady(final);
            foreach (var w in windows) stamps[w.Name] = WriteRecovery(roots.For(w.Name), ticket, final.Sessions[w.Name], final.LaunchKeys[w.Name]);
            status.Report("Restarting the session host…");
            foreach (var item in final.Host.Instances)
            {
                var remaining = await InspectAsync(default, retiring: true);
                reviewed.RequireSame(remaining, detached: true, ended);
                RequireReady(remaining);
                if (Stamp(ReadRecovery(roots.For(item.Name), ticket), remaining.LaunchKeys[item.Name]) != stamps[item.Name])
                    throw new InvalidOperationException($"{item.Name}: the recovery copy changed.");
                stopping = item;
                await Manage(item, InstanceOperation.Terminate);
                ended.Add(item.Generation);
                stopping = null;
            }
            // Repeated list requests would keep the host alive. Wait for the
            // original process handle and its storage cleanup instead.
            await previous.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));
            reserved = false;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            notes.Add(e.Message);
            if (stopping != null) notes.Add($"Check whether {stopping.Name} is still live. Recovery copy: {RecoveryPath(roots.For(stopping.Name), ticket)}");
            else if (ended.Count == 0) notes.Add("No terminals were ended by the upgrade.");
            if (reserved && !previous.HasExited)
            {
                try { await RecoverAttachedAsync(reviewed, notes); }
                catch (Exception recovery) when (recovery is not OutOfMemoryException) { notes.Add(recovery.Message); }
            }
            foreach (var item in windows.Where(w => ended.Contains(w.Generation)))
                notes.Add($"{item.Name} ended. Recovery copy in History: {RecoveryPath(roots.For(item.Name), ticket)}");
            throw new InvalidOperationException(string.Join('\n', notes), e);
        }

        // Reopen the foreground workspace last. Never try an ambiguous launch
        // twice: a missing receipt is not proof that the agent didn't start.
        var failed = false;
        HostHealth? replacement = null;
        var verified = new Dictionary<string, DirectoryInstance>();
        foreach (var original in windows.Reverse().OrderBy(i => i.UiPid != null))
        {
            status.Report($"Restoring {original.Name}…");
            try
            {
                await Launch("--instance", original.Name, "--restore-upgrade", ticket.ToString("N"), stamps[original.Name]);
                var check = await WaitUntil(h =>
                {
                    if (h.Pool != source.Pool || h.Health.ProcessId == source.Health.ProcessId || h.Health.Version != App.InformationalVersion ||
                        !string.Equals(h.Health.Executable, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
                        replacement != null && (h.Health.ProcessId != replacement.ProcessId || h.Health.Started != replacement.Started))
                        throw new InvalidOperationException("A different host started. Inspect live work before retrying.");
                    replacement ??= h.Health;
                    var w = h.Instances.FirstOrDefault(i => i.Name == original.Name);
                    if (w != null && original.Tabs.Any(t => w.Tabs.Any(n => n.NamingId == t.NamingId && n.SessionReported == true &&
                        (n.SessionId != t.SessionId || n.Harness != t.Harness))))
                        throw new InvalidOperationException("An agent reported a different conversation. Check this workspace before continuing.");
                    return w != null && Verified(original, w, App.InformationalVersion);
                }, "Could not verify every terminal or conversation. Check the restored tabs.", 50);
                var restored = check.Instances.Single(i => i.Name == original.Name);
                if (original.UiPid == null)
                {
                    // Even a briefly visible restore may now own a new draft or job.
                    await Manage(restored, InstanceOperation.Disconnect);
                    await WaitUntil(h => h.Instances.Any(w => w.Generation == restored.Generation && w.UiPid == null), "Could not return window to background.");
                }
                verified.Add(original.Name, restored);
                var count = original.Tabs.Count(t => t.SessionId != null);
                notes.Add($"{original.Name}  ·  {HostUpgradePlan.Count(original.Tabs.Count, "terminal")} restored" +
                    (count == 0 ? "" : $"  ·  {HostUpgradePlan.Count(count, "conversation")} verified") +
                    (original.UiPid == null ? "  ·  background" : ""));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                failed = true;
                notes.Add($"{original.Name}: {e.Message}\nRecovery copy: {RecoveryPath(roots.For(original.Name), ticket)}");
            }
        }
        if (failed) throw new InvalidOperationException(string.Join('\n', notes) + $"\nPrevious build: {source.Health.Executable}");
        // A second workspace may have taken much longer to start. Confirm the
        // first is still the same live workspace, even if it is backgrounded.
        var complete = await Inventory(default);
        foreach (var original in windows)
        {
            var opened = verified[original.Name];
            var live = complete.Instances.FirstOrDefault(w => w.Generation == opened.Generation);
            if (complete.Health.ProcessId != replacement?.ProcessId || live == null ||
                live.UiPid != (original.UiPid == null ? null : opened.UiPid) ||
                !Verified(original, live, App.InformationalVersion, background: original.UiPid == null))
                throw new InvalidOperationException($"{original.Name} changed during restoration. Check live work and History: {RecoveryPath(roots.For(original.Name), ticket)}");
        }
        foreach (var w in windows)
        {
            try { SessionHistory.Trim(roots.For(w.Name)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { notes.Add($"{w.Name}: History cleanup deferred."); }
        }
        return string.Join('\n', notes);
    }

    // The integration can report its session before the UI's next publication
    // clears PendingInput for the typed resume command. Do not race that update
    // when returning a restored workspace to the background. The host and UI
    // still recheck at disconnect in case new input arrived after this snapshot.
    internal static bool Verified(DirectoryInstance before, DirectoryInstance after, string build, bool background = false) =>
        (background ? after.UiPid == null : after.UiPid is > 0 && after.UiPid != before.UiPid && after.Version == build) && before.Generation != after.Generation &&
        before.Name == after.Name && !after.Temporary && !after.Parked && before.Isolated == after.Isolated &&
        after.Tabs.Count == before.Tabs.Count && before.Tabs.All(t => after.Tabs.Any(n => n.NamingId == t.NamingId &&
            n.Address.Generation == after.Generation && n.Address.Id != t.Address.Id && n.Address.Pool == t.Address.Pool &&
            n.ProcessId is > 0 && n.ProcessId != t.ProcessId && n.State is not ("Exited" or "Error") &&
            (before.UiPid != null || n.PendingInput == false) &&
            string.Equals(n.Directory, t.Directory, StringComparison.OrdinalIgnoreCase) && n.Harness == t.Harness && n.SessionId == t.SessionId &&
            (t.Harness == null || n.SessionReported == true)));
}
