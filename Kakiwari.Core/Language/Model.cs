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
}

public sealed record Inline(string Text, InlineStyle Style);

/// <summary>One line as the author wrote it. A line the author breaks is a break the layout keeps.</summary>
public sealed record Para(IReadOnlyList<Inline> Inlines, TextSpan Span, bool Bullet = false)
{
    /// <summary>A line written <c>![alt](path)</c>: a picture in place of text. <see cref="Plain"/> is then the alt text.</summary>
    public string? ImagePath { get; init; }

    /// <summary>A ``` fence inside an item: code in place of text.</summary>
    public CodeListing? Code { get; init; }

    public string Plain => string.Concat(Inlines.Select(i => i.Text));
}

/// <summary>A field's value: the line after the keyword, then any lines indented under it.</summary>
public sealed record TextValue(IReadOnlyList<Para> Lines, TextSpan Span)
{
    public string Plain => string.Join("\n", Lines.Select(l => l.Plain));
}

/// <summary>An item: <c>card</c>, <c>stat</c>, <c>step</c> or <c>side</c>, with its heading and body.</summary>
public sealed record Item(string Keyword, Para Head, IReadOnlyList<Para> Body, TextSpan Span)
{
    /// <summary>The nodes under this one, in a <c>tree</c>.</summary>
    public IReadOnlyList<Item> Children { get; init; } = [];

    /// <summary>The name a <c>flow</c> node is referred to by in <c>edge</c> lines.</summary>
    public string? Id { get; init; }
}

/// <summary><c>edge a -> b label</c>: an arrow from node <see cref="From"/> to node <see cref="To"/>.</summary>
public sealed record Edge(string From, string To, Para? Label, TextSpan FromSpan, TextSpan ToSpan, TextSpan Span);

/// <summary>One data series of a chart: its name and its points, each a category label and a value.</summary>
public sealed record Series(Para Name, IReadOnlyList<DataPoint> Points, TextSpan Span);

public sealed record DataPoint(string Label, double Value, TextSpan Span);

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
    public List<Item> Items { get; } = [];
    public List<Para> Bullets { get; } = [];
    public List<List<Para>> Rows { get; } = [];
    public CodeListing? Code { get; set; }
    /// <summary>The arrows of a <c>flow</c>, between the nodes named by their ids.</summary>
    public List<Edge> Edges { get; } = [];
    /// <summary>The data of a <c>chart</c>.</summary>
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
    /// <summary>Where the faces were chosen: what a missing font is reported against.</summary>
    public TextSpan? FontsSpan { get; set; }
    public string Lang { get; set; } = "ja";
    public int? Minutes { get; set; }
    public List<Section> Sections { get; } = [];
    public List<Slide> Slides { get; } = [];
}
