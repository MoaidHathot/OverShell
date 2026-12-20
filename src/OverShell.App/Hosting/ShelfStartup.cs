using OverShell.Core.Extensibility;
using OverShell.Core.Integrations;
using OverShell.Core.Shelf;

namespace OverShell.App.Hosting;

/// <summary>Explicit cold resume. Hold the same per-task leases as in-window
/// resume until the new controller has published its live IDs.</summary>
internal sealed class ShelfStartup(ShelfStore store) : IDisposable
{
    private readonly List<IDisposable> _leases = [];
    internal SavedWork[] Items { get; private set; } = [];

    internal async Task<InstanceLaunch> PrepareAsync(InstanceLaunch launch, InstanceRoots roots)
    {
        var ids = launch.ResumeSaved!;
        foreach (var id in ids.Order()) _leases.Add(store.Reserve(id));
        var index = await store.ReadAsync().ConfigureAwait(false);
        var records = ids.Select(id => index.Items.SingleOrDefault(i => i.Id == id) ?? throw new InvalidOperationException($"Saved work {id:N} not found")).ToArray();
        DirectoryHost? host = null;
        try
        {
            using var client = await LiveClient.Open(roots, new(LaunchAction.List), inventory: true).ConfigureAwait(false);
            host = client.Welcome.Directory;
        }
        catch (TimeoutException) { /* cold start without a session host */ }
        var live = host?.Instances.SelectMany(i => i.Tabs).FirstOrDefault(t => records.Any(r => r.Matches(t)));
        if (live is not null)
        {
            if (records.Length != 1) throw new InvalidOperationException("Some tasks are already live. Resume this group through Saved for later.");
            var address = live.Address;
            return new(LaunchAction.Attach, address.Instance, address.Pool, Expected: address.Generation, Links: [ProtocolRequest.FocusUrl(address.Id)]);
        }
        Items = records;
        // Older hosts don't understand Independent. Give those hosts a fresh
        // explicit address so the destination cannot overwrite Main's state.
        if (host is not null && host.Health.Capabilities?.MoveToNewWindow != true)
            launch = launch with { Name = launch.Resolve(host.Instances.Select(i => i.Name).ToArray(), true) };
        return launch;
    }

    internal Task CompleteAsync(MainWindow window) => store.SaveAsync(Items.Select((item, i) => item with
        { LastOpened = DateTimeOffset.Now, LastTabId = window.Tabs[i].Id }).ToArray());

    public void Dispose()
    {
        foreach (var lease in _leases) lease.Dispose();
        _leases.Clear();
    }
}
