using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using OverShell.Core.Integrations;
using OverShell.Core.Tabs;

namespace OverShell.App.Blocks;

/// <summary>Yazi draws its TUI on stderr. Redirect only the structured DDS stream, never parse terminal cells.</summary>
internal static class YaziAdapter
{
    public static ProcessLaunch Wrap(ProcessLaunch command)
    {
        // A GUI subsystem apphost does not own the pseudoconsole when it spawns Yazi.
        // Run this assembly through the console host; a standalone install may lack it.
        var dotnet = Path.GetFullPath("../../../dotnet.exe", RuntimeEnvironment.GetRuntimeDirectory());
        if (!File.Exists(dotnet)) dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        return File.Exists(dotnet) ? new(dotnet, [typeof(App).Assembly.Location, "--yazi-block", command.Executable,
            "--local-events=hover,cd", ..command.Arguments ?? []]) : command;
    }

    internal static async Task<int> Run(string[] arguments, EndpointInfo? endpoint)
    {
        if (arguments.Length == 0) return 2;
        var info = new ProcessStartInfo(arguments[0]) { UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var argument in arguments.Skip(1)) info.ArgumentList.Add(argument);
        using var child = Process.Start(info) ?? throw new InvalidOperationException("Could not start Yazi");
        var updates = Channel.CreateBounded<string>(new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest });
        var drain = Task.Run(async () =>
        {
            await foreach (var line in updates.Reader.ReadAllAsync())
            {
                try
                {
                    var pieces = line.Split(',', 4);
                    if (pieces.Length != 4 || pieces[0] is not ("cd" or "hover") || JsonNode.Parse(pieces[3])?["url"]?.ToString() is not { } path) continue;
                    await BlockClient.Send(endpoint!, "manage", new()
                    {
                        ["action"] = "emit", ["event"] = pieces[0] == "cd" ? "directory.changed" : "selection.changed",
                        ["block"] = Environment.GetEnvironmentVariable("OVERSHELL_TAB_ID"), ["data"] = new JsonObject { ["path"] = path }
                    }).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OutOfMemoryException) { Debug.WriteLine(e.Message); }
            }
        });
        while (await child.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
            if (endpoint is not null) updates.Writer.TryWrite(line);
        updates.Writer.TryComplete();
        await child.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAny(drain, Task.Delay(300)).ConfigureAwait(false);
        return child.ExitCode;
    }
}
