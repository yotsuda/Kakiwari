using System.Globalization;

namespace Kakiwari.Language;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static bool TryParse(string text, out Rgb rgb)
    {
        rgb = default;
        text = text.Trim();
        if (text.Length != 7 || text[0] != '#') return false;
        if (!int.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
        rgb = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Rgb Parse(string text) => TryParse(text, out var rgb) ? rgb : throw new FormatException(text);

    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>WCAG relative luminance.</summary>
    public double Luminance
    {
        get
        {
            static double C(byte v)
            {
                var s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * C(R) + 0.7152 * C(G) + 0.0722 * C(B);
        }
    }

    public static double Contrast(Rgb a, Rgb b)
    {
        var (x, y) = (a.Luminance, b.Luminance);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    public Rgb Mix(Rgb other, double t) => new(
        (byte)Math.Round(R + (other.R - R) * t),
        (byte)Math.Round(G + (other.G - G) * t),
        (byte)Math.Round(B + (other.B - B) * t));

    public override string ToString() => Hex;
}

/// <summary>
/// A look: two background tones, text, a muted text, one accent and what reads on it. Fixed per deck,
/// so slides cannot drift apart; the only override is the accent, and it is checked for contrast.
/// </summary>
public sealed record Theme(string Name, Rgb Bg, Rgb Bg2, Rgb Fg, Rgb Muted, Rgb Accent, Rgb OnAccent, Rgb Line)
{
    public static Theme Get(string name) => name switch
    {
        "ink" => new("ink", Rgb.Parse("#15181D"), Rgb.Parse("#21262E"), Rgb.Parse("#ECE9E2"), Rgb.Parse("#A9AEB6"),
            Rgb.Parse("#F0A43A"), Rgb.Parse("#15181D"), Rgb.Parse("#3A414B")),
        "field" => new("field", Rgb.Parse("#EEF1EC"), Rgb.Parse("#DDE5DB"), Rgb.Parse("#16231C"), Rgb.Parse("#4A5A50"),
            Rgb.Parse("#1D6A51"), Rgb.Parse("#F3F6F1"), Rgb.Parse("#C3CFC2")),
        _ => new("paper", Rgb.Parse("#F5F2EA"), Rgb.Parse("#E9E3D5"), Rgb.Parse("#1F1D1A"), Rgb.Parse("#5A544B"),
            Rgb.Parse("#AE4318"), Rgb.Parse("#FBF8F2"), Rgb.Parse("#D3CBB9")),
    };

    /// <summary>The colors one slide uses, by its tone.</summary>
    public Palette For(string tone) => tone switch
    {
        "alt" => new Palette(Bg2, Bg, Fg, Muted, Accent, OnAccent, Line),
        "accent" => new Palette(Accent, Accent.Mix(OnAccent, 0.14), OnAccent, OnAccent.Mix(Accent, 0.22), OnAccent, Accent, OnAccent.Mix(Accent, 0.5)),
        _ => new Palette(Bg, Bg2, Fg, Muted, Accent, OnAccent, Line),
    };
}

/// <summary><see cref="Surface"/> is what cards and code boxes sit on; <see cref="OnAccent"/> reads on <see cref="Accent"/>.</summary>
public sealed record Palette(Rgb Bg, Rgb Surface, Rgb Fg, Rgb Muted, Rgb Accent, Rgb OnAccent, Rgb Line);
