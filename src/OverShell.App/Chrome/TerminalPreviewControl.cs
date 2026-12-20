using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.App.Terminal;
using OverShell.App.Terminal.WindowsTerminal;
using OverShell.Core.Previews;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Read-only preview with the same content-aware framing on native and styled paths.</summary>
public sealed class TerminalPreviewControl : FrameworkElement
{
    public static readonly DependencyProperty TabProperty = DependencyProperty.Register(nameof(Tab), typeof(TerminalTab), typeof(TerminalPreviewControl), new PropertyMetadata(null, Changed));
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(DashboardSettings), typeof(TerminalPreviewControl), new PropertyMetadata(new DashboardSettings(), Changed));
    private static readonly DependencyPropertyKey BackendPropertyKey = DependencyProperty.RegisterReadOnly(nameof(Backend), typeof(string), typeof(TerminalPreviewControl), new PropertyMetadata("starting"));
    public static readonly DependencyProperty BackendProperty = BackendPropertyKey.DependencyProperty;
    private static readonly DependencyPropertyKey FrameActionPropertyKey = DependencyProperty.RegisterReadOnly(nameof(FrameAction), typeof(string), typeof(TerminalPreviewControl), new PropertyMetadata("Read"));
    public static readonly DependencyProperty FrameActionProperty = FrameActionPropertyKey.DependencyProperty;
    private static readonly DependencyPropertyKey FrameLabelPropertyKey = DependencyProperty.RegisterReadOnly(nameof(FrameLabel), typeof(string), typeof(TerminalPreviewControl), new PropertyMetadata("Full grid"));
    public static readonly DependencyProperty FrameLabelProperty = FrameLabelPropertyKey.DependencyProperty;
    private readonly DispatcherTimer _retry;
    private TerminalTab? _source;
    private Window? _owner;
    private ScrollViewer? _scroll;
    private ITerminalPreview? _mirror;
    private StyledPreviewSource? _styled;
    private bool _draw;
    private PreviewFraming? _framing;
    private PreviewLayout _layout;
    private bool _placementDirty = true;
    private bool _listening;
    private bool _textDemand;
    private DispatcherOperation? _placementUpdate;

    public TerminalPreviewControl()
    {
        Focusable = false;
        _retry = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _retry.Tick += (_, _) => UpdatePlacement();
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => Stop();
        SizeChanged += (_, _) => InvalidatePlacement();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Release(); else InvalidatePlacement(); };
    }

    public TerminalTab? Tab { get => (TerminalTab?)GetValue(TabProperty); set => SetValue(TabProperty, value); }
    public DashboardSettings Settings { get => (DashboardSettings)GetValue(SettingsProperty); set => SetValue(SettingsProperty, value); }
    public string Backend => (string)GetValue(BackendProperty);
    public string FrameAction => (string)GetValue(FrameActionProperty);
    public string FrameLabel => (string)GetValue(FrameLabelProperty);
    internal PreviewLayout Framed => _layout;
    private PreviewFraming Framing => _framing ?? Settings.Framing;

    internal void ToggleFraming()
    {
        _framing = FrameAction == "Read" ? PreviewFraming.Readable : PreviewFraming.Fit;
        InvalidatePlacement();
    }
    internal bool HasDemand { get; private set; }
    internal bool HasDrawing => _styled?.Image is not null;

    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (TerminalPreviewControl)d;
        if (e.Property == SettingsProperty || e.NewValue is null) control._framing = null;
        control.Stop();
        if (control.IsLoaded) control.Start();
        control.InvalidateVisual();
    }

    private void Start()
    {
        if (_listening) return;
        _source = Tab;
        _owner = Window.GetWindow(this);
        for (DependencyObject? parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is ScrollViewer scroll) { _scroll = scroll; break; }
        if (_source is not null) _source.PropertyChanged += SourceChanged;
        if (_owner is not null)
        {
            _owner.SizeChanged += OwnerSizeChanged;
            _owner.StateChanged += OwnerStateChanged;
            _owner.DpiChanged += OwnerDpiChanged;
            _owner.IsVisibleChanged += OwnerVisibleChanged;
        }
        if (_scroll is not null) _scroll.ScrollChanged += ScrollChanged;
        LayoutUpdated += OnLayoutUpdated;
        _listening = true;
        InvalidatePlacement();
    }

    private void Stop()
    {
        _placementUpdate?.Abort();
        _placementUpdate = null;
        Release();
        if (_source is not null) _source.PropertyChanged -= SourceChanged;
        if (_owner is not null)
        {
            _owner.SizeChanged -= OwnerSizeChanged;
            _owner.StateChanged -= OwnerStateChanged;
            _owner.DpiChanged -= OwnerDpiChanged;
            _owner.IsVisibleChanged -= OwnerVisibleChanged;
        }
        if (_scroll is not null) _scroll.ScrollChanged -= ScrollChanged;
        LayoutUpdated -= OnLayoutUpdated;
        _source = null;
        _owner = null;
        _scroll = null;
        _listening = false;
    }

    internal void InvalidatePlacement()
    {
        _placementDirty = true;
        if (IsLoaded && _placementUpdate?.Status != DispatcherOperationStatus.Pending)
            _placementUpdate = Dispatcher.BeginInvoke(() =>
            {
                _placementUpdate = null;
                if (_placementDirty) UpdatePlacement();
            }, DispatcherPriority.Loaded);
    }

    private void OwnerSizeChanged(object sender, SizeChangedEventArgs e) => InvalidatePlacement();
    private void OnLayoutUpdated(object? sender, EventArgs e) { if (_placementDirty) UpdatePlacement(); }
    private void OwnerStateChanged(object? sender, EventArgs e) { if (_owner?.WindowState == WindowState.Minimized) Release(); else InvalidatePlacement(); }
    private void OwnerDpiChanged(object sender, DpiChangedEventArgs e) => InvalidatePlacement();
    private void OwnerVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) { if (_owner?.IsVisible != true) Release(); else InvalidatePlacement(); }
    private void ScrollChanged(object sender, ScrollChangedEventArgs e) => InvalidatePlacement();
    private void SourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TerminalTab.ScreenText) && Backend == "text" && HasDemand) InvalidatePlacement();
    }

    private void UpdatePlacement()
    {
        _placementDirty = false;
        if (!_listening || !IsVisible || ActualWidth <= 0 || ActualHeight <= 0 || _owner is not { IsVisible: true } owner || owner.WindowState == WindowState.Minimized || _source is not { } tab)
        {
            Release();
            return;
        }
        var rectangle = TransformToAncestor(owner).TransformBounds(new Rect(RenderSize));
        var clip = Rect.Intersect(rectangle, new Rect(0, 0, owner.ActualWidth, owner.ActualHeight));
        if (_scroll is { } scroll)
        {
            var presenter = WindowsTerminalSurface.FindDescendant<ScrollContentPresenter>(scroll);
            var viewport = presenter is not null ? presenter.TransformToAncestor(owner).TransformBounds(new Rect(presenter.RenderSize))
                : scroll.TransformToAncestor(owner).TransformBounds(new Rect(scroll.RenderSize));
            clip.Intersect(viewport);
        }
        if (clip.IsEmpty || clip.Width < 1 || clip.Height < 1) { Release(); return; }
        if (!HasDemand) InvalidateVisual();
        HasDemand = true;
        var mode = Settings.EffectiveMode;
        if (mode == "auto" && tab.Surface.Capabilities.HasFlag(SurfaceCapabilities.LivePreview))
        {
            _mirror ??= tab.Surface.CreatePreview(new WindowInteropHelper(owner).Handle);
            var scale = PresentationSource.FromVisual(owner)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
            // A failed native attempt must not tear down a working fallback on
            // every retry. Switch consumers only after the mirror is usable.
            if (_mirror is not null && _styled is null && Framing != PreviewFraming.Fit) UseFrame(tab, draw: false);
            var destination = Position(_styled?.Content ?? default, rectangle);
            var visible = clip;
            if (_layout.Focused) visible.Intersect(Rect.Inflate(rectangle, -_layout.Padding, -_layout.Padding));
            if (visible.IsEmpty || visible.Width < 1 || visible.Height < 1) { Release(); return; }
            if (_mirror is not null && _mirror.Update(Rect.Transform(destination, scale), Rect.Transform(visible, scale), 6 * scale.M11))
            {
                if (Framing == PreviewFraming.Fit) ReleaseStyled();
                else UseFrame(tab, draw: false);
                ReleaseText();
                _retry.Stop();
                SetBackend("live");
                return;
            }
            _mirror?.Dispose();
            _mirror = null;
            _retry.Start(); // a new/recreated swap chain may become ready after the first frame
        }
        else _retry.Stop();

        if (mode != "text" && tab.Surface.Capabilities.HasFlag(SurfaceCapabilities.StyledPreview))
        {
            ReleaseText();
            UseFrame(tab, draw: true);
            Position(_styled!.Content, rectangle);
            SetBackend("styled");
        }
        else
        {
            ReleaseStyled();
            if (!_textDemand)
            {
                tab.AddTextPreviewReader();
                _textDemand = true;
                // Don't request another snapshot from an empty snapshot's own notification.
                if (tab.ScreenRows.Count == 0) tab.RequestScreen();
            }
            SetBackend("text");
            var rows = tab.ScreenRows;
            var used = rows.Count;
            while (used > 0 && string.IsNullOrWhiteSpace(rows[used - 1])) used--;
            var right = rows.Count > 0 ? rows.Max(line => line.AsSpan().TrimEnd().Length) : 0;
            var w = Math.Max(right, tab.Grid.Columns);
            var h = Math.Max(rows.Count, tab.Grid.Rows);
            Position(new(w, h, w * 8, h * 17, right, used, tab.AlternateScreen), rectangle);
        }
        InvalidateVisual();
    }

    private void UseFrame(TerminalTab tab, bool draw)
    {
        if (_draw != draw) ReleaseStyled();
        _draw = draw;
        _styled ??= StyledPreviewSource.Acquire(tab, Settings.EffectiveInterval, DrawingChanged, draw);
    }

    private Rect Position(PreviewContent content, Rect bounds)
    {
        _layout = PreviewLayout.Calculate(content, bounds.Width, bounds.Height, Framing);
        var image = _layout.Image;
        var readable = content.Rows > 0 && image.Height / content.Rows >= 15;
        var action = Framing == PreviewFraming.Readable || _layout.Focused && readable ? "Fit grid" : "Read";
        var label = _layout.Cropped ? "Recent output" : _layout.Focused ? "Zoomed output" : "Full grid";
        if (FrameAction != action) SetValue(FrameActionPropertyKey, action);
        if (FrameLabel != label) SetValue(FrameLabelPropertyKey, label);
        return _layout.Focused ? new Rect(bounds.X + image.Left, bounds.Y + image.Top, image.Width, image.Height) : bounds;
    }

    private void SetBackend(string value)
    {
        if (Backend == value) return;
        SetValue(BackendPropertyKey, value);
        InvalidateVisual();
    }
    private void DrawingChanged()
    {
        // The first live measurement completes inside Acquire, and is already
        // used by the current placement. Don't schedule another capture if
        // only the padding is visible and we release that lease immediately.
        if (_styled is not null) InvalidatePlacement();
    }
    private void ReleaseStyled() { _styled?.Release(DrawingChanged); _styled = null; }
    private void ReleaseText() { if (_textDemand) _source?.RemoveTextPreviewReader(); _textDemand = false; }
    private void Release()
    {
        var hadContent = _mirror is not null || _styled is not null || _textDemand;
        HasDemand = false;
        _retry.Stop();
        _mirror?.Dispose();
        _mirror = null;
        _layout = default;
        ReleaseStyled();
        ReleaseText();
        if (hadContent) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (Tab is not { } tab || ActualWidth <= 0 || ActualHeight <= 0) return;
        var bounds = new Rect(RenderSize);
        context.PushClip(new RectangleGeometry(bounds, 6, 6));
        context.DrawRectangle(tab.Background, null, bounds);
        if (_layout.Focused) context.PushClip(new RectangleGeometry(Rect.Inflate(bounds, -_layout.Padding, -_layout.Padding)));
        var fit = _layout.Image;
        if (HasDemand && _mirror is null && _styled?.Image is { } image)
        {
            if (fit.Scale > 0) context.DrawImage(image, new Rect(fit.Left, fit.Top, fit.Width, fit.Height));
        }
        else if (HasDemand && Backend == "text" && fit.Scale > 0)
        {
            var text = new FormattedText(string.Join('\n', tab.ScreenRows), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface((FontFamily)FindResource("Font.Mono"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 13, tab.Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip) { LineHeight = 17 };
            context.PushTransform(new TranslateTransform(fit.Left, fit.Top));
            context.PushTransform(new ScaleTransform(fit.Scale, fit.Scale));
            context.DrawText(text, new Point());
            context.Pop();
            context.Pop();
        }
        if (_layout.Focused) context.Pop();
        context.Pop();
    }
}
