using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OverShell.Core.Extensibility;
using static OverShell.App.Chrome.WorkspaceMenus;

namespace OverShell.App.Chrome;

public partial class WorkspaceHub
{
    private void NavigationClick(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(NavigateButton);
        string? previous = null;
        foreach (var link in _links)
        {
            if (previous is not null && previous != link.Section) Separate(menu);
            previous = link.Section;
            Add(menu, link.Title, () => Navigate(link.Route), link.Subtitle ?? link.Count, glyph: link.Glyph).ToolTip = link.Tooltip;
        }
        menu.IsOpen = true;
    }

    private void MoreClick(object sender, RoutedEventArgs e)
    {
        var menu = MenuFor(More);
        foreach (var id in new[] { "instance.switch", "instance.new", "instance.temporary", "updates.check", "settings.change", "help.keys", "help.about" })
        {
            if (Main.Commands.Find(id) is not { IsEnabled: true } command) continue;
            if (id == "updates.check") Separate(menu);
            Add(menu, command.Title, () => RunCommand(command.Id), Main.HintFor(command.Id));
        }
        var here = Main.CurrentSettings.Instances.Badge(_directory.CurrentPool, _directory.CurrentName).ListTitle(_directory.CurrentName);
        if (Main.HostConnected)
        {
            Separate(menu);
            Add(menu, $"Current workspace  ·  {here}", null);
            if (Main.Commands.Find("instance.moveTabs") is { IsEnabled: true }) Add(menu, "Move tabs to workspace…", () => RunCommand("instance.moveTabs"));
            if (Main.Commands.Find("instance.closePolicy") is { IsEnabled: true }) Add(menu, "Close behavior…", () => RunCommand("instance.closePolicy"));
        }
        menu.IsOpen = true;
    }

    private void RunCommand(string id)
    {
        if (_managing || Main.Commands.Find(id)?.IsEnabled != true) return;
        Exit(false);
        Main.Commands.TryExecute(id);
    }
    private void CreateClick(object sender, RoutedEventArgs e) => RunCommand("instance.window");
    private void RefreshClick(object sender, RoutedEventArgs e) { if (IsHistory) History.Refresh(); RefreshSaved(); Refresh(); }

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
        ViewIcon.Text = name switch { "Compact" => "\uE8EF", "Cards" => "\uECA5", _ => "\uE8FD" };
        ViewLabel.Text = $"{name}  ▾";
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
        var browse = Search.IsKeyboardFocusWithin || ActiveList.IsKeyboardFocusWithin;
        var altFree = Main.CurrentSettings.Keys.AltFree;
        if (_keys.Handle(key, modifiers, out var bound))
        {
            if (bound is "instance.switch" or "help.keys") RunCommand(bound);
            else if (bound is not null) Main.Commands.TryExecute(bound);
        }
        else if (key == Key.Escape || key == Key.Left && !altFree && modifiers == ModifierKeys.Alt) GoBack();
        else if (key == Key.F5) RefreshClick(this, e);
        else if (key == Key.N && ctrl && Create.IsEnabled) CreateClick(this, e);
        else if (key == Key.B && ctrl)
        {
            if (!ShowRail) NavigationClick(this, e);
            else if (Navigation.IsKeyboardFocusWithin) FocusPage();
            else if (Navigation.SelectedItem is { } link && Navigation.ItemContainerGenerator.ContainerFromItem(link) is ListBoxItem item) item.Focus();
            else Navigation.Focus();
        }
        else if (key == Key.Enter && Navigation.IsKeyboardFocusWithin) FocusPage();
        else if (key == Key.F && ctrl) { if (_detail) ToggleDetails(); else FocusPage(); }
        else if (IsCollection) return; // let History and Saved work handle their own keys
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
        else if (key is >= Key.D1 and <= Key.D7 && modifiers == (altFree ? ModifierKeys.Control | ModifierKeys.Shift : ModifierKeys.Alt) && !IsHosts)
        {
            if (key == Key.D6) Navigate(new(HubSection.Background), query: Search.Text);
            else
            {
                var option = key == Key.D7 ? SavedFilter : (RadioButton)Filters.Children[key - Key.D1];
                option.IsChecked = true;
                FilterClick(option, e);
            }
        }
        else if (key == Key.Delete && modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && !IsHosts && browse && !e.IsRepeat) EndClick(this, e);
        else if ((key == Key.Apps || key == Key.F10 && modifiers == ModifierKeys.Shift) && !IsHosts && browse) ShowActions(Rows);
        else if (key == Key.Space && modifiers == ModifierKeys.None && Rows.IsKeyboardFocusWithin) PreviewClick(this, e);
        else if (key == Key.F6 && Preview.IsVisible) Preview.ToggleFraming();
        else if (key == Key.Enter && browse) Choose(modifiers.HasFlag(ModifierKeys.Shift));
        else if (key is Key.Up or Key.Down && Search.IsKeyboardFocusWithin) WorkspaceLists.Step(ActiveList, key == Key.Down ? 1 : -1);
        else return;
        e.Handled = true;
    }
}
