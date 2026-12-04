using Kakiwari.Syntax;

namespace Kakiwari.Language;

[Flags]
public enum InlineStyle
{
    None = 0,
    /// <summary><c>**text**</c>: the accent color, bold. The word the audience should catch.</summary>
    Strong = 1,
    /// <summary><c>`text`</c>: monospaced.</summary>
    Code = 2,
    /// <summary><c>^4^</c> (or a written ⁴): smaller and raised, a power.</summary>
    Super = 4,
    /// <summary><c>~2~</c> (or a written ₂): smaller and lowered, an index.</summary>
    Sub = 8,
}

public sealed record Inline(string Text, InlineStyle Style)
{
    /// <summary><c>**text**{blue}</c>: the strong words in a color of their own, as written.</summary>
    public string? Color { get; init; }
}

/// <summary>One line as the author wrote it. A line the author breaks is a break the layout keeps.</summary>
public sealed record Para(IReadOnlyList<Inline> Inlines, TextSpan Span, bool Bullet = false)
{
    /// <summary>A line written <c>![alt](path)</c>: a picture in place of text. <see cref="Plain"/> is then the alt text.</summary>
    public string? ImagePath { get; init; }

    /// <summary>A ``` fence inside an item: code in place of text.</summary>
    public CodeListing? Code { get; init; }

    public string Plain => string.Concat(Inlines.Select(i => i.Text));

    /// <summary>A line of text written right under the one before it: the same paragraph, broken there, with no space between.</summary>
    public bool Joined { get; init; }

    /// <summary>A line of a <c>note</c> marked <c>@step(n)</c>: said when the parts of step n come in.</summary>
    public int? Step { get; init; }
}

/// <summary>A field's value: the line after the keyword, then any lines indented under it.</summary>
public sealed record TextValue(IReadOnlyList<Para> Lines, TextSpan Span)
{
    public string Plain => string.Join("\n", Lines.Select(l => l.Plain));

    /// <summary>The marks at the end of the field's line.</summary>
    public IReadOnlyList<Mark> Marks { get; init; } = [];
}

/// <summary><c>@name</c> or <c>@name(arg)</c> at the end of a line: what the line means, which the kind draws.</summary>
public sealed record Mark(string Name, string? Arg, TextSpan Span);

/// <summary>What <c>@key</c> and <c>@muted</c> say about an item, a row or a tag.</summary>
public enum Emphasis { None, Key, Muted }

public static class MarkList
{
    /// <summary>The color an <c>@color</c> mark names, as written.</summary>
    public static string? ColorOf(IReadOnlyList<Mark> marks) => marks.FirstOrDefault(m => m.Name == "color")?.Arg?.Trim();

    public static Emphasis EmphasisOf(IReadOnlyList<Mark> marks) =>
        marks.Any(m => m.Name == "key") ? Emphasis.Key : marks.Any(m => m.Name == "muted") ? Emphasis.Muted : Emphasis.None;
}

/// <summary>
/// An item, <c>- head</c>, and what is indented under it. Every kind reads the same item and draws what
/// it can: <see cref="Body"/> (all of it, bullets too) in a card, <see cref="Text"/> and
/// <see cref="Children"/> in a tree, the children as data points in a chart.
/// </summary>
public sealed record Item(Para Head, IReadOnlyList<Para> Body, TextSpan Span)
{
    /// <summary>The lines directly under the item that are not bullets.</summary>
    public IReadOnlyList<Para> Text { get; init; } = [];

    /// <summary>The bullets directly under the item, as items.</summary>
    public IReadOnlyList<Item> Children { get; init; } = [];

    /// <summary>The name <c>edge</c> lines refer to: <c>#name</c> at the end of the head, or a one-word head itself.</summary>
    public string? Id { get; init; }

    public IReadOnlyList<Mark> Marks { get; init; } = [];

    public Emphasis Emphasis => MarkList.EmphasisOf(Marks);

    /// <summary>The color <c>@color</c> names, as written.</summary>
    public string? Color => MarkList.ColorOf(Marks);
}

/// <summary><c>edge a -> b label</c>: an arrow from node <see cref="From"/> to node <see cref="To"/>.</summary>
public sealed record Edge(string From, string To, Para? Label, TextSpan FromSpan, TextSpan ToSpan, TextSpan Span);

/// <summary>One data series of a chart: its name and its points, each a category label and a value.</summary>
public sealed record Series(Para Name, IReadOnlyList<DataPoint> Points, TextSpan Span)
{
    /// <summary>The marks on the series' own line: <c>@key</c>, <c>@muted</c>, <c>@color</c>.</summary>
    public IReadOnlyList<Mark> Marks { get; init; } = [];
    public Emphasis Emphasis => MarkList.EmphasisOf(Marks);
    public string? Color => MarkList.ColorOf(Marks);
}

public sealed record DataPoint(string Label, double Value, TextSpan Span, Emphasis Emphasis = Emphasis.None)
{
    /// <summary>The digits written after the point (2.0: one), so the chart shows the values as written.</summary>
    public int Decimals { get; init; }

    /// <summary><c>@callout(…)</c>: a few words set beside the point on the chart (what happened there).</summary>
    public string? Callout { get; init; }

    /// <summary><c>@color(…)</c>: the point's own color, as written.</summary>
    public string? Color { get; init; }
}

public sealed record CodeListing(string Language, IReadOnlyList<string> Lines, IReadOnlyList<TextSpan> LineSpans, TextSpan Span);

public sealed class Section
{
    public required string Title { get; init; }
    public required int Ordinal { get; init; }
    public TextValue? Story { get; set; }
    public required TextSpan Span { get; init; }
}

public sealed class Slide
{
    public required KindSpec Kind { get; init; }
    public required SyntaxNode Node { get; init; }
    /// <summary>The slide's green node: the key the layout is cached under.</summary>
    public GreenNode Green => Node.Green;
    public string? Id { get; init; }
    public required int Index { get; init; }
    public Section? Section { get; init; }
    public Dictionary<string, TextValue> Fields { get; } = new(StringComparer.Ordinal);
    /// <summary>The <c>- item</c> outline: what every kind but a few draws.</summary>
    public List<Item> Items { get; } = [];
    public List<List<Para>> Rows { get; } = [];
    /// <summary>The marks after each row's last bar, row by row.</summary>
    public List<IReadOnlyList<Mark>> RowMarks { get; } = [];
    /// <summary>The marks at the end of the <c>slide</c> (or <c>panel</c>) line.</summary>
    public List<Mark> Marks { get; } = [];
    /// <summary>Marked <c>@skip</c>: kept in the file and the sheet, left out of the talk and of what is handed on.</summary>
    /// <summary>Not presented: marked <c>@skip</c> (a spare) or <c>@handout</c> (for the printed handout only).</summary>
    public bool Skipped => Marks.Any(m => m.Name is "skip" or "handout");

    /// <summary>Marked <c>@handout</c>: left out of the talk, kept in the PDF.</summary>
    public bool Handout => Marks.Any(m => m.Name == "handout");
    public CodeListing? Code { get; set; }
    /// <summary>The arrows of a <c>flow</c>, between the nodes named by their ids.</summary>
    public List<Edge> Edges { get; } = [];
    /// <summary>The items read as data (for the charts): one series, or a series per item with its points under it.</summary>
    public List<Series> Series { get; } = [];
    /// <summary>The parts of a <c>split</c> slide, each read as a slide of its own kind.</summary>
    public List<Slide> Panels { get; } = [];

    public TextValue? Field(string name) => Fields.GetValueOrDefault(name);

    /// <summary>The header line, <c>slide kind</c>: where a finding about the whole slide points.</summary>
    public TextSpan HeaderSpan
    {
        get
        {
            var keyword = Node.ChildTokens().First().Span;
            return Node.TokenOf(SyntaxKind.ValueToken) is { } value ? TextSpan.FromBounds(keyword.Start, value.Span.End) : keyword;
        }
    }
}

public sealed class Deck
{
    public string Title { get; set; } = "";
    public TextSpan TitleSpan { get; set; }
    public Dictionary<string, TextValue> Brief { get; } = new(StringComparer.Ordinal);
    public Theme Theme { get; set; } = Theme.Get("paper");
    /// <summary>
    /// Each color written on strong words (`**青い光**{blue}`), with where its `{…}` stands: what is said about the color
    /// (outside the palette, sinking into its slide) is said there, not over the whole text it is in.
    /// </summary>
    public List<(string Name, TextSpan Span)> InlineColors { get; } = [];
    /// <summary>Whether the deck's `theme` has `colors` of its own (over its base's palette).</summary>
    public bool ColorsWritten { get; set; }
    /// <summary>Where the faces were chosen: what a missing font is reported against.</summary>
    public TextSpan? FontsSpan { get; set; }
    public string Lang { get; set; } = "ja";
    public int? Minutes { get; set; }
    public List<Section> Sections { get; } = [];
    public List<Slide> Slides { get; } = [];
}
