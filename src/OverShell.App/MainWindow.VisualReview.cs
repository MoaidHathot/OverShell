using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media.Imaging;
using OverShell.App.Blocks;
using OverShell.Core;
using OverShell.Core.Extensibility;

namespace OverShell.App;

public partial class MainWindow
{
    private sealed record Note(string Source, string? Session, string Block, string Text, DateTimeOffset When);
    private readonly List<Note> _feedbackHistory = [];
    private readonly Dictionary<(string, string?), string> _baselines = [];

    private async void FeedbackHistory()
    {
        var id = CurrentBlock;
        if (id is null) return;
        var source = _layout.Links.GetValueOrDefault(id)?.Source ?? id;
        var session = Block(source).Terminal?.SessionId;
        var items = _feedbackHistory.Where(n => n.Source == source && n.Session == session)
            .Select(n => new PickItem(n.Text, n.Block, n.When.ToString("t"), Preview: () => n.Text, Tag: n)).ToList();
        var pick = await _shell.Ui.PickAsync("↩", "No feedback yet in this conversation", items);
        if (pick?.Tag is not Note note || !_blocks.TryGetValue(source, out var original) || original.Terminal?.SessionId != session) return;
        if (_layout.Links.GetValueOrDefault(id) is { } link && link.Source == source && (link.Session == null || link.Session == session))
            Feedback(id, note.Text);
        else if (id == source && _layout.Links.FirstOrDefault(p => p.Value.Source == source && p.Value.Session == session && Block(p.Key).Title == note.Block).Key is { } child)
            Feedback(child, note.Text);
    }

    private async void PreviewAction(LiveBlock block, string name, JsonObject data)
    {
        try
        {
            if (block.Content is not BrowserBlock browser) return;
            if (name == "viewport.choose")
            {
                var input = await _shell.Ui.PromptAsync("Viewport · width × height in CSS pixels", "390x844");
                if (input is null) return;
                var values = input.Split(['x', '×', 'X']);
                if (values.Length != 2 || !int.TryParse(values[0], out var width) || !int.TryParse(values[1], out var height)) throw new ArgumentException("Expected width x height");
                await browser.SetViewport(new() { ["width"] = width, ["height"] = height });
                return;
            }
            if (name == "viewport.beside")
            {
                OpenContent(new("browser", Source: block.Id, Title: "Mobile · 390", Input: new()
                {
                    ["url"] = data["url"]?.ToString(), ["viewport"] = new JsonObject { ["width"] = 390, ["height"] = 844 }
                }, Companion: new(Key: "mobile"), Activate: true), block.Controlled);
                return;
            }
            var link = _layout.Links.GetValueOrDefault(block.Id);
            var source = link?.Source ?? block.Id;
            var scope = (source, Block(source).Terminal?.SessionId);
            if (link?.Session != null && link.Session != scope.Item2) throw new ArgumentException("The source conversation changed");
            if (name == "capture.after" && !_baselines.ContainsKey(scope)) throw new ArgumentException("Capture a baseline first");
            var image = await browser.CaptureAsync() ?? throw new ArgumentException("Wait for the page to finish loading");
            if (!_blocks.ContainsKey(source) || !_blocks.ContainsKey(block.Id) || Block(source).Terminal?.SessionId != scope.Item2 ||
                _layout.Links.GetValueOrDefault(block.Id) != link || _closingBlocks) return;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            var path = new Input.TransferFileStore(AppPaths.ClipboardDir).Save("review.png", encoder.Save);
            if (name == "capture.before")
            {
                _baselines[scope] = path;
                if (_baselines.Count > 50) _baselines.Remove(_baselines.Keys.First());
                ShowStatusMessage("Baseline captured · compare when the page changes");
                return;
            }
            OpenContent(new(Intent: "image.compare", Source: source, Title: "Before / after", Input: new()
                { ["before"] = _baselines[scope], ["after"] = path }, Companion: new(Key: "compare"), Activate: true), false);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { ShowStatusMessage(e.Message); }
    }
}
