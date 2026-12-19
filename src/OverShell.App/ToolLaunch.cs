using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using OverShell.App.Hosting;

namespace OverShell.App;

/// <summary>
/// Running as a .NET tool (DESIGN.md §13). `dotnet tool install` writes a <c>.cmd</c> shim
/// that runs <c>OverShell.exe</c> from the tool store and — being a batch file — waits for
/// it; <c>dnx OverShell</c> waits too. For a command-line verb that is right. For the
/// window it would hold the user's terminal until they close OverShell, so the first
/// process waits for a detached twin to confirm startup, not for its lifetime.
/// <para>
/// The twin is started through ShellExecute, which hands down <em>no</em> inheritable
/// handles: with a plain CreateProcess the twin would keep the wrapper's stdout pipe
/// open, and anything capturing that output (<c>overshell | Out-Null</c>, a script) would
/// wait until the window closed — measured at three minutes before this was understood.
/// </para>
/// </summary>
internal static class ToolLaunch
{
    /// <summary>Passed to the twin so it does not detach again; never shown, never a URL.</summary>
    public const string DetachedMarker = "--detached";
    private const string ReplyPrefix = DetachedMarker + "=";
    private const PipeOptions Options = PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous;
    internal static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// True when this process was started through a tool wrapper: its image lives in a
    /// tool store (<c>\.store\overshell\</c>, from <c>dotnet tool install</c>) or in the
    /// NuGet packages folder (<c>\.nuget\packages\overshell\</c>, from <c>dnx</c>), and
    /// it is not already the twin.
    /// </summary>
    public static bool ShouldDetach(IReadOnlyList<string> args)
    {
        if (args.Any(a => a.Equals(DetachedMarker, StringComparison.OrdinalIgnoreCase) || a.Equals("--no-detach", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        // The NuGet cache can be relocated with NUGET_PACKAGES.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "DotnetToolSettings.xml"))) return true;
        var path = Environment.ProcessPath;
        return path is not null &&
               (path.Contains(@"\.store\overshell\", StringComparison.OrdinalIgnoreCase) ||
                path.Contains(@"\.nuget\packages\overshell\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Only the same executable is passed a private reply address. Older
    /// rollback targets may not understand it.</summary>
    public static async Task DetachAsync(IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate OverShell.exe"))
        {
            UseShellExecute = true,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var id = Guid.NewGuid();
        info.ArgumentList.Add(ReplyPrefix + id.ToString("N"));
        using var pipe = Listen(id);
        using var twin = Process.Start(info) ?? throw new InvalidOperationException("Could not start the OverShell window");
        await WaitForStartupAsync(pipe, twin, StartupTimeout).ConfigureAwait(false);
    }

    internal static string PipeName(Guid id) => $"overshell-launch-{id:N}";
    internal static NamedPipeServerStream Listen(Guid id) => new(PipeName(id), PipeDirection.In, 1, PipeTransmissionMode.Byte, Options);

    internal static async Task WaitForStartupAsync(NamedPipeServerStream pipe, Process twin, TimeSpan timeout)
    {
        using var deadline = new CancellationTokenSource(timeout);
        async Task<Packet> ReadReply()
        {
            await pipe.WaitForConnectionAsync(deadline.Token).ConfigureAwait(false);
            return await LiveProtocol.Read(pipe, deadline.Token).ConfigureAwait(false);
        }
        try
        {
            var reply = ReadReply();
            var exit = twin.WaitForExitAsync(deadline.Token);
            // Routing and launch errors exit immediately. Drain an already written
            // response even if Windows signals process exit before the read completes.
            if (await Task.WhenAny(reply, exit).ConfigureAwait(false) == exit && !deadline.IsCancellationRequested)
                deadline.CancelAfter(TimeSpan.FromMilliseconds(500));
            var result = await reply.ConfigureAwait(false);
            if (result.Pid != twin.Id || result.Kind is not ("ready" or "error"))
                throw new InvalidDataException("Unexpected startup confirmation");
            if (result.Kind == "error") throw new InvalidOperationException(result.Error ?? "Window startup failed");
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            throw new InvalidOperationException(twin.HasExited
                ? $"Window exited before confirming startup (exit {twin.ExitCode}). Check overshell-crash.log in %TEMP%."
                : "Window startup could not be confirmed. Check --instances before retrying.", e);
        }
        finally { deadline.Cancel(); }
    }

    public static async Task ReportAsync(Guid id, string? error)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var pipe = new NamedPipeClientStream(".", PipeName(id), PipeDirection.Out, Options);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await LiveProtocol.Write(pipe, new(error is null ? "ready" : "error", Pid: Environment.ProcessId, Error: error), timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            // A launcher can be interrupted or replaced itself. The UI already
            // owns the session; never relinquish it because a receipt was lost.
            Diagnostics.TraceLog.Agents.Write($"Could not report startup: {e.Message}");
        }
    }

    /// <summary>Do not forward private switches to the session host or URL handler.</summary>
    public static string[] Strip(IReadOnlyList<string> args, out Guid? reply)
    {
        reply = null;
        var count = args.Count;
        if (count > 0 && args[^1].StartsWith(ReplyPrefix, StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(args[^1].AsSpan(ReplyPrefix.Length), "N", out var id))
        {
            reply = id;
            count--;
        }
        return args.Take(count).Where(a => !a.Equals(DetachedMarker, StringComparison.OrdinalIgnoreCase) && !a.Equals("--no-detach", StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
