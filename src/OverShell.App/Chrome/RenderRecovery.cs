using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace OverShell.App.Chrome;

internal enum RenderAction { Report, UseSystemFonts, Retry, RetireWindow }

/// <summary>One policy per renderer. A failed WPF measure can be rescheduled without any new user input.</summary>
internal sealed class RenderRecovery
{
    private long _first;
    private int _faults;
    internal bool UsingSystemFonts { get; private set; }

    internal static bool IsFontFailure(Exception error)
    {
        for (Exception? e = error; e != null; e = e.InnerException)
        {
            if (e is not (IOException or COMException or FileFormatException) || e.StackTrace is not { } trace) continue;
            if (trace.Contains("MS.Internal.Text.TextInterface.", StringComparison.Ordinal) ||
                trace.Contains("MS.Internal.Shaping.TypefaceMap.", StringComparison.Ordinal) ||
                trace.Contains("MS.Internal.FontFace.", StringComparison.Ordinal) ||
                trace.Contains("System.Windows.Media.GlyphTypeface.", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    internal RenderAction Observe(Exception error, long now)
    {
        var font = IsFontFailure(error);
        if (!font && error.HResult != unchecked((int)0x88980406) && // UCEERR_RENDERTHREADFAILURE
            !(error.StackTrace is { } trace && (trace.Contains("System.Windows.ContextLayoutManager.", StringComparison.Ordinal) ||
                trace.Contains("System.Windows.Media.MediaContext.RenderMessageHandler", StringComparison.Ordinal))))
            return RenderAction.Report;

        if (_faults == 0 || now - _first >= 5_000) { _first = now; _faults = 0; }
        if (++_faults >= 3) return RenderAction.RetireWindow;
        return font && !UsingSystemFonts ? RenderAction.UseSystemFonts : RenderAction.Retry;
    }

    // A fallback list cannot help when DirectWrite has already selected a
    // face whose backing file disappeared. Replace the actual resource at a
    // higher priority than merged skin dictionaries, for this process only.
    internal void UseSystemFonts(Application app)
    {
        UsingSystemFonts = true;
        var mono = (app.TryFindResource("Font.Mono") as FontFamily)?.Source;
        app.Resources["Font.Mono"] = new FontFamily(mono == "Consolas" ? "Courier New" : "Consolas");
        app.Resources["Font.Ui"] = new FontFamily("Segoe UI");
        app.Resources["Font.Display"] = new FontFamily("Segoe UI");
        app.Resources["Font.Icons"] = new FontFamily("Segoe MDL2 Assets");
        foreach (Window window in app.Windows)
        {
            window.InvalidateMeasure();
            window.InvalidateVisual();
        }
    }
}
