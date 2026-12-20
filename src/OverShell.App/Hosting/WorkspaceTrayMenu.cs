using System.ComponentModel;
using System.Runtime.InteropServices;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Hosting;

/// <summary>A short-lived native popup on the host notification STA. Keep the
/// snapshot with the menu so a renamed or replaced workspace can't be substituted.</summary>
internal sealed class WorkspaceTrayMenu : IDisposable
{
    internal sealed record Item(string Label, DirectoryInstance Workspace, InstanceOperation? Operation);
    private readonly List<Item> _items = [];
    private nint _menu;
    internal IReadOnlyList<Item> Items => _items;

    public WorkspaceTrayMenu(DirectoryHost directory, InstanceSettings identities)
    {
        _menu = CreatePopupMenu();
        if (_menu == 0) throw new Win32Exception();
        try
        {
            var workspaces = directory.Instances.OrderBy(i => i.UiPid.HasValue).ThenBy(i => i.Name).ToArray();
            Append(0x0003, 0, $"OverShell · {directory.Pool ?? "default"} · {workspaces.Count(i => i.UiPid is null)} in background");
            Append(0x0800, 0, null);
            foreach (var item in workspaces)
            {
                var label = item.UiPid.HasValue ? "Show" : "Reconnect";
                Add(new($"{label} {Display(item)}\t{item.Tabs.Count} terminal{(item.Tabs.Count == 1 ? "" : "s")}", item, null));
            }
            Append(0x0800, 0, null);
            foreach (var item in workspaces.Where(i => i.UiPid.HasValue)) Add(new($"Disconnect {Display(item)} · keep running", item, InstanceOperation.Disconnect));
            foreach (var item in workspaces.Where(i => i.UiPid is null)) Add(new($"End workspace {Display(item)}…", item, InstanceOperation.Terminate));

            // The native menu interprets ampersands and tabs as formatting.
            string Display(DirectoryInstance item) => identities.Badge(directory.Pool, item.Name).ListTitle(item.Name)
                .Replace("&", "&&", StringComparison.Ordinal).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }
        catch { Dispose(); throw; }
    }

    private void Add(Item item)
    {
        _items.Add(item);
        Append(0, (nuint)_items.Count, item.Label);
    }

    private void Append(uint flags, nuint id, string? label)
    {
        if (!AppendMenuW(_menu, flags, id, label)) throw new Win32Exception();
    }

    internal Item? Pick(nint window)
    {
        if (!GetCursorPos(out var pos)) return null;
        _ = SetForegroundWindow(window);
        // Right mouse button, return the command ID instead of posting WM_COMMAND.
        var selected = TrackPopupMenuEx(_menu, 0x0102, pos.X, pos.Y, window, 0);
        _ = PostMessageW(window, 0, 0, 0);
        return selected > 0 && selected <= _items.Count ? _items[selected - 1] : null;
    }

    public void Dispose()
    {
        if (_menu != 0) DestroyMenu(_menu);
        _menu = 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? label);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint reserved);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);
}
