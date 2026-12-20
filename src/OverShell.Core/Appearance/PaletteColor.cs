using System.Globalization;

namespace OverShell.Core.Appearance;

/// <summary>
/// An sRGB colour with alpha, written the way the palette files and XAML skins write it:
/// <c>#RRGGBB</c>, <c>#AARRGGBB</c> (alpha first, XAML's order rather than CSS's) or the
/// <c>#RGB</c> shorthand. Kept free of WPF so palettes resolve and are tested in Core.
/// </summary>
public readonly record struct PaletteColor(byte A, byte R, byte G, byte B)
{
    public static readonly PaletteColor Black = new(255, 0, 0, 0);

    public static readonly PaletteColor White = new(255, 255, 255, 255);

    public static PaletteColor Rgb(byte r, byte g, byte b) => new(255, r, g, b);

    /// <summary>Parses <c>#RGB</c>, <c>#RRGGBB</c> or <c>#AARRGGBB</c>; anything else is false.</summary>
    public static bool TryParse(string? text, out PaletteColor color)
    {
        color = default;
        var span = (text ?? string.Empty).AsSpan().Trim();
        if (span.Length < 4 || span[0] != '#')
        {
            return false;
        }

        span = span[1..];
        switch (span.Length)
        {
            case 3:
                if (!Hex(span[..1], out var r3) || !Hex(span.Slice(1, 1), out var g3) || !Hex(span.Slice(2, 1), out var b3))
                {
                    return false;
                }

                color = Rgb((byte)(r3 * 17), (byte)(g3 * 17), (byte)(b3 * 17));
                return true;

            case 6:
                if (!Hex(span[..2], out var r) || !Hex(span.Slice(2, 2), out var g) || !Hex(span.Slice(4, 2), out var b))
                {
                    return false;
                }

                color = Rgb((byte)r, (byte)g, (byte)b);
                return true;

            case 8:
                if (!Hex(span[..2], out var a) || !Hex(span.Slice(2, 2), out var r8) || !Hex(span.Slice(4, 2), out var g8) || !Hex(span.Slice(6, 2), out var b8))
                {
                    return false;
                }

                color = new PaletteColor((byte)a, (byte)r8, (byte)g8, (byte)b8);
                return true;

            default:
                return false;
        }

        static bool Hex(ReadOnlySpan<char> digits, out int value) =>
            int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }

    public static PaletteColor Parse(string text) =>
        TryParse(text, out var color) ? color : throw new FormatException($"'{text}' is not a colour (#RRGGBB or #AARRGGBB)");

    /// <summary><c>#RRGGBB</c> when opaque, <c>#AARRGGBB</c> otherwise - the same text a palette file accepts.</summary>
    public string ToHex() => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    public override string ToString() => ToHex();

    public PaletteColor WithAlpha(byte alpha) => this with { A = alpha };

    /// <summary>The colour <paramref name="t"/> of the way towards <paramref name="other"/>, alpha included.</summary>
    public PaletteColor Mix(PaletteColor other, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new PaletteColor(Lerp(A, other.A), Lerp(R, other.R), Lerp(G, other.G), Lerp(B, other.B));

        byte Lerp(byte from, byte to) => (byte)Math.Round(from + ((to - from) * t), MidpointRounding.AwayFromZero);
    }

    /// <summary>This colour painted over an opaque <paramref name="background"/>: what the eye sees, for contrast checks.</summary>
    public PaletteColor Over(PaletteColor background)
    {
        var alpha = A / 255.0;
        return Rgb(Blend(R, background.R), Blend(G, background.G), Blend(B, background.B));

        byte Blend(byte front, byte back) => (byte)Math.Round((front * alpha) + (back * (1 - alpha)), MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// The quick perceived lightness (0..1) the shell has always used to pick dark or light text
    /// for a filled shape (the accent's "on" colour). Not WCAG; see <see cref="RelativeLuminance"/>.
    /// </summary>
    public double Lightness => ((0.2126 * R) + (0.7152 * G) + (0.0722 * B)) / 255.0;

    /// <summary>WCAG 2 relative luminance of the opaque colour.</summary>
    public double RelativeLuminance => (0.2126 * Linear(R)) + (0.7152 * Linear(G)) + (0.0722 * Linear(B));

    /// <summary>WCAG 2 contrast ratio between two opaque colours (1..21).</summary>
    public static double Contrast(PaletteColor a, PaletteColor b)
    {
        var la = a.RelativeLuminance;
        var lb = b.RelativeLuminance;
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Keep the original hue when possible. Used only to derive a missing
    /// role, never to rewrite a palette author's explicit choice.</summary>
    public PaletteColor ReadableOn(PaletteColor surface, double minimum = 4.5)
    {
        var color = Over(surface);
        if (Contrast(color, surface) >= minimum) return color;
        var end = Contrast(Black, surface) > Contrast(White, surface) ? Black : White;
        var low = 0d;
        var high = 1d;
        for (var i = 0; i < 9; i++)
        {
            var mid = (low + high) / 2;
            if (Contrast(color.Mix(end, mid), surface) < minimum) low = mid;
            else high = mid;
        }
        return color.Mix(end, high);
    }

    private static double Linear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
