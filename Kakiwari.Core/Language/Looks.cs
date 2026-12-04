namespace Kakiwari.Language;

/// <summary>
/// A preset theme (`theme horizon` in the brief): the backgrounds its slides are drawn on, by role, and the
/// palette it comes with. A backdrop is a drawing in SVG over the whole slide (viewBox 0 0 1920 1080) whose
/// colors are roles (`surface`, `emphasis`, `color2`, `on-emphasis` …): another palette repaints it, as a
/// PowerPoint theme's background follows the theme's colors.
/// </summary>
/// <remarks>
/// A backdrop keeps out of the way of what the slide says: a shape that stands out lies in the slide's edges
/// (left or right of 96 px, above 40 px, below 1050 px); anything farther in is a wash, so faint against the
/// ground that the text and the subtext read on it as on the surface. Tests hold every look, with every
/// palette, to that.
/// </remarks>
public sealed record Look(string Name, string Palette, string Description, IReadOnlyDictionary<string, string> Backdrops)
{
    /// <summary>Where each kind of slide lays out its content (base, cover, divider, closing); a role not given has the default.</summary>
    public IReadOnlyDictionary<string, Frame> Frames { get; init; } = new Dictionary<string, Frame>();
    /// <summary>Where a slide's headline goes: over its content, or in a column at its left.</summary>
    public Headline Headline { get; init; } = Headline.Top;
}

/// <summary>
/// The rectangle a slide lays its content out in, as slide coordinates of its edges (1920 × 1080): what the
/// backdrop leaves free. The page number and the source stay in the band under it.
/// </summary>
public sealed record Frame(float Left, float Top, float Right, float Bottom)
{
    /// <summary>The margins every slide had before themes drew large: 128 px round, the bottom band kept.</summary>
    public static readonly Frame Default = new(128, 128, 1792, 920);
    public float Width => Right - Left;
}

/// <summary>
/// `top`: the headline over the content. `side`: the kicker, headline, lead and tags stacked in a column
/// <paramref name="Width"/> wide at the frame's left (gap included), the content to its right; drawn on the
/// <paramref name="Ground"/> role when the backdrop fills the column (a band of the emphasis), whose ink it takes.
/// </summary>
public sealed record Headline(string Place, float Width = 0, string? Ground = null)
{
    public static readonly Headline Top = new("top");
    public bool Side => Place == "side";
}

public static class Looks
{
    /// <summary>The roles a backdrop is drawn for: content slides, the cover, a section's divider, the closing slide.</summary>
    public static readonly IReadOnlyList<string> Roles = ["base", "cover", "divider", "closing", "wide"];

    /// <summary>The presets, in alphabetical order (as the editor lists and steps through them); `plain` is what a deck has without one.</summary>
    public static readonly IReadOnlyList<string> Names = ["arc", "band", "bold", "column", "frame", "horizon", "notebook", "panel", "plain", "ribbon", "stage", "studio"];

    public static Look? Get(string name) => name switch
    {
        "plain" => new("plain", "paper", "No backdrop: the slide's ground alone. For anything.", new Dictionary<string, string>()),
        "horizon" => new("horizon", "ocean", "A soft horizon along the bottom, a sun rising on the cover. Lectures, science, explaining.", Horizon) { Frames = new Dictionary<string, Frame> { ["closing"] = Frame.Default with { Right = 1120 } } },
        "studio" => new("studio", "slate", "A bar down the left edge and small squares at the right. Reports, proposals, business.", Studio) { Frames = new Dictionary<string, Frame> { ["closing"] = Frame.Default with { Right = 1300 } } },
        "ribbon" => new("ribbon", "dusk", "Slanted ribbons in the corners. Talks, events, stories.", Ribbon) { Frames = new Dictionary<string, Frame> { ["closing"] = Frame.Default with { Right = 1440 } } },
        "arc" => new("arc", "field", "A great circle in a corner, its quarter on the cover. Ideas, science, plans.", Arc)
        {
            // The circle may stand a little into the frame's corner: the content keeps the whole width.
            Frames = new Dictionary<string, Frame> { ["cover"] = Frame.Default with { Right = 1150 }, ["divider"] = Frame.Default with { Left = 600 }, ["closing"] = Frame.Default with { Right = 1320 } },
        },
        "band" => new("band", "classic", "A band of the emphasis down the left, the headline on it in white. Reports, lessons, anything with a clear point per slide.", Band)
        {
            Frames = new Dictionary<string, Frame> { ["base"] = Frame.Default with { Left = 96 }, ["cover"] = Frame.Default with { Left = 320 }, ["divider"] = Frame.Default with { Left = 712 }, ["closing"] = Frame.Default with { Left = 220 } },
            Headline = new Headline("side", 616, "emphasis"),
        },
        "bold" => new("bold", "ember", "A great slanted plane of color on the cover and the dividers, a dark ground. Keynotes, launches, pitches.", Bold)
        {
            Frames = new Dictionary<string, Frame> { ["cover"] = Frame.Default with { Right = 940 }, ["divider"] = Frame.Default with { Left = 740 }, ["closing"] = Frame.Default with { Left = 700 } },
        },
        "column" => new("column", "night", "A thin column of color at the left, the headline beside it, a dark ground. Talks in a dim room, tech, night skies.", Column)
        {
            Frames = new Dictionary<string, Frame> { ["closing"] = Frame.Default with { Left = 200, Right = 1580 } },
            Headline = new Headline("side", 560),
        },
        "frame" => new("frame", "paper", "A fine frame round the slide with squares at its corners. Formal talks, history, culture.", FrameLook),
        "notebook" => new("notebook", "sakura", "Ruled lines, a margin line and punched holes, like a notebook. Classes, study notes, children.", Notebook)
        {
            // Paper's margin at the left (the holes and the margin line), a narrower one at the right.
            Frames = new Dictionary<string, Frame> { ["base"] = Frame.Default with { Left = 176, Right = 1840 }, ["cover"] = Frame.Default with { Left = 176, Right = 1840 }, ["divider"] = Frame.Default with { Left = 176, Right = 1840 }, ["closing"] = Frame.Default with { Left = 176, Right = 1840 } },
        },
        "panel" => new("panel", "calm", "A pale panel down the left holding the headline, the content beside it. Explaining, comparing, reading slides.", Panel)
        {
            Frames = new Dictionary<string, Frame> { ["base"] = Frame.Default with { Left = 96 }, ["cover"] = Frame.Default with { Right = 1040 }, ["divider"] = Frame.Default with { Right = 1040 }, ["closing"] = Frame.Default with { Left = 780 } },
            Headline = new Headline("side", 676, "surface"),
        },
        "stage" => new("stage", "vivid", "A slanted bar of color across the top, a deep one on the cover. Events, products, announcements.", Stage)
        {
            Frames = new Dictionary<string, Frame> { ["base"] = Frame.Default with { Top = 176 }, ["cover"] = Frame.Default with { Top = 330 }, ["divider"] = Frame.Default with { Top = 330 }, ["closing"] = Frame.Default with { Top = 330 } },
        },
        _ => null,
    };

    private static string Svg(string body) => $"<svg viewBox=\"0 0 1920 1080\">\n{body}\n</svg>";

    private const string Wave = "<path d=\"M0 1004 C 480 964 960 1044 1440 996 C 1680 972 1840 984 1920 992 L1920 1080 L0 1080 Z\" fill=\"surface\"/>";

    private static readonly IReadOnlyDictionary<string, string> Horizon = new Dictionary<string, string>
    {
        ["base"] = Svg(Wave + "\n<rect x=\"0\" y=\"1066\" width=\"1920\" height=\"14\" fill=\"emphasis\"/>"),
        ["cover"] = Svg("<circle cx=\"1660\" cy=\"300\" r=\"440\" fill=\"surface\"/>\n" + Wave
            + "\n<rect x=\"0\" y=\"1060\" width=\"1920\" height=\"20\" fill=\"emphasis\"/>\n<rect x=\"0\" y=\"1052\" width=\"1920\" height=\"8\" fill=\"color2\"/>"),
        ["divider"] = Svg("<rect x=\"0\" y=\"0\" width=\"64\" height=\"1080\" fill=\"emphasis\"/>\n" + Wave),
        // The cover's sun, low over a horizon line, the closing words to its left; the band of the page number kept clear.
        ["closing"] = Svg("<circle cx=\"1520\" cy=\"580\" r=\"300\" fill=\"text\" opacity=\"0.08\"/>\n<circle cx=\"1520\" cy=\"580\" r=\"220\" fill=\"text\" opacity=\"0.22\"/>\n"
            + "<rect x=\"1180\" y=\"900\" width=\"740\" height=\"4\" fill=\"text\" opacity=\"0.4\"/>\n<path d=\"M0 1060 C 640 1054 1280 1078 1920 1058 L1920 1080 L0 1080 Z\" fill=\"surface\"/>"),
    };

    private static readonly IReadOnlyDictionary<string, string> Studio = new Dictionary<string, string>
    {
        ["base"] = Svg("<rect x=\"0\" y=\"0\" width=\"24\" height=\"1080\" fill=\"emphasis\"/>\n"
            + "<rect x=\"1848\" y=\"0\" width=\"24\" height=\"24\" fill=\"color2\"/>\n<rect x=\"1880\" y=\"0\" width=\"24\" height=\"24\" fill=\"color4\"/>"),
        ["cover"] = Svg("<rect x=\"1240\" y=\"0\" width=\"680\" height=\"1080\" fill=\"surface\"/>\n"
            + "<rect x=\"0\" y=\"0\" width=\"56\" height=\"1080\" fill=\"emphasis\"/>\n<rect x=\"0\" y=\"1056\" width=\"1920\" height=\"24\" fill=\"color2\"/>"),
        ["divider"] = Svg("<rect x=\"0\" y=\"0\" width=\"56\" height=\"1080\" fill=\"emphasis\"/>\n<rect x=\"56\" y=\"0\" width=\"16\" height=\"1080\" fill=\"color2\"/>"),
        ["closing"] = Svg("<rect x=\"0\" y=\"0\" width=\"56\" height=\"1080\" fill=\"text\" opacity=\"0.3\"/>\n<rect x=\"1360\" y=\"0\" width=\"560\" height=\"940\" fill=\"text\" opacity=\"0.1\"/>\n"
            + "<rect x=\"1848\" y=\"0\" width=\"24\" height=\"24\" fill=\"text\" opacity=\"0.6\"/>\n<rect x=\"1880\" y=\"0\" width=\"24\" height=\"24\" fill=\"text\" opacity=\"0.35\"/>"),
    };

    private const string Ribbons = "<polygon points=\"1832,0 1880,0 1920,40 1920,88\" fill=\"emphasis\"/>\n"
        + "<polygon points=\"1892,0 1920,0 1920,28\" fill=\"color2\"/>\n"
        + "<polygon points=\"0,1000 0,1080 88,1080\" fill=\"color2\"/>\n"
        + "<polygon points=\"0,1052 0,1080 28,1080\" fill=\"emphasis\"/>";

    private static readonly IReadOnlyDictionary<string, string> Ribbon = new Dictionary<string, string>
    {
        ["base"] = Svg(Ribbons),
        ["cover"] = Svg("<polygon points=\"1920,520 1920,1080 1180,1080\" fill=\"surface\"/>\n" + Ribbons
            + "\n<polygon points=\"1836,120 1920,36 1920,92 1836,176\" fill=\"color3\"/>"),
        ["divider"] = Svg("<polygon points=\"0,0 88,0 0,88\" fill=\"emphasis\"/>\n" + Ribbons),
        // Ribbons grown large across the top right corner, a small one at the bottom left.
        ["closing"] = Svg("<polygon points=\"1480,0 1920,0 1920,440\" fill=\"text\" opacity=\"0.14\"/>\n<polygon points=\"1640,0 1720,0 1920,200 1920,280\" fill=\"text\" opacity=\"0.35\"/>\n"
            + "<polygon points=\"1780,0 1820,0 1920,100 1920,140\" fill=\"text\" opacity=\"0.6\"/>\n<polygon points=\"0,880 0,1080 116,1080\" fill=\"text\" opacity=\"0.25\"/>"),
    };

    private static string Rect(float x, float y, float w, float h, string fill, string? opacity = null) =>
        $"<rect x=\"{x}\" y=\"{y}\" width=\"{w}\" height=\"{h}\" fill=\"{fill}\"{(opacity is null ? "" : $" opacity=\"{opacity}\"")}/>";

    private static readonly IReadOnlyDictionary<string, string> Arc = new Dictionary<string, string>
    {
        ["base"] = Svg("<circle cx=\"1920\" cy=\"0\" r=\"300\" fill=\"emphasis\"/>\n<circle cx=\"1920\" cy=\"0\" r=\"352\" fill=\"none\" stroke=\"color2\" stroke-width=\"14\"/>"),
        ["cover"] = Svg("<circle cx=\"1920\" cy=\"1080\" r=\"700\" fill=\"emphasis\"/>\n<circle cx=\"1920\" cy=\"1080\" r=\"760\" fill=\"none\" stroke=\"color2\" stroke-width=\"16\"/>\n<circle cx=\"1500\" cy=\"200\" r=\"56\" fill=\"color3\"/>"),
        ["divider"] = Svg("<circle cx=\"0\" cy=\"1080\" r=\"520\" fill=\"emphasis\"/>\n<circle cx=\"0\" cy=\"1080\" r=\"576\" fill=\"none\" stroke=\"color2\" stroke-width=\"14\"/>"),
        ["closing"] = Svg("<circle cx=\"1920\" cy=\"0\" r=\"500\" fill=\"text\" opacity=\"0.14\"/>\n<circle cx=\"1920\" cy=\"0\" r=\"560\" fill=\"none\" stroke=\"text\" stroke-width=\"12\" opacity=\"0.4\"/>\n"
            + "<circle cx=\"1290\" cy=\"170\" r=\"40\" fill=\"text\" opacity=\"0.5\"/>"),
    };

    private static readonly IReadOnlyDictionary<string, string> Band = new Dictionary<string, string>
    {
        ["base"] = Svg(Rect(0, 0, 640, 1080, "emphasis") + "\n" + Rect(640, 0, 10, 1080, "color2")),
        // The cover keeps the band, narrower, so the title and a drawing have the slide.
        ["cover"] = Svg(Rect(0, 0, 220, 1080, "emphasis") + "\n" + Rect(220, 0, 12, 1080, "color2")),
        ["divider"] = Svg(Rect(0, 0, 640, 1080, "emphasis") + "\n" + Rect(640, 0, 10, 1080, "color2")),
        ["closing"] = Svg(Rect(0, 0, 112, 1080, "text") + "\n" + Rect(112, 0, 12, 1080, "color2")),
        // A slide whose content needs the width (it overflowed beside the band): the band thin, the headline at the top.
        ["wide"] = Svg(Rect(0, 0, 48, 1080, "emphasis") + "\n" + Rect(48, 0, 8, 1080, "color2")),
    };

    private const string BoldLeft = "<polygon points=\"0,0 420,0 600,1080 0,1080\" fill=\"emphasis\"/>\n<polygon points=\"432,0 482,0 662,1080 612,1080\" fill=\"color2\"/>";
    private const string BoldPlane = "<polygon points=\"1240,0 1920,0 1920,1080 1040,1080\" fill=\"emphasis\"/>\n<polygon points=\"1170,0 1230,0 1030,1080 970,1080\" fill=\"color2\"/>";

    private static readonly IReadOnlyDictionary<string, string> Bold = new Dictionary<string, string>
    {
        ["base"] = Svg(Rect(0, 0, 1920, 14, "emphasis") + "\n<polygon points=\"1800,0 1920,0 1920,120\" fill=\"emphasis\"/>"),
        ["cover"] = Svg(BoldPlane),
        // The page number stands at the bottom right: where a page has one, the plane is at the left.
        ["divider"] = Svg(BoldLeft),
        ["closing"] = Svg("<polygon points=\"0,0 420,0 600,1080 0,1080\" fill=\"text\" opacity=\"0.16\"/>\n<polygon points=\"432,0 482,0 662,1080 612,1080\" fill=\"text\" opacity=\"0.5\"/>"),
    };

    private static readonly IReadOnlyDictionary<string, string> Column = new Dictionary<string, string>
    {
        ["base"] = Svg(Rect(0, 0, 48, 1080, "emphasis") + "\n" + Rect(48, 0, 6, 1080, "color2")),
        ["cover"] = Svg(Rect(0, 0, 96, 1080, "emphasis") + "\n" + Rect(96, 0, 8, 1080, "color2")),
        ["divider"] = Svg(Rect(0, 0, 96, 1080, "emphasis") + "\n" + Rect(96, 0, 8, 1080, "color2")),
        ["closing"] = Svg(Rect(0, 0, 96, 1080, "text", "0.9") + "\n" + Rect(96, 0, 8, 1080, "text", "0.4") + "\n"
            + "<circle cx=\"1920\" cy=\"0\" r=\"300\" fill=\"none\" stroke=\"text\" stroke-width=\"10\" opacity=\"0.35\"/>"),
        ["wide"] = Svg(Rect(0, 0, 48, 1080, "emphasis") + "\n" + Rect(48, 0, 6, 1080, "color2")),
    };

    private static readonly string FrameLines = string.Join("\n",
        Rect(40, 40, 1840, 6, "color2"), Rect(40, 1034, 1840, 6, "color2"), Rect(40, 40, 6, 1000, "color2"), Rect(1874, 40, 6, 1000, "color2"),
        Rect(26, 26, 34, 34, "emphasis"), Rect(1860, 26, 34, 34, "emphasis"), Rect(26, 1020, 34, 34, "emphasis"), Rect(1860, 1020, 34, 34, "emphasis"));

    private static readonly IReadOnlyDictionary<string, string> FrameLook = new Dictionary<string, string>
    {
        ["base"] = Svg(FrameLines),
        ["cover"] = Svg(FrameLines + "\n" + Rect(64, 64, 1792, 3, "color2")),
        ["divider"] = Svg(FrameLines),
        ["closing"] = Svg(FrameLines.Replace("fill=\"color2\"", "fill=\"text\" opacity=\"0.35\"").Replace("fill=\"emphasis\"", "fill=\"text\" opacity=\"0.6\"")
            + "\n<polygon points=\"960,58 994,86 960,114 926,86\" fill=\"text\" opacity=\"0.6\"/>\n" + Rect(760, 85, 160, 2, "text", "0.35") + "\n" + Rect(1000, 85, 160, 2, "text", "0.35")),
    };

    private static readonly string Rules = string.Join("\n", Enumerable.Range(0, 14).Select(i => Rect(0, 160 + 64 * i, 1920, 2, "line", "0.5")))
        + "\n" + Rect(132, 0, 3, 1080, "color4") + "\n"
        + string.Join("\n", new[] { 200, 540, 880 }.Select(y => $"<circle cx=\"56\" cy=\"{y}\" r=\"16\" fill=\"surface\"/>"));

    private static readonly IReadOnlyDictionary<string, string> Notebook = new Dictionary<string, string>
    {
        ["base"] = Svg(Rules),
        ["cover"] = Svg(Rules),
        ["divider"] = Svg(Rules),
        ["closing"] = Svg(string.Join("\n", Enumerable.Range(0, 14).Select(i => Rect(0, 160 + 64 * i, 1920, 2, "text", "0.07")))
            + "\n" + Rect(132, 0, 3, 1080, "text", "0.45") + "\n" + string.Join("\n", new[] { 200, 540, 880 }.Select(y => $"<circle cx=\"56\" cy=\"{y}\" r=\"16\" fill=\"text\" opacity=\"0.3\"/>"))),
    };

    private static readonly IReadOnlyDictionary<string, string> Panel = new Dictionary<string, string>
    {
        ["base"] = Svg(Rect(0, 0, 700, 1080, "surface")),
        ["cover"] = Svg(Rect(1100, 0, 820, 1080, "surface") + "\n" + Rect(1100, 0, 12, 1080, "emphasis")),
        ["divider"] = Svg(Rect(1100, 0, 820, 1080, "surface") + "\n" + Rect(1100, 0, 12, 940, "emphasis")),
        // On the emphasis, the panel in a lighter tint of it, its edge a line of the words' color.
        ["closing"] = Svg(Rect(0, 0, 700, 1080, "text", "0.14") + "\n" + Rect(700, 0, 10, 1080, "text", "0.6")),
        // A slide whose content needs the width: the panel a thin strip, the headline at the top.
        ["wide"] = Svg(Rect(0, 0, 56, 1080, "surface")),
    };

    private static readonly IReadOnlyDictionary<string, string> Stage = new Dictionary<string, string>
    {
        ["base"] = Svg("<polygon points=\"0,0 1920,0 1920,72 0,104\" fill=\"emphasis\"/>\n<polygon points=\"0,104 1920,72 1920,84 0,116\" fill=\"color2\"/>"),
        ["cover"] = Svg("<polygon points=\"0,0 1920,0 1920,160 0,260\" fill=\"emphasis\"/>\n<polygon points=\"0,260 1920,160 1920,182 0,282\" fill=\"color2\"/>"),
        ["divider"] = Svg("<polygon points=\"0,0 1920,0 1920,160 0,260\" fill=\"emphasis\"/>\n<polygon points=\"0,260 1920,160 1920,182 0,282\" fill=\"color2\"/>"),
        // The cover's deep band, in tints of the words' color.
        ["closing"] = Svg("<polygon points=\"0,0 1920,0 1920,160 0,260\" fill=\"text\" opacity=\"0.16\"/>\n<polygon points=\"0,260 1920,160 1920,182 0,282\" fill=\"text\" opacity=\"0.45\"/>"),
    };

    /// <summary>A preset backdrop as a fence would give it, for the layouter to draw.</summary>
    public static CodeListing Listing(string svg)
    {
        var lines = svg.Split('\n');
        return new CodeListing("svg", lines, lines.Select(_ => new Syntax.TextSpan(0, 0)).ToList(), new Syntax.TextSpan(0, 0));
    }
}
