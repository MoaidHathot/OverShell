using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace OverShell.App.Terminal.ConPty;

/// <summary>
/// A local process behind a Windows pseudoconsole, driven directly through the ConPTY
/// API. Owns the pipes, the console host handle, the child process and one I/O thread.
/// <para>
/// Modelled on Windows Terminal's <c>ConptyConnection</c>: the child gets a private
/// environment block (<c>WT_SESSION</c>, <c>WT_PROFILE_ID</c>, profile overrides), the
/// host's reference handle is released right after launch so it exits when the last
/// client leaves, and when the child exits the pseudoconsole is closed, the output pipe
/// drained to the end, and only then is the exit reported — so no trailing output is lost.
/// </para>
/// </summary>
public sealed unsafe class ConPtySession : ITerminalSession
{
    private const int ReadBufferSize = 16 * 1024;
    private const int DrainTimeoutMs = 5_000;
    private const int GracefulExitTimeoutMs = 2_000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly Lock _gate = new();
    private readonly Lock _writeGate = new();
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly string? _programToken;

    private SafeFileHandle? _inputWrite;
    private SafeFileHandle? _outputRead;
    private FileStream? _input;
    private nint _hpc;
    private SafeProcessHandle? _process;
    private ProcessWaitHandle? _processWait;
    private RegisteredWaitHandle? _exitWait;
    private Thread? _ioThread;

    private int _columns;
    private int _rows;
    private bool _startRequested;
    private volatile bool _started;
    private volatile bool _inputClosed;
    private volatile bool _exited;
    private volatile bool _disposed;
    private int _exitSignalled;
    private int? _exitCode;
    private volatile int _processId;

    public ConPtySession(SessionDescriptor descriptor) : this(descriptor, null) { }

    internal ConPtySession(SessionDescriptor descriptor, string? programToken)
    {
        Descriptor = descriptor;
        _programToken = programToken;
    }

    public SessionDescriptor Descriptor { get; }

    public bool HasStarted => _started;

    public bool IsRunning => _started && !_exited;

    public int? ExitCode => _exitCode;

    public int? ProcessId => _processId == 0 ? null : _processId;

    public event EventHandler? Started;

    public event EventHandler? Exited;

    public event EventHandler<string>? OutputReceived;

    public void Start(int columns, int rows)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_startRequested)
            {
                throw new InvalidOperationException("The session has already been started.");
            }

            _startRequested = true;
            _columns = Math.Max(columns, 1);
            _rows = Math.Max(rows, 1);
        }

        // One dedicated thread per session: it launches, then blocks on the output pipe
        // for the lifetime of the child. Not a pool thread — reads block for minutes.
        _ioThread = new Thread(Run)
        {
            IsBackground = true,
            Name = "OverShell ConPTY I/O",
        };
        _ioThread.Start();
    }

    public void WriteInput(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || _inputClosed || _disposed || !_started)
        {
            return;
        }

        var buffer = text.Length <= 512
            ? stackalloc byte[text.Length * 3]
            : new byte[Utf8.GetMaxByteCount(text.Length)];

        var count = Utf8.GetBytes(text, buffer);

        lock (_writeGate)
        {
            if (_input is null || _inputClosed)
            {
                return;
            }

            try
            {
                _input.Write(buffer[..count]);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // The host went away under us; from here on input is simply dropped.
                _inputClosed = true;
            }
        }
    }

    public void Resize(int columns, int rows)
    {
        if (columns < 1 || rows < 1)
        {
            return;
        }

        lock (_gate)
        {
            _columns = columns;
            _rows = rows;

            if (_hpc != 0)
            {
                _ = ConPtyNative.ResizePseudoConsole(_hpc, new ConPtyNative.Coord { X = (short)columns, Y = (short)rows });
            }
        }
    }

    /// <summary>
    /// Flag only. The input pipe stays open: closing it makes the console host tear the
    /// session down, and this call must be safe to make while the surface is still alive.
    /// </summary>
    public void CloseInput() => _inputClosed = true;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseInput();

        nint hpc;
        lock (_gate)
        {
            hpc = _hpc;
            _hpc = 0;
        }

        // Closing the pseudoconsole is the equivalent of closing a console window: the host
        // delivers CTRL_CLOSE_EVENT to the shell and exits once it has. This returns at once.
        if (hpc != 0)
        {
            ConPtyNative.ClosePseudoConsole(hpc);
        }

        _exitWait?.Unregister(null);
        _exitWait = null;

        // Everything that can block — waiting for the shell, draining the pipe — happens
        // off the caller's thread. If the app is exiting, the OS finishes the job.
        ThreadPool.QueueUserWorkItem(_ => FinishTeardown());
    }

    // ---------------------------------------------------------------- I/O thread

    private void Run()
    {
        try
        {
            Launch();
        }
        catch (Exception e)
        {
            Emit($"\r\n[error launching \"{Descriptor.CommandLine}\": {e.Message}]\r\n");
            MarkExited(null);
            return;
        }

        ReadToEnd();
        FinishAfterOutputDrained();
    }

    private void Launch()
    {
        int columns;
        int rows;
        lock (_gate)
        {
            columns = _columns;
            rows = _rows;
        }

        if (!ConPtyNative.CreatePipe(out var inputRead, out var inputWrite, 0, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreatePipe (input)");
        }

        if (!ConPtyNative.CreatePipe(out var outputRead, out var outputWrite, 0, 0))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreatePipe (output)");
        }

        var size = new ConPtyNative.Coord { X = (short)Math.Min(columns, short.MaxValue), Y = (short)Math.Min(rows, short.MaxValue) };
        // A renderer-only welcome/restored-screen preamble has already advanced the cursor.
        // ConPTY must query that position or absolute cursor updates overwrite the preamble.
        var flags = string.IsNullOrEmpty(Descriptor.Preamble) ? 0u : ConPtyNative.PseudoConsoleInheritCursor;
        var hr = ConPtyNative.CreatePseudoConsole(size, inputRead, outputWrite, flags, out var hpc);
        if (hr < 0)
        {
            throw Marshal.GetExceptionForHR(hr) ?? new Win32Exception(hr, "CreatePseudoConsole");
        }

        // The host holds its own duplicates of the far ends; ours would only keep the pipes
        // from breaking when it exits.
        inputRead.Dispose();
        outputWrite.Dispose();

        _inputWrite = inputWrite;
        _outputRead = outputRead;

        SafeProcessHandle process;
        try
        {
            process = LaunchClient(hpc);
        }
        catch
        {
            ConPtyNative.ClosePseudoConsole(hpc);
            throw;
        }

        // Without this the host lingers after the shell exits for as long as we hold the
        // handle; with it, the output pipe breaks as soon as the last client detaches.
        try
        {
            _ = ConPtyNative.ReleasePseudoConsole(hpc);
        }
        catch (EntryPointNotFoundException)
        {
            // In-box kernel32 fallback on an older OS; the exit wait covers this case.
        }

        _process = process;
        _input = new FileStream(inputWrite, FileAccess.Write, bufferSize: 0);

        lock (_gate)
        {
            _hpc = hpc;

            // A resize may have arrived while the host was starting.
            if (_columns != columns || _rows != rows)
            {
                _ = ConPtyNative.ResizePseudoConsole(hpc, new ConPtyNative.Coord { X = (short)_columns, Y = (short)_rows });
            }
        }

        _started = true;
        Started?.Invoke(this, EventArgs.Empty);

        _processWait = new ProcessWaitHandle(process);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_processWait, OnClientExited, null, Timeout.Infinite, executeOnlyOnce: true);
    }

    private SafeProcessHandle LaunchClient(nint hpc)
    {
        nuint listSize = 0;
        _ = ConPtyNative.InitializeProcThreadAttributeList(0, 1, 0, ref listSize);
        if (listSize == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError(), "InitializeProcThreadAttributeList (size)");
        }

        var list = Marshal.AllocHGlobal((nint)listSize);
        var listInitialised = false;

        try
        {
            if (!ConPtyNative.InitializeProcThreadAttributeList(list, 1, 0, ref listSize))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "InitializeProcThreadAttributeList");
            }

            listInitialised = true;

            if (!ConPtyNative.UpdateProcThreadAttribute(list, 0, ConPtyNative.ProcThreadAttributePseudoConsole, hpc, (nuint)nint.Size, 0, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "UpdateProcThreadAttribute");
            }

            // Explicit, empty standard handles. Without STARTF_USESTDHANDLES the console
            // subsystem hands the child *our* standard handles whenever they are not console
            // handles — and when OverShell is launched from a shell with redirected stdio
            // (a pipeline, a tool, a CI runner) the tab's pwsh then writes its banner into
            // that pipe and exits on stdin EOF, never touching the pseudoconsole. With the
            // flag set and the handles null the child gets the pseudoconsole's own.
            var startup = new ConPtyNative.StartupInfoExW
            {
                StartupInfo =
                {
                    cb = (uint)sizeof(ConPtyNative.StartupInfoExW),
                    dwFlags = ConPtyNative.StartfUseStdHandles,
                    hStdInput = 0,
                    hStdOutput = 0,
                    hStdError = 0,
                },
                lpAttributeList = list,
            };

            // CreateProcessW may write into the command line buffer, so it needs its own copy.
            var program = Descriptor.ReviewedProgram;
            if (program != null && (_programToken == null || !Core.Agents.ProgramResume.LocalPath(Descriptor.CommandLine)))
                throw new InvalidOperationException("Program resume is unavailable in this host");
            var launch = program == null ? Descriptor.CommandLine : new Core.Tabs.ProcessLaunch(program.Argv[0], program.Argv[1..]).CommandLine;
            var commandLine = (launch + '\0').ToCharArray();
            var environment = BuildEnvironmentBlock();
            var directory = string.IsNullOrWhiteSpace(Descriptor.WorkingDirectory) ? null : Descriptor.WorkingDirectory;

            ConPtyNative.ProcessInformation info;

            fixed (char* application = program == null ? null : Descriptor.CommandLine)
            fixed (char* pCommandLine = commandLine)
            fixed (char* pEnvironment = environment)
            fixed (char* pDirectory = directory)
            {
                if (!ConPtyNative.CreateProcess(
                        application,
                        pCommandLine,
                        0,
                        0,
                        bInheritHandles: false,
                        ConPtyNative.ExtendedStartupInfoPresent | ConPtyNative.CreateUnicodeEnvironment,
                        pEnvironment,
                        pDirectory,
                        &startup,
                        &info))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
            }

            _ = ConPtyNative.CloseHandle(info.hThread);
            _processId = (int)info.dwProcessId;
            return new SafeProcessHandle(info.hProcess, ownsHandle: true);
        }
        finally
        {
            if (listInitialised)
            {
                ConPtyNative.DeleteProcThreadAttributeList(list);
            }

            Marshal.FreeHGlobal(list);
        }
    }

    /// <summary>
    /// The child's environment, built the way Windows Terminal builds it: regenerated from
    /// the registry so a new tab sees today's PATH (12.15) - or, when the descriptor says
    /// so, inherited from this process - plus what Terminal adds (<c>WT_SESSION</c>,
    /// <c>WT_PROFILE_ID</c>, the <c>WSLENV</c> entries that carry them into WSL), plus the
    /// descriptor's overrides. Sorted case-insensitively as <c>CreateProcess</c> requires.
    /// </summary>
    private string BuildEnvironmentBlock()
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var regenerated = Descriptor.ReloadEnvironment ? UserEnvironment.FromRegistry() : null;
        if (regenerated is not null)
        {
            foreach (var (key, value) in regenerated)
            {
                variables[key] = value;
            }

            EnvironmentSource = $"registry ({regenerated.Count} variables)";
        }
        else if (Descriptor.InheritedEnvironment is { } inherited)
        {
            foreach (var (key, value) in inherited) variables[key] = value;
            EnvironmentSource = "inherited (compatibility.reloadEnvironmentVariables is off)";
        }
        else
        {
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string key && key.Length > 0)
                {
                    variables[key] = entry.Value as string ?? string.Empty;
                }
            }

            EnvironmentSource = Descriptor.ReloadEnvironment ? "inherited (the registry block could not be built)" : "inherited (compatibility.reloadEnvironmentVariables is off)";
        }

        variables["WT_SESSION"] = _sessionId.ToString("D");

        if (!string.IsNullOrEmpty(Descriptor.ProfileId))
        {
            variables["WT_PROFILE_ID"] = Descriptor.ProfileId;
        }

        var carried = new List<string> { "WT_SESSION", "WT_PROFILE_ID" };
        foreach (var (key, value) in Descriptor.Environment)
        {
            if (value is null)
            {
                variables.Remove(key);
            }
            else
            {
                variables[key] = value;
                carried.Add(key);
            }
        }

        // WSLENV names the Windows variables WSL should see. Terminal adds its own two; the
        // integration variables ride along the same way, so a harness inside WSL can report.
        // Never PATH: that would replace WSL's own computed PATH.
        var wslEnv = variables.GetValueOrDefault("WSLENV") ?? string.Empty;
        var present = new HashSet<string>(wslEnv.Split(':', StringSplitOptions.RemoveEmptyEntries).Select(e => e.Split('/')[0]), StringComparer.OrdinalIgnoreCase) { "PATH" };
        var additional = string.Join(':', carried.Where(present.Add));
        if (additional.Length > 0)
        {
            variables["WSLENV"] = wslEnv.Length == 0 ? additional : additional + (wslEnv.StartsWith(':') ? string.Empty : ":") + wslEnv;
        }

        ConfigureProgramToken(variables, _programToken);
        var block = new StringBuilder();
        foreach (var (key, value) in variables)
        {
            block.Append(key).Append('=').Append(value).Append('\0');
        }

        return block.Append('\0').ToString();
    }

    /// <summary>Where the child's environment came from, for the explain panel: the registry, or this process and why.</summary>
    public string EnvironmentSource { get; private set; } = "not started";

    // The initial local program is the only recipient. Do not inherit a
    // parent terminal's proof or add ours to the WSL forwarding list.
    internal static void ConfigureProgramToken(IDictionary<string, string> variables, string? token)
    {
        const string name = "OSC7577_TOKEN";
        variables.Remove(name);
        if (token != null) variables[name] = token;
        if (variables.TryGetValue("WSLENV", out var list) && list.Contains(name, StringComparison.OrdinalIgnoreCase))
            variables["WSLENV"] = string.Join(':', list.Split(':').Where(e => !e.Split('/')[0].Equals(name, StringComparison.OrdinalIgnoreCase)));
    }

    private void ReadToEnd()
    {
        if (_outputRead is not { } handle)
        {
            return;
        }

        // Not disposed here: the handle is closed in FinishTeardown, after everything that
        // could still be holding it has stopped.
        var output = new FileStream(handle, FileAccess.Read, bufferSize: 0);
        var decoder = Utf8.GetDecoder();
        var bytes = new byte[ReadBufferSize];
        var chars = new char[Utf8.GetMaxCharCount(ReadBufferSize)];

        while (true)
        {
            int read;
            try
            {
                read = output.Read(bytes, 0, bytes.Length);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                break;
            }

            // Zero is how a broken pipe reports itself: the host has exited.
            if (read == 0)
            {
                break;
            }

            var decoded = decoder.GetChars(bytes, 0, read, chars, 0, flush: false);
            if (decoded > 0)
            {
                Emit(new string(chars, 0, decoded));
            }
        }
    }

    /// <summary>Runs on the I/O thread once the output pipe has broken.</summary>
    private void FinishAfterOutputDrained()
    {
        if (_disposed)
        {
            MarkExited(null);
            return;
        }

        int? code = null;
        if (_process is { IsInvalid: false } process)
        {
            // The pipe normally breaks a moment before the exit code is final.
            _ = ConPtyNative.WaitForSingleObject(process, DrainTimeoutMs);

            if (ConPtyNative.GetExitCodeProcess(process, out var raw))
            {
                if (raw == ConPtyNative.StillActive)
                {
                    // The host died but the shell did not: a client without a console is of no
                    // use to anyone. Match what closing a console window would have done.
                    _ = ConPtyNative.TerminateProcess(process, 1);
                }
                else
                {
                    code = unchecked((int)raw);
                }
            }
        }

        Emit(code is { } c
            ? $"\r\n[process exited with code {c}]\r\n"
            : "\r\n[session ended]\r\n");

        MarkExited(code);
    }

    /// <summary>
    /// Thread-pool callback when the shell exits. Closing the pseudoconsole here makes the
    /// output pipe break even when background children still hold the console open, which
    /// lets the I/O thread drain and report the exit in order.
    /// </summary>
    private void OnClientExited(object? state, bool timedOut)
    {
        if (_disposed)
        {
            return;
        }

        nint hpc;
        lock (_gate)
        {
            hpc = _hpc;
            _hpc = 0;
        }

        if (hpc != 0)
        {
            ConPtyNative.ClosePseudoConsole(hpc);
        }

        // If the host does not let go, do not leave the tab looking alive forever.
        if (_ioThread is { } io && !io.Join(DrainTimeoutMs))
        {
            int? code = null;
            if (_process is { IsInvalid: false } process && ConPtyNative.GetExitCodeProcess(process, out var raw) && raw != ConPtyNative.StillActive)
            {
                code = unchecked((int)raw);
            }

            MarkExited(code);
        }
    }

    private void MarkExited(int? code)
    {
        if (Interlocked.Exchange(ref _exitSignalled, 1) != 0)
        {
            return;
        }

        _exitCode = code;
        _exited = true;
        _inputClosed = true;
        Exited?.Invoke(this, EventArgs.Empty);
    }

    private void Emit(string chunk)
    {
        if (chunk.Length > 0)
        {
            OutputReceived?.Invoke(this, chunk);
        }
    }

    // ------------------------------------------------------------------ teardown

    private void FinishTeardown()
    {
        if (_process is { IsInvalid: false } process &&
            ConPtyNative.WaitForSingleObject(process, GracefulExitTimeoutMs) != ConPtyNative.WaitObject0)
        {
            _ = ConPtyNative.TerminateProcess(process, 1);
        }

        _ioThread?.Join(DrainTimeoutMs);
        MarkExited(_exitCode);

        lock (_writeGate)
        {
            _input?.Dispose();
            _input = null;
        }

        _inputWrite?.Dispose();
        _outputRead?.Dispose();
        _processWait?.Dispose();
        _process?.Dispose();
    }

    /// <summary>Lets the thread pool wait on a process handle without a <c>System.Diagnostics.Process</c>.</summary>
    private sealed class ProcessWaitHandle : WaitHandle
    {
        public ProcessWaitHandle(SafeProcessHandle process)
        {
            // Not owned: the session keeps the process handle alive for longer than this.
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
        }
    }
}
