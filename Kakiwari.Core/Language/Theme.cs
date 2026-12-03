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
    public const string DefaultSans = "Noto Sans JP";
    public const string DefaultMono = "Cascadia Mono";

    /// <summary>The headline and display face (drawn bold).</summary>
    public string HeadFamily { get; init; } = DefaultSans;
    public string BodyFamily { get; init; } = DefaultSans;
    public string MonoFamily { get; init; } = DefaultMono;

    /// <summary>The frame every page shares: a logo (an absolute path), a footer line, the section's name at the top.</summary>
    public string? LogoPath { get; init; }
    /// <summary>The logo for the accent tone, where the usual one would vanish. Without it, accent slides show no logo.</summary>
    public string? LogoInversePath { get; init; }
    public string? Footer { get; init; }
    public bool SectionLabel { get; init; }

    /// <summary>How every built slide moves: a motion theme, chosen once for the deck.</summary>
    public Kakiwari.Layout.Motion Motion { get; init; } = Kakiwari.Layout.Motion.Calm;

    /// <summary>The colors by their names in a <c>colors</c> block.</summary>
    public static readonly IReadOnlyList<string> ColorNames = ["bg", "bg2", "fg", "muted", "accent", "on-accent", "line"];

    public Theme WithColor(string name, Rgb c) => name switch
    {
        "bg" => this with { Bg = c },
        "bg2" => this with { Bg2 = c },
        "fg" => this with { Fg = c },
        "muted" => this with { Muted = c },
        "accent" => this with { Accent = c },
        "on-accent" => this with { OnAccent = c },
        "line" => this with { Line = c },
        _ => this,
    };

    /// <summary>The look's colors over this theme, keeping its faces and frame.</summary>
    public Theme WithColorsOf(Theme look) => this with
    {
        Name = look.Name, Bg = look.Bg, Bg2 = look.Bg2, Fg = look.Fg, Muted = look.Muted,
        Accent = look.Accent, OnAccent = look.OnAccent, Line = look.Line,
    };

    /// <summary>Pairs that must read, with the ratio each needs: what KW205 checks.</summary>
    public IEnumerable<(string What, Rgb Text, Rgb On, double Need)> ContrastPairs()
    {
        yield return ("fg on bg", Fg, Bg, 4.5);
        yield return ("fg on bg2", Fg, Bg2, 4.5);
        yield return ("muted on bg", Muted, Bg, 4.5);
        yield return ("muted on bg2", Muted, Bg2, 4.5);
        yield return ("accent on bg", Accent, Bg, 3.0);
        yield return ("on-accent on accent", OnAccent, Accent, 4.5);
    }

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
