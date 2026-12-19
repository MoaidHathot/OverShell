using System.Diagnostics;
using System.IO;
using OverShell.Core;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

internal static class UiUpdates
{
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

    internal static ProcessStartInfo Package(UiRelease release, string? pool, string? instance, string? generation, bool all)
    {
        if (!UpdateCatalog.Valid(release.Version)) throw new ArgumentException("Invalid package version");
        var info = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory };
        info.ArgumentList.Add("dnx");
        info.ArgumentList.Add("OverShell@" + release.Version);
        info.ArgumentList.Add("--source");
        info.ArgumentList.Add(release.Source ?? "https://api.nuget.org/v3/index.json");
        info.ArgumentList.Add("--");
        if (instance is null && !all)
        {
            info.ArgumentList.Add("--temporary");
            info.ArgumentList.Add("--host");
            info.ArgumentList.Add("try-" + Guid.NewGuid().ToString("N")[..10]);
        }
        else AddTarget(info.ArgumentList, pool, instance, generation);
        return info;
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
