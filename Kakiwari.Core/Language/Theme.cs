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

    /// <summary>The colors beyond the accent: what a chart's series, a pie's slices and parallel items take, and what <c>@color</c> names.</summary>
    public Hues Hues { get; init; } = Hues.Get("classic")!;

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

    /// <summary>The palette's first hue becomes the accent when the deck chooses a palette and no accent of its own.</summary>
    public Theme WithHues(Hues hues)
    {
        var theme = this with { Hues = hues };
        if (hues.Order.Count == 0) return theme;
        var accent = hues.On(Bg, Fg).Order[0];
        var on = new[] { OnAccent, new Rgb(255, 255, 255), Fg }.MaxBy(c => Rgb.Contrast(c, accent));
        return theme with { Accent = accent, OnAccent = on };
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
        "alt" => new Palette(Bg2, Bg, Fg, Muted, Accent, OnAccent, Line) { Hues = Hues.On(Bg2, Accent) },
        "accent" => new Palette(Accent, Accent.Mix(OnAccent, 0.14), OnAccent, OnAccent.Mix(Accent, 0.22), OnAccent, Accent, OnAccent.Mix(Accent, 0.5)) { Hues = Hues.Mono.On(Accent, OnAccent) },
        "dark" => Dark(),
        _ => new Palette(Bg, Bg2, Fg, Muted, Accent, OnAccent, Line) { Hues = Hues.On(Bg, Accent) },
    };

    /// <summary>
    /// `tone dark`: a dark ground for one slide of a light deck (light, a night sky), from the deck's own text
    /// color, with the text turned light and the accent and hues lightened until they stand out. In a deck that
    /// is dark already it is the deck's own ground.
    /// </summary>
    private Palette Dark()
    {
        if (Bg.Luminance < 0.2) return For("base");
        var bg = Fg.Mix(new Rgb(12, 16, 28), 0.35);
        var white = new Rgb(255, 255, 255);
        var accent = Accent;
        for (var i = 0; i < 10 && Rgb.Contrast(accent, bg) < 3.0; i++) accent = accent.Mix(white, 0.15);
        return new Palette(bg, bg.Mix(Bg, 0.1), Bg, Bg.Mix(bg, 0.3), accent, bg, bg.Mix(Bg, 0.25)) { Hues = Hues.On(bg, Bg) };
    }
}

/// <summary><see cref="Surface"/> is what cards and code boxes sit on; <see cref="OnAccent"/> reads on <see cref="Accent"/>.</summary>
public sealed record Palette(Rgb Bg, Rgb Surface, Rgb Fg, Rgb Muted, Rgb Accent, Rgb OnAccent, Rgb Line)
{
    /// <summary>The deck's hues as they stand on this background.</summary>
    public Hues Hues { get; init; } = Hues.Mono;

    /// <summary>
    /// The color of the <paramref name="i"/>th of several parallel things (series, slices, cards): the accent
    /// first, then the palette's hues in its order, leaving out the hue nearest the accent. A `mono` palette
    /// gives fading tints of the accent instead, as Kakiwari drew before palettes.
    /// </summary>
    public Rgb Hue(int i)
    {
        if (i == 0) return Accent;
        if (Hues.Order.Count == 0) return Accent.Mix(Bg, Math.Min(0.75, 0.3 * i));
        var near = Hues.NearestTo(Accent);
        var others = Hues.Order.Where(h => h != near).ToList();
        return others[(i - 1) % others.Count];
    }

    /// <summary>A color as <c>@color</c> or a drawing names it: a hue of the palette, a role of the theme, or <c>#RRGGBB</c>.</summary>
    public Rgb? Named(string name) => name switch
    {
        "accent" => Accent,
        "fg" => Fg,
        "muted" => Muted,
        "bg" => Bg,
        "bg2" or "surface" => Surface,
        "line" => Line,
        "on-accent" => OnAccent,
        _ when name.EndsWith("-light", StringComparison.Ordinal) && Hues.Area(name[..^6]) is { } c => c.Mix(new Rgb(255, 255, 255), 0.45),
        _ when name.EndsWith("-pale", StringComparison.Ordinal) && Hues.Area(name[..^5]) is { } c => c.Mix(new Rgb(255, 255, 255), 0.75),
        _ => Rgb.TryParse(name, out var rgb) ? rgb : Hues.Color(name),
    };

    /// <summary>
    /// A color for an area (the sun, the sea, a band of air): a palette color in its true tone, not darkened
    /// for contrast as a line or a word must be. Roles, tints and hex as <see cref="Named"/>.
    /// </summary>
    public Rgb? Area(string name) => Hues.Area(name) ?? Named(name);
}

/// <summary>
/// A palette: hues with names (<c>blue</c>, <c>red</c> …) in one family of shades, and the order parallel
/// things take them in. Chosen once for the deck with <c>palette</c>; a drawing or <c>@color</c> can still
/// name any color as <c>#RRGGBB</c>.
/// </summary>
public sealed record Hues(string Name, IReadOnlyDictionary<string, Rgb> Colors, IReadOnlyList<string> OrderNames)
{
    public static readonly IReadOnlyList<string> Names = ["classic", "vivid", "calm", "warm", "cool", "mono"];
    public static readonly IReadOnlyList<string> ColorNames = ["blue", "red", "green", "orange", "purple", "teal", "yellow", "pink", "brown", "gray"];
    /// <summary>The theme's roles, which <c>@color</c> can name as well.</summary>
    public static readonly IReadOnlyList<string> RoleNames = ["accent", "fg", "muted", "bg", "bg2", "line", "on-accent"];

    public IReadOnlyList<Rgb> Order => OrderNames.Select(n => Colors[n]).ToList();

    /// <summary>What <c>@color</c> and a drawing may name: a palette color, a theme role or <c>#RRGGBB</c>.</summary>
    public static bool IsColor(string? name) => name is { Length: > 0 }
        && (ColorNames.Contains(name) || RoleNames.Contains(name) || Rgb.TryParse(name, out _)
            || (name.EndsWith("-light", StringComparison.Ordinal) && ColorNames.Contains(name[..^6]))
            || (name.EndsWith("-pale", StringComparison.Ordinal) && ColorNames.Contains(name[..^5])));

    /// <summary>The colors in their true tones, before <see cref="On"/> darkens or lightens them for lines and words.</summary>
    public IReadOnlyDictionary<string, Rgb> Areas { get; init; } = new Dictionary<string, Rgb>();

    public Rgb? Color(string name) => Colors.TryGetValue(name, out var c) ? c : null;

    public Rgb? Area(string name) => Areas.TryGetValue(name, out var c) ? c : null;

    /// <summary>The hue closest to <paramref name="c"/>: the one the accent already stands for.</summary>
    public Rgb? NearestTo(Rgb c) => Order.Count == 0 ? null
        : Order.MinBy(h => Math.Pow(h.R - c.R, 2) + Math.Pow(h.G - c.G, 2) + Math.Pow(h.B - c.B, 2));

    /// <summary>
    /// The same hues for a background: on a dark one they are lightened until they stand out (3:1, what a
    /// mark needs), on a light one darkened likewise.
    /// </summary>
    public Hues On(Rgb bg, Rgb fg)
    {
        var dark = bg.Luminance < 0.2;
        var target = dark ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        var colors = Colors.ToDictionary(kv => kv.Key, kv =>
        {
            var c = dark ? kv.Value.Mix(target, 0.18) : kv.Value;
            for (var i = 0; i < 10 && Rgb.Contrast(c, bg) < 3.0; i++) c = c.Mix(target, 0.12);
            return c;
        });
        return this with { Colors = colors };
    }

    /// <summary>No hues of its own for parallel things: the accent and its tints. Named colors still resolve.</summary>
    public static Hues Mono => Get("mono")!;

    public static Hues? Get(string name)
    {
        string[] hex = name switch
        {
            // blue, red, green, orange, purple, teal, yellow, pink, brown, gray: the true tones (a sunny yellow,
            // not mustard), which areas keep; lines and words get them darkened (or lightened) to 3:1 by `On`.
            "classic" or "mono" => ["#3D7DD8", "#E04A3F", "#43A65A", "#F58C2B", "#8E63C9", "#23A5A5", "#F7C631", "#E0629D", "#A06A42", "#8A8A8A"],
            "vivid" => ["#2477FF", "#FF3B2F", "#1DB954", "#FF7A1A", "#8A4DFF", "#00B3B8", "#FFD21F", "#FF4FA0", "#B0652E", "#7C828A"],
            "calm" => ["#6E93B8", "#C97570", "#7BA582", "#D9A06A", "#9F8DBA", "#6AAAA5", "#D8BE6A", "#C68BA6", "#A3866E", "#9A9A94"],
            "warm" => ["#5E82A8", "#D9473A", "#93A43F", "#F2903A", "#A35A8E", "#5DA393", "#F2BE2E", "#E8738F", "#AD7448", "#9C9086"],
            "cool" => ["#3B82D0", "#D45A68", "#3DB08A", "#E69D45", "#7A68E0", "#22B5BA", "#C9C043", "#B86BB8", "#8F7D6B", "#7D8FA3"],
            _ => [],
        };
        if (hex.Length == 0) return null;
        var colors = ColorNames.Select((n, i) => (n, Rgb.Parse(hex[i]))).ToDictionary(t => t.n, t => t.Item2);
        string[] order = name switch
        {
            "mono" => [],
            "warm" => ["red", "orange", "yellow", "pink", "purple", "brown", "green", "blue"],
            "cool" => ["blue", "teal", "purple", "green", "pink", "gray", "orange", "red"],
            _ => ["blue", "orange", "green", "red", "purple", "teal", "yellow", "pink"],
        };
        return new Hues(name, colors, order) { Areas = colors };
    }
}
