using System.Text.Json.Nodes;
using OverShell.Core.Agents;

namespace OverShell.Core.Integrations;

/// <summary>Command-line clients use the same reviewed loopback routes as MCP. No implicit ownership between invocations.</summary>
public sealed record TerminalCli(string Method, string Path, JsonObject? Body, string[] Target, bool Follow = false, bool Text = false)
{
    public static TerminalCli Parse(string[] args)
    {
        if (args.Length == 0) throw new ArgumentException("Expected a terminal command");
        var command = args[0].ToLowerInvariant();
        var target = new List<string>();
        string? tab = null, payload = null, run = null, states = null;
        int? timeout = null;
        long after = 0;
        bool prompt = false, follow = false, text = false, enter = true;
        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            string Next() => ++i < args.Length && !args[i].StartsWith("--", StringComparison.Ordinal) ? args[i] : throw new ArgumentException($"{arg} needs a value");
            switch (arg)
            {
                case "--instance" or "--host": target.Add(arg); target.Add(Next()); break;
                case "--timeout" when command is "run" or "wait" or "events":
                    var max = command == "events" ? 30 : 115;
                    if (!int.TryParse(Next(), out var seconds) || seconds < (command == "run" ? 1 : 0) || seconds > max)
                        throw new ArgumentException($"Invalid timeout in seconds (maximum {max})");
                    timeout = seconds;
                    break;
                case "--run" when command == "wait":
                    run = Next();
                    if (!Guid.TryParseExact(run, "N", out _)) throw new ArgumentException("Expected a runId from run");
                    break;
                case "--prompt" when command == "wait": prompt = true; break;
                case "--states" when command == "wait":
                    states = Next();
                    if (states.Split(',').Any(s => !Enum.GetNames<AgentState>().Contains(s, StringComparer.OrdinalIgnoreCase)))
                        throw new ArgumentException("Unknown state. Use a comma-separated list such as Blocked,Error,Done");
                    break;
                case "--text" when command == "capture": text = true; break;
                case "--no-enter" when command == "send": enter = false; break;
                case "--follow" when command == "events": follow = true; break;
                case "--after" when command == "events":
                    if (!long.TryParse(Next(), out after) || after < 0) throw new ArgumentException("Invalid cursor");
                    break;
                case "--" when command is "run" or "send":
                    if (++i != args.Length - 1) throw new ArgumentException("Pass the command or input as one quoted string after --");
                    payload = args[i];
                    break;
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal) || tab != null || command is "tabs" or "events" || arg is "." or "..")
                        throw new ArgumentException("Unexpected argument. See overshell help");
                    tab = arg;
                    break;
            }
        }
        var location = target.ToArray();
        if (command == "tabs") return new("GET", "/v1/tabs", null, location);
        if (command == "events")
        {
            if (follow && timeout == 0) throw new ArgumentException("Use a positive timeout with --follow");
            return new("GET", $"/v1/events?after={after}&timeout={timeout ?? (follow ? 20 : 0)}", null, location, follow);
        }
        if (string.IsNullOrWhiteSpace(tab)) throw new ArgumentException("Supply a tab ID, unique label or alias:name");
        var root = "/v1/tabs/" + Uri.EscapeDataString(tab);
        if (command == "capture") return new("GET", root + "/screen", null, location, Text: text);
        if (command == "wait")
        {
            if ((run != null ? 1 : 0) + (prompt ? 1 : 0) + (states != null ? 1 : 0) > 1)
                throw new ArgumentException("Choose --prompt, --run or --states");
            if (run != null) return new("POST", root + "/result", new() { ["runId"] = run, ["timeoutSeconds"] = timeout ?? 60 }, location);
            return new("GET", $"{root}/wait?timeout={timeout ?? 60}&states={Uri.EscapeDataString(states ?? "")}" + (prompt ? "&prompt=1" : ""), null, location);
        }
        if (payload == null) throw new ArgumentException("Pass the command or input as one quoted string after --");
        if (command == "run") return new("POST", root + "/run", new() { ["command"] = payload, ["timeoutSeconds"] = timeout ?? 60, ["_client"] = "OverShell CLI" }, location);
        if (command == "send") return new("POST", root + "/input", new() { ["text"] = payload, ["enter"] = enter, ["_client"] = "OverShell CLI" }, location);
        throw new ArgumentException("Unknown terminal command");
    }

    public async Task<int> ExecuteAsync(McpServer.Transport transport, TextWriter writer, CancellationToken stop)
    {
        var path = Path;
        while (true)
        {
            var (status, reply) = await transport(Method, path, Body, stop).ConfigureAwait(false);
            if (reply is not JsonObject result) throw new IOException("Invalid response from OverShell");
            if (status != 200 || result.ContainsKey("error")) { writer.WriteLine(result.ToJsonString()); return 1; }
            if (!Follow)
            {
                writer.WriteLine(Text ? result["text"]?.GetValue<string>() : result.ToJsonString());
                if (result["timedOut"]?.GetValue<bool>() == true) return 3;
                return result.ContainsKey("runId") && result["exitCode"]?.GetValue<int>() is not (null or 0) ? 4 : 0;
            }
            if (result["stream"]?.GetValue<string>() is not { } stream || !Guid.TryParseExact(stream, "N", out _) ||
                result["cursor"]?.GetValue<long>() is not { } cursor || result["events"] is not JsonArray entries)
                throw new IOException("Invalid event stream");
            if (result["trimmed"]?.GetValue<bool>() == true) writer.WriteLine("{\"kind\":\"history.trimmed\"}");
            foreach (var entry in entries) writer.WriteLine(entry!.ToJsonString());
            writer.Flush();
            path = $"/v1/events?after={cursor}&stream={stream}" + Path[Path.IndexOf("&timeout=", StringComparison.Ordinal)..];
        }
    }
}
