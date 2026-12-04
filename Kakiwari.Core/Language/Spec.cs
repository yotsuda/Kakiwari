using Kakiwari.Syntax;

namespace Kakiwari.Language;

/// <summary>A field: <c>keyword value</c> on one line, more lines indented under it.</summary>
public sealed record FieldSpec(string Name, string Doc, bool Required = false);

/// <summary>Where a mark may stand: at the end of which line.</summary>
[Flags]
public enum MarkPlace
{
    Slide = 1,
    Item = 2,
    Row = 4,
    Tag = 8,
    Field = 16,
    Panel = 32,
    Anywhere = Slide | Item | Row | Tag | Field | Panel,
}

/// <summary>
/// A mark: <c>@name</c>, or <c>@name(arg)</c>, at the end of a line. Marks say what a line means (the one
/// that matters, a side note, unfinished); the kind decides how that is drawn.
/// </summary>
public sealed record MarkSpec(string Name, string Doc, MarkPlace Places, bool TakesArg = false, string Example = "");

/// <summary>The parts of a slide's content a kind draws. What a kind does not draw is kept, and reported as not shown.</summary>
[Flags]
public enum Shows
{
    None = 0,
    /// <summary><c>sub</c>: a smaller line under the point.</summary>
    Sub = 1,
    /// <summary><c>body</c>: paragraphs.</summary>
    Body = 2,
    /// <summary>The <c>- item</c> bullets.</summary>
    Items = 4,
    /// <summary>Table rows, <c>| a | b |</c>.</summary>
    Rows = 8,
    /// <summary>A ``` block.</summary>
    Code = 16,
    /// <summary><c>edge a -> b</c> lines.</summary>
    Edges = 32,
}

/// <summary>
/// A kind of slide: one way of drawing a slide's content. Every kind reads the same content (a point,
/// a sub line, a body, the <c>- item</c> outline, rows, code), so changing the kind is changing one word;
/// a kind draws the parts it can (<see cref="Shows"/>) and its own fields. The kinds are named
/// <c>category/name</c>, the category being what the slide says (a process, a relation, a hierarchy,
/// data...): within a category every kind says the same thing another way.
/// </summary>
public sealed record KindSpec(
    string Category,
    string Name,
    string Doc,
    Shows Shows,
    IReadOnlyList<FieldSpec>? Own = null,
    int MinItems = 0,
    int MaxItems = 0,
    string? ItemDoc = null,
    bool Panel = true,
    bool NeedsPoint = true,
    string Example = "")
{
    /// <summary>The name written after <c>slide</c>: <c>category/name</c>.</summary>
    public string Id => Category + "/" + Name;

    /// <summary>The fields of this kind only (not the shared ones).</summary>
    public IReadOnlyList<FieldSpec> Fields => Own ?? [];

    /// <remarks>A kind with its headline at the top draws `sub` too, as the line under it.</remarks>
    public bool Draws(Shows part) => (Shows & part) == part || (part == Shows.Sub && HeadlineAtTop);

    /// <summary>Whether the point is set as a headline at the top (with its kicker over it and its tags under it).</summary>
    public bool HeadlineAtTop => Category != "deck" && Name is not ("statement" or "quote" or "photo");
}

/// <summary>
/// The language in one place. The binder, completion, hover and the guide for an AI all read it, so
/// they cannot disagree about what a keyword means.
/// </summary>
public static class Spec
{
    public static readonly FieldSpec Point = new("point",
        "The one thing this slide says, as a sentence: it is the slide's headline. Read in order, the points tell the whole story (`kakiwari story`).",
        Required: true);

    /// <summary>The content every kind reads; each kind draws what it can of it.</summary>
    public static readonly IReadOnlyList<FieldSpec> ContentFields =
    [
        Point,
        new("sub", "A smaller line under the point: on a statement, a closing, a cover or a photo its second line; on any other slide one line of lead under the headline (what to look at, the step in the story)."),
        new("body", "Paragraphs, a line each (more lines indented under it): beside a picture, over a list."),
        new("kicker", "A small line over the headline (or over a statement), its parts split by ` | `: the slide's place in a series, dates, a size, `Think about it` over a question. One line (KW302 if wider)."),
        new("tags", "Labels under the headline, split by ` | `, each in a rounded box: `公式 | Web API | 現役 @key`. A label marked `@key` is filled with the accent."),
    ];

    public static readonly IReadOnlyList<FieldSpec> CommonFields =
    [
        new("note", "Speaker notes: what to say. Not shown on the slide."),
        new("source", "Where a figure or a quote comes from: one small line at the bottom left."),
        new("tone", "The slide's ground: `base` (the background), `surface` (the second ground), `emphasis` (a statement on the emphasis color) or `inverse` (the page the other way round: the text's color for the ground, the background's for the words, `inv-emphasis` for the emphasis; a dark page in a light deck for light, a night sky, a drawing that glows; a light page in a dark deck)."),
    ];

    private static readonly FieldSpec Src = new("src", "The image file (PNG, JPEG, WebP), relative to the deck. Reported if it would be enlarged enough to blur (KW306).");
    private static readonly FieldSpec Caption = new("caption", "A small line under the picture: what it is, or where it is from.");
    private static readonly FieldSpec Fit = new("fit", "`contain` shows all of the picture (the default); `cover` fills the space and crops what overflows.");
    private static readonly FieldSpec Focus = new("focus", "What to keep when the picture is cropped: `center` (the default), `top`, `bottom`, `left` or `right`.");
    private static readonly FieldSpec Center = new("center", "What the items share, or turn around: written at the middle.");
    private static readonly FieldSpec Unit = new("unit", "The unit of the values, shown over the axis: `億円`, `%`, `users`.");
    private static readonly FieldSpec By = new("by", "Who said it, or who presents it.");

    public static readonly IReadOnlyList<string> Fits = ["contain", "cover"];
    public static readonly IReadOnlyList<string> Focuses = ["center", "top", "bottom", "left", "right"];

    /// <summary>What every outline kind says about its items.</summary>
    private const string Outline = "`- <label>`, its text indented under it." + ItemImageDoc;

    /// <summary>The item text may hold a picture: a line written <c>![alt](path)</c>.</summary>
    public const string ItemImageDoc = " A line `![alt](path)` puts a picture there.";

    /// <summary>How data is written, for every chart.</summary>
    private const string Data = "`- <label> <value>`, one per point; for several series, `- <series>` with its points as bullets under it.";

    public static readonly IReadOnlyList<FieldSpec> DeckFields =
    [
        new("audience", "Who will see it, and how many. Decides the words, not the look."),
        new("goal", "What the audience should do or decide after it. Every point should serve it."),
        new("time", "How long the talk is, as `10m`. About one slide a minute; KW402 warns past two."),
        new("lang", "The language of the text, as `ja` or `en`, for the exported HTML (screen readers, search). Left out, it is `ja` if the deck has Japanese in it, else `en`. Line breaking reads Japanese and Latin text alike either way."),
        new("theme", "A preset theme: the backgrounds the slides are drawn on and the palette that comes with it, `plain` (none, the default), `arc`, `band` (headline in a band at the left), `bold` (dark), `column` (dark, headline at the left), `frame`, `horizon`, `notebook`, `panel` (headline at the left), `ribbon`, `stage` or `studio`; each frames the content where its design leaves room. The backgrounds are drawn in the deck's colors, so `colors` repaints them; a template and the deck's own `theme` blocks go over it."),
        new("template", "A theme file (`.kwt`), relative to the deck: colors, faces and the frame every page shares. The brief's `colors` and the deck's own `theme` blocks go over it."),
        new("motion", "How built slides move, the same on every page: `calm` (short and quiet, the default), `lively` (parts follow one another and settle with a small bounce) or `none`. Over the template's."),
        new("colors", "The deck's colors, one role a line under it, `role #RRGGBB` or `role orange` (a color name in its standard tone: red, blue, green, orange, purple, teal, yellow, pink, brown, gray); each role colors its things on its own: `background` (the slide), `surface` (cards, table headers, code), `text`, `subtext` (notes, labels, axes, the `sub` line), `line` (rules, grids), `emphasis` (a key, a strong word, a kicker, a closing slide, the first series), `on-emphasis` (words set on it), `color2` … `color5` (the next series and items), `inv-emphasis` (the emphasis of a `tone inverse` page, where the text's color is the ground). Write what you need and the rest is made to go with it: one of the five, and the others are made around the color wheel (its complement first); the background or the text, and the surface, subtext and line follow; the emphasis, and `inv-emphasis` follows. A color name (`@color(orange)`) is the one of the five that is that color. Written colors are drawn as written on every slide, never changed where they are drawn; colors that cannot read together are reported (KW205). In the editor, changing one rewrites the other lines to go with it; `@fixed` at the end of a line keeps that line as it is. Left out, the deck has the `paper` preset; the editor's CodeLens over `colors` writes a preset (paper, field, classic, calm, vivid, ink), and the guide lists them. Checked for contrast (KW205)."),
    ];

    public static readonly IReadOnlyList<FieldSpec> ThemeFields =
    [
        new("colors", "The deck's colors, as in the brief's `colors` (roles, `#RRGGBB` or a color name, `@fixed`, the rest made to go with what is written). A deck's own `colors` go over the template's."),
        new("fonts", "Typefaces, one per line under it: `head` (headlines, drawn bold), `body`, `mono`, each an installed family name."),
        new("logo", "An image shown on every page: small at the bottom left, larger on the cover. Relative to the theme's file."),
        new("logo-inverse", "The logo for slides on the accent color (a light version). Without it those slides show no logo."),
        new("footer", "A line on every page, at the bottom right before the page number."),
        new("frame", "Where a kind of slide lays out its content, clear of the backdrop: `frame base 128 128 1792 920` (the role, then the left, top, right and bottom edges in slide pixels of 1920 × 1080; base, cover, divider or closing). The page number and the source stay in the band below 960."),
        new("headline", "Where the headline goes: `headline top` (over the content, the default) or `headline side 520` (the kicker, headline, lead and tags in a column that wide at the frame's left, the content beside it); `headline side 556 on emphasis` when the backdrop fills the column with that role, whose ink the headline takes."),
        new("backdrop", "A background drawn under the slides, `backdrop base` (content slides), `cover`, `divider` or `closing`, with a ```svg fence under it (viewBox 0 0 1920 1080) whose colors are roles (`surface`, `emphasis`, `color2` …) so that the palette repaints it. Keep what stands out in the slide's edges (outside 96 px at the sides, 40 px at the top, 30 px at the bottom); anything farther in a wash as faint as the surface."),
        new("section-label", "`on` shows the section's number and title above each headline."),
        new("motion", "How built slides move: `calm`, `lively` or `none`. The deck's own `motion` wins."),
    ];

    public static readonly IReadOnlyList<string> FontRoles = ["head", "body", "mono"];

    public static readonly IReadOnlyList<FieldSpec> SectionFields =
    [
        new("story", "This part of the story in one sentence. Shown on a `deck/divider` slide."),
    ];

    /// <summary>The categories, in the order the kinds are listed, each with what it is for.</summary>
    public static readonly IReadOnlyDictionary<string, string> Categories = new Dictionary<string, string>
    {
        ["deck"] = "The frame of the talk: its cover, its section openers, its last slide.",
        ["text"] = "Words: one claim, a quotation, a few paragraphs, code.",
        ["list"] = "Parallel things side by side: ideas, figures.",
        ["process"] = "Things in order: steps, stages that repeat, dates, a flow of boxes, a narrowing.",
        ["relation"] = "How things stand to each other: overlap, a hub, two axes, two sides.",
        ["hierarchy"] = "What rests on or comes under what.",
        ["chart"] = "Numbers: columns, bars, a line, a pie, a table.",
        ["picture"] = "A picture: large, beside text, or behind it.",
        ["layout"] = "Several kinds on one slide.",
    };

    public static readonly IReadOnlyList<KindSpec> Kinds =
    [
        // ---- deck
        new("deck", "cover", "The title slide: the point is the title (the deck's title if left out), `sub` a line under it. A ```svg fence under it is drawn on the right half (as on `picture/drawing`), the title on the left: the picture the talk is about, from the first slide.",
            Shows.Sub | Shows.Code, [By, new("date", "When.")], Panel: false, NeedsPoint: false,
            Example: "slide deck/cover\n  point Kakiwari\n  sub Slides an AI can typeset\n  by Platform team\n  date 2026-12-03"),
        new("deck", "divider", "Opens a section: its number, its title and its story sentence. Takes no content of its own.",
            Shows.None, Panel: false, NeedsPoint: false,
            Example: "section The problem\n  story Slides break, and their author cannot tell\n\nslide deck/divider"),
        new("deck", "closing", "The last slide: the ask, on the accent color.",
            Shows.Sub, Panel: false,
            Example: "slide deck/closing\n  point Let's keep building it\n  sub Next: editable PPTX"),

        // ---- text
        new("text", "statement", "One sentence, large. For the claim the audience must remember.",
            Shows.Sub,
            Example: "slide text/statement\n  point Overflow comes from **guessing**, not measuring\n  sub Text width, line count: all estimated"),
        new("text", "plain", "Paragraphs and bullets. Prefer a diagram when the items are parallel, ordered or related: plain text is the last resort.",
            Shows.Body | Shows.Items, MaxItems: 8, ItemDoc: "`- <text>`, a bullet; lines indented under it continue it.",
            Example: "slide text/plain\n  point Why it matters\n  body One sentence of context.\n  - First reason\n  - Second reason"),
        new("text", "quote", "A quotation, large, with who said it. The point is the quotation.",
            Shows.None, [By],
            Example: "slide text/quote\n  point Typography exists to honor content\n  by Robert Bringhurst"),
        new("text", "code", "A code listing. Lines do not wrap: a line too wide is reported (KW302).",
            Shows.Code,
            Example: "slide text/code\n  point A slide is a few lines\n  ```kakiwari\n  slide text/statement\n    point Measure, don't guess\n  ```"),

        // ---- list
        new("list", "cards", "Two to four parallel ideas, as cards in a row. The way to turn a list into something to look at.",
            Shows.Items, MinItems: 2, MaxItems: 4, ItemDoc: "`- <heading>`, its text indented under it (lines, or `- ` bullets)." + ItemImageDoc,
            Example: "slide list/cards\n  point Three things set it apart\n  - Measures\n    Real fonts, real widths\n  - Explains\n    Every finding says what to do\n  - Remembers\n    One slide relaid per edit"),
        new("list", "stats", "Big figures with a label each, side by side.",
            Shows.Items, MinItems: 1, MaxItems: 4, ItemDoc: "`- <figure>`, its label indented under it.",
            Example: "slide list/stats\n  point Measured, not estimated\n  - 0 px\n    of overflow ships\n  - 1 slide\n    laid out per keystroke"),

        // ---- process
        new("process", "steps", "A sequence: numbered steps joined by a line.",
            Shows.Items, MinItems: 2, MaxItems: 5, ItemDoc: Outline,
            Example: "slide process/steps\n  point How a deck gets written\n  - Brief\n    Audience, goal, time\n  - Story\n    One point per slide\n  - Check\n    Fix what it measures"),
        new("process", "chevron", "A process as arrows pointing on: few steps with short labels, the text under each.",
            Shows.Items, MinItems: 2, MaxItems: 6, ItemDoc: Outline,
            Example: "slide process/chevron\n  point Three moves, in order\n  - Write\n    the point first\n  - Measure\n  - Fix"),
        new("process", "cycle", "Stages that repeat: each leads to the next, the last back to the first.",
            Shows.Items, MinItems: 3, MaxItems: 6, ItemDoc: Outline,
            Example: "slide process/cycle\n  point Every edit goes round the same loop\n  - Write\n  - Measure\n  - Fix"),
        new("process", "timeline", "Dated events along a line: a history, a plan, a roadmap.",
            Shows.Items, MinItems: 2, MaxItems: 6, ItemDoc: "`- <when>`; under it, the first line is what happened (bold), more lines say more.",
            Example: "slide process/timeline\n  point A year from idea to release\n  - 2026-04\n    The idea\n  - 2026-09\n    First prototype\n  - 2027-03\n    Release"),
        new("process", "gantt", "Periods on one time axis, a row each: when each thing was alive, and which still are. What is still running is in the accent color.",
            Shows.Items, MinItems: 1, MaxItems: 10, ItemDoc: "`- <label>`; the first line under it is its period: `2018 – 2021.9`, `2023.11 –` (still running), or `2018 – 2021.9 – 2026.6` (a thin tail for the time it lingered). More lines are a note under the label.",
            Example: "slide process/gantt\n  point Of four tools, two are still running\n  - Old CLI\n    2018 – 2021.9 – 2026.6\n    archived\n  - Manager\n    2020 – 2024.6\n  - New CLI\n    2023.11 –\n  - Mover\n    2021 –"),
        new("process", "sequence", "Who says what to whom, in order: participants side by side, messages as arrows between their lifelines, top to bottom. A handshake, a request and its response, an exchange between people or systems.",
            Shows.Items | Shows.Edges, MinItems: 2, MaxItems: 5,
            ItemDoc: "`- <label> #name`: a participant, left to right (a one-word label is its own name). Then each message as `edge a -> b what is said`, in the order they happen; `edge a -> a` is a loop (it works something out). Under `@build` the messages come one by one.",
            Example: "slide process/sequence\n  point Three greetings open the line\n  - Browser #browser\n  - Server #server\n  edge browser -> server Can you hear me?\n  edge server -> browser Yes. Can you?\n  edge browser -> server Yes, let's begin"),
        new("process", "flow", "Boxes joined by arrows: a system, a pipeline, a process with branches. Without `edge` lines the items are joined in order; with them, Kakiwari places the boxes in layers along the arrows.",
            Shows.Items | Shows.Edges, [new("direction", "Which way the arrows run: `right` or `down`. Left out, `right`, unless one box fans out to more boxes than the flow has steps (one to six): then `down`, so the fan spreads across the slide.")],
            MinItems: 2, MaxItems: 12, ItemDoc: "`- <label> #name`: the name is what `edge` lines refer to (a one-word label is its own name); a line or two under it.",
            Example: "slide process/flow\n  point A request passes three services\n  - Browser #web\n  - API server #api\n    checks the token\n  - Database #db\n  edge web -> api\n  edge api -> db writes"),
        new("process", "funnel", "Stages that narrow: many in, few out, the widest on top.",
            Shows.Items, MinItems: 2, MaxItems: 5, ItemDoc: "`- <label>`, top first; its text indented under it goes beside the funnel.",
            Example: "slide process/funnel\n  point Most visitors leave before trying it\n  - Visit\n    10,000\n  - Try\n    800\n  - Buy\n    90"),

        // ---- relation
        new("relation", "venn", "Two or three sets that overlap: what they share is the point, written at the center.",
            Shows.Items, [Center], MinItems: 2, MaxItems: 3, ItemDoc: "`- <label>`, a line or two under it.",
            Example: "slide relation/venn\n  point A good slide is all three at once\n  center Kakiwari\n  - Clear\n  - Measured\n  - Editable"),
        new("relation", "radial", "One idea at the center and what surrounds it: parts, stakeholders, consequences.",
            Shows.Items, [Center], MinItems: 2, MaxItems: 8, ItemDoc: "`- <label>`, a line under it. Without `center`, the first item is the hub.",
            Example: "slide relation/radial\n  point Everything turns on the measured layout\n  center Measured layout\n  - Preview\n  - PDF\n  - PPTX\n  - Viewer"),
        new("relation", "matrix", "Four quadrants on two axes: where things stand on two questions at once.",
            Shows.Items, [new("x-axis", "What the horizontal axis measures, low to high (shown under the grid)."),
                          new("y-axis", "What the vertical axis measures, low to high (shown above the grid).")],
            MinItems: 4, MaxItems: 4, ItemDoc: "`- <label>`, in reading order (top left, top right, bottom left, bottom right), or placed by name with `@at(tl)`, `@at(tr)`, `@at(bl)` or `@at(br)` (top = high on the y-axis, right = high on the x-axis).",
            Example: "slide relation/matrix\n  point Do first what matters and is urgent\n  x-axis Urgency\n  y-axis Importance\n  - Plan\n  - Do now\n  - Drop\n  - Delegate"),
        new("relation", "compare", "Two sides: before and after, theirs and ours. The side to favor is the one marked `@key`, else the second: write the sides in their natural order (before, then after) and mark the one the point is for.",
            Shows.Items, MinItems: 2, MaxItems: 2, ItemDoc: "`- <label>`, its text indented under it (lines, or `- ` bullets)." + ItemImageDoc,
            Example: "slide relation/compare\n  point Measuring beats guessing\n  - Today\n    - Width guessed per character\n  - Kakiwari\n    - Width from the font itself"),

        // ---- hierarchy
        new("hierarchy", "tree", "A hierarchy drawn top-down: an organization, a breakdown, a decision. The bullets under an item are its children.",
            Shows.Items, MinItems: 1, MaxItems: 3, ItemDoc: "`- <label>`; bullets indented under it are its children, other lines its text.",
            Example: "slide hierarchy/tree\n  point Decisions flow down three levels\n  - Board\n    - Engineering\n      - Team A\n      - Team B\n    - Sales"),
        new("hierarchy", "pyramid", "Levels that build on each other, the narrowest on top.",
            Shows.Items, MinItems: 2, MaxItems: 5, ItemDoc: "`- <label>`, top first; its text indented under it goes beside the pyramid.",
            Example: "slide hierarchy/pyramid\n  point Each layer rests on the one below\n  - Insight\n  - Knowledge\n  - Data"),

        // ---- chart
        new("chart", "column", "Vertical bars: values side by side. Mark the bar the point is about `@key`; several series get a legend.",
            Shows.Items, [Unit], MinItems: 1, MaxItems: 12, ItemDoc: Data,
            Example: "slide chart/column\n  point Sales doubled in three years\n  unit $M\n  - 2024 6.1\n  - 2025 8.4\n  - 2026 12.4 @key"),
        new("chart", "bar", "Horizontal bars: long labels, a ranking.",
            Shows.Items, [Unit], MinItems: 1, MaxItems: 12, ItemDoc: Data,
            Example: "slide chart/bar\n  point Most time goes to fixing layout\n  unit %\n  - Layout 46 @key\n  - Writing 31\n  - Review 23"),
        new("chart", "line", "A trend over time.",
            Shows.Items, [Unit], MinItems: 1, MaxItems: 24, ItemDoc: Data,
            Example: "slide chart/line\n  point Users grew every quarter\n  unit k\n  - Q1 12\n  - Q2 19\n  - Q3 31\n  - Q4 44"),
        new("chart", "stacked", "Vertical bars cut into parts: how each total is made up. Each item is a series (a part, named in the legend) with a point per bar under it.",
            Shows.Items, [Unit], MinItems: 1, MaxItems: 6, ItemDoc: "A series per part, its points as bullets under it: `- 営業` then `  - FY25 3.0`. Every series names the same bars. Values above zero.",
            Example: "slide chart/stacked\n  point Growth came from new regions\n  unit 億円\n  - 関東\n    - FY25 12\n    - FY26 13\n  - 地方\n    - FY25 6\n    - FY26 8\n  - APAC @key\n    - FY25 2\n    - FY26 5"),
        new("chart", "waterfall", "A total built up step by step: each item a part added (or, below zero, taken away), then the total. For how an amount splits up, or how one figure became another.",
            Shows.Items, [Unit, new("total", "The label of the total bar at the end (`Total`, or `合計` in a Japanese deck, if left out); `total none` leaves it out.")],
            MinItems: 2, MaxItems: 12, ItemDoc: Data + " The first item can be the starting amount; the others step from where the last one ended.",
            Example: "slide chart/waterfall\n  point The extra 8 goes where growth is\n  unit 億円\n  total 追加投資\n  - 営業の増員 3.5\n  - APAC 拠点 2.5 @key\n  - CS 2.0"),
        new("chart", "pie", "Shares of a whole: few slices, the largest first. The slice marked `@key` (or the first) is in the accent color.",
            Shows.Items, null, MinItems: 2, MaxItems: 6, ItemDoc: Data,
            Example: "slide chart/pie\n  point Most time goes to fixing layout\n  - Layout 46 @key\n  - Writing 31\n  - Review 23"),
        new("chart", "table", "Rows and columns. Written as `| a | b |` rows (the first is the header); without rows, the data or the items become the table.",
            Shows.Rows | Shows.Items, [Unit, new("widths", "How the width is shared, one number per column, as `20 40 40`. Left out, each column takes what its text needs.")], MaxItems: 12, ItemDoc: "Rows, or " + Data + " Items that are not data become two columns: the label, and its text.",
            Example: "slide chart/table\n  point Only one of them measures\n  | Tool | Measures | Editable PPTX |\n  | Marp | no | no |\n  | Kakiwari | yes | yes |"),

        // ---- picture
        new("picture", "image", "A picture as large as the slide allows, under the headline, with a caption.",
            Shows.None, [Src, Caption, Fit, Focus],
            Example: "slide picture/image\n  point The preview follows the cursor\n  src images/preview.png\n  caption VS Code, live preview"),
        new("picture", "figure", "A picture beside text: the picture makes the point, the text says what to see in it.",
            Shows.Body | Shows.Items, [Src, Caption, Fit, Focus, new("side", "Where the picture goes: `left` (the default) or `right`.")],
            MaxItems: 5, ItemDoc: "`- <text>`, a bullet beside the picture.",
            Example: "slide picture/figure\n  point The preview shows what was measured\n  src images/preview.png\n  - A red frame marks an overflow\n  - Click a slide to reach its text"),
        new("picture", "drawing", "A drawing for what no kind draws (light through the air, the parts of a machine, a fan of many arrows), written as SVG in a ```svg fence: rect, circle, ellipse, line, polyline, polygon, path, text and g, with transform, stroke-dasharray and marker-end (an arrowhead). Colors are palette names (`blue`), roles (`text`, `subtext`, `emphasis`, `background`) or `#RRGGBB`; text is set in the deck's faces, `**bold**{red}` works in it. Kakiwari fits the viewBox under the headline and makes every shape an editable PowerPoint shape. It reports labels that leave the viewBox (KW320), overlap (KW321), are smaller than 20 px on the slide (KW322) or do not stand out from what they sit on (KW323). Under `@build`, each top-level <g> is a step (`data-step=\"n\"` to choose). Plan the viewBox at the slide's shape (about 16:7 under a one-line headline) and set text at font-size ≥ 20 / scale.",
            Shows.Code, [Caption],
            Example: "slide picture/drawing\n  point Air scatters blue light the most\n  ```svg\n  <svg viewBox=\"0 0 860 360\">\n    <circle cx=\"80\" cy=\"180\" r=\"50\" fill=\"orange\"/>\n    <text x=\"80\" y=\"270\" text-anchor=\"middle\" font-size=\"24\">Sun</text>\n    <line x1=\"140\" y1=\"180\" x2=\"420\" y2=\"180\" stroke=\"subtext\" stroke-width=\"6\" marker-end=\"url(#a)\"/>\n    <circle cx=\"460\" cy=\"180\" r=\"14\" fill=\"text\"/>\n    <line x1=\"470\" y1=\"170\" x2=\"620\" y2=\"60\" stroke=\"blue\" stroke-width=\"6\" marker-end=\"url(#a)\"/>\n    <text x=\"640\" y=\"60\" font-size=\"24\" fill=\"blue\">**blue**{blue}: scattered</text>\n    <line x1=\"476\" y1=\"180\" x2=\"720\" y2=\"180\" stroke=\"red\" stroke-width=\"6\" marker-end=\"url(#a)\"/>\n    <text x=\"720\" y=\"220\" text-anchor=\"end\" font-size=\"24\" fill=\"red\">red: goes on</text>\n  </svg>\n  ```"),

        new("picture", "photo", "A photograph over the whole slide, the point written on it. The scrim under the text is made as dark as the photo needs for the text to read (4.5:1).",
            Shows.Sub, [Src, Focus, Caption], Panel: false,
            Example: "slide picture/photo\n  point Every slide, measured\n  src images/hall.jpg\n  focus top"),

        // ---- layout
        new("layout", "split", "Two or three panels side by side, each any kind: a diagram on one side and text on the other, a chart beside a table.",
            Shows.None, [new("widths", "How the width is shared, one number per panel, as `60 40`. Equal if left out.")],
            MinItems: 2, MaxItems: 3, ItemDoc: "`panel <kind>`, then that kind's content indented under it, as on a slide of that kind. A `point` in a panel is its heading.",
            Panel: false,
            Example: "slide layout/split\n  point A good slide is all three at once\n  widths 55 45\n  panel relation/venn\n    center Kakiwari\n    - Clear\n    - Measured\n    - Editable\n  panel text/plain\n    body Miss one and the slide fails.\n    - Unclear: not read\n    - Broken: not trusted"),
    ];

    public static readonly IReadOnlyList<MarkSpec> Marks =
    [
        new("key", "The one that matters: the item, row or tag the point is about. Every kind draws it in the accent and quiets the rest: a filled card, the accent bar, the accent row, a filled tag.",
            MarkPlace.Item | MarkPlace.Row | MarkPlace.Tag, Example: "- UiPathOrch 3.9 @key"),
        new("muted", "A side note: drawn quiet, in the muted color (what has ended, what is there for reference).",
            MarkPlace.Item | MarkPlace.Row | MarkPlace.Tag, Example: "- Orchestrator Manager @muted"),
        new("todo", "Unfinished: shown in the preview and reported (KW212) until it is removed. The note in brackets says what is left.",
            MarkPlace.Anywhere, TakesArg: true, Example: "- API の限界を知る @todo(例をもう 1 つ)"),
        new("build", "Show the slide in steps when presenting: the headline first, then its parts one by one (each item, row, or panel; the kind knows what a part is). `@build(focus)` shows everything at once and moves the accent from part to part instead. Nothing moves: the slide is laid out once, at its last step.",
            MarkPlace.Slide, TakesArg: true, Example: "slide list/cards @build"),
        new("step", "The step a part appears at (or takes the focus at) under `@build`: parts with the same number come together, `@step(0)` is there from the start. Without it, parts come in the order written.",
            MarkPlace.Item | MarkPlace.Row | MarkPlace.Panel, TakesArg: true, Example: "- 結論 @step(0)"),
        new("skip", "Leave the slide out of the talk and of HTML and PDF; it stays in the file, faint in the sheet and the preview, and a hidden slide in PowerPoint. Pages are numbered without it.",
            MarkPlace.Slide, Example: "slide chart/table @skip"),
        new("callout", "On a data point of `chart/column`, `chart/bar` or `chart/line`: a few words set beside it on the chart, what happened there (`Q2 4.8 @callout(新しい導入手順)`). One or two per chart; the rest goes in `note`.",
            MarkPlace.Item, TakesArg: true, Example: "- Q2 4.8 @callout(オンボーディング刷新)"),
        new("at", "On a `relation/matrix` item: the quadrant it goes in, `tl`, `tr`, `bl` or `br` (top = high on the y-axis, right = high on the x-axis), so you place it by meaning instead of by order.",
            MarkPlace.Item, TakesArg: true, Example: "- 人が深く読む @at(tr)"),
        new("was", "On a `list/stats` figure: the value before, shown small above it (`107% →`), so the audience reads the change, not only where it stands.",
            MarkPlace.Item, TakesArg: true, Example: "- 118% @was(107%)"),
        new("color", "The color of an item, a row, a series or a slice, where its role's color (a series takes the next of the five, a key the emphasis) is not what you mean, because the color means something (blue light, the red team): one of the palette's five by role (`color2`), a color name (`blue`: the one of the six that is blue; if none is, the standard blue, reported as outside the palette), a role (`subtext`, `text`) or `#RRGGBB` for the one color that must stand apart. Without it, parallel things take the palette's colors in order.",
            MarkPlace.Item | MarkPlace.Row, TakesArg: true, Example: "- 青い光 @color(blue)"),
        new("handout", "For the printed handout only: left out of the talk (and of HTML), a hidden slide in PowerPoint, but kept in the PDF. Use it for supplements the audience reads afterwards; `@skip` is for spares you may show if asked.",
            MarkPlace.Slide, Example: "slide text/plain @handout"),
    ];

    public static MarkSpec? Mark(string name) => Marks.FirstOrDefault(m => m.Name == name);

    private static readonly System.Text.RegularExpressions.Regex TrailingMarks =
        new(@"(?:(?:\s+|(?<=[^\x00-\x7F]))@(?<name>[A-Za-z][\w-]*)(?:\((?<arg>[^)]*)\))?)+\s*$");

    /// <summary>
    /// The marks at the end of a line, and the line without them. A mark is <c>@name</c> or <c>@name(arg)</c>
    /// after a space, or right after a letter that no address has (Japanese: <c>例を足す@todo</c>); `a@b.com` is text. <paramref name="start"/> is where <paramref name="text"/> starts in the source.
    /// </summary>
    public static (string Text, List<Mark> Marks) SplitMarks(string text, int start)
    {
        var m = TrailingMarks.Match(text);
        if (!m.Success) return (text, []);
        var marks = new List<Mark>();
        var names = m.Groups["name"].Captures;
        var args = m.Groups["arg"].Captures;
        foreach (System.Text.RegularExpressions.Capture name in names)
        {
            var at = name.Index - 1;
            var arg = args.FirstOrDefault(a => a.Index == name.Index + name.Length + 1);
            var end = arg is null ? name.Index + name.Length : arg.Index + arg.Length + 1;
            marks.Add(new Mark(name.Value, arg?.Value, new TextSpan(start + at, end - at)));
        }
        return (text[..m.Index], marks);
    }

    /// <summary>A kind by its full name, <c>category/name</c>.</summary>
    public static KindSpec? Kind(string id) => Kinds.FirstOrDefault(k => k.Id == id);

    /// <summary>The full names of all kinds.</summary>
    public static IReadOnlyList<string> KindIds { get; } = Kinds.Select(k => k.Id).ToList();

    /// <summary>
    /// What to suggest for a kind written wrong: a bare name (<c>pie</c>) is the kind of that name, which
    /// names are unique across the categories for; otherwise the nearest full name.
    /// </summary>
    public static string? SuggestKind(string written, IEnumerable<string>? among = null)
    {
        var ids = (among ?? KindIds).ToList();
        string? ByName(string name) => ids.FirstOrDefault(i => i.EndsWith("/" + name, StringComparison.Ordinal));
        if (written.Contains('/'))
        {
            // The right name in the wrong category (`process/venn`) is the kind of that name.
            return ByName(written[(written.IndexOf('/') + 1)..]) ?? Suggest(written, ids);
        }
        return ByName(written) ?? (Suggest(written, ids.Select(i => i[(i.IndexOf('/') + 1)..])) is { } near ? ByName(near) : null);
    }

    /// <summary>The kinds of a category, in order.</summary>
    public static IReadOnlyList<KindSpec> InCategory(string category) => Kinds.Where(k => k.Category == category).ToList();

    /// <summary>The kinds a panel of a split slide can be: all but those that need the whole slide.</summary>
    public static IReadOnlyList<string> PanelKinds { get; } = Kinds.Where(k => k.Panel).Select(k => k.Id).ToList();

    /// <summary>The kinds offered side by side in the preview's gallery: every kind that draws the outline.</summary>
    public static IReadOnlyList<string> GalleryKinds { get; } = Kinds.Where(k => k.Draws(Shows.Items) && k.Panel).Select(k => k.Id).ToList();

    /// <summary>The fields a slide of this kind can hold: the content, its own, and the common ones.</summary>
    public static IEnumerable<FieldSpec> FieldsOf(KindSpec kind) =>
        (kind.NeedsPoint || kind.Name == "cover" ? ContentFields : ContentFields.Skip(1)).Concat(kind.Fields).Concat(CommonFields);

    /// <summary>Every field any kind takes: a field of another kind is kept, not refused (it shows again when the kind changes back).</summary>
    public static IReadOnlyList<FieldSpec> AllSlideFields { get; } =
        ContentFields.Concat(CommonFields).Concat(Kinds.SelectMany(k => k.Fields)).DistinctBy(f => f.Name).ToList();


    public static readonly IReadOnlyList<string> Tones = ["base", "surface", "emphasis", "inverse"];

    public static readonly IReadOnlyDictionary<string, string> TopLevel = new Dictionary<string, string>
    {
        ["deck"] = "The deck: its title, then the brief indented under it (audience, goal, time, colors).",
        ["section"] = "A part of the story: its title, then `story` with one sentence. Slides below it belong to it.",
        ["theme"] = "The look of every page: `colors`, `fonts`, `logo`, `footer`, `section-label` indented under it. In the deck, or in a `.kwt` file the deck names with `template`.",
        ["slide"] = "A slide: `slide <category>/<kind>`, then its content indented under it: `point`, `- items`, fields. Categories: "
                    + string.Join(", ", Categories.Keys) + ".",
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
