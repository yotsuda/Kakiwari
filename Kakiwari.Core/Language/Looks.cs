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
/// <param name="Ja">The description in Japanese, for the editor.</param>
public sealed record Look(string Name, string Palette, string Description, string Ja, IReadOnlyDictionary<string, string> Backdrops)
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
    public static readonly IReadOnlyList<string> Roles = ["base", "cover", "divider", "closing"];

    /// <summary>The presets, in alphabetical order (as the editor lists and steps through them); `plain` is what a deck has without one.</summary>
    public static readonly IReadOnlyList<string> Names = ["horizon", "plain", "ribbon", "studio"];

    public static Look? Get(string name) => name switch
    {
        "plain" => new("plain", "paper", "No backdrop: the slide's ground alone. For anything.", "背景の飾りなし。どんな内容にも", new Dictionary<string, string>()),
        "horizon" => new("horizon", "ocean", "A soft horizon along the bottom, a sun rising on the cover. Lectures, science, explaining.", "下に柔らかな地平線、表紙に昇る太陽。講義・理科・解説に", Horizon),
        "studio" => new("studio", "slate", "A bar down the left edge and small squares at the right. Reports, proposals, business.", "左端の帯と右上の小さな四角。報告・提案・ビジネスに", Studio),
        "ribbon" => new("ribbon", "dusk", "Slanted ribbons in the corners. Talks, events, stories.", "四隅に斜めのリボン。講演・イベント・物語に", Ribbon),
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
        // On the emphasis the page number would sit on the wave: there it keeps to the bottom edge.
        ["closing"] = Svg("<path d=\"M0 1060 C 640 1054 1280 1078 1920 1058 L1920 1080 L0 1080 Z\" fill=\"surface\"/>"),
    };

    private static readonly IReadOnlyDictionary<string, string> Studio = new Dictionary<string, string>
    {
        ["base"] = Svg("<rect x=\"0\" y=\"0\" width=\"24\" height=\"1080\" fill=\"emphasis\"/>\n"
            + "<rect x=\"1848\" y=\"0\" width=\"24\" height=\"24\" fill=\"color2\"/>\n<rect x=\"1880\" y=\"0\" width=\"24\" height=\"24\" fill=\"color4\"/>"),
        ["cover"] = Svg("<rect x=\"1240\" y=\"0\" width=\"680\" height=\"1080\" fill=\"surface\"/>\n"
            + "<rect x=\"0\" y=\"0\" width=\"56\" height=\"1080\" fill=\"emphasis\"/>\n<rect x=\"0\" y=\"1056\" width=\"1920\" height=\"24\" fill=\"color2\"/>"),
        ["divider"] = Svg("<rect x=\"0\" y=\"0\" width=\"56\" height=\"1080\" fill=\"emphasis\"/>\n<rect x=\"56\" y=\"0\" width=\"16\" height=\"1080\" fill=\"color2\"/>"),
        ["closing"] = Svg("<rect x=\"0\" y=\"0\" width=\"56\" height=\"1080\" fill=\"text\" opacity=\"0.3\"/>"),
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
        ["closing"] = Svg("<polygon points=\"1832,0 1880,0 1920,40 1920,88\" fill=\"text\" opacity=\"0.35\"/>\n"
            + "<polygon points=\"0,1000 0,1080 88,1080\" fill=\"text\" opacity=\"0.35\"/>"),
    };

    /// <summary>A preset backdrop as a fence would give it, for the layouter to draw.</summary>
    public static CodeListing Listing(string svg)
    {
        var lines = svg.Split('\n');
        return new CodeListing("svg", lines, lines.Select(_ => new Syntax.TextSpan(0, 0)).ToList(), new Syntax.TextSpan(0, 0));
    }
}
