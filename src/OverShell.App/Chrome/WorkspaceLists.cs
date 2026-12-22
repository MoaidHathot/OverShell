using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core.Extensibility;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

internal sealed record TerminalRow(DirectoryTab Tab, string Section, InstanceBadge Badge, string Connection, string Age, bool Narrow, bool Disconnected)
{
    // A directory entry grants no screen access. Only a surface already owned by
    // this renderer can supply a preview, and only an explicit card requests it.
    public TerminalTab? Local { get; init; }
    public DashboardSettings? PreviewSettings { get; init; }
    public string RemoteSummary => $"{Connection}  ·  {Tab.Directory ?? Tab.Project ?? Tab.Address.Instance}";
    public string Address => $"{(Tab.Address.Pool is null ? "" : Tab.Address.Pool + "/")}{(WorkspaceIdentity.Generated(Tab.Address.Instance) ? Badge.ListTitle(Tab.Address.Instance) : Tab.Address.Instance)}:{Tab.Hint}";
    public WorkspaceMark Mark => WorkspaceMark.For(Badge, Tab.Address.Pool, Tab.Address.Instance);
    public string Title => string.IsNullOrEmpty(Tab.Alias) ? Tab.Label : $"{Tab.Label}   @{Tab.Alias}";
    public string Detail => string.Join("  ·  ", new[] { Narrow ? Address : null, Narrow && Disconnected ? "Background" : null, Tab.Harness ?? "Shell", Tab.Message ?? Tab.Directory ?? Tab.Project }.Where(s => !string.IsNullOrWhiteSpace(s)));
    public string StateLabel => Tab.State switch { "Blocked" => "Waiting", "Unknown" => Tab.Harness is null ? "Shell" : "Unknown", _ => Tab.State };
    public string Summary => $"{Address} · {Title} · {StateLabel} {Age}\n{Connection} · {Tab.Harness ?? "Shell"} · PID {Tab.ProcessId?.ToString() ?? "—"} · {Tab.Address.Id}\n{Tab.Directory}\n{Tab.Message}".Trim();
    public Visibility AddressVisibility => Narrow ? Visibility.Collapsed : Visibility.Visible;
    public override string ToString() => Summary;
}

internal static class WorkspaceLists
{
    internal static string Count(int count, string noun, string? plural = null) => $"{count} {(count == 1 ? noun : plural ?? noun + "s")}";

    internal static string Elapsed(TimeSpan elapsed) => elapsed.TotalDays >= 1 ? $"{(int)elapsed.TotalDays}d {elapsed.Hours}h"
        : elapsed.TotalHours >= 1 ? $"{(int)elapsed.TotalHours}h {elapsed.Minutes}m" : elapsed.TotalMinutes >= 1 ? $"{(int)elapsed.TotalMinutes}m" : "<1m";

    internal static string Age(DirectoryTab tab, DateTimeOffset now) =>
        (tab.State == "Working" ? tab.WorkingSince : tab.Waiting || tab.Attention ? tab.WaitingSince : null) is { } since ? Elapsed(now - since) : "";

    internal static void Step(ListBox list, int delta)
    {
        if (list.Items.Count == 0) return;
        list.SelectedIndex = Math.Clamp(list.SelectedIndex + delta, 0, list.Items.Count - 1);
        list.ScrollIntoView(list.SelectedItem);
    }

    // The directory can change while the operator reads it. Restore by live ID,
    // never label or row number. Ignore queued callbacks for superseded views.
    internal static void Replace<T>(ListBox list, T[] items, string? group, Func<T, bool> selected, bool preserve, bool selectFirst = true, double? restoreOffset = null) where T : class
    {
        var offset = restoreOffset ?? (preserve ? Viewer(list)?.VerticalOffset : null);
        var focused = list.IsKeyboardFocusWithin;
        var view = new ListCollectionView(items);
        if (group is not null) view.GroupDescriptions.Add(new PropertyGroupDescription(group));
        list.ItemsSource = view;
        list.SelectedItem = items.FirstOrDefault(selected) ?? (selectFirst ? view.Cast<T>().FirstOrDefault() : null);
        if (offset is null && list.SelectedItem is { } item) list.ScrollIntoView(item);
        if (offset is null && !focused) return;
        list.Dispatcher.InvokeAsync(() =>
        {
            if (!list.IsVisible || list.ItemsSource != view) return;
            if (offset is { } y) Viewer(list)?.ScrollToVerticalOffset(y);
            if (focused && (list.IsKeyboardFocusWithin || System.Windows.Input.Keyboard.FocusedElement is null) &&
                list.SelectedItem is { } current && list.ItemContainerGenerator.ContainerFromItem(current) is ListBoxItem row) row.Focus();
        }, DispatcherPriority.Loaded);
    }

    internal static ScrollViewer? Viewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Viewer(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
}
