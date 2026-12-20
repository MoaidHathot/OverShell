using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>
/// The Dashboard view: one card per tab, with faithful read-only terminal previews. A
/// single click on a card or its open button goes to that tab in the terminal view.
/// </summary>
public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        Cards.ItemContainerGenerator.ItemsChanged += (_, _) => InvalidatePreviews();
        Cards.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 0) return;
            var columns = Math.Max(1, Math.Floor(e.NewSize.Width / 450));
            CardWidth = Math.Clamp(Math.Floor(e.NewSize.Width / columns) - 17, 180, 720);
            CardHeight = Math.Clamp(Math.Round(CardWidth * 0.54) + 92, 265, 450);
            InvalidatePreviews();
        };
    }

    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(DashboardView), new PropertyMetadata(420d));
    public static readonly DependencyProperty CardHeightProperty = DependencyProperty.Register(nameof(CardHeight), typeof(double), typeof(DashboardView), new PropertyMetadata(300d));
    public double CardWidth { get => (double)GetValue(CardWidthProperty); private set => SetValue(CardWidthProperty, value); }
    public double CardHeight { get => (double)GetValue(CardHeightProperty); private set => SetValue(CardHeightProperty, value); }

    public static readonly DependencyProperty PreviewSettingsProperty = DependencyProperty.Register(nameof(PreviewSettings), typeof(DashboardSettings), typeof(DashboardView), new PropertyMetadata(new DashboardSettings()));
    public DashboardSettings PreviewSettings { get => (DashboardSettings)GetValue(PreviewSettingsProperty); set => SetValue(PreviewSettingsProperty, value); }

    internal void InvalidatePreviews() => InvalidatePreviews(Cards);
    private static void InvalidatePreviews(DependencyObject root)
    {
        if (root is TerminalPreviewControl preview) preview.InvalidatePlacement();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) InvalidatePreviews(VisualTreeHelper.GetChild(root, i));
    }

    public IEnumerable? Tabs
    {
        get => Cards.ItemsSource;
        set => Cards.ItemsSource = value;
    }

    /// <summary>The user wants to work in this tab: switch to the terminal view on it.</summary>
    public event Action<TerminalTab>? OpenRequested;

    public event Action<TerminalTab, FrameworkElement>? HoverRequested;
    public event Action<TerminalTab>? HoverEnded;

    private void Card_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TerminalTab tab } card) HoverRequested?.Invoke(tab, card);
    }

    private void Card_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TerminalTab tab }) HoverEnded?.Invoke(tab);
    }

    internal void EnsureVisible(TerminalTab tab)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (Cards.ItemContainerGenerator.ContainerFromItem(tab) is FrameworkElement element) element.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TerminalTab tab })
        {
            return;
        }

        e.Handled = true;
        OpenRequested?.Invoke(tab);
    }

    private void Frame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: TerminalTab tab } && Cards.ItemContainerGenerator.ContainerFromItem(tab) is ContentPresenter presenter &&
            presenter.ContentTemplate.FindName("PreviewBody", presenter) is TerminalPreviewControl preview) preview.ToggleFraming();
        e.Handled = true;
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TerminalTab tab })
        {
            OpenRequested?.Invoke(tab);
            e.Handled = true;
        }
    }
}
