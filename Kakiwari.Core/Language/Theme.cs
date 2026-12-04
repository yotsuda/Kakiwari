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
    public bool SectionLabel { get; init; }

    /// <summary>The palette: its six colors are what a chart's series, a pie's slices and parallel items take, and what <c>@color</c> names.</summary>
    public Hues Hues { get; init; } = Hues.Get("paper")!;

    /// <summary>How every built slide moves: a motion theme, chosen once for the deck.</summary>
    public Kakiwari.Layout.Motion Motion { get; init; } = Kakiwari.Layout.Motion.Calm;

    /// <summary>The colors by their names in a <c>colors</c> block.</summary>
    /// <summary>
    /// The roles a <c>colors</c> block gives colors to, by what they are for: the slide's `background`, the
    /// `surface` cards and table headers and code sit on, the body `text`, the `subtext` of notes, labels and axes,
    /// the `line` of rules and grids, the `emphasis` (a key, a strong word, a kicker, a closing slide, the first
    /// series), the `on-emphasis` text set on it, and `color2` … `color6`, the colors of the next series and items.
    /// </summary>
    public static readonly IReadOnlyList<string> ColorNames = ["background", "surface", "text", "subtext", "line", "emphasis", "on-emphasis", "color2", "color3", "color4", "color5", "color6"];

    /// <summary>
    /// The theme with one role given a color of the author's own (a corporate color): a ground, the text, the
    /// line, or one of the palette's six (`emphasis` is the first), which may be renamed to the color
    /// name `@color` will call it by. Null when the palette has no such slot (`mono` has one).
    /// </summary>
    public Theme? WithColor(string name, Rgb c, string? slotName = null)
    {
        switch (name)
        {
            case "background": return this with { Bg = c, Hues = Hues with { Bg = c } };
            case "surface": return this with { Bg2 = c, Hues = Hues with { Bg2 = c } };
            case "text": return this with { Fg = c, Hues = Hues with { Fg = c } };
            case "subtext": return this with { Muted = c, Hues = Hues with { Muted = c } };
            case "on-emphasis": return this with { OnAccent = c };
            case "line": return this with { Line = c };
        }
        if (Hues.SlotOf(name) is not { } slot) return null;
        var order = Hues.OrderNames.Count > 0 ? Hues.OrderNames.ToList() : [Hues.AccentName];
        if (slot >= order.Count) return null;
        var old = order[slot];
        // Without a name, the color is called the color it is nearest (a navy is `blue`), not the one it replaced.
        var renamed = slotName ?? Hues.Reference.MinBy(r => Rgb.Distance(r.Value, c)).Key;
        var colors = Hues.Areas.Where(kv => kv.Key != old && kv.Key != renamed).ToDictionary(kv => kv.Key, kv => kv.Value);
        // A name another slot has: the two swap names (`color2 #1B3A6B red` where color4 was red: color4 becomes the old color2's name).
        if (renamed != old && order.IndexOf(renamed) is var other and >= 0)
        {
            order[other] = old;
            colors[old] = Hues.Areas[renamed];
        }
        colors[renamed] = c;
        order[slot] = renamed;
        var hues = Hues with { Colors = colors, Areas = colors, OrderNames = Hues.OrderNames.Count > 0 ? order : [] };
        if (Hues.OrderNames.Count == 0) hues = hues with { OrderNames = [] };
        var theme = this with { Hues = hues };
        if (slot != 0) return theme;
        // The accent is the author's color as written; what reads on it follows.
        var on = new[] { Bg, new Rgb(255, 255, 255), Fg }.MaxBy(x => Rgb.Contrast(x, c));
        return theme with { Accent = c, OnAccent = on };
    }

    /// <summary>
    /// The accent a tone makes on a ground: darkened (on a dark ground, lightened) until it stands out as words
    /// do (3:1), then deepened until what is set on it reads (4.5:1), with that color.
    /// </summary>
    public static (Rgb Accent, Rgb OnAccent) AccentFor(Rgb tone, Rgb bg, Rgb fg)
    {
        var dark = bg.Luminance < 0.2;
        var toward = dark ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        var accent = tone;
        for (var i = 0; i < 12 && Rgb.Contrast(accent, bg) < 3.0; i++) accent = accent.Mix(toward, 0.08);
        // Words on the accent are light on a light deck (white or its ground), dark on a dark one (its ground);
        // the accent deepens, away from the ground, until they read.
        var white = new Rgb(255, 255, 255);
        var on = dark ? bg : Rgb.Contrast(white, accent) >= Rgb.Contrast(bg, accent) ? white : bg;
        for (var i = 0; i < 16 && Rgb.Contrast(on, accent) < 4.5; i++) accent = accent.Mix(toward, 0.06);
        return (accent, on);
    }

    /// <summary>
    /// The theme with the author's own colors (`colors`: a corporate color) and the rest made to go with them,
    /// so that writing one color gives a whole scheme:
    /// <list type="bullet">
    /// <item>a ground or the text written: the second ground, the muted text and the line are made from them, and
    /// the text too when the written ground leaves it hard to read;</item>
    /// <item>some of the six written: the others are made from the first written, around the color wheel, its
    /// complement first, then the rest of the wheel at even steps, each named by the color it is nearest, and
    /// none close to a color written;</item>
    /// <item>the accent made, not written: darkened to stand out and to carry words, as a palette's.</item>
    /// </list>
    /// What is written stays as written. Returns the keys the palette has no slot for (`mono` has one).
    /// </summary>
    /// <param name="fixedKeys">The roles that must stay as written (`@fixed`); any other written color is moved when it cannot read with the rest.</param>
    public (Theme Theme, List<string> Missing) WithAuthored(IReadOnlyList<(string Key, Rgb Color, string? Name)> written, IReadOnlySet<string>? fixedKeys = null)
    {
        var t = this;
        var missing = new List<string>();
        foreach (var (key, color, name) in written)
            if (t.WithColor(key, color, name) is { } changed) t = changed; else missing.Add(key);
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
            // Text without its ground: a ground it reads on.
            if (keys.Contains("text") && !keys.Contains("background") && !keys.Contains("surface") && Rgb.Contrast(t.Fg, t.Bg) < 7)
                t = t.WithColor("background", t.Fg.Luminance > 0.4 ? Rgb.FromHsl(hue, 0.15, 0.09) : Rgb.FromHsl(hue, 0.08, 0.97))!;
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
            if (Reads(t.Fg) < 4.5 && !Fixed("text"))
                t = t.WithColor("text", new[] { Darkest(), Lightest() }.MaxBy(Reads))!;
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
                if (Reads(t.Fg) < 4.5 && !Fixed("text")) t = t.WithColor("text", new[] { Darkest(), Lightest() }.MaxBy(Reads))!;
            }
            if (Reads(t.Muted) < 4.5 && !Fixed("subtext"))
            {
                var muted = t.Fg.Mix(t.Bg, 0.38);
                for (var i = 0; i < 10 && Reads(muted) < 4.6; i++) muted = muted.Mix(t.Fg, 0.12);
                t = t.WithColor("subtext", muted)!;
            }
        }

        var slots = Hues.SlotNames.ToList();
        var writtenSlots = slots.Where(keys.Contains).ToList();
        if (writtenSlots.Count > 0 && writtenSlots.Count < 6 && t.Hues.OrderNames.Count == 6)
        {
            var order = t.Hues.OrderNames.ToList();
            var areas = t.Hues.Areas.ToDictionary(kv => kv.Key, kv => kv.Value);
            var fixedHues = writtenSlots.Select(s => areas[order[Hues.SlotOf(s)!.Value]].ToHsl().H).ToList();
            var (h0, s0, l0) = areas[order[Hues.SlotOf(writtenSlots[0])!.Value]].ToHsl();
            var (sat, lit) = (Math.Clamp(s0, 0.45, 0.85), Math.Clamp(l0, 0.42, 0.6));
            var made = new List<double>();
            static double Apart(double a, double b) => Math.Abs(((a - b) % 360 + 540) % 360 - 180);
            // The complement first, then the wheel at even steps, skipping what is close to a color already there.
            var candidates = new[] { 180.0, 60, 240, 120, 300, 30, 210, 90, 270, 150, 330 }.Select(o => (h0 + o) % 360);
            var newOrder = order.ToList();
            var newAreas = writtenSlots.ToDictionary(s => order[Hues.SlotOf(s)!.Value], s => areas[order[Hues.SlotOf(s)!.Value]]);
            var used = newAreas.Keys.ToHashSet();
            foreach (var slot in slots.Where(s => !keys.Contains(s)))
            {
                var h = candidates.FirstOrDefault(c => fixedHues.Concat(made).All(f => Apart(c, f) >= 25), double.NaN);
                if (double.IsNaN(h)) h = (h0 + 37 * (made.Count + 1)) % 360;
                made.Add(h);
                var color = Rgb.FromHsl(h, sat, lit);
                var name = Hues.Reference.Where(r => !used.Contains(r.Key)).MinBy(r => Rgb.Distance(r.Value, color)).Key;
                used.Add(name);
                newOrder[Hues.SlotOf(slot)!.Value] = name;
                newAreas[name] = color;
            }
            t = t with { Hues = t.Hues with { OrderNames = newOrder, Colors = newAreas, Areas = newAreas } };
        }
        // The emphasis as words and marks: its color deepened until it stands out on the background and carries
        // words (a corporate color is kept as it is where it fills an area).
        if (written.Count > 0)
        {
            var (accent, on) = AccentFor(t.Hues.Area(t.Hues.AccentName)!.Value, t.Bg, t.Fg);
            t = t with { Accent = accent, OnAccent = keys.Contains("on-emphasis") ? t.OnAccent : on };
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
    }

    /// <summary>
    /// The theme a palette makes: its grounds and text as they are, the accent its first color darkened (or, on a
    /// dark ground, lightened) to stand out as words do, what reads best on the accent, and a faint line.
    /// </summary>
    public static Theme Get(Hues palette)
    {
        var (accent, on) = AccentFor(palette.Area(palette.AccentName)!.Value, palette.Bg, palette.Fg);
        return new Theme(palette.Name, palette.Bg, palette.Bg2, palette.Fg, palette.Muted, accent, on, palette.Bg.Mix(palette.Fg, 0.18)) { Hues = palette };
    }

    public static Theme Get(string palette) => Get(Hues.Get(palette) ?? Hues.Get("paper")!);

    /// <summary>The colors one slide uses, by its tone.</summary>
    public Palette For(string tone) => tone switch
    {
        "surface" => new Palette(Bg2, Bg, Fg, Muted, Accent, OnAccent, Line) { Hues = Hues.On(Bg2, Accent) },
        "emphasis" => new Palette(Accent, Accent.Mix(OnAccent, 0.14), OnAccent, OnAccent.Mix(Accent, 0.22), OnAccent, Accent, OnAccent.Mix(Accent, 0.5)) { Hues = Hues.Mono.On(Accent, OnAccent) },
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
        "emphasis" => Accent,
        "text" => Fg,
        "subtext" => Muted,
        "background" => Bg,
        "surface" => Surface,
        "line" => Line,
        "on-emphasis" => OnAccent,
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
    /// <summary>The preset color sets the editor offers for a <c>colors</c> block; `paper` is what a deck has without one.</summary>
    public static readonly IReadOnlyList<string> Names = ["paper", "field", "classic", "calm", "vivid", "ink"];

    /// <summary>
    /// A preset as the lines of a <c>colors</c> block: eight colors, as a PowerPoint theme shows them, the background,
    /// the text and the six. The surface, the subtext, the line and the text on the emphasis are made from them.
    /// </summary>
    public static IReadOnlyList<(string Role, Rgb Color, string? Name)>? Preset(string name)
    {
        if (Get(name) is not { } h) return null;
        var lines = new List<(string, Rgb, string?)> { ("background", h.Bg, null), ("text", h.Fg, null) };
        lines.AddRange(h.OrderNames.Select((n, i) => (SlotNames[i], h.Areas[n], (string?)n)));
        return lines;
    }

    /// <summary>The ground the palette sets: background, second background, text, muted text.</summary>
    public Rgb Bg { get; init; }
    public Rgb Bg2 { get; init; }
    public Rgb Fg { get; init; }
    public Rgb Muted { get; init; }

    /// <summary>The color that is the accent: the first in the order (`mono`: its only one).</summary>
    public string AccentName => OrderNames.Count > 0 ? OrderNames[0] : Areas.Keys.First();

    /// <summary>A palette holds six colors, as a PowerPoint theme holds six accents: more, and a deck stops looking like one.</summary>
    public const int Size = 6;
    public static readonly IReadOnlyList<string> ColorNames = ["blue", "red", "green", "orange", "purple", "teal", "yellow", "pink", "brown", "gray"];
    /// <summary>The theme's roles, which <c>@color</c> can name as well.</summary>
    public static readonly IReadOnlyList<string> RoleNames = ["text", "subtext", "background", "surface", "line", "on-emphasis"];

    /// <summary>The six colors' roles, in order: the first is the emphasis, the rest are numbered.</summary>
    public static readonly IReadOnlyList<string> SlotNames = ["emphasis", "color2", "color3", "color4", "color5", "color6"];

    /// <summary>The place (0–5) of `emphasis` or `color2` … `color6` among the six, else null.</summary>
    public static int? SlotOf(string name) => SlotNames.ToList().IndexOf(name) is var i and >= 0 ? i : null;

    public IReadOnlyList<Rgb> Order => OrderNames.Select(n => Colors[n]).ToList();

    /// <summary>What <c>@color</c> and a drawing may name: a palette color, a theme role or <c>#RRGGBB</c>.</summary>
    public static bool IsColor(string? name) => name is { Length: > 0 }
        && (ColorNames.Contains(name) || RoleNames.Contains(name) || Rgb.TryParse(name, out _)
            || SlotOf(name) is not null
            || (name.EndsWith("-light", StringComparison.Ordinal) && ColorNames.Contains(name[..^6]))
            || (name.EndsWith("-pale", StringComparison.Ordinal) && ColorNames.Contains(name[..^5])));

    /// <summary>The colors in their true tones, before <see cref="On"/> darkens or lightens them for lines and words.</summary>
    public IReadOnlyDictionary<string, Rgb> Areas { get; init; } = new Dictionary<string, Rgb>();

    public Rgb? Color(string name) => Nearest(name) is { } n && Colors.TryGetValue(n, out var c) ? c : null;

    public Rgb? Area(string name) => Nearest(name) is { } n && Areas.TryGetValue(n, out var c) ? c : null;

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
        // Each palette is a whole scheme, as a PowerPoint theme is: background, second background, text, muted
        // text, then six colors in the order parallel things take them, the first being the accent. The six are
        // in their true tones (a sunny yellow, not mustard): areas keep them, lines and words get them darkened
        // (on a dark ground, lightened) to 3:1 by `On`.
        // Eight colors each, as a PowerPoint theme shows them: the background, the text, then six in the order
        // parallel things take them, the first being the emphasis. The surface and the subtext are made from the
        // background and the text (SurfaceFor, SubtextFor), the same as when a deck writes its own. The six are in
        // their true tones (a sunny yellow, not mustard): areas keep them, lines and words get them darkened (on a
        // dark ground, lightened) to 3:1 by `On`.
        (string Bg, string Fg, (string Name, string Hex)[] Six)? p = name switch
        {
            "paper" => ("#F5F2EA", "#1F1D1A",
                [("red", "#C0502A"), ("blue", "#3E6E9E"), ("green", "#5F8A3E"), ("yellow", "#E8B33F"), ("purple", "#7D5A8C"), ("orange", "#E07B2E")]),
            "field" => ("#EEF1EC", "#16231C",
                [("green", "#2A7A5E"), ("blue", "#3B78A8"), ("orange", "#E08A35"), ("red", "#C9503F"), ("purple", "#7A5FA6"), ("yellow", "#EBC43F")]),
            "classic" => ("#FAFAF8", "#1C1C1C",
                [("blue", "#3D7DD8"), ("orange", "#F58C2B"), ("green", "#43A65A"), ("red", "#E04A3F"), ("purple", "#8E63C9"), ("yellow", "#F7C631")]),
            "calm" => ("#F4F3EF", "#2A2A28",
                [("blue", "#6E93B8"), ("orange", "#D9A06A"), ("green", "#7BA582"), ("red", "#C97570"), ("purple", "#9F8DBA"), ("teal", "#6AAAA5")]),
            "vivid" => ("#FFFFFF", "#111418",
                [("blue", "#2477FF"), ("orange", "#FF7A1A"), ("green", "#1DB954"), ("red", "#FF3B2F"), ("purple", "#8A4DFF"), ("yellow", "#FFD21F")]),
            "mono" => ("#F7F7F5", "#1C1C1C", [("blue", "#2F64A8")]),
            "ink" => ("#15181D", "#ECE9E2",
                [("orange", "#F0A43A"), ("blue", "#5B9BE6"), ("green", "#5CC08A"), ("red", "#EF6B5B"), ("purple", "#A68BEB"), ("yellow", "#F2D04A")]),
            _ => null,
        };
        if (p is not var (bgHex, fgHex, six)) return null;
        var colors = six.ToDictionary(c => c.Name, c => Rgb.Parse(c.Hex));
        // `mono` has one color and no order: parallel things take tints of the accent.
        IReadOnlyList<string> order = name == "mono" ? [] : six.Select(c => c.Name).ToList();
        var (bg, fg) = (Rgb.Parse(bgHex), Rgb.Parse(fgHex));
        var bg2 = SurfaceFor(bg, fg);
        return new Hues(name, colors, order) { Areas = colors, Bg = bg, Bg2 = bg2, Fg = fg, Muted = SubtextFor(bg, bg2, fg) };
    }

    /// <summary>The surface a background and text make: the background a shade toward the text.</summary>
    public static Rgb SurfaceFor(Rgb bg, Rgb fg) => bg.Mix(fg, bg.Luminance > 0.2 ? 0.07 : 0.08);

    /// <summary>The subtext: between the text and the background, as near the background as still reads on both grounds (4.5:1).</summary>
    public static Rgb SubtextFor(Rgb bg, Rgb bg2, Rgb fg)
    {
        var muted = fg.Mix(bg, 0.42);
        for (var i = 0; i < 12 && (Rgb.Contrast(muted, bg) < 4.6 || Rgb.Contrast(muted, bg2) < 4.6); i++) muted = muted.Mix(fg, 0.1);
        return muted;
    }

    /// <summary>What each color name stands for, to find the nearest color of a palette that lacks it, and to name a color made.</summary>
    public static readonly IReadOnlyDictionary<string, Rgb> Reference = new Dictionary<string, Rgb>
    {
        ["blue"] = Rgb.Parse("#3D7DD8"), ["red"] = Rgb.Parse("#E04A3F"), ["green"] = Rgb.Parse("#43A65A"), ["orange"] = Rgb.Parse("#F58C2B"),
        ["purple"] = Rgb.Parse("#8E63C9"), ["teal"] = Rgb.Parse("#23A5A5"), ["yellow"] = Rgb.Parse("#F7C631"), ["pink"] = Rgb.Parse("#E0629D"),
        ["brown"] = Rgb.Parse("#A06A42"), ["gray"] = Rgb.Parse("#8A8A8A"),
    };

    /// <summary>
    /// The color of this palette a name stands for: itself if the palette has it, else the nearest of its six
    /// (`teal` in `classic` is drawn blue, and reported); null for a palette with none (`mono`) or a word that is no color.
    /// </summary>
    public string? Nearest(string name) =>
        Areas.ContainsKey(name) ? name
        : SlotOf(name) is { } slot
            ? (slot < OrderNames.Count ? OrderNames[slot] : AccentName)
        : Reference.TryGetValue(name, out var want) && Areas.Count > 0
            ? Areas.MinBy(kv => Rgb.Distance(kv.Value, want)).Key
            : null;

    /// <summary>Whether the palette holds a color by this name (the base name of `blue-light` too).</summary>
    public bool Has(string name) => Areas.ContainsKey(name.EndsWith("-light", StringComparison.Ordinal) ? name[..^6] : name.EndsWith("-pale", StringComparison.Ordinal) ? name[..^5] : name);
}
