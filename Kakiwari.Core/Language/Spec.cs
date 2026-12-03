namespace Kakiwari.Language;

/// <summary>A field: <c>keyword value</c> on one line, more lines indented under it.</summary>
public sealed record FieldSpec(string Name, string Doc, bool Required = false);

/// <summary>
/// A kind of slide: its layout, the fields it takes, and the items it holds. The kinds are the layout
/// idioms a presentation designer reaches for (a statement, big numbers, a row of cards, steps, a
/// comparison, a table, a quote...), so choosing the kind IS choosing how the point is made.
/// </summary>
public sealed record KindSpec(
    string Name,
    string Doc,
    IReadOnlyList<FieldSpec> Fields,
    string? Item = null,
    string? ItemDoc = null,
    int MinItems = 0,
    int MaxItems = 0,
    bool Bullets = false,
    bool Table = false,
    bool Code = false,
    bool HasPoint = true,
    string Example = "",
    bool Edges = false);

/// <summary>
/// The language in one place. The binder, completion, hover and the guide for an AI all read it, so
/// they cannot disagree about what a keyword means.
/// </summary>
public static class Spec
{
    public static readonly FieldSpec Point = new("point",
        "The one thing this slide says, as a sentence: it is the slide's headline. Read in order, the points tell the whole story (`kakiwari story`).",
        Required: true);

    private static readonly FieldSpec Src = new("src", "The image file (PNG, JPEG, WebP), relative to the deck. Reported if it would be enlarged enough to blur (KW306).", Required: true);
    private static readonly FieldSpec Caption = new("caption", "A small line under the picture: what it is, or where it is from.");
    private static readonly FieldSpec Fit = new("fit", "`contain` shows all of the picture (the default); `cover` fills the space and crops what overflows.");
    private static readonly FieldSpec Focus = new("focus", "What to keep when the picture is cropped: `center` (the default), `top`, `bottom`, `left` or `right`.");

    public static readonly IReadOnlyList<string> Fits = ["contain", "cover"];
    public static readonly IReadOnlyList<string> Focuses = ["center", "top", "bottom", "left", "right"];

    /// <summary>The item text may hold a picture: a line written <c>![alt](path)</c>.</summary>
    public const string ItemImageDoc = " A line `![alt](path)` puts a picture there.";

    public static readonly IReadOnlyList<FieldSpec> CommonFields =
    [
        new("note", "Speaker notes: what to say. Not shown on the slide."),
        new("source", "Where a figure or a quote comes from: one small line at the bottom left."),
        new("tone", "The slide's background: `base`, `alt` (the second tone) or `accent` (a statement in the accent color)."),
    ];

    public static readonly IReadOnlyList<FieldSpec> DeckFields =
    [
        new("audience", "Who will see it, and how many. Decides the words, not the look."),
        new("goal", "What the audience should do or decide after it. Every point should serve it."),
        new("time", "How long the talk is, as `10m`. About one slide a minute; KW402 warns past two."),
        new("look", "The theme: `paper` (warm light), `ink` (dark) or `field` (cool light)."),
        new("accent", "The accent color as `#RRGGBB`, over the look's own. Checked for contrast (KW205)."),
        new("lang", "The language of the text, as `ja` or `en`. Decides how lines break."),
        new("template", "A theme file (`.kwt`), relative to the deck: colors, faces and the frame every page shares. Applied over `look`."),
    ];

    public static readonly IReadOnlyList<FieldSpec> ThemeFields =
    [
        new("base", "The look to start from: `paper`, `ink` or `field`. Its colors, before `colors` changes any."),
        new("colors", "Colors, one per line under it: `bg`, `bg2`, `fg`, `muted`, `accent`, `on-accent`, `line`, each `#RRGGBB`. Checked for contrast (KW205)."),
        new("fonts", "Typefaces, one per line under it: `head` (headlines, drawn bold), `body`, `mono`, each an installed family name."),
        new("logo", "An image shown on every page: small at the bottom left, larger on the cover. Relative to the theme's file."),
        new("logo-inverse", "The logo for slides on the accent color (a light version). Without it those slides show no logo."),
        new("footer", "A line on every page, at the bottom right before the page number."),
        new("section-label", "`on` shows the section's number and title above each headline."),
    ];

    public static readonly IReadOnlyList<string> FontRoles = ["head", "body", "mono"];

    public static readonly IReadOnlyList<FieldSpec> SectionFields =
    [
        new("story", "This part of the story in one sentence. Shown on a `divider` slide."),
    ];

    public static readonly IReadOnlyList<KindSpec> Kinds =
    [
        new("cover", "The title slide.",
            [new("title", "The deck's title.", Required: true), new("sub", "A line under the title."),
             new("by", "Who presents it."), new("date", "When.")],
            HasPoint: false,
            Example: "slide cover\n  title Kakiwari\n  sub Slides an AI can typeset\n  by Platform team\n  date 2026-12-03"),

        new("divider", "Opens a section: its number, its title and its story sentence. Takes no content of its own.",
            [], HasPoint: false,
            Example: "section The problem\n  story Slides break, and their author cannot tell\n\nslide divider"),

        new("statement", "One sentence, large. For the claim the audience must remember.",
            [Point, new("sub", "A smaller line under it.")],
            Example: "slide statement\n  point Overflow comes from **guessing**, not measuring\n  sub Text width, line count: all estimated"),

        new("number", "Big figures with a label each, side by side.",
            [Point], Item: "stat", ItemDoc: "`stat <figure>`, the label indented under it.", MinItems: 1, MaxItems: 4,
            Example: "slide number\n  point Measured, not estimated\n  stat 0 px\n    of overflow ships\n  stat 1 slide\n    laid out per keystroke"),

        new("cards", "Two to four parallel ideas, as cards in a row. The way to turn a list into something to look at.",
            [Point], Item: "card", ItemDoc: "`card <heading>`, its text indented under it (lines, or `- ` bullets)." + ItemImageDoc, MinItems: 2, MaxItems: 4,
            Example: "slide cards\n  point Three things set it apart\n  card Measures\n    Real fonts, real widths\n  card Explains\n    Every finding says what to do\n  card Remembers\n    One slide relaid per edit"),

        new("steps", "A sequence: numbered steps joined by a line.",
            [Point], Item: "step", ItemDoc: "`step <heading>`, its text indented under it." + ItemImageDoc, MinItems: 2, MaxItems: 5,
            Example: "slide steps\n  point How a deck gets written\n  step Brief\n    Audience, goal, time\n  step Story\n    One point per slide\n  step Check\n    Fix what it measures"),

        new("compare", "Two sides: before and after, theirs and ours. The second side is the one to favor.",
            [Point], Item: "side", ItemDoc: "`side <label>`, its text indented under it (lines, or `- ` bullets)." + ItemImageDoc, MinItems: 2, MaxItems: 2,
            Example: "slide compare\n  point Measuring beats guessing\n  side Today\n    - Width guessed per character\n  side Kakiwari\n    - Width from the font itself"),

        new("timeline", "Dated events along a line: a history, a plan, a roadmap.",
            [Point], Item: "event", ItemDoc: "`event <when>`; under it, the first line is what happened (bold), more lines say more.", MinItems: 2, MaxItems: 6,
            Example: "slide timeline\n  point A year from idea to release\n  event 2026-04\n    The idea\n  event 2026-09\n    First prototype\n  event 2027-03\n    Release"),

        new("tree", "A hierarchy drawn top-down: an organization, a breakdown, a decision. Nodes nest by indentation.",
            [Point], Item: "node", ItemDoc: "`node <label>`; indented under it, more `node` lines are its children, other lines its text.", MinItems: 1, MaxItems: 3,
            Example: "slide tree\n  point Decisions flow down three levels\n  node Board\n    node Engineering\n      node Team A\n      node Team B\n    node Sales"),

        new("chart", "Numbers as a chart: columns, bars or a line. One series speaks through `highlight`; several get a legend.",
            [Point,
             new("type", "`column` (vertical bars, the default), `bar` (horizontal, for long labels or a ranking) or `line` (a trend over time)."),
             new("unit", "The unit of the values, shown over the axis: `億円`, `%`, `users`."),
             new("highlight", "The category to show in the accent color, the others muted: the one the point is about.")],
            Item: "series", ItemDoc: "`series <name>`, a line per point under it: `<label> <value>`.", MinItems: 1, MaxItems: 6,
            Example: "slide chart\n  point Sales doubled in three years\n  unit $M\n  highlight 2026\n  series Sales\n    2024 6.1\n    2025 8.4\n    2026 12.4"),

        new("split", "Two or three panels side by side, each any kind: a diagram on one side and text on the other, a chart beside a table.",
            [Point, new("widths", "How the width is shared, one number per panel, as `60 40`. Equal if left out.")],
            Item: "panel", ItemDoc: "`panel <kind>`, then that kind's lines indented under it, as on a slide of that kind. A `point` in a panel is its heading.", MinItems: 2, MaxItems: 3,
            Example: "slide split\n  point A good slide is all three at once\n  widths 55 45\n  panel venn\n    center Kakiwari\n    - Clear\n    - Measured\n    - Editable\n  panel text\n    body Miss one and the slide fails.\n    - Unclear: not read\n    - Broken: not trusted"),

        new("text", "Paragraphs and bullets: the words beside a diagram in a split, or a slide of plain text.",
            [Point, new("body", "Paragraphs, a line each (more lines indented under it).")],
            Bullets: true, MaxItems: 8,
            Example: "slide text\n  point Why it matters\n  body One sentence of context.\n  - First reason\n  - Second reason"),

        new("flow", "Boxes joined by arrows: a system, a pipeline, a process with branches. Write the nodes and the edges; Kakiwari places them in layers along the arrows.",
            [Point, new("direction", "Which way the arrows run: `right` (the default) or `down`.")],
            Item: "node", ItemDoc: "`node <name> <label>`: the name is for `edge` lines, the label is shown; a line or two under it.", MinItems: 2, MaxItems: 12,
            Edges: true,
            Example: "slide flow\n  point A request passes three services\n  node web Browser\n  node api API server\n    checks the token\n  node db Database\n  edge web -> api\n  edge api -> db writes"),

        new("chevron", "A process as arrows pointing on: few steps with short labels, the text under each.",
            [Point], Item: "step", ItemDoc: "`step <label>` (or `- <label>`), a line or two under it.", MinItems: 2, MaxItems: 6,
            Example: "slide chevron\n  point Three moves, in order\n  - Write\n    the point first\n  - Measure\n  - Fix"),

        new("venn", "Two or three sets that overlap: what they share is the point, written at the center.",
            [Point, new("center", "What the sets share, written where they overlap.")],
            Item: "set", ItemDoc: "`set <label>` (or `- <label>`), a line or two under it.", MinItems: 2, MaxItems: 3,
            Example: "slide venn\n  point A good slide is all three at once\n  center Kakiwari\n  - Clear\n  - Measured\n  - Editable"),

        new("radial", "One idea at the center and what surrounds it: parts, stakeholders, consequences.",
            [Point, new("center", "The hub. Without it, the first item is the hub.")],
            Item: "spoke", ItemDoc: "`spoke <label>` (or `- <label>`), a line under it.", MinItems: 2, MaxItems: 8,
            Example: "slide radial\n  point Everything turns on the measured layout\n  center Measured layout\n  - Preview\n  - PDF\n  - PPTX\n  - Viewer"),

        new("cycle", "Stages that repeat: each leads to the next, the last back to the first.",
            [Point], Item: "stage", ItemDoc: "`stage <label>`, a line or two under it.", MinItems: 3, MaxItems: 6,
            Example: "slide cycle\n  point Every edit goes round the same loop\n  stage Write\n  stage Measure\n  stage Fix"),

        new("matrix", "Four quadrants on two axes: where things stand on two questions at once.",
            [Point, new("x-axis", "What the horizontal axis measures, low to high (shown under the grid)."),
             new("y-axis", "What the vertical axis measures, low to high (shown above the grid).")],
            Item: "quadrant", ItemDoc: "`quadrant <label>`, in reading order: top left, top right, bottom left, bottom right.", MinItems: 4, MaxItems: 4,
            Example: "slide matrix\n  point Do first what matters and is urgent\n  x-axis Urgency\n  y-axis Importance\n  quadrant Plan\n  quadrant Do now\n  quadrant Drop\n  quadrant Delegate"),

        new("pyramid", "Levels that build on each other, the narrowest on top.",
            [Point], Item: "level", ItemDoc: "`level <label>`, top first; its text indented under it goes beside the pyramid.", MinItems: 2, MaxItems: 5,
            Example: "slide pyramid\n  point Each layer rests on the one below\n  level Insight\n  level Knowledge\n  level Data"),

        new("funnel", "Stages that narrow: many in, few out, the widest on top.",
            [Point], Item: "level", ItemDoc: "`level <label>`, top first; its text indented under it goes beside the funnel.", MinItems: 2, MaxItems: 5,
            Example: "slide funnel\n  point Most visitors leave before trying it\n  level Visit\n    10,000\n  level Try\n    800\n  level Buy\n    90"),

        new("list", "A short list. Prefer `cards`, `table` or `steps`: a list is the last resort.",
            [Point], Bullets: true, MinItems: 2, MaxItems: 6,
            Example: "slide list\n  point What the prototype does\n  - Parses losslessly\n  - Measures every line\n  - Previews as you type"),

        new("table", "Rows and columns. The first row is the header.",
            [Point], Table: true,
            Example: "slide table\n  point Only one of them measures\n  | Tool | Measures | Editable PPTX |\n  | Marp | no | no |\n  | Kakiwari | yes | planned |"),

        new("quote", "A quotation, large, with who said it. `point` is the quotation.",
            [Point, new("by", "Who said it.")],
            Example: "slide quote\n  point Typography exists to honor content\n  by Robert Bringhurst"),

        new("code", "A code listing. Lines do not wrap: a line too wide is reported (KW302).",
            [Point], Code: true,
            Example: "slide code\n  point A slide is a few lines\n  ```kakiwari\n  slide statement\n    point Measure, don't guess\n  ```"),

        new("image", "A picture as large as the slide allows, under the headline, with a caption.",
            [Point, Src, Caption, Fit, Focus],
            Example: "slide image\n  point The preview follows the cursor\n  src images/preview.png\n  caption VS Code, live preview"),

        new("figure", "A picture beside text: the picture makes the point, the text says what to see in it.",
            [Point, Src, Caption, Fit, Focus,
             new("side", "Where the picture goes: `left` (the default) or `right`."),
             new("body", "Text beside the picture, a line per paragraph (more lines indented under it).")],
            Bullets: true, MaxItems: 5,
            Example: "slide figure\n  point The preview shows what was measured\n  src images/preview.png\n  - A red frame marks an overflow\n  - Click a slide to reach its text"),

        new("photo", "A photograph over the whole slide, the point written on it. The scrim under the text is made as dark as the photo needs for the text to read (4.5:1).",
            [Point, Src, Focus, new("sub", "A smaller line under the point."), Caption],
            Example: "slide photo\n  point Every slide, measured\n  src images/hall.jpg\n  focus top"),

        new("closing", "The last slide: the ask, on the accent color.",
            [Point, new("sub", "A smaller line under it.")],
            Example: "slide closing\n  point Let's keep building it\n  sub Next: editable PPTX"),
    ];

    public static KindSpec? Kind(string name) => Kinds.FirstOrDefault(k => k.Name == name);

    /// <summary>
    /// The kinds that take the outline form (<c>- item</c>, text indented under it): every diagram whose items
    /// are a label and some text. Between these the kind can be changed by one word, the content kept;
    /// the VS Code preview offers them side by side. Charts (data) and flows (named edges) do not.
    /// </summary>
    public static readonly IReadOnlyList<string> OutlineKinds =
        ["cards", "steps", "chevron", "cycle", "radial", "venn", "pyramid", "funnel", "tree", "matrix", "timeline", "compare", "number"];

    public static bool TakesOutline(KindSpec kind) => OutlineKinds.Contains(kind.Name);

    /// <summary>The kinds a panel of a split slide can be: all but those that need the whole slide.</summary>
    public static IReadOnlyList<string> PanelKinds =>
        Kinds.Select(k => k.Name).Where(n => n is not ("cover" or "divider" or "photo" or "closing" or "split")).ToList();

    /// <summary>The item words of the diagram kinds; any of them is an item on any diagram.</summary>
    public static IReadOnlyList<string> OutlineItemWords => Kinds.Where(TakesOutline).Select(k => k.Item!).Distinct().ToList();

    public static IEnumerable<FieldSpec> FieldsOf(KindSpec kind) => kind.Fields.Concat(CommonFields);

    public static readonly IReadOnlyList<string> Looks = ["paper", "ink", "field"];

    public static readonly IReadOnlyList<string> Tones = ["base", "alt", "accent"];

    public static readonly IReadOnlyDictionary<string, string> TopLevel = new Dictionary<string, string>
    {
        ["deck"] = "The deck: its title, then the brief indented under it (audience, goal, time, look).",
        ["section"] = "A part of the story: its title, then `story` with one sentence. Slides below it belong to it.",
        ["theme"] = "The look of every page: `base`, `colors`, `fonts`, `logo`, `footer`, `section-label` indented under it. In the deck, or in a `.kwt` file the deck names with `template`.",
        ["slide"] = "A slide: `slide <kind>`, then its fields and items indented under it. Kinds: "
                    + string.Join(", ", Kinds.Select(k => k.Name)) + ".",
    };

    /// <summary>The nearest name, for "did you mean".</summary>
    public static string? Suggest(string word, IEnumerable<string> candidates)
    {
        string? best = null;
        var bestDistance = int.MaxValue;
        foreach (var c in candidates)
        {
            var d = Distance(word, c);
            if (d < bestDistance) { bestDistance = d; best = c; }
        }
        return bestDistance <= Math.Max(1, word.Length / 3) ? best : null;
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
        {
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            // Two letters swapped (piont → point) is one slip, not two.
            if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
        }
        return d[a.Length, b.Length];
    }
}
