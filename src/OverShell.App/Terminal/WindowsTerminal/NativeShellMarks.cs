using System.Runtime.InteropServices;

namespace OverShell.App.Terminal.WindowsTerminal;

internal sealed record RenderedCommand(string Command, string Output, int ExitCode);

/// <summary>Read on demand on the HWND owner thread. Never send keys or alter the selection.</summary>
internal static class NativeShellMarks
{
    [DllImport("Microsoft.Terminal.Control.dll")]
    private static extern int TerminalReadCommand(nint hwnd, out int code, out nint line, out nint output);

    [DllImport("Microsoft.Terminal.Control.dll")]
    private static extern int TerminalScrollToPrompt(nint hwnd, int direction);

    // A mismatched native DLL (e.g. an incomplete extraction) should never
    // bring down the dispatcher during a background command notification.
    internal static bool Jump(nint hwnd, int direction)
    {
        try { return hwnd != 0 && TerminalScrollToPrompt(hwnd, direction) == 0; }
        catch (EntryPointNotFoundException) { return false; }
    }

    internal static RenderedCommand? Last(nint hwnd)
    {
        try
        {
            if (hwnd == 0 || TerminalReadCommand(hwnd, out var code, out var line, out var output) != 0) return null;
            try { return new(Marshal.PtrToStringUni(line) ?? "", Marshal.PtrToStringUni(output) ?? "", code); }
            finally { Marshal.FreeCoTaskMem(line); Marshal.FreeCoTaskMem(output); }
        }
        catch (EntryPointNotFoundException) { return null; }
    }
}
