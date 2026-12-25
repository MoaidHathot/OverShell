using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using OverShell.Core.Blocks;

namespace OverShell.App.Blocks;

internal sealed partial class BrowserBlock
{
    private Guid _controller;
    private string? _origin;
    private bool _ready, _acting;
    private ulong _navigation;
    private readonly Queue<string> _issues = new();
    private readonly Button _sharing = new() { Content = "AI", Visibility = Visibility.Collapsed, MinWidth = 30,
        Margin = new(0, 6, 3, 6), Padding = new(5, 0, 5, 0), Style = (Style)Application.Current.FindResource("Block.Button"),
        ToolTip = "This client can inspect and interact with this preview. Click to take back control." };

    internal void AssignController(Guid controller)
    {
        if (!_context.Controlled || _profile != null || _controller != Guid.Empty || controller == Guid.Empty ||
            _html == null && !WebPolicy.Allowed(_url, true)) return;
        _origin = _html != null ? "about:blank" : new Uri(_url!).GetLeftPart(UriPartial.Authority);
        _controller = controller;
        _sharing.Visibility = Visibility.Visible;
    }

    internal void ReleaseController()
    {
        _controller = Guid.Empty;
        _sharing.Visibility = Visibility.Collapsed;
        _issues.Clear();
    }

    private bool SameOrigin(string source) => _origin == "about:blank" ? source == "about:blank" :
        WebPolicy.Allowed(source, true) && new Uri(source).GetLeftPart(UriPartial.Authority) == _origin;

    private void NoteIssue(string issue)
    {
        if (_controller == Guid.Empty) return;
        if (_issues.Count == 40) _issues.Dequeue();
        _issues.Enqueue(issue.Length > 512 ? issue[..512] + "…" : issue);
    }

    // Observe only the new, private preview. No request bodies, headers,
    // cookies, input values, stack frames or query strings in diagnostics.
    private void DevToolsIssue(string kind, string json)
    {
        if (_controller == Guid.Empty || json.Length > 65536) return;
        try
        {
            var message = JsonNode.Parse(json);
            if (kind == "console")
            {
                if (message?["type"]?.ToString() != "error") return;
                var values = message["args"]?.AsArray().Take(8).Select(a => a?["value"]?.ToString() ?? a?["type"]?.ToString());
                NoteIssue("Console · " + string.Join(' ', values ?? []));
            }
            else if (kind == "network") NoteIssue("Network · " + message?["errorText"]);
            else
            {
                var details = message?["exceptionDetails"];
                NoteIssue("Exception · " + (details?["exception"]?["description"] ?? details?["text"])?.ToString().Split('\n')[0]);
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { NoteIssue("Browser error"); }
    }

    internal async Task<JsonObject> AutomateAsync(Guid client, JsonObject args, CancellationToken token)
    {
        void Check()
        {
            token.ThrowIfCancellationRequested();
            if (_disposed || client == Guid.Empty || client != _controller)
                throw new InvalidOperationException("Open a new private local preview using this client");
        }
        Check();
        var action = args["action"]?.GetValue<string>();
        if (action == "diagnostics") return new()
        {
            ["ready"] = _ready && !Suspended, ["visible"] = _web.IsVisible, ["responses"] = _requests, ["errors"] = _errors,
            ["issues"] = JsonSerializer.SerializeToNode(_issues)
        };
        if (_acting) throw new InvalidOperationException("Another preview action is pending");
        if (Core is not { } core || !_ready || Suspended || !SameOrigin(core.Source))
            throw new InvalidOperationException("Wait for the local preview to load and check diagnostics");
        var navigation = _navigation;
        _acting = true;
        try
        {
            if (action == "screenshot")
            {
                byte[] bytes;
                if (args["fullPage"]?.GetValue<bool>() == true) bytes = await CaptureFullPage();
                else
                {
                    using var png = new MemoryStream();
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, png);
                    bytes = png.ToArray();
                }
                Check();
                if (navigation != _navigation || !_ready || !SameOrigin(core.Source)) throw new InvalidOperationException("The preview changed while capturing");
                if (bytes.Length > 3 * 1024 * 1024) throw new InvalidOperationException("Image exceeds 3 MiB. Choose a smaller viewport.");
                return new() { ["png"] = Convert.ToBase64String(bytes) };
            }
            if (action is not ("click" or "type")) throw new ArgumentException("Choose diagnostics, screenshot, click or type");
            var selector = args["selector"]?.GetValue<string>();
            var text = args["text"]?.GetValue<string>();
            if (selector is not { Length: > 0 and <= 512 } || action == "type" && text is not { Length: <= 8192 })
                throw new ArgumentException("Specify a CSS selector (up to 512 characters) and, for type, text (up to 8192 characters)");
            // Only a fixed operation, with JSON-encoded data. Check again in the
            // document itself: a navigation may have started across the await.
            var input = JsonSerializer.Serialize(new { selector, text, action, origin = _origin });
            var answer = await core.ExecuteScriptAsync($$"""
                (({selector,text,action,origin}) => {
                  if ((origin === 'about:blank' ? location.href : location.origin) !== origin) return 'Page changed';
                  const matches = document.querySelectorAll(selector);
                  if (matches.length !== 1) return 'Select exactly one element';
                  const el = matches[0];
                  if (!(el instanceof HTMLElement) || el.matches(':disabled, input[type=password], input[type=file]') || !el.checkVisibility({visibilityProperty:true,opacityProperty:true})) return 'Choose a visible, enabled element';
                  if (action === 'click') { el.click(); return 'ok'; }
                  if (el.readOnly || !(el instanceof HTMLTextAreaElement || el instanceof HTMLInputElement && ['text','search','email','tel','url','number'].includes(el.type))) return 'Choose an editable text field';
                  const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
                  Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, text);
                  el.dispatchEvent(new Event('input', {bubbles:true}));
                  el.dispatchEvent(new Event('change', {bubbles:true}));
                  return 'ok';
                })({{input}})
                """);
            Check();
            var result = JsonSerializer.Deserialize<string>(answer);
            if (result != "ok") throw new InvalidOperationException(result ?? "Preview changed or selector is invalid");
            return new() { ["ok"] = true };
        }
        finally { _acting = false; }
    }
}
