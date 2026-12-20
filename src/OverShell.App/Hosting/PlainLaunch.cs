using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

/// <summary>Resolve once before detaching. A picker decision is never reinterpreted by the twin.</summary>
internal static class PlainLaunch
{
    public static string[]? Route(InstanceSettings settings, DirectoryHost? host)
    {
        var policy = settings.OnLaunch?.ToLowerInvariant();
        if (policy == "ask") return null;
        if (policy == "new") return ["--new-instance"];
        var requested = InstanceLaunch.Parse([], settings);
        // An intentional park is never an implicit request to unpark on launch.
        IReadOnlyList<DirectoryInstance> live = host?.Instances.Where(i => !i.Parked).ToArray() ?? [];
        string[] prefix = requested.Pool is { } pool ? ["--host", pool] : [];
        var name = requested.Name ?? InstanceLaunch.Main;
        if (policy == "reuse" && live.Count > 0) name = live[0].Name;
        else if (policy != "main" && string.IsNullOrWhiteSpace(settings.DefaultInstance))
        {
            if (live.Count > 1) return null;
            if (live.Count == 1) name = live[0].Name;
        }
        return live.FirstOrDefault(i => i.Name == name && i.Tabs.Count != 0) is { } target
            ? [.. prefix, "--attach", target.Name, "--expect", target.Generation]
            : [.. prefix, "--instance", name];
    }

    public static bool Newer(string incoming, DirectoryInstance target) => target.UiPid.HasValue &&
        target.Version?.Split('+')[0] is { } old && UpdateCatalog.Valid(old) && UpdateCatalog.Valid(incoming) && UpdateCatalog.Compare(incoming, old) > 0;

    public static string[] Apply(string policy, DirectoryHost host, DirectoryInstance target, string[] selected) => policy switch
    {
        "upgrade" when host.Health.Protocol == LiveProtocol.Major => [.. host.Pool is { } pool ? new[] { "--host", pool } : [],
            "--upgrade", "--instance", target.Name, "--expect", target.Generation],
        "separate" => ["--host", "try-" + Guid.NewGuid().ToString("N")[..10], "--temporary"],
        _ => selected,
    };
}
