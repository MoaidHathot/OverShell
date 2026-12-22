using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using OverShell.App.Chrome;
using OverShell.Core.Blocks;

namespace OverShell.App.Blocks;

/// <summary>A float is an inset in the existing window. Native backgrounds are parked, never covered by WPF.</summary>
internal sealed class BlockFloat : Grid, IDisposable
{
    private readonly FloatingBackdrop _backdrop;
    private readonly Canvas _canvas = new();
    private readonly Border _frame;
    private readonly Placement _placement;
    private Rect _bounds;

    public BlockFloat(Window owner, FrameworkElement content, TerminalTab? source, Placement placement, Rect initial, Action dismiss,
        bool drawBackdrop = true, double dimAmount = .29)
    {
        _bounds = initial;
        _placement = placement;
        SetZIndex(this, 50);
        _backdrop = new(owner);
        _backdrop.SetSource(source, null);
        if (drawBackdrop)
        {
            Children.Add(_backdrop);
            var dim = new Border { Background = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Clamp(dimAmount, 0, 1)), 0, 0, 0)) };
            dim.MouseLeftButtonDown += (_, e) => { e.Handled = true; dismiss(); };
            Children.Add(dim);
        }
        Children.Add(_canvas);
        var panel = new DockPanel();
        var grip = new Thumb { Cursor = Cursors.SizeNWSE, Width = 20, Height = 12, HorizontalAlignment = HorizontalAlignment.Right, ToolTip = "Drag to resize" };
        grip.SetResourceReference(StyleProperty, "Block.Corner");
        grip.DragDelta += (_, e) =>
        {
            _bounds.Width = Math.Max(240, _bounds.Width + e.HorizontalChange);
            _bounds.Height = Math.Max(130, _bounds.Height + e.VerticalChange);
            Refit();
        };
        var move = new Thumb { Height = 12, Cursor = Cursors.SizeAll, ToolTip = "Drag to move" };
        move.SetResourceReference(StyleProperty, "Block.Handle");
        move.DragDelta += (_, e) => { _bounds.Offset(e.HorizontalChange, e.VerticalChange); Refit(); };
        move.DragCompleted += (_, _) =>
        {
            if (_bounds.Left < 18) _bounds.X = 0;
            if (ActualWidth - _bounds.Right < 18) _bounds.X = ActualWidth - _bounds.Width;
            if (_bounds.Top < 18) _bounds.Y = 0;
            if (ActualHeight - _bounds.Bottom < 18) _bounds.Y = ActualHeight - _bounds.Height;
            Refit();
        };
        BlockControls.Dock(panel, move, Dock.Top);
        BlockControls.Dock(panel, grip, Dock.Bottom);
        panel.Children.Add(content);
        _frame = new Border { Child = panel, CornerRadius = new(10), BorderThickness = new(1), ClipToBounds = true };
        _frame.SetResourceReference(Border.BorderBrushProperty, "Accent.Muted");
        _frame.SetResourceReference(Border.BackgroundProperty, "Surface.Chrome");
        _canvas.Children.Add(_frame);
        SizeChanged += (_, _) => Refit();
    }

    public Rect Bounds => _bounds;

    private void Refit()
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        if (_bounds.IsEmpty || _bounds.Width < 1)
        {
            var w = Math.Min(ActualWidth, Math.Max(290, ActualWidth * Placement.Fraction(_placement.Width)));
            var h = Math.Min(ActualHeight, Math.Max(150, ActualHeight * Placement.Fraction(_placement.Height)));
            _bounds = new((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
        }
        _bounds = FloatingPlacement.SnapToPixels(FloatingPlacement.Constrain(_bounds, RenderSize), VisualTreeHelper.GetDpi(this));
        Canvas.SetLeft(_frame, _bounds.Left);
        Canvas.SetTop(_frame, _bounds.Top);
        _frame.Width = _bounds.Width;
        _frame.Height = _bounds.Height;
        _backdrop.SetHole(new Rect(_bounds.X, _bounds.Y, _bounds.Width, _frame.Height));
    }

    public void Dispose() => _backdrop.Dispose();
}
