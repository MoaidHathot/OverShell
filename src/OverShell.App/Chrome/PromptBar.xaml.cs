using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.IO;
using OverShell.App.Input;
using OverShell.Core.Input;
using OverShell.Core.Settings;

namespace OverShell.App.Chrome;

/// <summary>Who a prompt goes to.</summary>
public enum PromptTarget
{
    Active,
    Agents,
    Blocked,
    Group,
    All,
}

internal sealed record ComposerPreview(string Body, string Address, PromptRecipient[] Recipients, string? Error);

/// <summary>Preview a route and submit one draft. Queues and delivery receipts
/// belong to the workspace so they remain available after a bar is hidden.</summary>
public partial class PromptBar : UserControl
{
    private readonly PromptHistory _history = new();
    private readonly ObservableCollection<PromptAttachment> _attachments = [];
    private readonly ClipboardWorkQueue _clipboard = new();
    private readonly TransferFileStore _files = new(Core.AppPaths.ClipboardDir);
    private bool _sending;
    private int _clipboardFailures;
    private IReadOnlyList<Snippet> _snippets = [];
    private PromptTarget _target;
    private DeliveryMode _mode;
    private ComposerPreview? _preview;

    public PromptBar()
    {
        InitializeComponent();
        AttachmentItems.ItemsSource = _attachments;
        _attachments.CollectionChanged += (_, _) =>
        {
            AttachmentPanel.Visibility = _attachments.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            RefreshPreview();
        };
        AttachmentPanel.Visibility = Visibility.Collapsed;
        SizeChanged += (_, _) => Layout();
        IsVisibleChanged += (_, _) => { if (IsVisible) RefreshPreview(); };
        Layout();
        Input.CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste,
            (_, e) => { e.Handled = true; PasteFromClipboard(); },
            (_, e) => { e.CanExecute = true; e.Handled = true; }));
        ClipboardReader = asFiles => ClipboardAccess.RetryAsync(() => Clipboard.GetDataObject() is { } data
            ? TerminalClipboard.Read(data, _files, asFiles, materializeImage: true)
            : TransferContent.Empty);
    }

    public Func<PromptDraft, PromptTarget, bool>? SendRequested { get; set; }
    internal Func<PromptDraft, PromptTarget, DeliveryMode, PromptRecipient[], bool>? DeliveryRequested { get; set; }
    internal Func<string, PromptTarget, ComposerPreview>? PreviewRequested { get; set; }
    internal Func<PromptTarget, int>? TargetCount { get; set; }
    internal Action? OutboxRequested { get; set; }

    internal Func<bool, Task<TransferContent>> ClipboardReader { get; set; }
    internal Task ClipboardIdle => _clipboard.Completion;
    public IReadOnlyList<PromptAttachment> Attachments => _attachments;
    public IReadOnlyList<PromptDraft> HistoryEntries => _history.Entries;
    public string TransferErrorText => TransferError.Text;

    public event Action? HideRequested;

    public string RouteText => _preview?.Address ?? "";

    private PromptRecipient? _boundDraft;
    internal void PrepareQuestion(PromptRecipient recipient, string text)
    {
        _boundDraft = recipient;
        SelectedTarget = PromptTarget.Active;
        Text = text;
        RefreshPreview();
    }

    private void Input_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TransferError == null) return;
        if (Input.Text.Length == 0) _boundDraft = null;
        TransferError.Visibility = Visibility.Collapsed;
        RefreshPreview();
    }

    public PromptTarget SelectedTarget
    {
        get => _target;
        set { _target = value; TransferError.Visibility = Visibility.Collapsed; Layout(); }
    }

    public DeliveryMode SelectedDelivery
    {
        get => _mode;
        set { _mode = value; TransferError.Visibility = Visibility.Collapsed; Layout(); }
    }

    private static (string Label, string Icon) Audience(PromptTarget target) => target switch
    {
        PromptTarget.Agents => ("All agents", "\uE716"), PromptTarget.Blocked => ("Agents needing you", "\uE7BA"),
        PromptTarget.Group => ("This tab’s group", "\uE8FD"), PromptTarget.All => ("Every tab", "\uE737"),
        _ => ("Active tab", "\uE756")
    };

    internal static (string Label, string Icon, string Hint) ModeInfo(DeliveryMode mode) => mode switch
    {
        DeliveryMode.SendNow => ("Send now", "\uE724", "Submit immediately"),
        DeliveryMode.QueueNext => ("Queue next", "\uE8FD", "Agent inbox or local wait"),
        DeliveryMode.Draft => ("Draft", "\uE70F", "Paste without Enter"),
        _ => ("When ready", "\uE823", "Wait for idle agents")
    };

    private void Layout()
    {
        var compact = ActualWidth < 720;
        var mini = ActualWidth < 465;
        var tiny = ActualWidth < 355;
        Grid.SetRow(Recipients, compact ? 1 : 0);
        Grid.SetColumn(Recipients, compact ? 0 : 1);
        Grid.SetColumnSpan(Recipients, compact ? 3 : 1);
        Recipients.Margin = compact ? new(0, 5, 0, 0) : new(8, 0, 4, 0);
        TargetIcon.Visibility = ModeIcon.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        OutboxLabel.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        TargetLabel.MaxWidth = tiny ? 68 : mini ? 103 : 148;
        TargetLabel.Text = Audience(_target).Label;
        TargetIcon.Text = Audience(_target).Icon;
        ModeLabel.Text = ModeInfo(_mode).Label;
        ModeIcon.Text = ModeInfo(_mode).Icon;
        Delivery.ToolTip = ModeInfo(_mode).Hint + " (F3)";
        Hint.Text = compact ? "Write a message…" : "Write a message…   @tab or #group to address";
        SendLabel.Visibility = mini ? Visibility.Collapsed : Visibility.Visible;
        RefreshPreview();
    }

    internal void SetPending(int count)
    {
        Pending.Text = count.ToString();
        Pending.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(Outbox, $"Message outbox · {count} pending");
    }

    private string Describe(PromptRecipient tab) => tab.Route(_mode) switch
    {
        DeliveryAction.Wait when tab.Native && !tab.Listening => "Waiting for bridge",
        DeliveryAction.Wait => "Wait locally",
        DeliveryAction.Queue => "OpenCode inbox",
        DeliveryAction.Steer => "OpenCode steer",
        DeliveryAction.Draft => "Paste only",
        DeliveryAction.Reject => "Unavailable · use Inbox",
        _ => "Terminal input"
    };

    internal void RefreshPreview()
    {
        Hint.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (PreviewRequested == null) return;
        _preview = PreviewRequested(Input.Text, _target);
        if (_boundDraft is { } bound && (_preview.Recipients is not [var one] || !bound.SameConversation(one)))
            _preview = _preview with { Error = $"Return to {bound.Label} or clear this draft to change recipients" };
        var targets = _preview.Recipients;
        var waiting = targets.Count(t => t.Route(_mode) == DeliveryAction.Wait);
        var rejected = targets.Count(t => t.Route(_mode) == DeliveryAction.Reject);
        var summary = targets.Length == 1 ? $"{targets[0].Label}  ·  {(targets[0].IsAgent ? targets[0].State.ToString() : "Shell")}  ·  {Describe(targets[0])}" :
            $"{targets.Length} recipients" + (waiting > 0 ? $"  ·  {waiting} will wait" : "") + (rejected > 0 ? $"  ·  {rejected} unavailable" : "");
        if (_mode == DeliveryMode.QueueNext && targets.Any(t => !t.Native) && !(targets.Length == 1 && waiting == 1)) summary += "  ·  Local fallback";
        if (_preview.Address.Length > 0 && targets.Length > 1) summary = _preview.Address[2..] + "  ·  " + summary;
        Route.Text = _preview.Error ?? summary;
        Route.SetResourceReference(ForegroundProperty, _preview.Error != null || rejected > 0 ? "State.Warning" : "Text.Secondary");
        Recipients.ToolTip = _preview.Error ?? "View recipients (F6)\n" + string.Join("\n", targets.Take(12).Select(t => $"{t.Label}  ·  {(t.IsAgent ? t.State : "Shell")}  ·  {Describe(t)}"));
        TargetLabel.Text = _preview.Address.Length > 0 ? "Addressed" : Audience(_target).Label;
        SendLabel.Text = _mode switch { DeliveryMode.Draft => "Draft", DeliveryMode.QueueNext => "Queue", _ => "Send" };
        BtnSend.ToolTip = $"{SendLabel.Text} · Enter to apply, Shift+Enter for a new line";
        AutomationProperties.SetName(BtnSend, SendLabel.Text);
        BtnSend.IsEnabled = !_sending && _preview.Error == null && (!string.IsNullOrWhiteSpace(_preview.Body) || Attachments.Count != 0);
    }

    private ContextMenu Menu(Button button)
    {
        var menu = WorkspaceMenus.MenuFor(button);
        button.ContextMenu = menu;
        menu.Placement = PlacementMode.Top;
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible && Window.GetWindow(this)?.IsActive == true) Input.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
        return menu;
    }

    private void TargetClick(object sender, RoutedEventArgs e)
    {
        var menu = Menu(Target);
        foreach (var choice in Enum.GetValues<PromptTarget>())
        {
            var (label, icon) = Audience(choice);
            WorkspaceMenus.Add(menu, label, () => SelectedTarget = choice, TargetCount?.Invoke(choice).ToString(), glyph: choice == _target ? "\uE73E" : icon);
        }
        menu.IsOpen = true;
    }

    private void DeliveryClick(object sender, RoutedEventArgs e)
    {
        var menu = Menu(Delivery);
        foreach (var choice in Enum.GetValues<DeliveryMode>())
        {
            var (label, icon, detail) = ModeInfo(choice);
            WorkspaceMenus.Add(menu, label, () => SelectedDelivery = choice, detail, glyph: choice == _mode ? "\uE73E" : icon);
        }
        menu.IsOpen = true;
    }

    private void RecipientsClick(object sender, RoutedEventArgs e)
    {
        RefreshPreview();
        var menu = Menu(Recipients);
        if (_preview?.Error is { } error) WorkspaceMenus.Add(menu, error, null);
        foreach (var recipient in _preview?.Recipients ?? [])
            WorkspaceMenus.Add(menu, recipient.Label, null, $"{(recipient.IsAgent ? recipient.State : "Shell")} · {Describe(recipient)}", glyph: "\uE77B");
        menu.IsOpen = true;
    }

    private void OutboxClick(object sender, RoutedEventArgs e) => OutboxRequested?.Invoke();

    private void ComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key == Key.F2) TargetClick(Target, e);
        else if (e.Key == Key.F3) DeliveryClick(Delivery, e);
        else if (e.Key == Key.F4) OutboxRequested?.Invoke();
        else if (e.Key == Key.F6) RecipientsClick(Recipients, e);
        else if (e.Key == Key.Escape) HideRequested?.Invoke();
        else return;
        e.Handled = true;
    }

    public string Text
    {
        get => Input.Text;
        set => Input.Text = value;
    }

    /// <summary>Prompts sent this session, oldest first — for Up/Down in the box and for diagnostics.</summary>
    public IReadOnlyList<string> History => _history.Entries.Select(d => d.Text).ToArray();

    public void SetSnippets(IReadOnlyList<Snippet> snippets)
    {
        _snippets = snippets;
        BtnSnippets.IsEnabled = snippets.Count > 0;
        BtnSnippets.ToolTip = snippets.Count > 0 ? $"{snippets.Count} snippet(s) from snippets.jsonc" : "No snippets — add some to snippets.jsonc";
    }

    public void FocusInput()
    {
        Input.Focus();
        Input.CaretIndex = Input.Text.Length;
    }

    internal bool HasDraft => _attachments.Count != 0 || !string.IsNullOrWhiteSpace(Input.Text);
    public PromptDraft CaptureDraft() => new(Input.Text, _attachments.Select(a => a.Path));

    public void AttachFiles(IEnumerable<string> paths)
    {
        // Validate the entire incoming list before changing the draft.
        var files = paths.Select(path => Path.GetFullPath(path)).ToArray();
        foreach (var path in files)
        {
            if (!_attachments.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase)))
                _attachments.Add(new PromptAttachment(path));
        }
    }

    internal void ApplyTransfer(TransferContent content)
    {
        if (content.ApplicationPaste) throw new InvalidOperationException("Prompt attachments must be materialized before delivery.");
        AttachFiles(content.Files);
        if (content.Text.Length > 0)
        {
            var start = Input.SelectionStart;
            Input.SelectedText = content.Text;
            Input.Select(start + content.Text.Length, 0);
        }

        TransferError.Text = string.Empty;
        TransferError.Visibility = Visibility.Collapsed;
    }

    public void PasteFromClipboard(bool asFiles = false) =>
        _clipboard.Enqueue(async () => ApplyTransfer(await ClipboardReader(asFiles)), error =>
        {
            _clipboardFailures++;
            ShowTransferError(error);
        });

    internal bool TryClipboardCommand(string command)
    {
        if (!Input.IsKeyboardFocusWithin) return false;
        switch (command.ToLowerInvariant())
        {
            case "clipboard.paste": PasteFromClipboard(); return true;
            case "clipboard.pastefiles": PasteFromClipboard(asFiles: true); return true;
            case "clipboard.copy":
            case "clipboard.copyifselection": ApplicationCommands.Copy.Execute(null, Input); return true;
            default: return false;
        }
    }

    /// <summary>Waits for an in-flight paste, sends one snapshot, and clears only an accepted draft.</summary>
    public void Send() => _ = SendAsync();

    public async Task SendAsync()
    {
        if (_sending) return;
        if (_boundDraft != null)
        {
            RefreshPreview();
            if (_preview?.Error != null) return;
        }
        _sending = true;
        BtnSend.IsEnabled = false;
        var expected = _preview?.Recipients ?? [];
        var target = SelectedTarget;
        var delivery = SelectedDelivery;
        var failuresBefore = _clipboardFailures;
        try
        {
            Task pending;
            do { pending = _clipboard.Completion; await pending; } while (pending != _clipboard.Completion);
            if (_clipboardFailures != failuresBefore) return;
            var draft = CaptureDraft();
            if (draft.IsEmpty) return;
            if (!(DeliveryRequested?.Invoke(draft, target, delivery, expected) ?? SendRequested?.Invoke(draft, target) ?? false)) return;
            _history.Record(draft);
            Input.Clear();
            _attachments.Clear();
            TransferError.Text = string.Empty;
            TransferError.Visibility = Visibility.Collapsed;
        }
        catch (Exception e) { ShowTransferError(e); }
        finally { _sending = false; BtnSend.IsEnabled = true; RefreshPreview(); }
    }

    private void ShowTransferError(Exception error)
    {
        TransferError.Text = error.Message;
        TransferError.Visibility = Visibility.Visible;
    }

    internal void RecallHistory(bool previous)
    {
        var draft = previous ? _history.Previous(CaptureDraft()) : _history.Next();
        if (draft is null) return;
        Input.Text = draft.Text;
        _attachments.Clear();
        AttachFiles(draft.Files);
        Input.CaretIndex = Input.Text.Length;
    }

    private void Attach_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Attach files", Filter = "All files (*.*)|*.*", Multiselect = true, CheckFileExists = true, DereferenceLinks = false };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) AttachFiles(dialog.FileNames);
        Input.Focus();
    }

    private void RemoveAttachment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PromptAttachment attachment }) RemoveAttachment(attachment);
    }

    public bool RemoveAttachment(PromptAttachment attachment) => _attachments.Remove(attachment);

    private void Transfer_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        try { e.Effects = TerminalClipboard.CanRead(e.Data) ? CopyEffect(e.AllowedEffects) : DragDropEffects.None; }
        catch { e.Effects = DragDropEffects.None; }
    }

    private void Transfer_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = CopyEffect(e.AllowedEffects);
        if (e.Effects == DragDropEffects.None) return;
        try
        {
            var content = TerminalClipboard.Read(e.Data, _files, materializeImage: true);
            if (content.IsEmpty) { e.Effects = DragDropEffects.None; return; }
            var index = Input.GetCharacterIndexFromPoint(e.GetPosition(Input), snapToText: true);
            if (index >= 0) Input.Select(index, 0);
            ApplyTransfer(content);
            Input.Focus();
        }
        catch (Exception error) { e.Effects = DragDropEffects.None; ShowTransferError(error); }
    }

    private static DragDropEffects CopyEffect(DragDropEffects allowed) => allowed.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy
        : allowed.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.None;

    private void Input_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Return when (Keyboard.Modifiers & ModifierKeys.Shift) == 0:
                e.Handled = true;
                Send();
                break;

            case Key.Escape:
                e.Handled = true;
                HideRequested?.Invoke();
                break;

            // History only when the caret cannot move within the text, so multi-line editing keeps its arrows.
            case Key.Up when _history.Entries.Count > 0 && Input.GetLineIndexFromCharacterIndex(Input.CaretIndex) == 0:
                e.Handled = true;
                RecallHistory(previous: true);
                break;

            case Key.Down when _history.IsBrowsing && Input.GetLineIndexFromCharacterIndex(Input.CaretIndex) == Input.LineCount - 1:
                e.Handled = true;
                RecallHistory(previous: false);
                break;
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e) => Send();

    private void Hide_Click(object sender, RoutedEventArgs e) => HideRequested?.Invoke();

    private void Snippets_Click(object sender, RoutedEventArgs e)
    {
        if (_snippets.Count == 0)
        {
            return;
        }

        var menu = new ContextMenu
        {
            Style = (Style)FindResource("ShellContextMenu"),
            PlacementTarget = BtnSnippets,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
        };
        var itemStyle = (Style)FindResource("ShellMenuItem");

        foreach (var snippet in _snippets)
        {
            var item = new MenuItem
            {
                Header = snippet.Name,
                Style = itemStyle,
                ToolTip = snippet.Description ?? snippet.Text,
                DataContext = new MenuAccent((System.Windows.Media.Brush)FindResource("Accent.Base")),
            };
            var captured = snippet;
            item.Click += (_, _) =>
            {
                Input.Text = captured.Text;
                FocusInput();
            };
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    /// <summary>Binding shim so the shared menu item template can show a dot.</summary>
    private sealed record MenuAccent(System.Windows.Media.Brush Accent);
}

public sealed record PromptAttachment(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : Path;
}
