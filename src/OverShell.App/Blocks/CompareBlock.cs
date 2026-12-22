using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

internal sealed class CompareBlock : IBlockContent
{
    private readonly DockPanel _root = Surface(new DockPanel());
    private readonly Grid _images = new();
    private readonly Slider _slider = new() { Minimum = 0, Maximum = 1, Value = .5, Margin = new(15), Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = Text("", 12, "Text.Secondary");
    private readonly string _directory;
    private BitmapSource? _before, _after, _diff;
    private int _generation;
    private CancellationTokenSource? _work;
    private string? _left, _right;
    public object View => _root;
    public IReadOnlyList<string> Capabilities => ["refresh"];
    public CompareBlock(BlockHostContext ctx)
    {
        _directory = ctx.Plan.Directory;
        var bar = new WrapPanel { Margin = new(10) };
        foreach (var label in new[] { "Before", "After", "Side by side", "Slider", "Diff" })
        {
            var command = Button(label, () => { if (label is "Before" or "After") Choose(label == "Before"); else Draw(label); });
            command.Margin = new(3); bar.Children.Add(command);
        }
        Dock(_root, bar, System.Windows.Controls.Dock.Top);
        _status.Margin = new(12, 2, 12, 10);
        Dock(_root, _status, System.Windows.Controls.Dock.Bottom);
        Dock(_root, _slider, System.Windows.Controls.Dock.Bottom);
        _root.Children.Add(_images);
        Invoke("refresh", ctx.Plan.Input);
    }
    private void Choose(bool before)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { InitialDirectory = _directory, Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dlg.ShowDialog(Window.GetWindow(_root)) != true) return;
        if (before) _left = dlg.FileName; else _right = dlg.FileName;
        Read();
    }
    private async void Read()
    {
        var version = ++_generation;
        _work?.Cancel();
        using var work = _work = new CancellationTokenSource();
        var token = work.Token;
        try
        {
            if (_left is not { } a || _right is not { } b) { _status.Text = "Choose a before and an after image."; return; }
            _status.Text = "Comparing images…";
            var result = await Task.Run(() =>
            {
                var left = Decode(Path.GetFullPath(a, _directory));
                token.ThrowIfCancellationRequested();
                var right = Decode(Path.GetFullPath(b, _directory));
                var width = Math.Max(left.PixelWidth, right.PixelWidth);
                var height = Math.Max(left.PixelHeight, right.PixelHeight);
                if ((long)width * height > 12000000) return (left, right, diff: (BitmapSource?)null, detail: "Combined canvas exceeds 12 MP · side by side only");
                var stride = width * 4;
                var pixels = new byte[stride * height]; var second = new byte[pixels.Length];
                left.CopyPixels(pixels, stride, 0); right.CopyPixels(second, stride, 0);
                // Align top-left at natural resolution instead of stretching one screenshot
                // to match the other. Scrollbars and full-page height changes are meaningful.
                var dimensions = "";
                if (left.PixelWidth != right.PixelWidth || left.PixelHeight != right.PixelHeight)
                {
                    dimensions = $"   ·   {left.PixelWidth} × {left.PixelHeight} → {right.PixelWidth} × {right.PixelHeight}";
                    left = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
                    right = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, second, stride);
                    left.Freeze(); right.Freeze();
                }
                var changed = 0;
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    if (i % 65536 == 0) token.ThrowIfCancellationRequested();
                    if (!pixels.AsSpan(i, 4).SequenceEqual(second.AsSpan(i, 4))) { changed++; pixels[i] = 125; pixels[i + 1] = 71; pixels[i + 2] = 250; }
                    else { pixels[i] /= 4; pixels[i + 1] /= 4; pixels[i + 2] /= 4; }
                    pixels[i + 3] = 255;
                }
                var diff = BitmapSource.Create(left.PixelWidth, left.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
                diff.Freeze();
                return (left, right, diff, detail: $"{changed:N0} changed pixels   ·   {changed * 4d / pixels.Length:P1}{dimensions}");
            }, token);
            if (_generation != version) return;
            (_before, _after, _diff, _status.Text) = result;
            _status.ToolTip = _status.Text;
            Draw("Side by side");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (version == _generation) _status.Text = e.Message; }
        finally { if (_work == work) _work = null; }
    }
    private static BitmapSource Decode(string path)
    {
        using var file = File.OpenRead(path);
        var frame = BitmapFrame.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        if ((long)frame.PixelWidth * frame.PixelHeight > 12000000) throw new ArgumentException("Compare images up to 12 MP");
        var data = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var copy = new WriteableBitmap(data); copy.Freeze(); return copy;
    }
    private void Draw(string mode)
    {
        if (_before is null || _after is null || _diff == null && mode != "Side by side") return;
        _slider.ValueChanged -= Clip;
        _images.SizeChanged -= Resized;
        _images.Children.Clear();
        _slider.Visibility = mode == "Slider" ? Visibility.Visible : Visibility.Collapsed;
        if (mode == "Diff") _images.Children.Add(new Image { Source = _diff });
        else if (mode == "Slider")
        {
            _images.Children.Add(new Image { Source = _after });
            var original = new Image { Source = _before };
            original.SizeChanged += Resized;
            _images.Children.Add(original);
            _images.SizeChanged += Resized; _slider.ValueChanged += Clip; UpdateClip();
        }
        else _images.Children.Add(BlockStage.Split(new Image { Source = _before, ToolTip = "Before" }, new Image { Source = _after, ToolTip = "After" }, false, .5, _ => { }));
    }
    private void Clip(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateClip();
    private void Resized(object sender, SizeChangedEventArgs e) => UpdateClip();
    private void UpdateClip()
    {
        if (_images.Children.Count == 2 && _images.Children[1] is Image image)
            image.Clip = new RectangleGeometry(new Rect(0, 0, image.ActualWidth * _slider.Value, image.ActualHeight));
    }
    public bool Invoke(string action, JsonObject args)
    {
        if (action != "refresh") return false;
        _left = args["before"]?.ToString() ?? _left; _right = args["after"]?.ToString() ?? _right;
        Read(); return true;
    }
    public void Focus() => _root.MoveFocus(new(System.Windows.Input.FocusNavigationDirection.First));
    public void Dispose()
    {
        _generation++;
        _work?.Cancel();
        _slider.ValueChanged -= Clip;
        _images.SizeChanged -= Resized;
        _before = _after = _diff = null;
        _images.Children.Clear();
    }
}
