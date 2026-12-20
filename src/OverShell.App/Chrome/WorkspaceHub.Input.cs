using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using OverShell.Core.Extensibility;

namespace OverShell.App.Chrome;

public partial class WorkspaceHub
{
    private ContextMenu MenuFor(FrameworkElement anchor, bool pointer = false) => new()
    {
        PlacementTarget = anchor,
        Placement = pointer ? PlacementMode.MousePoint : PlacementMode.Bottom,
        Style = (Style)FindResource("ShellContextMenu"),
    };

    private void Add(ContextMenu menu, string label, Action action, string? hint = null, bool danger = false)
    {
        var item = new MenuItem
        {
            Header = label.Replace("_", "__", StringComparison.Ordinal),
            InputGestureText = hint ?? "", Style = (Style)FindResource("ShellMenuItem"),
        };
        if (danger) item.SetResourceReference(ForegroundProperty, "Text.Danger");
        item.Click += (_, _) => { menu.IsOpen = false; Dispatcher.BeginInvoke(() => { if (IsVisible) action(); }, DispatcherPriority.Input); };
        menu.Items.Add(item);
    }
    private void Separate(ContextMenu menu) => menu.Items.Add(new Separator { Style = (Style)FindResource("MenuSeparator") });

    private void NavigationClick(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(NavigateButton);
        string? previous = null;
        foreach (var link in _links)
        {
            if (previous is not null && previous != link.Section) Separate(menu);
            previous = link.Section;
            Add(menu, link.Title, () => Navigate(link.Route), link.Subtitle ?? link.Count);
        }
        menu.IsOpen = true;
    }

    private void MoreClick(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(More);
        foreach (var id in new[] { "instance.window", "instance.new", "instance.moveTabs", "instance.temporary", "instance.closePolicy", "updates.check", "settings.change", "help.about" })
        {
            if (Main.Commands.Find(id) is not { IsEnabled: true } command) continue;
            if (id == "instance.closePolicy") Separate(menu);
            Add(menu, command.Title, () => RunCommand(command.Id), Main.HintFor(command.Id));
        }
        menu.IsOpen = true;
    }

    private void RunCommand(string id)
    {
        Exit(false);
        Main.Commands.TryExecute(id);
    }
    private void CreateClick(object sender, RoutedEventArgs e) => RunCommand("instance.window");
    private void RefreshClick(object sender, RoutedEventArgs e) { RefreshSaved(); Refresh(); }

    private void GroupClick(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(GroupButton);
        foreach (var option in Enum.GetValues<FleetGrouping>())
            Add(menu, option.ToString(), () => { _group = option; Render(true); }, option == _group ? "✓" : null);
        menu.IsOpen = true;
    }

    internal void ChooseView(string name)
    {
        Rows.ItemTemplate = (DataTemplate)FindResource($"Terminal{name}");
        ViewButton.Content = name switch { "Compact" => "\uE8EF", "Cards" => "\uECA5", _ => "\uE8FD" };
        ViewButton.ToolTip = $"{name} · Change presentation";
        if (Rows.SelectedItem is { } row) Rows.ScrollIntoView(row);
    }
    private void ViewClick(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(ViewButton);
        foreach (var name in new[] { "List", "Compact", "Cards" })
            Add(menu, name, () => ChooseView(name), ReferenceEquals(Rows.ItemTemplate, FindResource($"Terminal{name}")) ? "✓" : null);
        menu.IsOpen = true;
    }

    private void RowMenu(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject node || ItemsControl.ContainerFromElement(Rows, node) is not ListBoxItem row) return;
        Rows.SelectedItem = row.DataContext;
        ShowActions(row, true);
        e.Handled = true;
    }
    private void ShowActions(FrameworkElement anchor, bool pointer = false)
    {
        if (_managing || SelectedSpace() is not { } scope) return;
        var (host, item) = scope;
        var menu = MenuFor(anchor, pointer);
        var title = Main.CurrentSettings.Instances.Badge(host.Pool, item.Name).ListTitle(item.Name);
        Add(menu, $"Manage {title}", () => Navigate(new(HubSection.Workspace, item.Generation, host.Pool)), "Ctrl+M");
        if (host.Health.Protocol == Hosting.LiveProtocol.Major)
        {
            if (item.UiPid.HasValue) Add(menu, "Hide and keep running", () => ChangeWorkspace(host.Pool, item, false));
            Separate(menu);
            Add(menu, "End workspace…", () => ChangeWorkspace(host.Pool, item, true), "Ctrl+Shift+Del", true);
        }
        menu.IsOpen = true;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        var modifiers = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = modifiers == ModifierKeys.Control;
        var bound = modifiers == ModifierKeys.None ? null : Main.BoundHubCommand(key, modifiers);
        var browse = Search.IsKeyboardFocusWithin || ActiveList.IsKeyboardFocusWithin;
        if (key == Key.Escape || key == Key.Left && modifiers == ModifierKeys.Alt) GoBack();
        else if (key == Key.F5) RefreshClick(this, e);
        else if (key == Key.N && ctrl && Create.IsEnabled) CreateClick(this, e);
        else if (bound is "instances.dashboard" or "instances.manage" or "instances.inbox" or "instances.background" or "instances.hosts" or "shelf.manage" or "instance.switch")
        {
            if (bound == "instance.switch") RunCommand(bound);
            else Main.Commands.TryExecute(bound);
        }
        else if (key == Key.Enter && Navigation.IsKeyboardFocusWithin) FocusPage();
        else if (key == Key.F && ctrl) { _detail = false; Layout(); FocusPage(); }
        else if (IsSaved) return; // let the saved-work page handle its own keys
        else if (key == Key.I && ctrl) ToggleDetails();
        else if (key == Key.M && ctrl && !IsHosts) ManageClick(this, e);
        else if (key == Key.G && ctrl && GroupButton.IsEnabled && !IsHosts) GroupClick(this, e);
        else if (key == Key.S && ctrl && IsWorkspace && Overview.AppearanceSection.IsVisible)
            Overview.SaveAppearance.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        else if (key is >= Key.D1 and <= Key.D4 && ctrl && IsWorkspace && SelectedSpace() is not null)
        {
            ToggleDetails(true);
            Overview.SelectSection(key - Key.D1, true);
        }
        else if (key is >= Key.D1 and <= Key.D7 && modifiers == ModifierKeys.Alt && !IsHosts)
        {
            if (key == Key.D6) Navigate(new(HubSection.Background));
            else
            {
                var option = key == Key.D7 ? SavedFilter : (RadioButton)Filters.Children[key - Key.D1];
                option.IsChecked = true;
                FilterClick(option, e);
            }
        }
        else if (key == Key.Delete && modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && !IsHosts && browse && !e.IsRepeat) EndClick(this, e);
        else if ((key == Key.Apps || key == Key.F10 && modifiers == ModifierKeys.Shift) && !IsHosts && browse) ShowActions(Rows);
        else if (key == Key.Space && Rows.IsKeyboardFocusWithin) PreviewClick(this, e);
        else if (key == Key.F6 && Preview.IsVisible) Preview.ToggleFraming();
        else if (key == Key.Enter && browse) Choose(modifiers.HasFlag(ModifierKeys.Shift));
        else if (key is Key.Up or Key.Down && Search.IsKeyboardFocusWithin) WorkspaceLists.Step(ActiveList, key == Key.Down ? 1 : -1);
        else return;
        e.Handled = true;
    }
}
