using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OverShell.Core.Search;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

public sealed record TabPreviewChip(string Text, bool Current = false, bool Inserted = false, bool Outer = false);

/// <summary>One row in the palette. <see cref="Invoke"/> runs after the window has closed.</summary>
public sealed class PaletteItem
{
    public required string Title { get; init; }

    public string? Detail { get; init; }

    /// <summary>Right-aligned hint: a key chord, or a tab's Alt+N.</summary>
    public string? Hint { get; init; }

    /// <summary>An ephemeral selection address, separate from the tab's displayed name and runtime ID.</summary>
    public int? Number { get; init; }
    public Visibility NumberVisibility => Number is null ? Visibility.Collapsed : Visibility.Visible;
    public IReadOnlyList<TabPreviewChip>? TabPreview { get; init; }
    public Visibility TabPreviewVisibility => TabPreview == null ? Visibility.Collapsed : Visibility.Visible;
    public bool CurrentPosition => TabPreview != null && Preferred;

    public string? Glyph { get; init; }

    public Brush? Dot { get; init; }

    /// <summary>Extra text the fuzzy search also matches on (working directory, harness, state).</summary>
    public string? Keywords { get; init; }

    /// <summary>Lower-case state name for the <c>@state</c> filter; null for commands.</summary>
    public string? State { get; init; }

    /// <summary>Project name for the <c>#project</c> filter; null for commands.</summary>
    public string? Project { get; init; }

    /// <summary>A terminal mirrored in full while this row is selected; takes precedence over text.</summary>
    public TerminalTab? PreviewTab { get; init; }

    /// <summary>Optional text preview for non-terminal picker rows.</summary>
    public Func<string?>? Preview { get; init; }

    public required Action Invoke { get; init; }

    public Action? AlternateInvoke { get; init; }

    /// <summary>Runs when the row becomes the selection - a live preview (the palette picker); never for a closed window.</summary>
    public Action? Selected { get; init; }

    /// <summary>Selected first when the list opens or the filter changes, if it is in the list: the current value.</summary>
    public bool Preferred { get; init; }

    public Visibility DotVisibility => Dot is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility GlyphVisibility => Dot is null && !string.IsNullOrEmpty(Glyph) ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>
    /// The icon font for a Fluent glyph (the Private Use Area, U+E000-F8FF), the UI font for
    /// anything else - a PUA code point in the UI font is an empty box.
    /// </summary>
    public FontFamily GlyphFont => (FontFamily)Application.Current.FindResource(
        !string.IsNullOrEmpty(Glyph) && Glyph[0] >= '\uE000' && Glyph[0] <= '\uF8FF' ? "Font.Icons" : "Font.Ui");
    public Visibility DetailVisibility => string.IsNullOrEmpty(Detail) ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>
/// The command palette and tab switcher, and the one-line input box (rename): an owned,
/// activated window rather than a <c>Popup</c>, because the terminal's native child HWND
/// holds Win32 focus and a popup never takes it (DESIGN.md §12.7, spike 3). Closing hands
/// focus back through <see cref="Closed"/>, where the owner refocuses its terminal.
/// </summary>
public partial class PaletteWindow : Window
{
    private const double ListWidth = 620;
    private const double PreviewWidth = 620;
    private readonly WindowWorkArea? _monitor;

    private readonly Func<PaletteQuery, IReadOnlyList<PaletteItem>> _source;
    private readonly Action<string>? _accept;
    private readonly DispatcherTimer _previewTimer;
    private bool _closing;
    private bool _literalQuery;
    private PaletteItem? _selectionAnnounced;

    /// <summary>Set before Closed; the chosen action runs afterwards, once focus traffic has settled.</summary>
    public bool Accepted { get; private set; }

    /// <summary>Optional live context, recomputed when the source or query refreshes.</summary>
    public Func<string?>? ContextSource { get; set; }
    internal Action? EmptyEnter { get; set; }

    internal bool CanInvokeAlternate => List.SelectedItem is PaletteItem { AlternateInvoke: not null };
    internal bool InvokeAlternate()
    {
        if (List.SelectedItem is not PaletteItem { AlternateInvoke: { } action }) return false;
        CloseOnce(action);
        return true;
    }

    /// <summary>What Enter does: closes and runs the selected row's action.</summary>
    internal bool InvokeSelected()
    {
        if (List.SelectedItem is not PaletteItem item) return false;
        CloseOnce(item.Invoke);
        return true;
    }

    private PaletteWindow(Window owner, Func<PaletteQuery, IReadOnlyList<PaletteItem>> source, Action<string>? accept)
    {
        InitializeComponent();
        Owner = owner;
        _monitor = WindowWorkArea.Read(owner);
        _source = source;
        _accept = accept;

        // Only extension-provided text needs polling here. Terminal previews own their
        // visible-consumer lifecycle and share renderer frames or styled snapshots.
        _previewTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _previewTimer.Tick += (_, _) => UpdatePreview();

        Deactivated += (_, _) => CloseOnce(restoreOwner: false);
        Loaded += (_, _) => { Input.Focus(); Input.CaretIndex = Input.Text.Length; Place(); };
        Closed += (_, _) => _previewTimer.Stop();
    }

    /// <summary>Opens the search palette. <paramref name="initial"/> seeds the box (<c>&gt;</c> for commands).</summary>
    public static PaletteWindow Show(Window owner, string initial, Func<PaletteQuery, IReadOnlyList<PaletteItem>> source, DashboardSettings? previewSettings = null)
    {
        var window = new PaletteWindow(owner, source, accept: null);
        if (previewSettings is not null) window.ApplyPreviewSettings(previewSettings);
        if (initial.Length == 0) window.Refresh();
        else window.Input.Text = initial; // TextChanged populates the list synchronously.
        window.Place();
        ChromeRendering.Show(window);
        return window;
    }

    /// <summary>
    /// A picker over a fixed list (recently closed tabs, saved sessions): the same window
    /// with its own glyph and empty-list text; the text typed filters the list the way the
    /// switcher does, through <paramref name="source"/>.
    /// </summary>
    public static PaletteWindow Picker(Window owner, string glyph, string emptyText, Func<PaletteQuery, IReadOnlyList<PaletteItem>> source,
        bool literalQuery = false, string? context = null, string? filterHint = null)
    {
        var window = new PaletteWindow(owner, source, accept: null) { _promptGlyph = glyph, _emptyText = emptyText, _literalQuery = literalQuery };
        if (filterHint != null)
        {
            window.FilterHint.Text = filterHint;
            System.Windows.Automation.AutomationProperties.SetName(window.Input, filterHint);
        }
        window.SetContext(context);
        window.Refresh();
        window.Place();
        ChromeRendering.Show(window);
        return window;
    }

    /// <summary>
    /// A question with a few answers: the question stands where the search text would be,
    /// read-only; arrows and Enter choose, Esc or clicking away is the first answer that
    /// changes nothing (the caller puts the safe answer last and treats "closed" as it).
    /// </summary>
    public static PaletteWindow Ask(Window owner, string glyph, string question, IReadOnlyList<PaletteItem> answers)
    {
        var window = new PaletteWindow(owner, _ => answers, accept: null) { _promptGlyph = glyph, _emptyText = string.Empty };
        window.Input.Text = question;
        window.Input.IsReadOnly = true;
        window.Input.CaretBrush = Brushes.Transparent;
        window.Input.Cursor = System.Windows.Input.Cursors.Arrow;
        window._fixedQuery = true;
        window.Refresh();
        window.Place();
        ChromeRendering.Show(window);
        return window;
    }

    private bool _fixedQuery;

    private string? _promptGlyph;
    private string? _emptyText;

    public void SetContext(string? text)
    {
        TxtContext.Text = text ?? string.Empty;
        TxtContext.ToolTip = text;
        TxtContext.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Refresh a live source, retaining a selected row when it still exists.</summary>
    public void RefreshItems()
    {
        Refresh(List.SelectedItem as PaletteItem);
    }

    internal void ApplyPreviewSettings(DashboardSettings settings) => TerminalPreview.Settings = settings;

    /// <summary>Opens a single-line prompt; Enter calls <paramref name="accept"/> with the text.</summary>
    public static PaletteWindow Prompt(Window owner, string prompt, string initial, Action<string> accept)
    {
        var window = new PaletteWindow(owner, _ => [], accept);
        window.TxtPrompt.Text = "\uE70F"; // pencil
        window.List.Visibility = Visibility.Collapsed;
        window.TxtEmpty.Text = prompt;
        window.TxtEmpty.Visibility = Visibility.Visible;
        window.Input.Text = initial;

        // SizeToContent measures once at Show; content changed after InitializeComponent
        // must be laid out first or the last line is clipped by its own margin.
        window.UpdateLayout();
        window.Place();
        ChromeRendering.Show(window);
        window.Input.SelectAll();
        return window;
    }

    /// <summary>Just below the tab strip, centred on the owner — where the eye already is. Re-run when the width changes.</summary>
    private void Place()
    {
        if (Owner is not { } owner)
        {
            return;
        }

        var preview = Preview.Visibility == Visibility.Visible;
        var desired = preview ? Math.Clamp(owner.ActualWidth * 0.9, 910, 1120) : ListWidth;
        if (_monitor is { } monitor)
        {
            var hasContext = TxtContext.Visibility == Visibility.Visible;
            var bounds = monitor.Picker(desired, 520 + (hasContext ? 120 : 0));
            Width = bounds.Width;
            Left = bounds.X;
            Top = bounds.Y;
            List.MaxHeight = Math.Clamp(bounds.Height - (hasContext ? 220 : 100), 70, 420);
            Preview.MinHeight = Math.Min(List.MaxHeight, 300);
            Preview.MaxHeight = List.MaxHeight;
        }
        else
        {
            Width = desired;
            Left = owner.Left + ((owner.ActualWidth - Width) / 2);
            Top = owner.Top + 72;
        }
        PreviewColumn.Width = new GridLength(preview ? Math.Clamp(Math.Min(Width - 305, Width * 0.55), 0, PreviewWidth) : 0);
    }

    private void Refresh(PaletteItem? selected = null)
    {
        if (ContextSource is { } context) SetContext(context());
        if (_accept is not null)
        {
            return;
        }

        var query = _fixedQuery ? PaletteQuery.Parse(string.Empty) : _literalQuery
            ? new PaletteQuery(false, Input.Text.Trim(), null, null) : PaletteQuery.Parse(Input.Text);
        var items = _source(query);
        List.ItemsSource = items;
        List.SelectedItem = (selected is null ? null : items.FirstOrDefault(i => selected.PreviewTab is { } tab
            ? ReferenceEquals(i.PreviewTab, tab) : i.Title == selected.Title)) ?? items.FirstOrDefault(i => i.Preferred) ?? items.FirstOrDefault();
        TxtEmpty.Text = _emptyText ?? (query.CommandsMode ? "No matching command" : "No matching tab");
        TxtEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtPrompt.Text = _promptGlyph ?? (query.CommandsMode ? "\uE756" : "\uE721"); // command prompt / search

        var preview = items.Any(i => i.PreviewTab is not null || i.Preview is not null);
        Preview.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        if (IsLoaded)
        {
            Place();
        }

        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_closing) return;
        var selected = List.SelectedItem as PaletteItem;

        // Once per row that becomes the selection: a refresh both changes the selection and
        // updates the preview, and the text preview's timer calls back here as well.
        if (!ReferenceEquals(selected, _selectionAnnounced))
        {
            _selectionAnnounced = selected;
            selected?.Selected?.Invoke();
        }

        TerminalPreview.Tab = selected?.PreviewTab;
        FrameBar.Visibility = TerminalPreview.Visibility = selected?.PreviewTab is not null ? Visibility.Visible : Visibility.Collapsed;
        if (selected is { PreviewTab: null, Preview: { } preview })
        {
            var text = preview() ?? string.Empty;
            TxtPreview.Text = text.Length == 0 ? "(reading…)" : text;
            TextScroller.Visibility = Visibility.Visible;
            _previewTimer.Start();
        }
        else
        {
            TxtPreview.Text = string.Empty;
            TextScroller.Visibility = Visibility.Collapsed;
            _previewTimer.Stop();
        }
    }

    internal Diagnostics.InteractionProbe? Timings { get; set; }
    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        using var timing = Timings?.Begin(Core.Extensibility.Interaction.PaletteFilter);
        Refresh();
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    private void Frame_Click(object sender, RoutedEventArgs e) => TerminalPreview.ToggleFraming();

    private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F6 when TerminalPreview.Tab is not null && Keyboard.Modifiers == ModifierKeys.None:
                TerminalPreview.ToggleFraming();
                e.Handled = true;
                break;
            case Key.Escape:
                e.Handled = true;
                CloseOnce();
                break;

            case Key.Return:
                e.Handled = true;
                if (_accept is { } accept)
                {
                    var text = Input.Text;
                    CloseOnce(() => accept(text));
                }
                else if (List.SelectedItem is PaletteItem item)
                {
                    CloseOnce(item.Invoke);
                }
                else EmptyEnter?.Invoke();

                break;

            case Key.Down:
                e.Handled = true;
                Move(1);
                break;

            case Key.Up:
                e.Handled = true;
                Move(-1);
                break;

            case Key.PageDown:
                e.Handled = true;
                Move(8);
                break;

            case Key.PageUp:
                e.Handled = true;
                Move(-8);
                break;
        }
    }

    private void List_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (List.SelectedItem is PaletteItem item)
        {
            CloseOnce(item.Invoke);
        }
    }

    private void Move(int delta)
    {
        if (List.Items.Count == 0)
        {
            return;
        }

        List.SelectedIndex = Math.Clamp(List.SelectedIndex + delta, 0, List.Items.Count - 1);
        List.ScrollIntoView(List.SelectedItem);
    }

    /// <summary>
    /// Close exactly once, then run the chosen action after the window is gone — so the
    /// action's own focus changes (a new tab, a rename) are not undone by the palette's
    /// closing focus traffic.
    /// </summary>
    private void CloseOnce(Action? then = null, bool restoreOwner = true)
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Accepted = then is not null;
        var owner = Owner;
        var returnFocus = restoreOwner && IsActive;
        Close();
        // With several top-level terminal windows, WPF may activate the main window
        // instead of this palette's owner. Explicit dismissal returns to its own window;
        // dismissal by deactivation respects wherever the user clicked.
        if (returnFocus && owner is not null) WindowChromeInterop.ActivateLocal(owner);

        if (then is not null)
        {
            Dispatcher.BeginInvoke(then, DispatcherPriority.Input);
        }
    }

    /// <summary>
    /// Closing deactivates the window, and Deactivated would close it again: a direct
    /// <see cref="Window.Close"/> from the owner must set the flag too.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        var returnToOwner = !_closing && IsActive;
        var owner = Owner;
        _closing = true;
        base.OnClosing(e);
        if (e.Cancel) { _closing = false; return; }
        _previewTimer.Stop();
        TerminalPreview.Tab = null; // detach the native visual before its destination HWND is destroyed
        if (returnToOwner && owner is not null)
        {
            // Direct programmatic Close has no CloseOnce action to restore activation.
            // A replacement picker may already have opened by the time this runs.
            Dispatcher.BeginInvoke(() =>
            {
                if (owner.IsVisible && !Application.Current.Windows.OfType<Window>().Any(w => w.IsActive && !ReferenceEquals(w, owner))) owner.Activate();
            }, DispatcherPriority.Input);
        }
    }
}
