using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using OverShell.Core;
using OverShell.Core.Blocks;

namespace OverShell.App.Blocks;

internal sealed partial class BrowserBlock
{
    private readonly BlockHostContext _context;
    private readonly string? _profile;
    private readonly int _suspendAfter;
    private readonly DispatcherTimer _suspend = new(), _retry = new();
    private readonly DispatcherTimer _resize = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
    private readonly DispatcherTimer _activityUpdate = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly Button _activity = new() { Visibility = Visibility.Collapsed, MinWidth = 24, Padding = new(4, 0, 4, 0),
        Margin = new(0, 6, 0, 6), Style = (Style)Application.Current.FindResource("Block.Button") };
    private int _attempts, _errors, _requests;
    private JsonObject? _requestedSize;
    private string? _sizeNote;
    private int _sizeVersion;
    private readonly HashSet<string> _history = new();
    internal bool Suspended { get; private set; }
    internal int ErrorCount => _errors;

    private void Resume()
    {
        if (!Suspended || Core is not { } core) return;
        core.Resume();
        Suspended = false;
    }

    private void VisibilityChanged()
    {
        if (_disposed) return;
        _suspend.Stop();
        if (_root.IsVisible)
        {
            TryBrowser(Resume);
            Start();
            if (_attempts > 0) _retry.Start();
            QueueViewportFit();
        }
        else
        {
            _retry.Stop();
            _resize.Stop();
            if (_suspendAfter == 0) return;
            _suspend.Interval = TimeSpan.FromSeconds(_suspendAfter);
            _suspend.Start();
        }
    }

    private async Task Suspend()
    {
        if (_root.IsVisible || Suspended || Core is not { } core) return;
        try
        {
            if (!await core.TrySuspendAsync() || _disposed) return;
            if (_root.IsVisible) core.Resume(); else Suspended = true;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!_disposed) Status(e.Message); }
    }

    private async void Find()
    {
        try
        {
            if (Core is not { } core) return;
            var options = core.Environment.CreateFindOptions();
            options.FindTerm = "";
            options.SuppressDefaultFindDialog = false;
            await core.Find.StartAsync(options);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Status(e.Message); }
    }

    private void UpdateActivity()
    {
        _activityUpdate.Stop();
        if (_disposed) return;
        _activity.Content = _errors > 0 ? $"! {_errors}" : $"↕ {_requests}";
        _activity.ToolTip = $"{_requests} responses · {_errors} errors · Developer tools";
        _activity.SetResourceReference(Control.ForegroundProperty, _errors > 0 ? "State.Error" : "Text.Secondary");
        _activity.Visibility = (_errors + _requests > 0 && _root.ActualWidth >= (_errors > 0 ? 320 : 495)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task WatchActivity(CoreWebView2 core)
    {
        void Refresh() { if (!_disposed && !_activityUpdate.IsEnabled) _activityUpdate.Start(); }
        core.NavigationStarting += (_, _) => { _requests = _errors = 0; _retry.Stop(); Refresh(); };
        core.WebResourceResponseReceived += (_, e) =>
        {
            _requests++;
            if (e.Response.StatusCode >= 400)
            {
                _errors++;
                if (_controller != Guid.Empty && Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var address))
                    NoteIssue($"HTTP {e.Response.StatusCode} · {address.AbsolutePath}");
            }
            Refresh();
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (_localOnly || !e.IsSuccess || Url is not { } url) return;
            _history.Add(new Uri(url).GetLeftPart(UriPartial.Path));
            if (_history.Count > 50) _history.Remove(_history.First());
        };
        try
        {
            core.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown").DevToolsProtocolEventReceived += (_, e) =>
            { _errors++; if (_controller != Guid.Empty) DevToolsIssue("exception", e.ParameterObjectAsJson); Refresh(); };
            core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled").DevToolsProtocolEventReceived += (_, e) =>
            {
                if (e.ParameterObjectAsJson.Contains("\"type\":\"error\"", StringComparison.Ordinal)) { _errors++; DevToolsIssue("console", e.ParameterObjectAsJson); Refresh(); }
            };
            await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
            if (_controller != Guid.Empty)
            {
                core.GetDevToolsProtocolEventReceiver("Network.loadingFailed").DevToolsProtocolEventReceived += (_, e) =>
                { if (_controller != Guid.Empty) { _errors++; DevToolsIssue("network", e.ParameterObjectAsJson); Refresh(); } };
                await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Status(e.Message); }
    }

    private void ViewportMenu(FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Style = (Style)target.FindResource("ShellContextMenu") };
        void Add(string title, Action run)
        {
            var item = new MenuItem { Header = title, Style = (Style)target.FindResource("ShellMenuItem") };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        foreach (var (name, width, height) in new[] { ("Fit pane", 0, 0), ("Mobile", 390, 844), ("Tablet", 768, 1024), ("Desktop", 1440, 900) })
            Add(width == 0 ? name : $"{name}  ·  {width} × {height}", () => _ = SetViewport(new() { ["width"] = width, ["height"] = height }));
        Add("Custom dimensions…", () => _context.Emit("viewport.choose", new()));
        Add("Open mobile companion", () => { if (Url is { } url) _context.Emit("viewport.beside", new() { ["url"] = url }); });
        Add("Save full-page screenshot…", SavePage);
        Add("Capture baseline", () => _context.Emit("capture.before", new()));
        Add("Compare against baseline", () => _context.Emit("capture.after", new()));
        if (!_localOnly)
        {
            Add("Bookmark current page", () =>
            {
                if (Url is not { } url) return;
                try
                {
                    var saved = ReadBookmarks();
                    saved.Add(new Uri(url).GetLeftPart(UriPartial.Path));
                    File.WriteAllLines(Bookmarks, saved.TakeLast(100));
                    Status("Bookmark saved");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Status(e.Message); }
            });
            foreach (var url in ReadBookmarks().Concat(_history.Reverse()).Distinct().Take(12)) Add(url, () => Navigate(url));
        }
        menu.IsOpen = true;
    }

    private static string Bookmarks => Path.Combine(AppPaths.StateRoot, "bookmarks.txt");
    private static HashSet<string> ReadBookmarks()
    {
        try { return File.Exists(Bookmarks) ? File.ReadLines(Bookmarks).Where(s => WebPolicy.Allowed(s, false)).Take(100).ToHashSet() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private void QueueViewportFit()
    {
        if (_disposed || _requestedSize is null || !_root.IsVisible || Core == null) return;
        _resize.Stop();
        _resize.Start();
    }

    internal async Task SetViewport(JsonObject args)
    {
        try
        {
            var (width, height) = WebPolicy.Viewport(args);
            var version = ++_sizeVersion;
            _requestedSize = width == 0 ? null : args.DeepClone().AsObject();
            _resize.Stop();
            if (Core is not { } core) return;
            if (width == 0 && height == 0)
            {
                await core.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
                if (_disposed || version != _sizeVersion) return;
                _sizeNote = null;
                Status(null);
                return;
            }
            var scale = Math.Clamp(Math.Min(_body.ActualWidth / width, _body.ActualHeight / height), .1, 1);
            // Mobile emulation invents a 980px layout viewport for pages without a meta viewport.
            // These are exact CSS breakpoint previews, including on those pages.
            await core.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", JsonSerializer.Serialize(new { width, height, scale, mobile = false, deviceScaleFactor = 1 }));
            if (_disposed || version != _sizeVersion) return;
            _sizeNote = $"{width} × {height}   ·   {scale:P0}   ·   Choose Fit pane to reset";
            Status(null);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Status(e.Message); }
    }

    private async void SavePage()
    {
        if (Core == null) return;
        var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "preview.png", Filter = "PNG|*.png" };
        if (dialog.ShowDialog(Window.GetWindow(_root)) != true) return;
        try
        {
            await File.WriteAllBytesAsync(dialog.FileName, await CaptureFullPage());
            Status("Screenshot saved");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Status(e.Message); }
    }

    internal async Task<byte[]> CaptureFullPage()
    {
        var core = Core ?? throw new InvalidOperationException("Wait for the browser to load");
        var metrics = JsonNode.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"))!["cssContentSize"]!;
        var width = metrics["width"]!.GetValue<double>(); var height = metrics["height"]!.GetValue<double>();
        if (width * height > 32000000 || height > 32000 || width > 16000) throw new ArgumentException("Page too large for a single image");
        var options = JsonSerializer.Serialize(new { format = "png", captureBeyondViewport = true, clip = new { x = 0, y = 0, width, height, scale = 1 } });
        var png = JsonNode.Parse(await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", options))!["data"]!.ToString();
        return Convert.FromBase64String(png);
    }
}
