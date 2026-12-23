using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace OverShell.Core.Integrations;

public static class BlockClient
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(135) };

    public static async Task<JsonObject> Send(EndpointInfo info, string operation, JsonObject args)
    {
        if (!info.IsAlive || !Uri.TryCreate(info.Url, UriKind.Absolute, out var target) || target.Scheme != "http" || target.Host != "127.0.0.1")
            throw new InvalidOperationException("No running OverShell window");
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(target, "/v1/blocks/" + operation));
        request.Headers.Authorization = new("Bearer", info.Token);
        request.Content = new StringContent(args.ToJsonString(), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request).ConfigureAwait(false);
        var result = JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)) as JsonObject;
        if (result is null || !response.IsSuccessStatusCode && result["error"] is null) throw new IOException($"Block request failed ({(int)response.StatusCode})");
        return result;
    }

    public static (string Operation, JsonObject Body) Parse(string[] args, string directory)
    {
        var index = 0;
        string Next() => index < args.Length && !args[index].StartsWith("--", StringComparison.Ordinal) ? args[index++] : throw new ArgumentException("Missing argument. See overshell help");
        var command = Next();
        var body = new JsonObject();
        var input = new JsonObject();
        var placement = new JsonObject();
        string operation;
        switch (command)
        {
            case "mode":
                var mode = Next();
                operation = mode == "list" ? "modes" : "mode";
                body["id"] = mode;
                break;
            case "open": operation = "smart"; body["target"] = Next(); break;
            case "task": operation = "task"; body["id"] = Next(); break;
            case "project": operation = "project"; body["id"] = Next(); break;
            case "pick": operation = "pick"; body["intent"] = Next(); break;
            case "app":
                var op = Next();
                operation = op switch { "toggle" => op, "open" or "new" => "open", "list" => "apps", _ => throw new ArgumentException("Use app open|toggle|new|list") };
                if (operation != "apps") body["app"] = Next();
                if (op == "new") body["new"] = true;
                break;
            case "intent":
                operation = Next() switch { "list" => "intents", "describe" => "describe", _ => throw new ArgumentException("Use intent list|describe") };
                if (operation == "describe") body["intent"] = Next();
                break;
            case "block":
                var action = Next();
                operation = action == "list" ? "list" : "manage";
                if (operation == "manage") body["action"] = action;
                break;
            default: throw new ArgumentException("Expected open, app, intent, block, mode, task, project or pick");
        }
        if (operation is "open" or "smart" or "pick" or "task" or "project" or "toggle") body["activate"] = true;
        if (operation is not ("list" or "manage" or "modes")) body["cwd"] = directory;
        while (index < args.Length)
        {
            var option = args[index++];
            switch (option)
            {
                case "--cwd": body["cwd"] = Path.GetFullPath(Next(), directory); break;
                case "--position" or "--before-tab" or "--after-tab" when operation is "open" or "smart" or "toggle":
                    if (body.ContainsKey("position")) throw new ArgumentException("Choose one tab position");
                    var where = Next();
                    body["position"] = option == "--position" ? Tabs.TabPlacement.Named(where) ?? throw new ArgumentException("Unknown tab position")
                        : new JsonObject { [option == "--before-tab" ? "before" : "after"] = where };
                    break;
                case "--source": case "--title": case "--app": case "--key": case "--event": body[option[2..]] = Next(); break;
                case "--to-tab": case "--to": body["to"] = Next(); break;
                case "--id": body["block"] = Next(); break;
                case "--background": body["activate"] = false; break;
                case "--activate": body["activate"] = true; break;
                case "--multiple": input["multiple"] = true; break;
                case "--json": body["json"] = true; break;
                case "--timeout": body["timeoutSeconds"] = int.Parse(Next()); break;
                case "--show" or "--hide" or "--toggle" when operation == "mode": body["action"] = option[2..]; break;
                case "--companion": body["companion"] = new JsonObject { ["key"] = Next() }; break;
                case "--input": input = JsonNode.Parse(Next())!.AsObject(); break;
                case "--data": body["data"] = JsonNode.Parse(Next())!.AsObject(); break;
                case "--content": body["content"] = Jsonc.ReadFile(Path.GetFullPath(Next(), directory), out var error) as JsonObject ?? throw new ArgumentException(error ?? "Missing UI file"); break;
                case "--path": case "--url": (operation == "manage" ? body : input)[option[2..]] = Next(); break;
                case "--html": (operation == "manage" ? body : input)["html"] = Next(); break;
                case "--line" or "--column": (operation == "manage" ? body : input)[option[2..]] = int.Parse(Next()); break;
                case "--width" or "--height" when operation == "manage": body[option[2..]] = int.Parse(Next()); break;
                case "--width" or "--height": placement[option[2..]] = Next(); break;
                case "--before" or "--after": (operation == "manage" ? body : input)[option[2..]] = Next(); break;
                case "--text" when operation == "manage": body["text"] = Next(); break;
                case "--preserve" when operation == "manage": body["preserve"] = true; break;
                case "--tests" or "--plan" when operation == "mode": input[option[2..]] = Next(); break;
                case "--float": case "--tab": case "--detached": placement["mode"] = option == "--float" ? "floating" : option[2..]; break;
                case "--left": case "--right": case "--above": case "--below":
                    if (operation == "manage") body["direction"] = option[2..];
                    else { placement["mode"] = "split"; placement["direction"] = option[2..]; }
                    break;
                case "--size": (operation == "manage" ? body : placement)["size"] = Next(); break;
                default: throw new ArgumentException($"Unknown block option '{option}'");
            }
        }
        if (body["position"] is { } position)
        {
            _ = Tabs.TabPosition.Parse(position);
            if (placement["mode"]?.ToString() is not (null or "tab"))
                throw new ArgumentException("A tab position cannot be used with a split, float or detached window");
        }
        if (input.Count > 0) body["input"] = input;
        if (placement.Count > 0) body["presentation"] = placement;
        var cwd = body["cwd"]?.ToString() ?? directory;
        if (operation == "smart" && body["target"]?.ToString() is { } target && Blocks.AppCatalog.Identifier(target) &&
            (target.Contains('.') || body.ContainsKey("content")) && !File.Exists(Path.Combine(cwd, target)) && !Directory.Exists(Path.Combine(cwd, target)))
        {
            body.Remove("target"); body["intent"] = target; operation = "open";
        }
        return (operation, body);
    }
}
