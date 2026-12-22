using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OverShell.Core.Input;

namespace OverShell.App.Chrome;

public partial class MessageOutbox : Window
{
    internal sealed record Row(PromptDelivery Item)
    {
        public string Recipient => Item.Recipient.Label;
        public string Time => Item.Created.LocalDateTime.ToString("HH:mm");
        public string Mode => PromptBar.ModeInfo(Item.Mode).Label;
        public string Icon => PromptBar.ModeInfo(Item.Mode).Icon;
        public string Preview => Item.Draft.Text.ReplaceLineEndings(" ") + (Item.Draft.Files.Count is > 0 and var n ? $"  ·  {n} attachment{(n == 1 ? "" : "s")}" : "");
        public bool Pending => Item.Pending;
        public bool Problem => Item.State is DeliveryState.Failed or DeliveryState.Unconfirmed;
        public bool Delivered => Item.State is DeliveryState.Sent or DeliveryState.Delivered or DeliveryState.Drafted;
        public string State => Item.State switch
        {
            DeliveryState.Waiting => "Waiting", DeliveryState.Submitting => "Sending…", DeliveryState.Queued => "Queued · OpenCode",
            DeliveryState.Cancelling => "Cancelling…", _ => Item.State.ToString()
        };
        public string Detail => $"{Recipient}  ·  {Item.Detail}";
        public override string ToString() => $"{Recipient}, {Mode}, {State}";
    }

    private readonly PromptOutbox _queue;
    private PromptDelivery? _editing;
    private bool _refreshing;
    private PromptDelivery? Current => (Rows.SelectedItem as Row)?.Item;

    internal MessageOutbox(Window owner, PromptOutbox queue)
    {
        _queue = queue;
        Owner = owner;
        InitializeComponent();
        WindowWorkArea.Read(owner)?.Fit(this);
        SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(this);
        Loaded += (_, _) => { Refresh(); Rows.Focus(); };
        queue.Changed += Refresh;
        Closed += (_, _) =>
        {
            queue.Changed -= Refresh;
            if (_editing != null) queue.EndEdit(_editing, null, DateTimeOffset.Now);
        };
    }

    private void Filter(object sender, RoutedEventArgs e) => Refresh();
    private void Refresh()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var selected = _editing ?? Current;
            var all = _queue.Items.Reverse().Select(i => new Row(i)).ToArray();
            var visible = all.Where(r => All.IsChecked == true || Pending.IsChecked == true && r.Pending || Issues.IsChecked == true && r.Problem).ToArray();
            WorkspaceLists.Replace(Rows, visible, null, row => row.Item == selected, selected != null);
            Summary.Text = $"{_queue.PendingCount} pending  ·  {all.Length} recent  ·  This workspace window";
            Empty.Text = all.Length == 0 ? "Messages you send from the composer will appear here." : "No messages in this view.";
            Empty.Visibility = visible.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdateActions();
        }
        finally { _refreshing = false; }
    }

    private void Selected(object sender, SelectionChangedEventArgs e) { if (!_refreshing) UpdateActions(); }
    private void UpdateActions()
    {
        var editing = _editing != null;
        var item = _editing ?? Current;
        Details.Visibility = item == null ? Visibility.Collapsed : Visibility.Visible;
        // Keep the themed list enabled. WPF's disabled ListBox template paints
        // the system window colour, which is white even on a dark palette.
        Rows.IsHitTestVisible = Filters.IsHitTestVisible = !editing;
        KeyboardNavigation.SetTabNavigation(Rows, editing ? KeyboardNavigationMode.None : KeyboardNavigationMode.Once);
        KeyboardNavigation.SetTabNavigation(Filters, editing ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        Rows.Focusable = !editing;
        Rows.Opacity = Filters.Opacity = editing ? .78 : 1;
        Edit.Visibility = CancelMessage.Visibility = !editing && item?.CanEdit == true ? Visibility.Visible : Visibility.Collapsed;
        Editor.Visibility = Save.Visibility = Back.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        Save.IsEnabled = item is { State: DeliveryState.Editing or DeliveryState.Queued };
        Guide.Text = editing ? "Ctrl+Enter  Save" : item?.CanEdit == true ? "F2  Edit    Del  Cancel" : "Esc  Close";
        Description.Text = editing && item?.State == DeliveryState.Queued ? "OpenCode still has this message. Saving replaces it only if the original can be cancelled."
            : item?.Detail ?? "";
        Description.ToolTip = Description.Text;
    }

    private void EditClick(object sender, RoutedEventArgs e)
    {
        if (_editing != null || Current is not { CanEdit: true } item) return;
        if (!_queue.BeginEdit(item, DateTimeOffset.Now)) return;
        _editing = item;
        Editor.Text = item.Draft.Text;
        UpdateActions();
        Editor.Focus();
        Editor.CaretIndex = Editor.Text.Length;
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        if (_editing != null || Current is not { CanEdit: true } item) return;
        if (!_queue.Cancel(item, DateTimeOffset.Now)) Description.Text = "Could not cancel · check the original agent inbox";
    }

    private void BackClick(object sender, RoutedEventArgs e) => Finish(null);
    private void SaveClick(object sender, RoutedEventArgs e) => Finish(Editor.Text);
    private void Finish(string? text)
    {
        if (_editing is not { } item) return;
        if (!_queue.EndEdit(item, text, DateTimeOffset.Now) && text != null)
        {
            Description.Text = "Message is empty or no longer editable. Go back to check its status.";
            return;
        }
        _editing = null;
        Refresh();
        Rows.Focus();
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { if (_editing != null) Finish(null); else Close(); }
        else if (e.Key == Key.Enter && _editing != null && Keyboard.Modifiers == ModifierKeys.Control && Save.IsEnabled) Finish(Editor.Text);
        else if (e.Key == Key.F2 && _editing == null) EditClick(this, e);
        else if (e.Key == Key.Delete && _editing == null && !e.IsRepeat) CancelClick(this, e);
        else return;
        e.Handled = true;
    }
}
