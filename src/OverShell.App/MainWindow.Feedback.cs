using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Input;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App;

public partial class MainWindow
{
    private async void Feedback(string id, string? initial = null)
    {
        if (!_layout.Links.TryGetValue(id, out var link) || !_tabsById.TryGetValue(link.Source, out var target) ||
            !target.AcceptsInput || !_blocks.TryGetValue(id, out var preview))
        {
            ShowStatusMessage("Link this preview to a running terminal first");
            return;
        }
        try
        {
            var session = target.SessionId;
            var agent = target.IsAgent;
            var browser = preview.Content as BrowserBlock;
            var url = browser?.Url;
            var selected = (preview.Content as DocumentBlock)?.Selected;
            var image = browser is null ? null : await browser.CaptureAsync();
            if (_closingBlocks || !_blocks.ContainsKey(id) || !target.AcceptsInput || session != target.SessionId ||
                _layout.Links.GetValueOrDefault(id) != link || agent != target.IsAgent) return;
            var dialog = new Window { Owner = Window.GetWindow(preview.View) ?? this, Width = 550, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                MaxHeight = Math.Max(285, SystemParameters.WorkArea.Height - 40), ShowInTaskbar = false, Title = "Feedback · OverShell" };
            Chrome.WindowWorkArea.Read(dialog.Owner)?.Fit(dialog);
            dialog.SourceInitialized += (_, _) => WindowChromeInterop.StyleDialog(dialog);
            var body = new StackPanel { Margin = new Thickness(22) };
            dialog.SetResourceReference(BackgroundProperty, "Surface.Base");
            dialog.Content = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var title = Text($"Feedback for {target.Label}", 18);
            title.FontWeight = FontWeights.SemiBold;
            body.Children.Add(title);
            var note = Text(preview.Title, 12, "Text.Secondary");
            note.Margin = new Thickness(0, 4, 0, 12);
            body.Children.Add(note);
            var ink = new InkCanvas { Background = Brushes.Transparent, DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.OrangeRed, Width = 3, Height = 3 } };
            var include = new CheckBox { Content = "Include screenshot · draw to annotate", IsChecked = false, Margin = new Thickness(0, 8, 0, 0) };
            include.SetResourceReference(StyleProperty, "Block.Toggle");
            var region = new Border { BorderThickness = new Thickness(2), BorderBrush = (Brush)FindResource("Accent.Base"),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Hidden, IsHitTestVisible = false };
            if (image is not null)
            {
                var scale = Math.Min(475d / image.PixelWidth, 225d / image.PixelHeight);
                var canvas = new Grid { Width = image.PixelWidth * scale, Height = image.PixelHeight * scale, ClipToBounds = true };
                canvas.Children.Add(new Image { Source = image, Stretch = Stretch.Fill });
                canvas.Children.Add(ink);
                canvas.Children.Add(region);
                body.Children.Add(canvas);
                var controls = new DockPanel();
                var crop = new CheckBox { Content = "Crop", Margin = new Thickness(14, 8, 10, 0) };
                crop.SetResourceReference(StyleProperty, "Block.Toggle");
                crop.Click += (_, _) => ink.EditingMode = crop.IsChecked == true ? InkCanvasEditingMode.None : InkCanvasEditingMode.Ink;
                Point? start = null;
                ink.PreviewMouseDown += (_, e) => { include.IsChecked = true; if (crop.IsChecked == true) { start = e.GetPosition(ink); ink.CaptureMouse(); } };
                ink.PreviewMouseMove += (_, e) =>
                {
                    if (start is not { } from) return;
                    var p = e.GetPosition(ink);
                    var rect = new Rect(from, new Point(Math.Clamp(p.X, 0, canvas.Width), Math.Clamp(p.Y, 0, canvas.Height)));
                    region.Margin = new Thickness(rect.Left, rect.Top, 0, 0);
                    region.Width = rect.Width; region.Height = rect.Height;
                    region.Visibility = Visibility.Visible;
                };
                ink.PreviewMouseUp += (_, _) => { if (start is null) return; start = null; ink.ReleaseMouseCapture(); };
                ink.LostMouseCapture += (_, _) => start = null;
                Dock(controls, Button("Reset", () => { ink.Strokes.Clear(); region.Visibility = Visibility.Hidden; }), System.Windows.Controls.Dock.Right);
                Dock(controls, crop, System.Windows.Controls.Dock.Right);
                controls.Children.Add(include);
                body.Children.Add(controls);
            }
            var shareUrl = new CheckBox { Content = "Include URL", ToolTip = url, Margin = new Thickness(0, 7, 0, 0) };
            shareUrl.SetResourceReference(StyleProperty, "Block.Toggle");
            if (url is not null)
            {
                var urlRow = new DockPanel();
                Dock(urlRow, shareUrl, System.Windows.Controls.Dock.Left);
                var sourceUrl = Text(url, 12, "Text.Secondary");
                sourceUrl.Margin = new Thickness(10, 7, 0, 0);
                sourceUrl.ToolTip = url;
                urlRow.Children.Add(sourceUrl);
                body.Children.Add(urlRow);
            }
            var message = BlockControls.Input(initial ?? (string.IsNullOrWhiteSpace(selected) ? "" : $"Regarding: {selected}\n"));
            message.Tag = "What should change?";
            message.Margin = new Thickness(0, 15, 0, 15);
            message.Height = 102;
            message.AcceptsReturn = true;
            message.TextWrapping = TextWrapping.Wrap;
            message.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            body.Children.Add(message);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            body.Children.Add(buttons);
            buttons.Children.Add(Button("Cancel", dialog.Close));
            var send = Button(agent ? "Send feedback" : "Prepare prompt", () =>
            {
                if (!Tabs.Contains(target) || !target.AcceptsInput || session != target.SessionId || agent != target.IsAgent ||
                    _layout.Links.GetValueOrDefault(id) != link || link.Session is not null && link.Session != session)
                { note.Text = "The source conversation changed. Reopen feedback."; return; }
                if (string.IsNullOrWhiteSpace(message.Text)) { message.Focus(); return; }
                try
                {
                    var attachments = new List<string>();
                    if (include.IsChecked == true && image is not null)
                    {
                        var drawing = new DrawingVisual();
                        var scale = image.PixelWidth / ink.ActualWidth;
                        using (var dc = drawing.RenderOpen())
                        {
                            dc.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
                            dc.PushTransform(new ScaleTransform(scale, scale));
                            ink.Strokes.Draw(dc);
                            dc.Pop();
                        }
                        var bitmap = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(drawing);
                        BitmapSource result = bitmap;
                        if (region.IsVisible && region.Width >= 4 && region.Height >= 4)
                            result = new CroppedBitmap(bitmap, new Int32Rect((int)(region.Margin.Left * scale), (int)(region.Margin.Top * scale),
                                (int)(region.Width * scale), (int)(region.Height * scale)));
                        var png = new PngBitmapEncoder();
                        png.Frames.Add(BitmapFrame.Create(result));
                        attachments.Add(new Input.TransferFileStore(AppPaths.ClipboardDir).Save("feedback.png", png.Save));
                    }
                    var text = message.Text + (shareUrl.IsChecked == true ? "\n" + url : "");
                    if (agent)
                    {
                        // A leading @ in feedback must never address another terminal.
                        target.Paste(new PromptDraft(text, attachments).Compose(target.FormatFiles));
                        target.SendText("\r");
                    }
                    dialog.Close();
                    ShowBlock(target.Id, true);
                    if (!agent)
                    {
                        ShowPromptBar(true);
                        CurrentPrompt.SelectedTarget = Chrome.PromptTarget.Active;
                        CurrentPrompt.ApplyTransfer(new(text, attachments));
                        CurrentPrompt.FocusInput();
                    }
                    _feedbackHistory.Insert(0, new(target.Id, session, preview.Title, message.Text, DateTimeOffset.Now));
                    if (_feedbackHistory.Count > 50) _feedbackHistory.RemoveAt(50);
                    QueueBlockEvent(id, agent ? "feedback.sent" : "feedback.prepared", new()
                    {
                        ["source"] = target.Id, ["session"] = session, ["attachments"] = attachments.Count
                    }, preview.Controlled);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { note.Text = e.Message; }
            }, true);
            send.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(send);
            dialog.Loaded += (_, _) => { message.Focus(); message.CaretIndex = message.Text.Length; };
            dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
            dialog.Show();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }
}
