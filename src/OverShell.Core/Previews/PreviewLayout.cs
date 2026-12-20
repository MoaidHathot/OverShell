namespace OverShell.Core.Previews;

public enum PreviewFraming { Smart, Fit, Readable }

/// <summary>Only geometry is retained for a live mirror. Cell widths come from
/// the renderer, not UTF-16 lengths (a single grapheme can occupy two cells).</summary>
public readonly record struct PreviewContent(int Columns, int Rows, int Width, int Height, int UsedColumns, int UsedRows, bool Canvas)
{
    public static PreviewContent Measure(TerminalPreviewFrame frame, bool alternate = false)
    {
        int right = 0, bottom = 0;
        uint? fill = null;
        var canvas = alternate;
        foreach (var run in frame.Runs)
        {
            // Different wide background bands are content in their own right,
            // even when a full-screen application paints them with spaces.
            if (run.Cells >= frame.Columns / 2)
            {
                fill ??= run.Background;
                canvas |= fill != run.Background;
            }
            var trimmed = run.Text.AsSpan().TrimEnd(' ');
            if (trimmed.IsEmpty) continue;
            var cells = Math.Max(1, run.Cells - (run.Text.Length - trimmed.Length));
            right = Math.Max(right, run.Column + cells);
            bottom = Math.Max(bottom, run.Row + 1);
        }
        return new(frame.Columns, frame.Rows, frame.PixelWidth, frame.PixelHeight, right, bottom, canvas);
    }
}

/// <summary>Scale an unchanged terminal surface into a preview in device-independent
/// pixels. The live composition visual and the styled drawing use the same rectangle.</summary>
public readonly record struct PreviewLayout(PreviewFit Image, bool Focused, bool Cropped, double Padding)
{
    public static PreviewLayout Calculate(PreviewContent source, double width, double height, PreviewFraming mode)
    {
        var fit = PreviewFit.Calculate(source.Width, source.Height, width, height);
        var whole = new PreviewLayout(fit, false, false, 0);
        if (fit.Scale <= 0 || mode == PreviewFraming.Fit || source.Columns <= 0 || source.Rows <= 0 ||
            source.UsedRows == 0 || source.UsedColumns == 0 || width < 64 || height < 48 ||
            mode == PreviewFraming.Smart && source.Canvas) return whole;

        const double pad = 10;
        var cellWidth = (double)source.Width / source.Columns;
        var cellHeight = (double)source.Height / source.Rows;
        var availableWidth = width - 2 * pad;
        var availableHeight = height - 2 * pad;
        var contentWidth = Math.Min(source.Columns, source.UsedColumns + 1) * cellWidth;
        var contentHeight = source.UsedRows * cellHeight;
        var scale = Math.Min(availableWidth / contentWidth, availableHeight / contentHeight);
        // Keep a stable reading size for busy logs. Smart never removes any
        // occupied cells; Readable deliberately follows the last printed line.
        scale = mode == PreviewFraming.Readable ? 19 / cellHeight : Math.Min(scale, 21 / cellHeight);
        if (scale <= fit.Scale) return whole;
        var rowHeight = cellHeight * scale;
        var skipped = Math.Max(0, source.UsedRows - (int)Math.Floor(availableHeight / rowHeight + 0.0001));
        var cropped = skipped > 0 || source.UsedColumns * cellWidth * scale > availableWidth + 0.01;
        return new(new(scale, pad, pad - skipped * rowHeight, source.Width * scale, source.Height * scale), true, cropped, pad);
    }
}
