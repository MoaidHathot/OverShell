using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core.Notifications;

namespace OverShell.App.Notifications;

/// <summary>One in-window toast. Clicking it focuses the tab it is about.</summary>
public sealed class Toast
{
    public required string TabId { get; init; }

    public required string Title { get; init; }

    public required string Message { get; init; }

    public string? Detail { get; init; }

    public required Brush Accent { get; init; }

    /// <summary>A blocked tab that can be answered from here: Allow / Deny buttons show (§12.17).</summary>
    public bool CanAnswer { get; init; }

    public Visibility DetailVisibility => string.IsNullOrEmpty(Detail) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility AnswerVisibility => CanAnswer ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FloatVisibility => TabId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    internal DispatcherTimer? Timer { get; set; }
}

/// <summary>
/// The in-app toast layer: an owned, non-activating window pinned to the top-right corner
/// of the terminal area. A separate HWND because nothing WPF draws inside the main window
/// can appear over the native terminal (airspace); non-activating so a toast arriving
/// while the user types never steals a keystroke. Follows the owner as it moves.
/// </summary>
public partial class ToastHost : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int MaxVisible = 4;

    private readonly Window _owner;
    private readonly FrameworkElement _anchor;
    private readonly Action<string> _focusTab;
    private bool _closed;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLongW(nint hwnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLongW(nint hwnd, int index, int value);

    public ToastHost(Window owner, FrameworkElement anchor, Action<string> focusTab)
    {
        InitializeComponent();
        Owner = owner;
        _owner = owner;
        _anchor = anchor;
        _focusTab = focusTab;
        Items.ItemsSource = Toasts;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            _ = SetWindowLongW(hwnd, GwlExStyle, GetWindowLongW(hwnd, GwlExStyle) | WsExNoActivate | WsExToolWindow);
        };

        owner.LocationChanged += OnGeometryChanged;
        owner.SizeChanged += OnGeometryChanged;
        owner.StateChanged += OnGeometryChanged;
        SizeChanged += OnGeometryChanged;
    }

    private void OnGeometryChanged(object? sender, EventArgs e) => Reposition();

    protected override void OnClosed(EventArgs e)
    {
        // A settings reload replaces the notification pipeline while its owner
        // stays open. A later resize must not try to show the retired window.
        _closed = true;
        _owner.LocationChanged -= OnGeometryChanged;
        _owner.SizeChanged -= OnGeometryChanged;
        _owner.StateChanged -= OnGeometryChanged;
        SizeChanged -= OnGeometryChanged;
        foreach (var toast in Toasts) toast.Timer?.Stop();
        Toasts.Clear();
        base.OnClosed(e);
    }

    public ObservableCollection<Toast> Toasts { get; } = [];

    /// <summary>Shows a toast for <paramref name="durationMs"/>; the oldest goes when there are too many.</summary>
    public void Show(NotificationEvent e, Brush accent, int durationMs)
    {
        var values = e.TemplateValues();
        var canAnswer = e.Kind == NotificationKind.Blocked && e.CanAnswer && AnswerTab is not null;
        Show(new Toast
        {
            TabId = e.TabId,
            Title = values["title"],
            Message = e.Message,
            Detail = e.Detail ?? e.WorkingDirectory,
            Accent = accent,
            CanAnswer = canAnswer,
        }, canAnswer ? Math.Max(durationMs, 15000) : durationMs);
    }

    /// <summary>Answers a blocked tab from a toast's button: (tab id, approve) -> taken.</summary>
    public Func<string, bool, bool>? AnswerTab { get; init; }
    public Action<string>? FloatTab { get; init; }

    private void Float_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Toast toast })
        {
            Remove(toast);
            FloatTab?.Invoke(toast.TabId);
            e.Handled = true;
        }
    }

    private void Allow_Click(object sender, RoutedEventArgs e) => Answer(sender, approve: true, e);

    private void Deny_Click(object sender, RoutedEventArgs e) => Answer(sender, approve: false, e);

    private void Answer(object sender, bool approve, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Toast toast })
        {
            if (AnswerTab?.Invoke(toast.TabId, approve) == true)
            {
                Remove(toast);
            }

            e.Handled = true;
        }
    }
    /// <summary>
    /// A line from OverShell itself rather than about a tab — what the status bar would
    /// say when a layout has no status bar (Zen). Clicking it only dismisses it.
    /// </summary>
    public void Announce(string title, string message, Brush accent, int durationMs) =>
        Show(new Toast { TabId = string.Empty, Title = title, Message = message, Accent = accent }, durationMs);

    private void Show(Toast toast, int durationMs)
    {
        if (_closed) return;
        while (Toasts.Count >= MaxVisible)
        {
            Remove(Toasts[0]);
        }

        toast.Timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(Math.Max(1000, durationMs)) };
        toast.Timer.Tick += (_, _) => Remove(toast);
        toast.Timer.Start();

        Toasts.Add(toast);
        Reposition();

        if (!IsVisible)
        {
            base.Show();
        }
    }

    /// <summary>Removes every toast about a tab — it was looked at, or closed.</summary>
    public void DismissFor(string tabId)
    {
        foreach (var toast in Toasts.Where(t => t.TabId == tabId).ToArray())
        {
            Remove(toast);
        }
    }

    private void Remove(Toast toast)
    {
        toast.Timer?.Stop();
        Toasts.Remove(toast);
        if (Toasts.Count == 0 && IsVisible)
        {
            Hide();
        }
    }

    private void Reposition()
    {
        if (Toasts.Count == 0)
        {
            return;
        }

        if (_owner.WindowState == WindowState.Minimized || !_owner.IsVisible || !_anchor.IsLoaded)
        {
            if (IsVisible)
            {
                Hide();
            }

            return;
        }

        // The anchor's top-right in screen pixels, back to DIPs for Left/Top.
        var source = PresentationSource.FromVisual(_anchor);
        if (source?.CompositionTarget is null)
        {
            return;
        }

        var topRight = _anchor.PointToScreen(new Point(_anchor.ActualWidth, 0));
        var dip = source.CompositionTarget.TransformFromDevice.Transform(topRight);
        Left = dip.X - Width;
        Top = dip.Y;

        if (!IsVisible)
        {
            base.Show();
        }
    }

    private void Toast_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Toast toast })
        {
            Remove(toast);
            if (toast.TabId.Length > 0)
            {
                _focusTab(toast.TabId);
            }

            e.Handled = true;
        }
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Toast toast })
        {
            Remove(toast);
            e.Handled = true;
        }
    }
}
