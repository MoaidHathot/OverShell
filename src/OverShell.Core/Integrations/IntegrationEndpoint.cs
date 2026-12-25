using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace OverShell.Core.Integrations;

/// <summary>A tab as the diagnostics endpoint describes it.</summary>
public sealed record TabSummary(string Id, string Label, string? Harness, string State, string? Project, string? Explain);

/// <summary>
/// The one door every harness integration comes through: a loopback HTTP listener with a
/// per-run bearer token. Copilot hooks (via a <c>cmd.exe</c>+<c>curl</c> shim), the
/// OpenCode plugin (<c>fetch</c>), a PowerShell one-liner — anything that can POST JSON.
/// <para>
/// Requests are parsed here on a listener thread; <see cref="ReportReceived"/> fires on
/// that thread and the UI layer marshals. Nothing in this class knows what a tab is.
/// </para>
/// </summary>
public sealed class IntegrationEndpoint : IDisposable
{
    private const int MaxBodyBytes = 256 * 1024;

    private HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public IntegrationEndpoint()
    {
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
    }

    public string Token { get; }

    public int Port { get; private set; }

    /// <summary>e.g. <c>http://127.0.0.1:54321</c>, no trailing slash.</summary>
    public string BaseUrl => $"http://127.0.0.1:{Port}";

    public bool IsRunning => _listener.IsListening;

    /// <summary>Raised on the listener thread.</summary>
    public event Action<IntegrationReport>? ReportReceived;

    /// <summary>Supplies <c>GET /v1/tabs</c>. Set by the UI layer; called on the listener thread.</summary>
    public Func<IReadOnlyList<TabSummary>>? TabsProvider { get; set; }

    /// <summary>Commands for the integrations to carry out, per tab (§12.17): the UI enqueues, the harness's plugin long-polls.</summary>
    public TabCommandQueue Commands { get; } = new();

    /// <summary>
    /// The control API (§12.18) when it is on: set by the UI layer, null when
    /// <c>endpoint.control</c> is off - the routes then answer 403 and the endpoint is what it
    /// was before, a place for reports and polls.
    /// </summary>
    public ShellControl? Control { get; set; }
    public Func<string, JsonObject, Task<WorkResponse>>? Work { get; set; }

    /// <summary>For a hosted terminal, forward control requests to its current window only.
    /// Reports and command polling always terminate here, even with no attached UI.</summary>
    public EndpointInfo? AttachedWindow { get; set; }
    public string? SourceBlock { get; init; }
    private static readonly HttpClient Relay = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { Timeout = TimeSpan.FromSeconds(125) };

    /// <summary>How long a poll with nothing waiting is held before an empty answer.</summary>
    public static readonly TimeSpan PollHold = TimeSpan.FromSeconds(25);

    /// <summary>Every request, for the trace log: method, path, status, elapsed.</summary>
    public event Action<string>? Trace;

    /// <summary>Environment a child process needs to reach this endpoint.</summary>
    public IReadOnlyDictionary<string, string?> EnvironmentFor(string tabId) => new Dictionary<string, string?>
    {
        ["OVERSHELL_ENDPOINT"] = BaseUrl,
        ["OVERSHELL_TOKEN"] = Token,
        ["OVERSHELL_TAB_ID"] = tabId,
        ["OVERSHELL_BLOCK_ID"] = tabId,
        // Copilot CLI refuses plain http hooks unless told localhost is fine.
        ["COPILOT_HOOK_ALLOW_LOCALHOST"] = "1",
    };

    /// <summary>Binds a free ephemeral port. Throws if none of a few dozen attempts succeeds.</summary>
    public void Start()
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            var port = RandomNumberGenerator.GetInt32(49152, 65535);
            try
            {
                _listener.Prefixes.Clear();
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();
                Port = port;
                _loop = Task.Run(LoopAsync);
                return;
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
            {
                // Port taken or reserved (Hyper-V and WSL reserve whole ranges in 49152-65535).
                // A failed Start() leaves the HttpListener disposed - the next Prefixes.Clear()
                // would throw ObjectDisposedException - so every attempt gets a fresh one.
                _listener = new HttpListener();
            }
        }

        throw new InvalidOperationException("No free loopback port for the integration endpoint.");
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _listener.Stop();
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        _stop.Dispose();
    }

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (_stop.IsCancellationRequested)
            {
                return;
            }
            catch (HttpListenerException)
            {
                continue;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var request = context.Request;
        var response = context.Response;
        var path = request.Url?.AbsolutePath.TrimEnd('/') ?? string.Empty;
        int status;

        try
        {
            status = await RouteAsync(request, response, path).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            status = 500;
            await WriteAsync(response, 500, new JsonObject { ["error"] = e.Message }).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                response.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        Trace?.Invoke($"{request.HttpMethod} {path} -> {status} in {System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");
    }

    private async Task<int> RouteAsync(HttpListenerRequest request, HttpListenerResponse response, string path)
    {
        if (path == "/v1/health")
        {
            return await WriteAsync(response, 200, new JsonObject { ["ok"] = true }).ConfigureAwait(false);
        }

        if (!Authorized(request))
        {
            return await WriteAsync(response, 401, new JsonObject { ["error"] = "unauthorized" }).ConfigureAwait(false);
        }

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (path == "/v1/events" && request.HttpMethod == "GET")
        {
            if (AttachedWindow is { } attached) return await ForwardAsync(attached, request, response).ConfigureAwait(false);
            if (Control is not { } active) return await WriteAsync(response, 403, new JsonObject { ["error"] = "Workspace control unavailable" }).ConfigureAwait(false);
            if (!long.TryParse(request.QueryString["after"] ?? "0", out var after) || after < 0 ||
                !int.TryParse(request.QueryString["timeout"] ?? "0", out var seconds) || seconds is < 0 or > 30)
                return await WriteResultAsync(response, ControlResult.BadRequest("Use a non-negative cursor and a timeout of 0–30 seconds")).ConfigureAwait(false);
            var events = await active.Events.ReadAsync(after, request.QueryString["stream"], TimeSpan.FromSeconds(seconds), _stop.Token).ConfigureAwait(false);
            if (active != Control || !active.IsConnected) return await WriteResultAsync(response, ControlResult.Disconnected).ConfigureAwait(false);
            return await WriteAsync(response, events["error"] == null ? 200 : 409, events).ConfigureAwait(false);
        }
        if (segments is ["v1", "work", var operation])
        {
            if (AttachedWindow is { } attached) return await ForwardAsync(attached, request, response).ConfigureAwait(false);
            if (Control is not { } active || Work is not { } handler)
                return await WriteAsync(response, 403, new JsonObject { ["error"] = "Workspace control unavailable" }).ConfigureAwait(false);
            if (!active.IsConnected) return await WriteResultAsync(response, ControlResult.Disconnected).ConfigureAwait(false);
            var args = new JsonObject();
            if (operation != "capabilities" || request.HttpMethod != "GET")
            {
                if (request.HttpMethod != "POST" || await ReadBodyAsync(request).ConfigureAwait(false) is not { } input || Jsonc.Parse(input, out _) is not JsonObject obj)
                    return await WriteAsync(response, 400, new JsonObject { ["error"] = "A JSON object is required" }).ConfigureAwait(false);
                args = obj;
            }
            var answer = await handler(operation, args).ConfigureAwait(false);
            return await WriteAsync(response, answer.Status, answer.Body).ConfigureAwait(false);
        }
        var onTabs = segments.Length >= 2 && segments[0] == "v1" && segments[1] == "tabs";
        var tabKey = onTabs && segments.Length >= 3 ? Uri.UnescapeDataString(segments[2]) : null;
        var leaf = onTabs && segments.Length == 4 ? segments[3] : null;

        if (request.HttpMethod == "GET" && onTabs && segments.Length == 2)
        {
            if (AttachedWindow is { } window) return await ForwardAsync(window, request, response).ConfigureAwait(false);
            // The control's description when it is on (a superset), the summary otherwise.
            if (Control is { } control)
            {
                return await WriteAsync(response, 200, new JsonObject { ["tabs"] = await control.ListAsync().ConfigureAwait(false) }).ConfigureAwait(false);
            }

            var tabs = new JsonArray();
            foreach (var t in TabsProvider?.Invoke() ?? [])
            {
                tabs.Add(new JsonObject
                {
                    ["id"] = t.Id, ["label"] = t.Label, ["harness"] = t.Harness, ["state"] = t.State, ["project"] = t.Project, ["explain"] = t.Explain,
                });
            }

            return await WriteAsync(response, 200, new JsonObject { ["tabs"] = tabs }).ConfigureAwait(false);
        }

        // GET /v1/tabs/{tabId}/commands?after=N - a long poll for the integration's work queue (12.17).
        if (request.HttpMethod == "GET" && tabKey is not null && leaf == "commands")
        {
            _ = long.TryParse(request.QueryString["after"], out var after);
            var hold = PollHold;
            if (int.TryParse(request.QueryString["holdMs"], out var holdMs))
            {
                hold = TimeSpan.FromMilliseconds(Math.Clamp(holdMs, 0, 30000));
            }

            var commands = await Commands.PollAsync(tabKey, after, hold).ConfigureAwait(false);
            var array = new JsonArray();
            foreach (var command in commands)
            {
                array.Add(command.ToJson());
            }

            return await WriteAsync(response, 200, new JsonObject { ["commands"] = array }).ConfigureAwait(false);
        }

        // ---- the control API (12.18): everything else under /v1/tabs ----
        var blockRoute = segments is ["v1", "blocks"] or ["v1", "blocks", "open" or "toggle" or "list" or "apps" or "intents" or "describe" or "manage" or "mode" or "modes" or "pick" or "task" or "project" or "smart" or "browser"];
        var controlRoute = blockRoute || path == "/v1/navigation/return" || onTabs && (
            (request.HttpMethod == "POST" && segments.Length == 2) ||
            (request.HttpMethod is "GET" or "DELETE" && segments.Length == 3) ||
            (segments.Length == 4 && leaf is "screen" or "wait" or "input" or "run" or "result" or "reply" or "alias" or "presentation" or "shortcut" or "lifetime"));
        if (controlRoute)
        {
            if (AttachedWindow is { } window) return await ForwardAsync(window, request, response).ConfigureAwait(false);
            if (Control is not { } control)
            {
                return await WriteAsync(response, 403, new JsonObject { ["error"] = "the control API is off (settings: endpoint.control)" }).ConfigureAwait(false);
            }

            if (blockRoute)
            {
                var op = segments.Length == 3 ? segments[2] : "list";
                if (request.HttpMethod != "POST" && !(request.HttpMethod == "GET" && op is "list" or "apps" or "intents" or "modes"))
                    return await WriteAsync(response, 405, new JsonObject { ["error"] = "method not allowed" }).ConfigureAwait(false);
                var args = request.HttpMethod == "GET" ? new JsonObject() : Jsonc.Parse(await ReadBodyAsync(request).ConfigureAwait(false) ?? "", out _) as JsonObject;
                if (args is null) return await WriteAsync(response, 400, new JsonObject { ["error"] = "Expected a JSON object" }).ConfigureAwait(false);
                if (request.Headers["X-OverShell-Source"] is { } source && (args["source"] is null || args["source"]?.ToString() == "self")) args["source"] = source;
                var result = await control.BlocksAsync(op, args, _stop.Token).ConfigureAwait(false);
                return await WriteAsync(response, result["error"] is null ? 200 : 400, result).ConfigureAwait(false);
            }
            return await RouteControlAsync(control, request, response, segments, tabKey, leaf).ConfigureAwait(false);
        }

        if (request.HttpMethod != "POST")
        {
            return await WriteAsync(response, 405, new JsonObject { ["error"] = "method not allowed" }).ConfigureAwait(false);
        }

        var body = await ReadBodyAsync(request).ConfigureAwait(false);
        var node = body is null ? null : Jsonc.Parse(body, out _);

        if (path == "/v1/report")
        {
            var report = IntegrationReport.Parse(string.Empty, node, out var error);
            if (report is null)
            {
                return await WriteAsync(response, 400, new JsonObject { ["error"] = error }).ConfigureAwait(false);
            }

            ReportReceived?.Invoke(report);
            return await WriteAsync(response, 200, new JsonObject { ["ok"] = true }).ConfigureAwait(false);
        }

        if (path == "/v1/release")
        {
            var tab = (node as JsonObject)?["tab"]?.GetValue<string>();
            var source = (node as JsonObject)?["source"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(tab) || string.IsNullOrWhiteSpace(source))
            {
                return await WriteAsync(response, 400, new JsonObject { ["error"] = "\"tab\" and \"source\" are required" }).ConfigureAwait(false);
            }

            ReportReceived?.Invoke(new IntegrationReport(tab, source, null, Agents.AgentState.Exited, null, "released", null, null, null, Release: true));
            return await WriteAsync(response, 200, new JsonObject { ["ok"] = true }).ConfigureAwait(false);
        }

        // /v1/copilot/{tabId}/{event}, /v1/claude/{tabId}/{event}, /v1/codex/{tabId}/notify: raw hook payloads, translated.
        if (segments.Length == 4 && segments[0] == "v1" && segments[1] is "copilot" or "claude" or "codex")
        {
            var tabId = Uri.UnescapeDataString(segments[2]);
            var report = segments[1] switch
            {
                "copilot" => CopilotHookTranslator.Translate(tabId, segments[3], node),
                "claude" => ClaudeHookTranslator.Translate(tabId, segments[3], node),
                _ => CodexNotifyTranslator.Translate(tabId, node),
            };
            if (report is not null)
            {
                ReportReceived?.Invoke(report);
            }

            return await WriteAsync(response, 200, new JsonObject { ["ok"] = true }).ConfigureAwait(false);
        }

        return await WriteAsync(response, 404, new JsonObject { ["error"] = "not found" }).ConfigureAwait(false);
    }

    /// <summary>
    /// The control routes (§12.18), each a spelling of one <see cref="ShellControl"/> call:
    /// <c>GET /v1/tabs/{tab}</c>, <c>GET .../screen</c>, <c>GET .../wait?states=&amp;timeout=</c>,
    /// <c>POST /v1/tabs</c>, <c>POST .../input</c>, <c>POST .../reply</c>, <c>DELETE /v1/tabs/{tab}</c>.
    /// A tab is its id or a unique label.
    /// </summary>
    private async Task<int> RouteControlAsync(ShellControl control, HttpListenerRequest request, HttpListenerResponse response, string[] segments, string? tabKey, string? leaf)
    {
        // A client may have cached this endpoint before its discovery file was
        // removed. Only cached tab descriptions are meaningful after pipe loss.
        if (!control.IsConnected && (request.HttpMethod != "GET" || leaf is not null))
            return await WriteResultAsync(response, ControlResult.Disconnected).ConfigureAwait(false);
        if (segments.SequenceEqual(new[] { "v1", "navigation", "return" }))
            return request.HttpMethod == "POST"
                ? await WriteResultAsync(response, await control.ReturnAsync().ConfigureAwait(false)).ConfigureAwait(false)
                : await WriteAsync(response, 405, new JsonObject { ["error"] = "method not allowed" }).ConfigureAwait(false);
        if (request.HttpMethod == "POST" && segments.Length == 2)
        {
            var body = await ReadBodyAsync(request).ConfigureAwait(false);
            var node = (body is null ? null : Jsonc.Parse(body, out _)) as JsonObject ?? new JsonObject();
            var (tab, result) = await control.OpenAsync(node).ConfigureAwait(false);
            return tab is null
                ? await WriteResultAsync(response, result).ConfigureAwait(false)
                : await WriteAsync(response, 201, tab).ConfigureAwait(false);
        }

        if (tabKey is null)
        {
            return await WriteAsync(response, 404, new JsonObject { ["error"] = "not found" }).ConfigureAwait(false);
        }

        if (request.HttpMethod == "DELETE" && segments.Length == 3)
        {
            return await WriteResultAsync(response, await control.CloseAsync(tabKey).ConfigureAwait(false)).ConfigureAwait(false);
        }

        if (request.HttpMethod == "GET")
        {
            switch (leaf)
            {
                case null:
                {
                    var tab = await control.DescribeAsync(tabKey).ConfigureAwait(false);
                    return tab is null
                        ? await WriteResultAsync(response, ControlResult.NotFound(tabKey)).ConfigureAwait(false)
                        : await WriteAsync(response, 200, tab).ConfigureAwait(false);
                }

                case "screen":
                {
                    var screen = await control.ScreenAsync(tabKey).ConfigureAwait(false);
                    return screen is null
                        ? await WriteResultAsync(response, ControlResult.NotFound(tabKey)).ConfigureAwait(false)
                        : await WriteAsync(response, 200, screen).ConfigureAwait(false);
                }

                case "wait":
                {
                    var timeout = TimeSpan.FromSeconds(60);
                    if (double.TryParse(request.QueryString["timeout"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
                    {
                        timeout = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, ShellControl.MaxWait.TotalSeconds));
                    }

                    var states = ShellControl.ParseStates(request.QueryString["states"]);
                    var outcome = await control.WaitAsync(tabKey, states, timeout, _stop.Token, request.QueryString["prompt"] == "1").ConfigureAwait(false);
                    return await WriteAsync(response, 200, outcome).ConfigureAwait(false);
                }
            }

            return await WriteAsync(response, 405, new JsonObject { ["error"] = "method not allowed" }).ConfigureAwait(false);
        }

        if (request.HttpMethod == "POST" && leaf is "input" or "run" or "result" or "reply" or "alias" or "presentation" or "shortcut" or "lifetime")
        {
            var body = await ReadBodyAsync(request).ConfigureAwait(false);
            var node = (body is null ? null : Jsonc.Parse(body, out _)) as JsonObject;
            if (leaf == "result")
            {
                var id = ShellControl.Str(node, "runId");
                if (!Guid.TryParseExact(id, "N", out _)) return await WriteResultAsync(response, ControlResult.BadRequest("A runId is required")).ConfigureAwait(false);
                var wait = int.TryParse(ShellControl.Str(node, "timeoutSeconds"), out var value) ? Math.Clamp(value, 0, 115) : 0;
                var receipt = await control.ResultAsync(tabKey, id!, ShellControl.Controller(node), wait, _stop.Token).ConfigureAwait(false);
                return await WriteResultAsync(response, control == Control ? receipt : ControlResult.Disconnected).ConfigureAwait(false);
            }
            if (leaf == "lifetime")
                return await WriteResultAsync(response, await control.LifetimeAsync(tabKey, node ?? new JsonObject()).ConfigureAwait(false)).ConfigureAwait(false);
            if (leaf == "presentation")
                return await WriteResultAsync(response, await control.PresentAsync(tabKey, ShellControl.Str(node, "mode") ?? "", node).ConfigureAwait(false)).ConfigureAwait(false);
            if (leaf == "shortcut")
            {
                var (binding, outcome) = await control.ShortcutAsync(tabKey, node ?? new JsonObject()).ConfigureAwait(false);
                return binding is null ? await WriteResultAsync(response, outcome).ConfigureAwait(false)
                    : await WriteAsync(response, 200, binding).ConfigureAwait(false);
            }
            if (leaf == "alias")
            {
                if (node is null || !node.ContainsKey("alias") || node["alias"] is not null && !(node["alias"] is JsonValue value && value.TryGetValue<string>(out _)))
                    return await WriteResultAsync(response, ControlResult.BadRequest("alias must be text or null")).ConfigureAwait(false);
                return await WriteResultAsync(response, await control.AliasAsync(tabKey, node["alias"]?.GetValue<string>()).ConfigureAwait(false)).ConfigureAwait(false);
            }
            if (leaf is "input" or "run")
            {
                var run = leaf == "run";
                var enter = ShellControl.Bool(node, "enter");
                if (!run && enter == true && node != null && !node.ContainsKey("text")) node["text"] = "";
                var field = run ? "command" : "text";
                if (node is null || node[field] is not JsonValue value || !value.TryGetValue<string>(out var text) ||
                    (node.ContainsKey("enter") && enter == null) || run && (string.IsNullOrWhiteSpace(text) || text.Any(char.IsControl) || text.Length > 8192))
                    return await WriteResultAsync(response, ControlResult.BadRequest(run ? "Send one command line up to 8192 characters" : "Expected text and an optional boolean enter")).ConfigureAwait(false);
                var timeout = int.TryParse(ShellControl.Str(node, "timeoutSeconds"), out var seconds) ? Math.Clamp(seconds, 1, 115) : 60;
                var input = new InputRequest(text, run || enter != false, ShellControl.Controller(node), run ? timeout : null)
                    { Client = ShellControl.Str(node, "_client") };
                return await WriteResultAsync(response, await control.InputAsync(tabKey, input, _stop.Token).ConfigureAwait(false)).ConfigureAwait(false);
            }

            return await WriteResultAsync(response, await control.ReplyAsync(tabKey, ShellControl.Str(node, "answer"), ShellControl.Str(node, "text"),
                ShellControl.Str(node, "_client"), ShellControl.Controller(node)).ConfigureAwait(false)).ConfigureAwait(false);
        }

        return await WriteAsync(response, 405, new JsonObject { ["error"] = "method not allowed" }).ConfigureAwait(false);
    }

    private static Task<int> WriteResultAsync(HttpListenerResponse response, ControlResult result) => result.Status switch
    {
        ControlStatus.Ok => WriteAsync(response, 200, result.Data ?? new JsonObject { ["ok"] = true }),
        ControlStatus.NotFound => WriteAsync(response, 404, new JsonObject { ["error"] = result.Message ?? "not found" }),
        ControlStatus.BadRequest => WriteAsync(response, 400, new JsonObject { ["error"] = result.Message ?? "bad request" }),
        ControlStatus.Disconnected => WriteAsync(response, 503, new JsonObject { ["error"] = result.Message }),
        _ => WriteAsync(response, 409, new JsonObject { ["error"] = result.Message ?? "refused" }),
    };

    private async Task<int> ForwardAsync(EndpointInfo window, HttpListenerRequest request, HttpListenerResponse response)
    {
        if (!Uri.TryCreate(window.Url, UriKind.Absolute, out var target) || target.Scheme != "http" || target.Host != "127.0.0.1")
            throw new InvalidOperationException("Expected a local UI endpoint");
        var query = request.QueryString;
        var fields = string.Join('&', query.AllKeys.OfType<string>().Where(k => !k.Equals("token", StringComparison.OrdinalIgnoreCase))
            .Select(k => Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString(query[k] ?? "")));
        var url = new UriBuilder(target) { Path = request.Url!.AbsolutePath, Query = fields };
        using var message = new HttpRequestMessage(new HttpMethod(request.HttpMethod), url.Uri);
        message.Headers.Authorization = new("Bearer", window.Token);
        if (SourceBlock is not null) message.Headers.Add("X-OverShell-Source", SourceBlock);
        if (request.HasEntityBody && await ReadBodyAsync(request).ConfigureAwait(false) is { } body)
            message.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var result = await Relay.SendAsync(message).ConfigureAwait(false);
        response.StatusCode = (int)result.StatusCode;
        response.ContentType = "application/json";
        await result.Content.CopyToAsync(response.OutputStream).ConfigureAwait(false);
        return response.StatusCode;
    }

    private bool Authorized(HttpListenerRequest request)
    {
        var header = request.Headers["Authorization"];
        if (header is not null && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(header[7..].Trim()),
                Encoding.ASCII.GetBytes(Token));
        }

        // The cmd.exe + curl shim cannot quote a header, so the token may ride in the query string.
        var query = request.QueryString["token"];
        return query is not null &&
               CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(query), Encoding.ASCII.GetBytes(Token));
    }

    private static async Task<string?> ReadBodyAsync(HttpListenerRequest request)
    {
        if (!request.HasEntityBody)
        {
            return null;
        }

        if (request.ContentLength64 > MaxBodyBytes)
        {
            return null;
        }

        using var reader = new StreamReader(request.InputStream, request.ContentEncoding ?? Encoding.UTF8);
        var buffer = new char[MaxBodyBytes];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await reader.ReadAsync(buffer.AsMemory(total)).ConfigureAwait(false)) > 0)
        {
            total += read;
        }

        return new string(buffer, 0, total);
    }

    private static async Task<int> WriteAsync(HttpListenerResponse response, int status, JsonObject body)
    {
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        response.StatusCode = status;
        response.ContentType = "application/json";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        return status;
    }
}
