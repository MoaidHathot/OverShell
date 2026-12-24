using System.Diagnostics;
using System.IO;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

internal static class UiUpdates
{
    internal static string Capabilities(HostHealth host)
    {
        if (host.Protocol != LiveProtocol.Major) return $"Incompatible host protocol {host.Protocol}. Use a separate pool.";
        if (host.Capabilities is not { } features)
            return "This host does not report capabilities. Shortcuts, floating panels, panel geometry and live move features are unverified.";
        var missing = new List<string>();
        if (!features.LiveShortcuts) missing.Add("live shortcuts");
        if (!features.LiveFloats) missing.Add("floating panels");
        if (!features.PanelGeometry) missing.Add("panel geometry");
        if (!features.MoveReceipts) missing.Add("CLI move confirmations");
        if (!features.MoveToNewWindow) missing.Add("moving directly into a new workspace");
        if (!features.SavedTerminals) missing.Add("background parking of saved tabs");
        return missing.Count == 0 ? "Host supports live shortcuts, floating panels, panel geometry, CLI move confirmations and moves into new workspaces."
            : $"Unavailable on this host: {string.Join(", ", missing)}.";
    }

    internal static async Task ReplaceAsync(DirectoryHost host, DirectoryInstance instance, bool rollback)
    {
        if (host.Health.Protocol != LiveProtocol.Major) throw new InvalidOperationException("Incompatible session host");
        var args = new List<string>();
        AddTarget(args, host.Pool, instance.Name, instance.Generation);
        if (!rollback)
        {
            try { await ToolLaunch.DetachAsync(args).ConfigureAwait(false); }
            catch (Exception e) when (e is not OutOfMemoryException) { throw new InvalidOperationException($"{instance.Name}: {e.Message}", e); }
            return;
        }

        var path = instance.PreviousExecutable;
        if (path is null || !File.Exists(path) || !Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetFileName(path), "OverShell.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The previous UI executable is unavailable");
        // Older builds know only --no-detach. Check the actual controller lease
        // instead of introducing a new argument that would break rollback.
        var info = new ProcessStartInfo(path) { UseShellExecute = true };
        info.ArgumentList.Add("--no-detach");
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start the previous UI");
        var roots = new InstanceRoots(AppPaths.ResolveStateRoot(Environment.GetEnvironmentVariable).Path, host.Pool);
        using var deadline = new CancellationTokenSource(ToolLaunch.StartupTimeout);
        try
        {
            while (!process.HasExited)
            {
                await Task.Delay(250, deadline.Token).ConfigureAwait(false);
                using var probe = await LiveClient.Open(roots, new(LaunchAction.List), inventory: true, cancellation: deadline.Token).ConfigureAwait(false);
                var current = probe.Welcome.Directory?.Instances.FirstOrDefault(i => i.Generation == instance.Generation)
                    ?? throw new InvalidOperationException("The original instance is no longer live");
                if (current.UiPid == process.Id && !process.HasExited) return;
            }
            throw new InvalidOperationException($"Previous UI exited before taking ownership of {instance.Name} (exit {process.ExitCode})");
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            throw new InvalidOperationException($"Could not confirm rollback of {instance.Name}. Check --instances before retrying.", e);
        }
    }

    internal static ProcessStartInfo Package(UiRelease release, string? pool, string? instance, string? generation, bool all, bool restartHost = false)
    {
        if (!UpdateCatalog.Valid(release.Version)) throw new ArgumentException("Invalid package version");
        var info = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        info.ArgumentList.Add("dnx");
        info.ArgumentList.Add("OverShell@" + release.Version);
        info.ArgumentList.Add("--source");
        info.ArgumentList.Add(release.Source ?? "https://api.nuget.org/v3/index.json");
        info.ArgumentList.Add("--");
        if (restartHost)
        {
            if (!HostUpgrade.SupportsRestart(release.Version)) throw new ArgumentException("Host restart requires an OverShell 0.13.0 or newer launcher.");
            if (pool is not null) { info.ArgumentList.Add("--host"); info.ArgumentList.Add(pool); }
            info.ArgumentList.Add("--upgrade-host");
        }
        else if (instance is null && !all)
        {
            info.ArgumentList.Add("--temporary");
            info.ArgumentList.Add("--host");
            info.ArgumentList.Add("try-" + Guid.NewGuid().ToString("N")[..10]);
        }
        else AddTarget(info.ArgumentList, pool, instance, generation);
        return info;
    }

    /// <summary>DNX has no console when invoked from the version picker. Drain
    /// both pipes concurrently; the tool reports launch failures on stdout,
    /// whereas the SDK generally reports package resolution failures on stderr.</summary>
    internal static async Task<string?> RunPackageAsync(ProcessStartInfo start)
    {
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.StandardOutputEncoding = System.Text.Encoding.UTF8;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start DNX");
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var output = DiagnosticAsync(process.StandardOutput, timeout.Token);
        var errors = DiagnosticAsync(process.StandardError, timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            // A previously installed tool may still pass its handles to the UI.
            var lines = await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            if (process.ExitCode == 0) return null;
            var reason = lines.FirstOrDefault(line => line?.StartsWith("OverShell: ", StringComparison.Ordinal) == true) ?? lines[1] ?? lines[0];
            return reason is null ? $"DNX exited with code {process.ExitCode}. Check --instances." : $"{reason} (DNX exit {process.ExitCode})";
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            return "DNX did not finish reporting startup. Check --instances before retrying.";
        }
        finally { timeout.Cancel(); }
    }

    private static async Task<string?> DiagnosticAsync(StreamReader reader, CancellationToken cancellation)
    {
        string? last = null, launchError = null;
        while (await reader.ReadLineAsync(cancellation).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            last = line.Length <= 500 ? line : line[..500] + "…";
            if (last.StartsWith("OverShell: ", StringComparison.Ordinal)) launchError = last;
        }
        return launchError ?? last;
    }

    private static void AddTarget(ICollection<string> args, string? pool, string? instance, string? generation)
    {
        if (pool is not null) { args.Add("--host"); args.Add(pool); }
        if (instance is null) { args.Add("--upgrade-all"); return; }
        args.Add("--upgrade");
        args.Add("--instance"); args.Add(instance);
        if (generation is not null) { args.Add("--expect"); args.Add(generation); }
    }
}
