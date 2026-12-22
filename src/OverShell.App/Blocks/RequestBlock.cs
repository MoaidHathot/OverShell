using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using OverShell.Core;
using OverShell.Core.Blocks;
using static OverShell.App.Blocks.BlockControls;

namespace OverShell.App.Blocks;

/// <summary>Requests originate only from an explicit Send click. No ambient Windows credentials or cookies.</summary>
internal sealed class RequestBlock : IBlockContent
{
    private readonly DockPanel _root = Surface(new DockPanel { Margin = new(12) });
    private readonly TextBox _url = BlockControls.Input();
    private readonly TextBox _body = BlockControls.Input();
    private readonly TextBox _response = BlockControls.Input();
    private readonly ComboBox _verb = new() { ItemsSource = new[] { "GET", "HEAD", "POST", "PUT", "PATCH", "DELETE" }, SelectedIndex = 0, Width = 92 };
    private readonly ComboBox _history = new() { Margin = new(0, 8, 0, 8) };
    private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false })
        { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private readonly bool _local;
    private bool _disposed;
    public object View => _root;
    public RequestBlock(BlockHostContext context, bool local)
    {
        _local = local;
        _url.Text = context.Plan.Input["url"]?.ToString() ?? "";
        _url.Tag = "http://localhost:…";
        _url.Margin = new(8, 0, 8, 0);
        var row = new DockPanel();
        Dock(row, _verb, System.Windows.Controls.Dock.Left);
        Dock(row, Button("Send", Send, true), System.Windows.Controls.Dock.Right);
        row.Children.Add(_url);
        Dock(_root, row, System.Windows.Controls.Dock.Top);
        _history.SelectionChanged += (_, _) => { if (_history.SelectedItem is string item) _url.Text = item; };
        _history.Visibility = Visibility.Collapsed;
        Dock(_root, _history, System.Windows.Controls.Dock.Top);
        _body.Height = 108;
        _body.Margin = new(0, 8, 0, 8);
        _body.AcceptsReturn = true;
        _body.Tag = "JSON request body";
        _body.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _body.VerticalContentAlignment = VerticalAlignment.Top;
        Dock(_root, _body, System.Windows.Controls.Dock.Top);
        _response.VerticalContentAlignment = VerticalAlignment.Top;
        _response.IsReadOnly = true;
        _response.TextWrapping = TextWrapping.Wrap;
        _response.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _root.Children.Add(_response);
    }
    private async void Send()
    {
        if (!WebPolicy.Allowed(_url.Text, _local)) { _response.Text = "Choose an allowed HTTP(S) URL."; return; }
        using var request = new HttpRequestMessage(new HttpMethod((string)_verb.SelectedItem), _url.Text);
        if (_body.Text.Length > 0 && request.Method != HttpMethod.Head && request.Method != HttpMethod.Get)
            request.Content = new StringContent(_body.Text, Encoding.UTF8, "application/json");
        try
        {
            _response.Text = "Waiting for response…";
            using var result = await _client.SendAsync(request);
            var text = await result.Content.ReadAsStringAsync();
            if (_disposed) return;
            _response.Text = $"{(int)result.StatusCode} {result.ReasonPhrase}\n\n" + (Jsonc.Parse(text, out _) is { } obj ? Jsonc.Serialize(obj) : text);
            _history.Items.Insert(0, request.RequestUri!.GetLeftPart(UriPartial.Path));
            if (_history.Items.Count > 20) _history.Items.RemoveAt(20);
            _history.Visibility = Visibility.Visible;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!_disposed) _response.Text = e.Message; }
    }
    public void Focus() => _url.Focus();
    public void Dispose() { _disposed = true; _client.Dispose(); }
}
