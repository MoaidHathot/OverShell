using System.Diagnostics;
using System.IO;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

internal static class UiUpdates
{
    internal static void Replace(DirectoryHost host, DirectoryInstance instance, bool rollback)
    {
        if (host.Health.Protocol != LiveProtocol.Major) throw new InvalidOperationException("Incompatible session host");
        var path = rollback ? instance.PreviousExecutable : Environment.ProcessPath;
        if (path is null || !File.Exists(path) || !Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetFileName(path), "OverShell.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The previous UI executable is unavailable");
        var info = new ProcessStartInfo(path) { UseShellExecute = false };
        info.ArgumentList.Add("--no-detach");
        AddTarget(info, host.Pool, instance.Name, instance.Generation);
        using var process = Process.Start(info);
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
        else AddTarget(info, pool, instance, generation);
        return info;
    }

    private static void AddTarget(ProcessStartInfo info, string? pool, string? instance, string? generation)
    {
        if (pool is not null) { info.ArgumentList.Add("--host"); info.ArgumentList.Add(pool); }
        if (instance is null) { info.ArgumentList.Add("--upgrade-all"); return; }
        info.ArgumentList.Add("--upgrade");
        info.ArgumentList.Add("--instance"); info.ArgumentList.Add(instance);
        if (generation is not null) { info.ArgumentList.Add("--expect"); info.ArgumentList.Add(generation); }
    }
}
