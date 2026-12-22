using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OverShell.Core;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

/// <summary>Local-only document renderer. A PDF is the sole allowed file URL. Diagram source is passed as text.</summary>
internal sealed class WebDocument : IBlockContent
{
    private readonly DockPanel _root = Surface(new DockPanel());
    private readonly WebView2 _web = new() { AllowExternalDrop = false };
    private readonly TextBlock _message = Text("Choose a document", 13, "Text.Secondary");
    private readonly string _directory;
    private readonly bool _pdf;
    private string? _path, _allowed;
    private bool _disposed, _loading, _reload, _inlinePending;
    private int _version;
    internal CoreWebView2? Core => _disposed ? null : _web.CoreWebView2;
    public object View => _root;
    public IReadOnlyList<string> Capabilities => ["preview.open", "refresh"];
    public WebDocument(BlockHostContext context)
    {
        _directory = context.Plan.Directory;
        _pdf = context.Plan.App.Host == "pdf";
        _path = context.Plan.Input["path"]?.ToString();
        var bar = new DockPanel { Margin = new(12, 4, 10, 4) };
        Dock(bar, Icon("\uE72C", "Refresh", Load), System.Windows.Controls.Dock.Right);
        Dock(bar, Icon("\uE8E5", "Open file", () =>
        {
            var picker = new Microsoft.Win32.OpenFileDialog { InitialDirectory = _directory, Filter = _pdf ? "PDF|*.pdf" : "Diagram|*.mmd;*.mermaid" };
            if (picker.ShowDialog(Window.GetWindow(_root)) == true) { _path = picker.FileName; Load(); }
        }), System.Windows.Controls.Dock.Right);
        bar.Children.Add(_message);
        Dock(_root, bar, System.Windows.Controls.Dock.Top);
        _web.KeyDown += (_, e) =>
        {
            if (Application.Current.MainWindow is MainWindow window &&
                window.DispatchBrowserChord(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
        };
        _root.Children.Add(_web);
        _root.IsVisibleChanged += (_, _) => { if (_root.IsVisible && (Core is null || _reload)) Load(); };
    }
    private async void Load()
    {
        if (_disposed || _path is null) return;
        if (!_root.IsVisible || _loading) { _reload = true; return; }
        _reload = false;
        _loading = true;
        var version = ++_version;
        try
        {
            if (_web.CoreWebView2 == null)
            {
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(AppPaths.StateRoot, "documents"));
                if (_disposed) return;
                var options = env.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                options.ProfileName = "document-" + Guid.NewGuid().ToString("N");
                await _web.EnsureCoreWebView2Async(env, options);
                if (_disposed) return;
                var core = _web.CoreWebView2 ?? throw new InvalidOperationException("WebView2 is not ready");
                core.Settings.IsWebMessageEnabled = core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsScriptEnabled = !_pdf;
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.NavigationStarting += (_, e) =>
                {
                    // NavigateToString has about:blank origin but a data:text/html
                    // navigation URI on Evergreen. Admit only our one pending load.
                    if (_inlinePending && !e.IsUserInitiated && !e.IsRedirected && e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))
                    { _inlinePending = false; return; }
                    if (e.Uri == "about:blank" || e.Uri == _allowed) return;
                    e.Cancel = true;
                    _message.Text = "Document navigation blocked: " + e.Uri[..Math.Min(35, e.Uri.Length)];
                };
                core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
                core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                core.DownloadStarting += (_, e) => e.Cancel = true;
            }
            var view = _web.CoreWebView2 ?? throw new InvalidOperationException("WebView2 is not ready");
            var path = Path.GetFullPath(_path, _directory);
            if (path.StartsWith("\\\\") || !File.Exists(path)) throw new IOException("Choose a local document");
            _message.Text = Path.GetFileName(path);
            _message.ToolTip = path;
            if (_pdf)
            {
                if (!path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Expected a PDF file");
                view.Navigate(_allowed = new Uri(path).AbsoluteUri);
                return;
            }
            if (new FileInfo(path).Length > 131072) throw new ArgumentException("Diagram exceeds 128 KiB");
            var diagram = await File.ReadAllTextAsync(path);
            var renderer = await Task.Run(() =>
            {
                using var resource = typeof(WebDocument).Assembly.GetManifestResourceStream("mermaid.min.js.br") ?? throw new InvalidOperationException("Missing diagram engine");
                using var stream = new BrotliStream(resource, CompressionMode.Decompress);
                using var text = new StreamReader(stream);
                return text.ReadToEnd();
            });
            if (_disposed || _reload) return;
            var colour = (_root.FindResource("Surface.Base") as SolidColorBrush)?.Color ?? Colors.White;
            var theme = colour.R + colour.G + colour.B < 384 ? "dark" : "default";
            var page = $$"""
                <!doctype html><meta charset="utf-8">
                <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'none'; base-uri 'none'; form-action 'none'">
                <style>body { background: #{{colour.R:X2}}{{colour.G:X2}}{{colour.B:X2}}; color: {{(theme == "dark" ? "#eee" : "#222")}}; margin: 20px; font: 14px system-ui; }
                main { display: grid; place-items: center; min-height: calc(100vh - 40px); white-space: pre-wrap; } </style>
                <main>Rendering diagram…</main>
                """;
            view.NavigationCompleted += Render;
            _inlinePending = true;
            view.NavigateToString(page);
            async void Render(object? sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                if (_disposed) return;
                view.NavigationCompleted -= Render;
                if (version != _version) return;
                _inlinePending = false;
                if (!e.IsSuccess) { _message.Text += $" · {e.WebErrorStatus}"; return; }
                try
                {
                    // The source never becomes script or HTML. CSP forbids document scripts,
                    // URLs and remote assets. Only the packaged engine runs via the host.
                    var call = $$"""
                        ;(async function(){
                            const output = document.querySelector('main');
                            try {
                                mermaid.initialize({securityLevel:'strict',startOnLoad:false,theme:'{{theme}}',maxTextSize:131072, maxEdges:500,
                                                     flowchart:{htmlLabels:false} });
                                const result = await mermaid.render('diagram', {{JsonSerializer.Serialize(diagram)}});
                                output.innerHTML = result.svg;
                                document.title = 'Diagram ready';
                            } catch(error) {
                                output.textContent = error.message;
                                document.title = 'Diagram error';
                            }
                        })();
                        """;
                    await view.ExecuteScriptAsync(renderer + "\n" + call);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { _message.Text = ex.Message; }
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { _message.Text = e.Message; _message.ToolTip = e.Message; }
        finally { _loading = false; if (_reload && !_disposed && _root.IsVisible) Load(); }
    }
    public void Focus() => _web.Focus();
    public bool Invoke(string action, JsonObject arguments)
    {
        if (action is not ("preview.open" or "refresh")) return false;
        _path = arguments["path"]?.ToString() ?? _path; Load(); return true;
    }
    public void Dispose() { _disposed = true; _web.Dispose(); }
}
