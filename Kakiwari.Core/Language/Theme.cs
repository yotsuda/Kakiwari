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

    /// <summary>
    /// How far apart two colors look, for naming them: the hue first (weighted by how colorful they are, so greys
    /// are near each other whatever their hue), then saturation and lightness. RGB distance calls a navy teal.
    /// </summary>
    public static double Distance(Rgb a, Rgb b)
    {
        var (ha, sa, la) = a.ToHsl();
        var (hb, sb, lb) = b.ToHsl();
        var hue = Math.Abs(((ha - hb) % 360 + 540) % 360 - 180);
        return hue / 1.8 * Math.Min(1, sa + sb) + 60 * Math.Abs(sa - sb) + 80 * Math.Abs(la - lb);
    }

    /// <summary>Hue (0–360), saturation and lightness (0–1).</summary>
    public (double H, double S, double L) ToHsl()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (max == min) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        var h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60, s, l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360;
        double Channel(double t)
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            var p = 2 * l - q;
            t = (t + 1) % 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        byte B8(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return s == 0 ? new Rgb(B8(l), B8(l), B8(l)) : new Rgb(B8(Channel(h + 1.0 / 3)), B8(Channel(h)), B8(Channel(h - 1.0 / 3)));
    }
}

/// <summary>
/// The deck's colors, from its palette: two background tones, text, a muted text, the accent (the palette's
/// first color) and what reads on it, and a line. Fixed per deck, so slides cannot drift apart; a template's
/// `colors` may give a role a color of its own, and it is checked for contrast.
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
    /// <summary>The emphasis on an inverse page (`tone inverse`), where the text's color is the ground.</summary>
    public Rgb InvAccent { get; init; }
    /// <summary>The preset theme the deck starts from (`theme horizon` in the brief): its name.</summary>
    public string Look { get; init; } = "plain";
    /// <summary>Where each kind of slide lays out its content; the default where the theme gives none.</summary>
    public IReadOnlyDictionary<string, Frame> Frames { get; init; } = new Dictionary<string, Frame>();
    /// <summary>Where the headline goes: over the content, or in a column at its left.</summary>
    public Headline Headline { get; init; } = Headline.Top;
    public Frame FrameOf(string? role) => role is not null && Frames.TryGetValue(role, out var f) ? f : Frame.Default;
    /// <summary>The backgrounds drawn under each kind of slide (base, cover, divider, closing), as SVG fences.</summary>
    public IReadOnlyDictionary<string, CodeListing> Backdrops { get; init; } = new Dictionary<string, CodeListing>();
    public bool SectionLabel { get; init; }

    /// <summary>The palette: its five colors are what a chart's series, a pie's slices and parallel items take, and what <c>@color</c> names.</summary>
    public Hues Hues { get; init; } = Hues.Get("paper")!;

    /// <summary>How every built slide moves: a motion theme, chosen once for the deck.</summary>
    public Kakiwari.Layout.Motion Motion { get; init; } = Kakiwari.Layout.Motion.Calm;

    /// <summary>The colors by their names in a <c>colors</c> block.</summary>
    /// <summary>
    /// The roles a <c>colors</c> block gives colors to, by what they are for: the slide's `background`, the
    /// `surface` cards and table headers and code sit on, the body `text`, the `subtext` of notes, labels and axes,
    /// the `line` of rules and grids, the `emphasis` (a key, a strong word, a kicker, a closing slide, the first
    /// series), the `on-emphasis` text set on it, `color2` … `color5`, the colors of the next series and items, and
    /// `inv-emphasis`, the emphasis of an inverse page.
    /// </summary>
    public static readonly IReadOnlyList<string> ColorNames = ["background", "surface", "text", "subtext", "line", "emphasis", "inv-emphasis", "on-emphasis", "color2", "color3", "color4", "color5"];

    /// <summary>
    /// The theme with one role given a color of the author's own (a corporate color): a ground, the text, the
    /// line, or one of the palette's five (`emphasis` is the first), which may be renamed to the color
    /// name `@color` will call it by. Null when the palette has no such slot (`mono` has one).
    /// </summary>
    public Theme? WithColor(string name, Rgb c)
    {
        switch (name)
        {
            case "background": return this with { Bg = c, Hues = Hues with { Bg = c } };
            case "surface": return this with { Bg2 = c, Hues = Hues with { Bg2 = c } };
            case "text": return this with { Fg = c, Hues = Hues with { Fg = c } };
            case "subtext": return this with { Muted = c, Hues = Hues with { Muted = c } };
            case "on-emphasis": return this with { OnAccent = c };
            case "line": return this with { Line = c };
            case "inv-emphasis": return this with { InvAccent = c, Hues = Hues with { Inv = c } };
        }
        if (Hues.SlotOf(name) is not { } slot) return null;
        // `mono` has the emphasis alone.
        if (slot > 0 && Hues.OrderNames.Count == 0) return null;
        // the five are kept by role: the color written is the color drawn, everywhere in the deck.
        var colors = Hues.Areas.ToDictionary(kv => kv.Key, kv => kv.Value);
        colors[name] = c;
        var theme = this with { Hues = Hues with { Colors = colors, Areas = colors } };
        return slot == 0 ? theme with { Accent = c, OnAccent = OnAccentFor(c, Bg) } : theme;
    }

    /// <summary>
    /// What words on the emphasis are written in: light on a light deck (white or its ground, whichever reads
    /// better), the ground on a dark one. The emphasis itself is never changed: it is the palette's.
    /// </summary>
    /// <summary>
    /// An emphasis the editor makes (not one written): darkened (on a dark ground, lightened) until it stands out
    /// as words do (3:1) and what is set on it reads (4.5:1). It goes into the definition, so it is the same on every slide.
    /// </summary>
    public static Rgb Readable(Rgb tone, Rgb bg)
    {
        var toward = bg.Luminance < 0.2 ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        var c = tone;
        for (var i = 0; i < 12 && Rgb.Contrast(c, bg) < 3.0; i++) c = c.Mix(toward, 0.08);
        for (var i = 0; i < 16 && Rgb.Contrast(OnAccentFor(c, bg), c) < 4.5; i++) c = c.Mix(toward, 0.06);
        return c;
    }

    /// <summary>
    /// The color of the same hue that reads on <paramref name="ground"/>: darkened on a light ground, lightened on
    /// a dark one, step by step until it reaches <paramref name="ratio"/>. For a quick fix: words keep their color, readable.
    /// </summary>
    public static Rgb ReadableOn(Rgb tone, Rgb ground, double ratio = 4.5)
    {
        var toward = Rgb.Contrast(new Rgb(0, 0, 0), ground) >= Rgb.Contrast(new Rgb(255, 255, 255), ground) ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        var c = tone;
        for (var i = 0; i < 40 && Rgb.Contrast(c, ground) < ratio; i++) c = c.Mix(toward, 0.05);
        return c;
    }

    public static Rgb OnAccentFor(Rgb accent, Rgb bg)
    {
        var white = new Rgb(255, 255, 255);
        return bg.Luminance < 0.2 ? bg : Rgb.Contrast(white, accent) >= Rgb.Contrast(bg, accent) ? white : bg;
    }

    /// <summary>
    /// The theme with the author's own colors (`colors`: a corporate color) and the rest made to go with them,
    /// so that writing one color gives a whole scheme:
    /// <list type="bullet">
    /// <item>a ground or the text written: the second ground, the muted text and the line are made from them, and
    /// the text too when the written ground leaves it hard to read;</item>
    /// <item>some of the five written: the others are made from the first written, around the color wheel, its
    /// complement first, then the rest of the wheel at even steps, none close to a color written;</item>
    /// <item>the emphasis not written: made deep enough to stand out and to carry words.</item>
    /// </list>
    /// What is in <paramref name="fixedKeys"/> stays as written (the deck passes every written key; the editor
    /// the changed line and the `@fixed` ones, and writes what is made into the block). Returns the keys the palette has no slot for (`mono` has one).
    /// </summary>
    /// <param name="fixedKeys">The roles that must stay as written (`@fixed`); any other written color is moved when it cannot read with the rest.</param>
    public (Theme Theme, List<string> Missing) WithAuthored(IReadOnlyList<(string Key, Rgb Color, string? Name)> written, IReadOnlySet<string>? fixedKeys = null)
    {
        var t = this;
        var missing = new List<string>();
        foreach (var (key, color, name) in written)
            if (t.WithColor(key, color) is { } changed) t = changed; else missing.Add(key);
        var keys = written.Select(w => w.Key).Except(missing).ToHashSet();

        // The grounds and the text go together: whichever of them is written, the others are made so that the
        // text reads on both grounds and the subtext too (a surface written dark makes a dark deck, its text light).
        string[] grounds = ["background", "surface", "text", "subtext", "line"];
        if (grounds.Any(keys.Contains))
        {
            var hue = t.Accent.ToHsl().H;
            Rgb Darkest() => Rgb.FromHsl(hue, 0.15, 0.12);
            Rgb Lightest() => Rgb.FromHsl(hue, 0.08, 0.95);
            // A surface without its background: the background is the surface, a shade farther from the text.
            if (keys.Contains("surface") && !keys.Contains("background"))
            {
                var darkSurface = t.Bg2.Luminance < 0.2;
                t = t.WithColor("background", t.Bg2.Mix(darkSurface ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255), darkSurface ? 0.3 : 0.55))!;
            }
            // Text without its ground: a ground it reads on, a faint tint of the emphasis if that reads well (7:1),
            // else white (or, for light text, near black), whichever reads better than the ground there now.
            if (keys.Contains("text") && !keys.Contains("background") && !keys.Contains("surface") && Rgb.Contrast(t.Fg, t.Bg) < 7)
            {
                var lightText = t.Fg.Luminance > 0.4;
                var tint = lightText ? Rgb.FromHsl(hue, 0.15, 0.09) : Rgb.FromHsl(hue, 0.08, 0.97);
                var plain = lightText ? new Rgb(14, 15, 18) : new Rgb(255, 255, 255);
                var ground = Rgb.Contrast(t.Fg, tint) >= 7 ? tint : plain;
                if (Rgb.Contrast(t.Fg, ground) > Rgb.Contrast(t.Fg, t.Bg)) t = t.WithColor("background", ground)!;
            }
            var light = t.Bg.Luminance > 0.2;
            if (!keys.Contains("surface") && (keys.Contains("background") || keys.Contains("text") || Rgb.Contrast(t.Fg, t.Bg2) < 4.5))
                t = t.WithColor("surface", Hues.SurfaceFor(t.Bg, t.Fg))!;
            // The text: the dark or the light one, whichever reads better on both grounds.
            if (!keys.Contains("text") && Math.Min(Rgb.Contrast(t.Fg, t.Bg), Rgb.Contrast(t.Fg, t.Bg2)) < 7)
                t = t.WithColor("text", new[] { Darkest(), Lightest() }.MaxBy(c => Math.Min(Rgb.Contrast(c, t.Bg), Rgb.Contrast(c, t.Bg2))))!;
            if (!keys.Contains("subtext")) t = t.WithColor("subtext", Hues.SubtextFor(t.Bg, t.Bg2, t.Fg))!;
            if (!keys.Contains("line")) t = t.WithColor("line", t.Bg.Mix(t.Fg, 0.18))!;

            // What is written but not fixed gives way where it cannot read with the rest: the text first, then the
            // surface, then the background; the subtext after. Only fixed colors that cannot read together are left
            // as they are, for KW205 to report.
            bool Fixed(string role) => fixedKeys?.Contains(role) == true;
            double Reads(Rgb c) => Math.Min(Rgb.Contrast(c, t.Bg), Rgb.Contrast(c, t.Bg2));
            // Written text that does not read keeps its hue: deepened (on a dark ground, lightened) only as far as it must.
            Rgb Deepen(Rgb c)
            {
                var toward = new[] { Darkest(), Lightest() }.MaxBy(Reads);
                for (var i = 0; i < 20 && Reads(c) < 4.6; i++) c = c.Mix(toward, 0.08);
                return c;
            }
            if (Reads(t.Fg) < 4.5 && !Fixed("text"))
                t = t.WithColor("text", keys.Contains("text") ? Deepen(t.Fg) : new[] { Darkest(), Lightest() }.MaxBy(Reads))!;
            // The two grounds apart (a light background, a dark surface): one follows the other. The one still as a preset
            // has it is taken as untouched and follows the one just chosen; else the surface follows the background.
            static bool AsPreset(string role, Rgb c) => Hues.Names.Any(n => Hues.Preset(n)!.Any(l => l.Role == role && l.Color == c));
            var order = AsPreset("background", t.Bg) && !AsPreset("surface", t.Bg2) ? new[] { "background", "surface" } : ["surface", "background"];
            foreach (var role in order)
            {
                if (Reads(t.Fg) >= 4.5 || Fixed(role)) continue;
                if (role == "surface") t = t.WithColor("surface", t.Bg.Mix(t.Fg, t.Bg.Luminance > 0.2 ? 0.06 : 0.08))!;
                else
                {
                    var darkSurface = t.Bg2.Luminance < 0.2;
                    t = t.WithColor("background", t.Bg2.Mix(darkSurface ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255), darkSurface ? 0.3 : 0.55))!;
                }
                if (Reads(t.Fg) < 4.5 && !Fixed("text")) t = t.WithColor("text", Deepen(t.Fg))!;
            }
            if (Reads(t.Muted) < 4.5 && !Fixed("subtext"))
                t = t.WithColor("subtext", keys.Contains("subtext") ? Deepen(t.Muted) : Hues.SubtextFor(t.Bg, t.Bg2, t.Fg))!;
        }

        // Some of the five written: the others made from the first written, around the wheel. A color made is part
        // of the definition the editor writes out, so the emphasis, when made, is made deep enough to carry words.
        var slots = Hues.SlotNames.ToList();
        var writtenSlots = slots.Where(keys.Contains).ToList();
        if (writtenSlots.Count > 0 && writtenSlots.Count < Hues.Size && t.Hues.OrderNames.Count == Hues.Size)
        {
            var areas = t.Hues.Areas;
            var fixedHues = writtenSlots.Select(s => areas[s].ToHsl().H).ToList();
            var (h0, s0, l0) = areas[writtenSlots[0]].ToHsl();
            var (sat, lit) = (Math.Clamp(s0, 0.45, 0.85), Math.Clamp(l0, 0.42, 0.6));
            var made = new List<double>();
            static double Apart(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);
            // The complement first, then the wheel at even steps, skipping what is close to a color already there.
            var candidates = new[] { 180.0, 60, 240, 120, 300, 30, 210, 90, 270, 150, 330 }.Select(o => (h0 + o) % 360);
            var newAreas = writtenSlots.ToDictionary(s => s, s => areas[s]);
            foreach (var slot in slots.Where(s => !keys.Contains(s)))
            {
                var h = candidates.FirstOrDefault(c => fixedHues.Concat(made).All(f => Apart(c, f) >= 25), double.NaN);
                if (double.IsNaN(h)) h = (h0 + 37 * (made.Count + 1)) % 360;
                made.Add(h);
                // Made to stand on the ground (3:1, as lines and areas need); the emphasis also to carry words.
                var color = Rgb.FromHsl(h, sat, lit);
                color = slot == "emphasis" ? Readable(color, t.Bg) : ReadableOn(color, t.Bg, 3.0);
                newAreas[slot] = color;
            }
            t = t with { Hues = t.Hues with { Colors = newAreas, Areas = newAreas } };
        }
        if (written.Count > 0)
        {
            // An emphasis not written that no longer stands on the ground written (a dark one): made to, once, for the whole deck.
            if (!keys.Contains("emphasis") && t.Hues.Area(t.Hues.AccentName) is { } was
                && (Rgb.Contrast(was, t.Bg) < 3.0 || Rgb.Contrast(OnAccentFor(was, t.Bg), was) < 4.5))
                t = t.WithColor("emphasis", Readable(was, t.Bg)) ?? t;
            var accent = t.Hues.Area(t.Hues.AccentName)!.Value;
            t = t with { Accent = accent, OnAccent = keys.Contains("on-emphasis") ? t.OnAccent : OnAccentFor(accent, t.Bg) };
            // The inverse page's emphasis, not written: the emphasis made to stand on the text's color, once for the deck.
            if (!keys.Contains("inv-emphasis")) t = t.WithColor("inv-emphasis", Readable(accent, t.Fg))!;
        }
        return (t, missing);
    }

    /// <summary>A palette's colors over this theme, its grounds and text and accent all, keeping the faces and frame.</summary>
    public Theme WithPalette(Hues palette)
    {
        var t = Get(palette);
        return this with { Name = t.Name, Bg = t.Bg, Bg2 = t.Bg2, Fg = t.Fg, Muted = t.Muted, Accent = t.Accent, OnAccent = t.OnAccent, Line = t.Line, Hues = palette };
    }

    /// <summary>Pairs that must read, with the ratio each needs: what KW205 checks.</summary>
    public IEnumerable<(string What, Rgb Text, Rgb On, double Need)> ContrastPairs()
    {
        yield return ("text on background", Fg, Bg, 4.5);
        yield return ("text on surface", Fg, Bg2, 4.5);
        yield return ("subtext on background", Muted, Bg, 4.5);
        yield return ("subtext on surface", Muted, Bg2, 4.5);
        yield return ("emphasis on background", Accent, Bg, 3.0);
        yield return ("on-emphasis on emphasis", OnAccent, Accent, 4.5);
        yield return ("inv-emphasis on text", InvAccent, Fg, 3.0);
    }

    /// <summary>
    /// The theme a palette makes: its grounds, text and five as they are (the emphasis the first of the five), what
    /// reads best on the emphasis, and a faint line.
    /// </summary>
    public static Theme Get(Hues palette)
    {
        var accent = palette.Area(palette.AccentName)!.Value;
        return new Theme(palette.Name, palette.Bg, palette.Bg2, palette.Fg, palette.Muted, accent, OnAccentFor(accent, palette.Bg), palette.Bg.Mix(palette.Fg, 0.18)) { Hues = palette, InvAccent = palette.Inv };
    }

    public static Theme Get(string palette) => Get(Hues.Get(palette) ?? Hues.Get("paper")!);

    /// <summary>The colors one slide uses, by its tone.</summary>
    public Palette For(string tone) => tone switch
    {
        // the five are the palette's on every slide, whatever its ground: only the grounds and the text change with the tone.
        "surface" => new Palette(Bg2, Bg, Fg, Muted, Accent, OnAccent, Line) { Hues = Hues },
        // On the emphasis, parallel things take tints of what reads on it; a named color is still the palette's.
        "emphasis" => new Palette(Accent, Accent.Mix(OnAccent, 0.14), OnAccent, OnAccent.Mix(Accent, 0.22), OnAccent, Accent, OnAccent.Mix(Accent, 0.5)) { Hues = Hues with { OrderNames = [] } },
        "inverse" => Inverse(),
        _ => new Palette(Bg, Bg2, Fg, Muted, Accent, OnAccent, Line) { Hues = Hues },
    };

    /// <summary>
    /// `tone inverse`: the page the other way round, the text's color for its ground and the background's for its
    /// words (a dark page in a light deck, a light one in a dark deck), with the palette's `inv-emphasis` for its
    /// emphasis. No color is made for the page: the surface, subtext and line come from those two, as they do on
    /// every page, and the five stay as defined.
    /// </summary>
    private Palette Inverse()
    {
        var surface = Hues.SurfaceFor(Fg, Bg);
        return new Palette(Fg, surface, Bg, Hues.SubtextFor(Fg, surface, Bg), InvAccent, OnAccentFor(InvAccent, Fg), Fg.Mix(Bg, 0.25)) { Hues = Hues };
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
        "emphasis" => Accent,
        "text" => Fg,
        "subtext" => Muted,
        "background" => Bg,
        "surface" => Surface,
        "line" => Line,
        "on-emphasis" => OnAccent,
        _ when Hues.SplitTint(name) is (var bare, { } tint) && Hues.Area(bare) is { } c => Hues.Tinted(c, tint),
        _ => Rgb.TryParse(name, out var rgb) ? rgb : Hues.Color(name),
    };

    /// <summary>
    /// A color for an area (the sun, the sea, a band of air): a palette color as defined, as for lines and words.
    /// Roles, tints and hex as <see cref="Named"/>.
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
    /// <summary>The preset color sets the editor offers for a <c>colors</c> block; `paper` is what a deck has without one.</summary>
    public static readonly IReadOnlyList<string> Names = ["calm", "classic", "dusk", "ember", "field", "ink", "night", "ocean", "paper", "sakura", "slate", "vivid"];

    /// <summary>What each preset is: its ground and its five, in English (the editor shows it in its language).</summary>
    public static string Describe(string name) => name switch
    {
        "paper" => "warm light (the default): red, blue, green, yellow, orange",
        "field" => "cool light: green, blue, orange, red, yellow",
        "classic" => "neutral light: blue, orange, green, red, yellow",
        "calm" => "soft light: blue, orange, green, red, teal",
        "vivid" => "white, saturated: blue, orange, green, red, yellow",
        "ocean" => "cool light, sea and sand: blue, teal, yellow, orange, red",
        "slate" => "quiet light, business: blue, teal, orange, green, red",
        "dusk" => "warm light, evening: pink, orange, yellow, blue, red",
        "sakura" => "pale light, pastel: pink, blue, green, yellow, purple",
        "ember" => "dark, warm: orange, yellow, red, blue, green",
        "night" => "dark, cool: blue, orange, green, red, yellow",
        "ink" => "dark: orange, blue, green, red, yellow",
        _ => "",
    };

    /// <summary>
    /// A preset as the lines of a <c>colors</c> block: eight colors, as a PowerPoint theme shows them, the background,
    /// the text, the five and `inv-emphasis`. The surface, the subtext, the line and the text on the emphasis are made from them.
    /// </summary>
    public static IReadOnlyList<(string Role, Rgb Color, string? Name)>? Preset(string name)
    {
        if (Get(name) is not { } h) return null;
        var lines = new List<(string, Rgb, string?)> { ("background", h.Bg, null), ("text", h.Fg, null) };
        // The emphasis and the inverse page's emphasis together, then the other four.
        lines.AddRange(h.OrderNames.Take(1).Select(n => (n, h.Areas[n], (string?)null)));
        lines.Add(("inv-emphasis", h.Inv, null));
        lines.AddRange(h.OrderNames.Skip(1).Select(n => (n, h.Areas[n], (string?)null)));
        return lines;
    }

    /// <summary>The emphasis on an inverse page (`tone inverse`: the text's color for the ground, the background's for the words).</summary>
    public Rgb Inv { get; init; }

    /// <summary>The ground the palette sets: background, second background, text, muted text.</summary>
    public Rgb Bg { get; init; }
    public Rgb Bg2 { get; init; }
    public Rgb Fg { get; init; }
    public Rgb Muted { get; init; }

    /// <summary>The color that is the accent: the first in the order (`mono`: its only one).</summary>
    public string AccentName => OrderNames.Count > 0 ? OrderNames[0] : Areas.Keys.First();

    /// <summary>A palette holds five colors for parallel things (with `inv-emphasis`, six, as a PowerPoint theme holds six accents): more, and a deck stops looking like one.</summary>
    public const int Size = 5;
    public static readonly IReadOnlyList<string> ColorNames = ["blue", "red", "green", "orange", "purple", "teal", "yellow", "pink", "brown", "gray"];
    /// <summary>The theme's roles, which <c>@color</c> can name as well.</summary>
    public static readonly IReadOnlyList<string> RoleNames = ["text", "subtext", "background", "surface", "line", "on-emphasis"];

    /// <summary>The five colors' roles, in order: the first is the emphasis, the rest are numbered.</summary>
    public static readonly IReadOnlyList<string> SlotNames = ["emphasis", "color2", "color3", "color4", "color5"];

    /// <summary>The place (0–4) of `emphasis` or `color2` … `color5` among the five, else null.</summary>
    public static int? SlotOf(string name) => SlotNames.ToList().IndexOf(name) is var i and >= 0 ? i : null;

    public IReadOnlyList<Rgb> Order => OrderNames.Select(n => Colors[n]).ToList();

    /// <summary>What <c>@color</c> and a drawing may name: a palette color, a theme role or <c>#RRGGBB</c>.</summary>
    public static bool IsColor(string? name) => name is { Length: > 0 }
        && (ColorNames.Contains(name) || RoleNames.Contains(name) || Rgb.TryParse(name, out _)
            || SlotOf(name) is not null
            || (SplitTint(name) is (var bare, not null) && (ColorNames.Contains(bare) || SlotOf(bare) is not null)));

    /// <summary>The tints a color takes, by its suffix: lighter (`-light`), pale (`-pale`), darker (`-dark`).</summary>
    public static readonly IReadOnlyList<string> Tints = ["light", "pale", "dark"];

    /// <summary>`blue-light` as (`blue`, `light`); a name without a tint as itself and null.</summary>
    public static (string Bare, string? Tint) SplitTint(string name) =>
        Tints.FirstOrDefault(t => name.EndsWith("-" + t, StringComparison.Ordinal) && name.Length > t.Length + 1) is { } tint
            ? (name[..^(tint.Length + 1)], tint) : (name, null);

    /// <summary>
    /// A color in a tint: toward white for `light` (45%) and `pale` (75%), toward black for `dark` (35%), on any
    /// ground alike. The same in the PowerPoint file, as a tint or a shade of the theme's color.
    /// </summary>
    public static Rgb Tinted(Rgb c, string tint) => tint switch
    {
        "light" => c.Mix(new Rgb(255, 255, 255), 0.45),
        "pale" => c.Mix(new Rgb(255, 255, 255), 0.75),
        "dark" => c.Mix(new Rgb(0, 0, 0), 0.35),
        _ => c,
    };

    /// <summary>the five by role, as defined: the same for areas, lines and words, on every slide.</summary>
    public IReadOnlyDictionary<string, Rgb> Areas { get; init; } = new Dictionary<string, Rgb>();

    /// <summary>A color as lines, words and areas all take it: one of the five as defined, or a name they lack in its standard tone.</summary>
    public Rgb? Color(string name) => Area(name);

    /// <summary>The same: the palette's colors are never changed where they are drawn.</summary>
    public Rgb? Area(string name) => Nearest(name) is { } n && Areas.TryGetValue(n, out var c) ? c : Reference.TryGetValue(name, out var standard) ? standard : null;

    /// <summary>The hue closest to <paramref name="c"/>: the one the accent already stands for.</summary>
    public Rgb? NearestTo(Rgb c) => Order.Count == 0 ? null
        : Order.MinBy(h => Math.Pow(h.R - c.R, 2) + Math.Pow(h.G - c.G, 2) + Math.Pow(h.B - c.B, 2));

    /// <summary>No hues of its own for parallel things: the accent and its tints. Named colors still resolve.</summary>
    public static Hues Mono => Get("mono")!;

    public static Hues? Get(string name)
    {
        // Eight colors each, as a PowerPoint theme shows them: the background, the text, five in the order parallel
        // things take them (the first being the emphasis), and the emphasis of an inverse page (`tone inverse`, the
        // text's color for its ground). The surface and the subtext are made from the background and the text
        // (SurfaceFor, SubtextFor), as when a deck writes its own. Every color is drawn as it is here wherever it is
        // used, so each emphasis is deep enough to carry words on its own ground.
        (string Bg, string Fg, (string Name, string Hex)[] Five, string Inv)? p = name switch
        {
            "paper" => ("#F5F2EA", "#1F1D1A",
                [("red", "#C0502A"), ("blue", "#3E6E9E"), ("green", "#5F8A3E"), ("yellow", "#E8B33F"), ("orange", "#E07B2E")], "#CB6D4E"),
            "field" => ("#EEF1EC", "#16231C",
                [("green", "#2A7A5E"), ("blue", "#3B78A8"), ("orange", "#E08A35"), ("red", "#C9503F"), ("yellow", "#EBC43F")], "#599882"),
            "classic" => ("#FAFAF8", "#1C1C1C",
                [("blue", "#3976CB"), ("orange", "#F58C2B"), ("green", "#3E9C54"), ("red", "#E04A3F"), ("yellow", "#F7C631")], "#5086D1"),
            "calm" => ("#F4F3EF", "#2A2A28",
                [("blue", "#597795"), ("orange", "#D9A06A"), ("green", "#7BA582"), ("red", "#C97570"), ("teal", "#6AAAA5")], "#7D95AC"),
            "vivid" => ("#FFFFFF", "#111418",
                [("blue", "#2270F0"), ("orange", "#FF7A1A"), ("green", "#19A84B"), ("red", "#FF3B2F"), ("yellow", "#FFD21F")], "#2F79F1"),
            "ocean" => ("#F1F5F8", "#102230",
                [("blue", "#1F5F8B"), ("teal", "#2A9D8F"), ("yellow", "#E9C46A"), ("orange", "#F4A261"), ("red", "#E06548")], "#618FAE"),
            "slate" => ("#F6F7F9", "#1B2430",
                [("blue", "#2B4C7E"), ("teal", "#3E8E8A"), ("orange", "#D08C3E"), ("green", "#6E8B3D"), ("red", "#A8473F")], "#7E91B1"),
            "dusk" => ("#F7F1EC", "#2B1F24",
                [("pink", "#8E3B66"), ("orange", "#E0742C"), ("yellow", "#D9A93A"), ("blue", "#4A6FA5"), ("red", "#C2453B")], "#B47D99"),
            "sakura" => ("#FBF6F7", "#2E2328",
                [("pink", "#B3446C"), ("blue", "#7FA7D9"), ("green", "#9CC5A1"), ("yellow", "#F2C46D"), ("purple", "#B79AD6")], "#C87996"),
            "ember" => ("#1A1412", "#F1E8E2",
                [("orange", "#F28C38"), ("yellow", "#F5C451"), ("red", "#E25F4F"), ("blue", "#7FB3D5"), ("green", "#9ACD7E")], "#A76027"),
            "night" => ("#0F1726", "#E6ECF5",
                [("blue", "#4FC3F7"), ("orange", "#F7B955"), ("green", "#7EE0B5"), ("red", "#FF7A85"), ("yellow", "#FFE066")], "#337C9C"),
            "mono" => ("#F7F7F5", "#1C1C1C", [("blue", "#2F64A8")], "#5A86C0"),
            "ink" => ("#15181D", "#ECE9E2",
                [("orange", "#F0A43A"), ("blue", "#5B9BE6"), ("green", "#5CC08A"), ("red", "#EF6B5B"), ("yellow", "#F2D04A")], "#986825"),
            _ => null,
        };
        if (p is not var (bgHex, fgHex, five, invHex)) return null;
        // Kept by role; the names above are only what each color is (a name in a drawing finds a color by its hue).
        var colors = five.Select((c, i) => (SlotNames[i], Rgb.Parse(c.Hex))).ToDictionary(c => c.Item1, c => c.Item2);
        // `mono` has one color and no order: parallel things take tints of the accent.
        IReadOnlyList<string> order = name == "mono" ? [] : SlotNames.Take(five.Length).ToList();
        var (bg, fg) = (Rgb.Parse(bgHex), Rgb.Parse(fgHex));
        var bg2 = SurfaceFor(bg, fg);
        return new Hues(name, colors, order) { Areas = colors, Bg = bg, Bg2 = bg2, Fg = fg, Muted = SubtextFor(bg, bg2, fg), Inv = Rgb.Parse(invHex) };
    }

    /// <summary>
    /// The surface a background and text make: the background a shade toward the text, or, where that would
    /// leave the text hard to read on it (a colored text), a neutral shade; the background itself if none reads.
    /// </summary>
    public static Rgb SurfaceFor(Rgb bg, Rgb fg)
    {
        var amount = bg.Luminance > 0.2 ? 0.07 : 0.08;
        var toward = bg.Mix(fg, amount);
        if (Rgb.Contrast(fg, toward) >= 4.5 || Rgb.Contrast(fg, bg) < 4.5) return toward;
        var neutral = bg.Luminance > 0.2 ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        for (var a = 0.05; a > 0.005; a -= 0.01)
            if (bg.Mix(neutral, a) is var s && Rgb.Contrast(fg, s) >= 4.5) return s;
        return bg;
    }

    /// <summary>The subtext: between the text and the background, as near the background as still reads on both grounds (4.5:1).</summary>
    public static Rgb SubtextFor(Rgb bg, Rgb bg2, Rgb fg)
    {
        bool Reads(Rgb c) => Rgb.Contrast(c, bg) >= 4.6 && Rgb.Contrast(c, bg2) >= 4.6;
        var muted = fg.Mix(bg, 0.42);
        for (var i = 0; i < 12 && !Reads(muted); i++) muted = muted.Mix(fg, 0.1);
        if (Reads(muted)) return muted;
        // A text that only just reads (a colored one) leaves no room between it and the ground: a neutral gray instead,
        // from the ground toward black (on a dark ground, white) until it reads.
        var toward = bg.Luminance > 0.2 ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        var gray = bg;
        for (var i = 0; i < 40 && !Reads(gray); i++) gray = gray.Mix(toward, 0.04);
        return gray;
    }

    /// <summary>What each color name stands for, to find the nearest color of a palette that lacks it, and to name a color made.</summary>
    public static readonly IReadOnlyDictionary<string, Rgb> Reference = new Dictionary<string, Rgb>
    {
        ["blue"] = Rgb.Parse("#3D7DD8"), ["red"] = Rgb.Parse("#E04A3F"), ["green"] = Rgb.Parse("#3E9C54"), ["orange"] = Rgb.Parse("#F58C2B"),
        ["purple"] = Rgb.Parse("#8E63C9"), ["teal"] = Rgb.Parse("#23A5A5"), ["yellow"] = Rgb.Parse("#F7C631"), ["pink"] = Rgb.Parse("#E0629D"),
        ["brown"] = Rgb.Parse("#A06A42"), ["gray"] = Rgb.Parse("#8A8A8A"),
    };

    /// <summary>
    /// Which of the five a name stands for. A role (`color3`) is its own; a color name (`green`) is the one of the
    /// five that is that color (nearer its standard tone than any other name's), the nearest if several are; null
    /// when none is, and the name is then its standard tone, as `#RRGGBB` would be. Nothing is named by force:
    /// five greens answer to `green` (the greenest), and `blue` is the standard blue.
    /// </summary>
    /// <summary>
    /// The color name a color is, by its hue (the angle on the color wheel), not by its distance to a standard
    /// tone, so that a muted purple is purple and a deep green green: gray when it has little color; brown when
    /// it is an orange or red-orange that is dark and dull.
    /// </summary>
    public static string NameOf(Rgb c)
    {
        var (h, s, l) = c.ToHsl();
        if (s < 0.15 || l < 0.08 || l > 0.95) return "gray";
        if (h is >= 15 and < 45 && l < 0.5 && s < 0.55) return "brown";
        return h switch
        {
            < 20 or >= 345 => "red",
            < 38 => "orange",
            < 65 => "yellow",
            < 165 => "green",
            < 195 => "teal",
            < 255 => "blue",
            < 300 => "purple",
            _ => "pink",
        };
    }

    public string? Nearest(string name)
    {
        if (SlotOf(name) is { } slot) return slot < OrderNames.Count ? OrderNames[slot] : AccentName;
        if (!Reference.TryGetValue(name, out var want)) return null;
        var those = Areas.Where(kv => NameOf(kv.Value) == name).ToList();
        return those.Count == 0 ? null : those.MinBy(kv => Rgb.Distance(kv.Value, want)).Key;
    }


}
