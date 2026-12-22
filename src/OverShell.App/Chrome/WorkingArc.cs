using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace OverShell.App.Chrome;

/// <summary>The open ring on a working terminal. Only its render transform moves;
/// the dot, label and terminal layout stay still. The template owns visibility.</summary>
public sealed class WorkingArc : Shape
{
    private const int PeriodMs = 2400;
    private static readonly Geometry Arc = Geometry.Parse("M7,0.75 A6.25,6.25 0 1 1 0.75,7");
    private static readonly DoubleAnimation Turn = MakeTurn();
    private static readonly DependencyProperty AnimationsProperty = DependencyProperty.Register(
        "Animations", typeof(bool), typeof(WorkingArc), new PropertyMetadata(false, MotionChanged));
    private static readonly DependencyProperty ContrastProperty = DependencyProperty.Register(
        "Contrast", typeof(bool), typeof(WorkingArc), new PropertyMetadata(false, MotionChanged));

    private readonly RotateTransform _rotation = new();
    private Window? _owner;
    private ScrollContentPresenter? _viewport;
    private Rect? _lastBounds;

    protected override Geometry DefiningGeometry => Arc;

    public WorkingArc()
    {
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = _rotation;
        SetResourceReference(AnimationsProperty, SystemParameters.ClientAreaAnimationKey);
        SetResourceReference(ContrastProperty, SystemParameters.HighContrastKey);
        Loaded += (_, _) => Watch();
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => Watch();
        DataContextChanged += (_, _) =>
        {
            // The context bar can switch between two working tabs without
            // changing visibility. Pick up the new tab's phase in that case.
            if (_owner is null) return;
            Stop();
            Watch();
        };
    }

    private static DoubleAnimation MakeTurn()
    {
        var turn = new DoubleAnimation
        {
            By = 360, Duration = TimeSpan.FromMilliseconds(PeriodMs), RepeatBehavior = RepeatBehavior.Forever,
        };
        Timeline.SetDesiredFrameRate(turn, 30);
        turn.Freeze();
        return turn;
    }

    private static void MotionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((WorkingArc)d).Watch();

    private void Watch()
    {
        var owner = IsLoaded && IsVisible && (bool)GetValue(AnimationsProperty) && !(bool)GetValue(ContrastProperty)
            ? Window.GetWindow(this) : null;
        if (owner == _owner) return;
        Stop();
        if (owner is null) return;
        _owner = owner;
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollContentPresenter viewport) { _viewport = viewport; break; }
        owner.StateChanged += WindowChanged;
        owner.LocationChanged += WindowChanged;
        owner.DpiChanged += WindowChanged;
        LayoutUpdated += CheckBounds;
        CheckBounds(null, EventArgs.Empty);
    }

    private void Stop()
    {
        if (_owner is null) return;
        _owner.StateChanged -= WindowChanged;
        _owner.LocationChanged -= WindowChanged;
        _owner.DpiChanged -= WindowChanged;
        LayoutUpdated -= CheckBounds;
        _owner = null;
        _viewport = null;
        _lastBounds = null;
        Rotate(false);
    }

    private void WindowChanged(object? sender, EventArgs e)
    {
        _lastBounds = null;
        CheckBounds(sender, e);
    }

    private void CheckBounds(object? sender, EventArgs e)
    {
        if (_owner is not { IsVisible: true } owner || owner.WindowState == WindowState.Minimized || !IsVisible ||
            VisualTreeHelper.GetParent(this) is not FrameworkElement parent || !owner.IsAncestorOf(this))
        {
            _lastBounds = null;
            Rotate(false);
            return;
        }

        // A scrolled-away tab is still IsVisible. Measure the unrotated slot
        // so the animation never wakes itself at a viewport edge.
        var origin = parent.TranslatePoint((Point)VisualTreeHelper.GetOffset(this), owner);
        var bounds = new Rect(origin, RenderSize);
        bounds.Intersect(new Rect(owner.RenderSize));
        if (_viewport is { } clip && owner.IsAncestorOf(clip))
            bounds.Intersect(new Rect(clip.TranslatePoint(default, owner), clip.RenderSize));
        if (_lastBounds == bounds) return;
        _lastBounds = bounds;
        Rotate(bounds.Width > 0 && bounds.Height > 0 && PresentationSource.FromVisual(owner) is not null &&
            WindowWorkArea.OnScreen(owner, bounds));
    }

    private void Rotate(bool moving)
    {
        if (_rotation.HasAnimatedProperties == moving) return;
        if (!moving)
        {
            _rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            _rotation.Angle = 0;
            return;
        }

        // Different tabs start at different angles, including after a batch
        // reconnect. Multiple views of the same tab share the same phase.
        var offset = DataContext is TerminalTab tab ? (uint)tab.Id.GetHashCode(StringComparison.Ordinal) : 0;
        _rotation.Angle = (Environment.TickCount64 + offset) % PeriodMs * 360d / PeriodMs;
        _rotation.BeginAnimation(RotateTransform.AngleProperty, Turn);
    }
}
