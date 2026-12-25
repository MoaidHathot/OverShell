using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OverShell.Core;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

/// <summary>One controller per live block. The Evergreen runtime is only required when a web block becomes visible.</summary>
internal sealed partial class BrowserBlock : IBlockContent
{
    private readonly DockPanel _root = Surface(new DockPanel());
    private readonly Grid _body = new();
    private readonly TextBox _address = BlockControls.Input();
    private readonly TextBlock _status = Text("", 12, "Text.Secondary");
    private readonly Button _back, _forward, _external, _viewport;
    private bool _localOnly;
    private readonly WebView2 _web = new();
    private string? _url, _html;
    private bool _starting, _disposed, _initialized, _inlinePending;
    public object View => _root;
    internal CoreWebView2? Core => !_disposed && _initialized ? _web.CoreWebView2 : null;
    internal string? Url
    {
        get
        {
            try { return Core?.Source is { } address && WebPolicy.Allowed(address, _localOnly) ? address : null; }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException) { return null; }
        }
    }
    public IReadOnlyList<string> Capabilities => ["navigate", "html.update", "refresh", "back", "forward", "zoomIn", "zoomOut", "zoomReset", "find", "viewport", "suspend", "resume"];

    internal void RequireControlledNavigation(bool local)
    {
        if (_profile != null) throw new InvalidOperationException("Use a private preview for automatic navigation");
        if (local) _localOnly = true;
    }

    public BrowserBlock(BlockHostContext context, bool localOnly, bool controlled = false, int suspendAfter = 60)
    {
        _context = context;
        _localOnly = localOnly;
        _profile = controlled ? null : context.Plan.App.BrowserProfile;
        if (_profile is not null && !AppCatalog.Identifier(_profile)) throw new ArgumentException("Invalid browser profile name");
        _suspendAfter = Math.Clamp(suspendAfter, 0, 3600);
        _suspend.Tick += async (_, _) => { _suspend.Stop(); await Suspend(); };
        _activityUpdate.Tick += (_, _) => UpdateActivity();
        _requestedSize = context.Plan.Input["viewport"] as JsonObject;
        _resize.Tick += async (_, _) => { _resize.Stop(); if (_requestedSize != null && !_disposed && _root.IsVisible) await SetViewport(_requestedSize); };
        _retry.Tick += (_, _) => { _retry.Stop(); if (_root.IsVisible && !_disposed) TryBrowser(() => Core?.Reload()); };
        _url = context.Plan.Input["url"]?.GetValue<string>();
        _html = context.Plan.Input["html"]?.GetValue<string>();
        if (_url is not null && !WebPolicy.Allowed(_url, localOnly)) throw new ArgumentException("URL is not permitted");
        if (_html?.Length > 400000) throw new ArgumentException("Use a development server for large HTML documents");
        var toolbar = Surface(new DockPanel { Height = 42 }, "Surface.Chrome");
        _back = Icon("\uE72B", "Back", () => TryBrowser(() => Invoke("back", new())));
        _forward = Icon("\uE72A", "Forward", () => TryBrowser(() => Invoke("forward", new())));
        _back.IsEnabled = _forward.IsEnabled = false;
        _back.Margin = new(6, 0, 0, 0);
        Dock(toolbar, _back, System.Windows.Controls.Dock.Left);
        Dock(toolbar, _forward, System.Windows.Controls.Dock.Left);
        Dock(toolbar, Icon("\uE72C", "Reload", () => TryBrowser(() => Invoke("refresh", new()))), System.Windows.Controls.Dock.Left);
        Dock(toolbar, Icon("\uE712", "Browser actions", () => BrowserMenu(toolbar)), System.Windows.Controls.Dock.Right);
        _viewport = Icon("\uE8EA", "Responsive preview", () => ViewportMenu(toolbar));
        Dock(toolbar, _viewport, System.Windows.Controls.Dock.Right);
        Dock(toolbar, _sharing, System.Windows.Controls.Dock.Right);
        _sharing.Click += (_, _) => { ReleaseController(); Status("Preview control returned to you"); };
        Dock(toolbar, _activity, System.Windows.Controls.Dock.Right);
        _activity.Click += (_, _) => TryBrowser(() => Core?.OpenDevToolsWindow());
        _external = Icon("\uE8A7", "Open in system browser", OpenExternal);
        Dock(toolbar, _external, System.Windows.Controls.Dock.Right);
        toolbar.SizeChanged += (_, _) =>
        {
            _external.Visibility = toolbar.ActualWidth >= 440 ? Visibility.Visible : Visibility.Collapsed;
            _forward.Visibility = toolbar.ActualWidth >= 330 ? Visibility.Visible : Visibility.Collapsed;
            _back.Visibility = toolbar.ActualWidth >= 235 ? Visibility.Visible : Visibility.Collapsed;
            _viewport.Visibility = toolbar.ActualWidth >= 290 ? Visibility.Visible : Visibility.Collapsed;
            UpdateActivity();
        };
        _address.Margin = new(5, 6, 5, 6);
        _address.Tag = localOnly ? "Local preview URL" : "Enter a URL";
        AutomationProperties.SetName(_address, localOnly ? "Local preview address" : "Web address");
        _address.Text = _url ?? "";
        _address.GotKeyboardFocus += (_, _) => _address.SelectAll();
        _address.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { _address.Text = Url ?? _url ?? ""; Focus(); e.Handled = true; }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            var url = _address.Text.Trim();
            if (!url.Contains("://")) url = (url.StartsWith("localhost") || url.StartsWith("127.") ? "http://" : "https://") + url;
            if (!WebPolicy.Allowed(url, _localOnly)) { Status(_localOnly ? "This preview allows loopback addresses only." : "Enter an HTTP or HTTPS address."); return; }
            ReleaseController();
            Navigate(url);
        };
        toolbar.Children.Add(_address);
        Dock(_root, toolbar, System.Windows.Controls.Dock.Top);
        _status.Margin = new(14, 6, 14, 6);
        Dock(_root, _status, System.Windows.Controls.Dock.Bottom);
        _root.Children.Add(_body);
        _root.IsVisibleChanged += (_, _) => VisibilityChanged();
        _body.SizeChanged += (_, _) => QueueViewportFit();
        _web.AllowExternalDrop = false;
        _web.KeyDown += (_, e) =>
        {
            ReleaseController();
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Application.Current.MainWindow is MainWindow window && window.DispatchBrowserChord(key, Keyboard.Modifiers)) e.Handled = true;
            else if (key == Key.L && Keyboard.Modifiers == ModifierKeys.Control) { _address.Focus(); e.Handled = true; }
        };
        if (_url is null && _html is null) Welcome();
        else Status("Connecting to preview…");
    }

    private void BrowserMenu(FrameworkElement target)
    {
        var menu = new ContextMenu { PlacementTarget = target, Style = (Style)target.FindResource("ShellContextMenu") };
        foreach (var (action, label) in new[] { ("back", "Back"), ("forward", "Forward"), ("find", "Find in page…"),
                     ("zoomIn", "Zoom in"), ("zoomOut", "Zoom out"), ("zoomReset", "Actual size"), ("viewport", "Responsive preview…"),
                     ("external", "Open in system browser"), ("tools", "Developer tools") })
        {
            if (action == "back" && _back.IsVisible || action == "forward" && _forward.IsVisible || action == "external" && _external.IsVisible ||
                action == "viewport" && _viewport.IsVisible) continue;
            var item = new MenuItem { Header = label, Style = (Style)target.FindResource("ShellMenuItem") };
            item.Click += (_, _) => TryBrowser(() =>
            {
                if (action == "tools") Core?.OpenDevToolsWindow();
                else if (action == "external") OpenExternal();
                else if (action == "viewport") ViewportMenu(target);
                else Invoke(action, new());
            });
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void TryBrowser(Action action)
    {
        if (_disposed) return;
        try { action(); }
        catch (Exception e) when (e is not OutOfMemoryException) { Status(e.Message); }
    }

    private void OpenExternal() => TryBrowser(() =>
    {
        if (Url is { } current) Process.Start(new ProcessStartInfo(current) { UseShellExecute = true })?.Dispose();
    });

    private void Status(string? value)
    {
        value ??= _sizeNote;
        _status.Text = value ?? "";
        _status.ToolTip = value;
        _status.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Welcome()
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var title = Text("What's cooking?", 24);
        title.FontWeight = FontWeights.SemiBold;
        stack.Children.Add(title);
        var tip = Text("Enter a URL above or connect to a local server.", 13, "Text.Secondary");
        tip.Margin = new(0, 6, 0, 16);
        stack.Children.Add(tip);
        var row = new WrapPanel();
        foreach (var port in new[] { "3000", "5173", "8080" })
        {
            var b = Button(":" + port, () => Navigate("http://localhost:" + port));
            b.Margin = new(0, 0, 8, 0);
            row.Children.Add(b);
        }
        stack.Children.Add(row);
        _body.Children.Add(stack);
        Status(null);
    }

    private void Navigate(string url)
    {
        if (!WebPolicy.Allowed(url, _localOnly)) throw new ArgumentException("This address is not permitted");
        _html = null;
        _retry.Stop();
        _attempts = 0;
        _address.Text = _url = url;
        if (Core is { } core) TryBrowser(() => { Resume(); core.Navigate(url); }); else Start();
    }

    private async void Start()
    {
        if (_starting || _disposed || _initialized || !_root.IsVisible || _url is null && _html is null) return;
        _starting = true;
        try
        {
            _body.Children.Clear();
            _body.Children.Add(_web);
            var path = Path.Combine(AppPaths.StateRoot, _localOnly ? "local-web" : "web");
            var env = await CoreWebView2Environment.CreateAsync(null, path);
            if (_disposed) return;
            var options = env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = _profile is null;
            options.ProfileName = _profile ?? "block-" + Guid.NewGuid().ToString("N");
            await _web.EnsureCoreWebView2Async(env, options);
            if (_disposed) return;
            var core = _web.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            void Validate(object? sender, CoreWebView2NavigationStartingEventArgs e)
            {
                if (_inlinePending && !e.IsUserInitiated && !e.IsRedirected && e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))
                { _inlinePending = false; return; }
                e.Cancel = e.Uri != "about:blank" && !WebPolicy.Allowed(e.Uri, _localOnly);
                if (e.Cancel) Status("Navigation blocked · check the address or preview policy");
            }
            core.NavigationStarting += Validate;
            core.NavigationStarting += (_, e) =>
            {
                _ready = false;
                _navigation = e.NavigationId;
                _issues.Clear();
                if (_controller != Guid.Empty && (!SameOrigin(e.Uri) &&
                    !(_origin == "about:blank" && _html != null && e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase)))) ReleaseController();
            };
            core.FrameNavigationStarting += Validate;
            core.SourceChanged += (_, _) => { if (!_address.IsKeyboardFocusWithin) _address.Text = Url ?? ""; };
            core.HistoryChanged += (_, _) => { _back.IsEnabled = core.CanGoBack; _forward.IsEnabled = core.CanGoForward; };
            core.NavigationCompleted += (_, e) =>
            {
                if (_disposed) return;
                if (e.NavigationId == _navigation) _ready = e.IsSuccess;
                _inlinePending = false;
                _retry.Stop();
                if (e.IsSuccess) { _attempts = 0; Status(null); _context.Emit("browser.ready", new()); }
                else if (_root.IsVisible && WebPolicy.Allowed(_url, true) && e.WebErrorStatus is CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset)
                {
                    _retry.Interval = TimeSpan.FromSeconds(Math.Min(15, 1 << Math.Min(_attempts++, 4)));
                    Status($"Waiting for the dev server · retry in {_retry.Interval.TotalSeconds:0}s");
                    _retry.Start();
                }
                else Status($"{e.WebErrorStatus} · Start your server, then reload.");
            };
            core.ProcessFailed += (_, _) => Status("Browser process ended · reload or reopen this preview.");
            _initialized = true;
            await WatchActivity(core);
            if (_disposed) return;
            if (_html is not null) { _inlinePending = true; core.NavigateToString(_html); } else core.Navigate(_url!);
            if (_requestedSize != null) await SetViewport(_requestedSize);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!_disposed) Status("WebView2 could not start · " + e.Message);
        }
        finally { _starting = false; }
    }

    public void Focus()
    {
        if (Core is null) _address.Focus(); else _web.Focus();
    }

    public bool Invoke(string action, JsonObject arguments)
    {
        switch (action)
        {
            case "find": Find(); break;
            case "viewport":
                // Report malformed dimensions to the caller before the asynchronous WebView operation.
                WebPolicy.Viewport(arguments);
                _ = SetViewport(arguments);
                break;
            case "suspend": _ = Suspend(); break;
            case "resume": Resume(); break;
            case "navigate" when arguments["url"]?.GetValue<string>() is { } url && WebPolicy.Allowed(url, _localOnly): Navigate(url); break;
            case "html.update" when arguments["html"]?.GetValue<string>() is { } html:
                if (html.Length > 400000) throw new ArgumentException("Use a development server for large HTML documents");
                _html = html; _url = null; _address.Clear(); _retry.Stop(); _attempts = 0;
                if (Core is { } mock) { Resume(); _inlinePending = true; mock.NavigateToString(html); }
                else Start();
                break;
            case "refresh":
                if (Core is { } core)
                {
                    Resume();
                    if (_html != null && Url == null) { _inlinePending = true; core.NavigateToString(_html); }
                    else core.Reload();
                }
                else Start();
                break;
            case "back": if (Core?.CanGoBack == true) Core.GoBack(); break;
            case "forward": if (Core?.CanGoForward == true) Core.GoForward(); break;
            case "zoomIn": _web.ZoomFactor = Math.Min(5, _web.ZoomFactor + .1); break;
            case "zoomOut": _web.ZoomFactor = Math.Max(.25, _web.ZoomFactor - .1); break;
            case "zoomReset": _web.ZoomFactor = 1; break;
            default: return false;
        }
        return true;
    }

    internal async Task<BitmapSource?> CaptureAsync()
    {
        if (Core is not { } core || !_web.IsVisible) return null;
        using var output = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
        output.Position = 0;
        return BitmapFrame.Create(output, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    public void Dispose() { _disposed = true; _suspend.Stop(); _retry.Stop(); _resize.Stop(); _activityUpdate.Stop(); _web.Dispose(); }
}
