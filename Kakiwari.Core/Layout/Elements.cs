using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari.Layout;

/// <summary>What a slide is drawn from: positioned, measured, final. The SVG and Skia renderers only paint it.</summary>
public abstract record Element
{
    /// <summary>
    /// The box the element covers, for marking it in the preview. A run outside a text box is only
    /// estimated (its width is not measured here).
    /// </summary>
    public (float X, float Y, float W, float H) Box => this switch
    {
        RectElement r => (r.X, r.Y, r.W, r.H),
        GradientElement g => (g.X, g.Y, g.W, g.H),
        LineElement l => (MathF.Min(l.X1, l.X2), MathF.Min(l.Y1, l.Y2), MathF.Abs(l.X2 - l.X1), MathF.Abs(l.Y2 - l.Y1)),
        PolygonElement p => (p.Points.Min(q => q.X), p.Points.Min(q => q.Y), p.Points.Max(q => q.X) - p.Points.Min(q => q.X), p.Points.Max(q => q.Y) - p.Points.Min(q => q.Y)),
        ShapeElement s => (s.Points.Min(q => q.X), s.Points.Min(q => q.Y), s.Points.Max(q => q.X) - s.Points.Min(q => q.X), s.Points.Max(q => q.Y) - s.Points.Min(q => q.Y)),
        EllipseElement c => (c.Cx - c.R, c.Cy - c.R, 2 * c.R, 2 * c.R),
        TextElement t => (t.X, t.Baseline - t.Size, t.Text.Length * t.Size * 0.6f, t.Size * 1.2f),
        TextBox b => (b.X, b.Y, b.W, b.Lines.Count * b.LineHeight),
        ImageElement i => (i.X, i.Y, i.W, i.H),
        _ => (0, 0, 0, 0),
    };

    /// <summary>The same element, <paramref name="dy"/> lower on the slide.</summary>
    public Element Lowered(float dy) => this switch
    {
        RectElement r => r with { Y = r.Y + dy },
        GradientElement g => g with { Y = g.Y + dy },
        LineElement l => l with { Y1 = l.Y1 + dy, Y2 = l.Y2 + dy },
        PolygonElement p => p with { Points = p.Points.Select(q => (q.X, q.Y + dy)).ToList() },
        ShapeElement s => s with { Points = s.Points.Select(q => (q.X, q.Y + dy)).ToList(), Gradient = s.Gradient is { } g ? g with { Y1 = g.Y1 + dy, Y2 = g.Y2 + dy } : null, StrokeGradient = s.StrokeGradient is { } sg ? sg with { Y1 = sg.Y1 + dy, Y2 = sg.Y2 + dy } : null },
        EllipseElement c => c with { Cy = c.Cy + dy },
        TextElement t => t with { Baseline = t.Baseline + dy },
        TextBox b => b with { Y = b.Y + dy },
        ImageElement i => i with { Y = i.Y + dy },
        _ => this,
    };
}

public sealed record RectElement(float X, float Y, float W, float H, Rgb Fill, float Radius = 0) : Element
{
    /// <summary>The slide's ground laid over the backdrop's rules under a chart or diagram: not measured or moved with the body.</summary>
    public bool Ground { get; init; }
}

/// <summary>A vertical fade of one color, from <see cref="AlphaTop"/> to <see cref="AlphaBottom"/>: the scrim under text on a photo.</summary>
public sealed record GradientElement(float X, float Y, float W, float H, Rgb Color, float AlphaTop, float AlphaBottom) : Element;

public sealed record LineElement(float X1, float Y1, float X2, float Y2, Rgb Stroke, float Width) : Element
{
    /// <summary>An arrowhead at the (X2, Y2) end.</summary>
    public bool Arrow { get; init; }

    /// <summary>The arrowhead's triangle, and where the shaft stops so that it does not poke through the tip.</summary>
    public ((float X, float Y)[] Head, float ShaftX, float ShaftY) ArrowGeometry()
    {
        var length = MathF.Max(14, Width * 4);
        var (dx, dy) = (X2 - X1, Y2 - Y1);
        var d = MathF.Max(1e-3f, MathF.Sqrt(dx * dx + dy * dy));
        var (ux, uy) = (dx / d, dy / d);
        var (bx, by) = (X2 - ux * length, Y2 - uy * length);
        var half = length * 0.55f;
        return ([(X2, Y2), (bx - uy * half, by + ux * half), (bx + uy * half, by - ux * half)], bx + ux * 2, by + uy * 2);
    }
}

/// <summary>
/// A drawn outline, the stuff of a <c>picture/drawing</c>: points joined in order (closed or open), filled,
/// stroked or both, with arrowheads at its ends if asked. Curves arrive already flattened into points.
/// </summary>
public sealed record ShapeElement(IReadOnlyList<(float X, float Y)> Points, bool Closed, Rgb? Fill, Rgb? Stroke, float StrokeWidth) : Element
{
    public float Opacity { get; init; } = 1;
    public bool Dashed { get; init; }
    /// <summary>A gradient over the area, in place of <see cref="Fill"/> (which keeps its mean color, for what the checks read).</summary>
    public Gradient? Gradient { get; init; }
    /// <summary>A gradient along the line, in place of <see cref="Stroke"/> (which keeps its mean color): light fading as it goes.</summary>
    public Gradient? StrokeGradient { get; init; }
    public bool ArrowStart { get; init; }
    public bool ArrowEnd { get; init; }

    /// <summary>The outline with its ends pulled back under the arrowheads, and the heads' triangles.</summary>
    public (IReadOnlyList<(float X, float Y)> Points, IReadOnlyList<(float X, float Y)[]> Heads) WithArrows()
    {
        var points = Points.ToList();
        var heads = new List<(float X, float Y)[]>();
        if (Stroke is not { } stroke || points.Count < 2) return (points, heads);
        if (ArrowEnd)
        {
            var (head, sx, sy) = new LineElement(points[^2].X, points[^2].Y, points[^1].X, points[^1].Y, stroke, StrokeWidth).ArrowGeometry();
            heads.Add(head);
            points[^1] = (sx, sy);
        }
        if (ArrowStart)
        {
            var (head, sx, sy) = new LineElement(points[1].X, points[1].Y, points[0].X, points[0].Y, stroke, StrokeWidth).ArrowGeometry();
            heads.Add(head);
            points[0] = (sx, sy);
        }
        return (points, heads);
    }
}

/// <summary>
/// A gradient in the slide's coordinates: linear from (X1, Y1) to (X2, Y2), or radial around (X1, Y1) out to
/// <see cref="R"/>. Each stop is where along it (0 to 1), its color and its opacity.
/// </summary>
public sealed record Gradient(bool Radial, float X1, float Y1, float X2, float Y2, float R, IReadOnlyList<(float Offset, Rgb Color, float Alpha)> Stops)
{
    /// <summary>The color the gradient reads as on the whole: its stops mixed evenly.</summary>
    public Rgb Mean => Stops.Skip(1).Select((s, i) => (s.Color, i)).Aggregate(Stops[0].Color, (acc, t) => acc.Mix(t.Color, 1.0 / (t.i + 2)));
}

/// <summary>A filled polygon: the bands of a pyramid or a funnel.</summary>
public sealed record PolygonElement(IReadOnlyList<(float X, float Y)> Points, Rgb Fill) : Element;

public sealed record EllipseElement(float Cx, float Cy, float R, Rgb Fill) : Element
{
    /// <summary>Below 1 the circle lets what is under it show through: the overlaps of a Venn diagram.</summary>
    public float Alpha { get; init; } = 1;
}

/// <summary>One run of text in one style, its left end at <see cref="X"/> and its baseline at <see cref="Baseline"/>.</summary>
public sealed record TextElement(float X, float Baseline, string Text, float Size, FaceKind Face, Rgb Fill) : Element
{
    /// <summary>Part of a <see cref="TextBox"/>: exporters that keep text editable write the box instead.</summary>
    public bool Boxed { get; init; }
}

/// <summary>
/// A laid-out block of text as a whole: its box, its lines (as the layout broke them) and its runs.
/// The SVG and Skia renderers paint the <see cref="TextElement"/>s; the PPTX writer writes this, so the
/// text stays one editable text box with the layout's line breaks.
/// </summary>
public sealed record TextBox(float X, float Y, float W, float LineHeight, float Size, bool Center,
    IReadOnlyList<IReadOnlyList<TextRun>> Lines) : Element;

/// <summary>A run of a <see cref="TextBox"/>: its words, face and color, and <see cref="Shift"/> 1 raised (a power), -1 lowered (an index).</summary>
public readonly record struct TextRun(string Text, FaceKind Face, Rgb Fill, int Shift = 0);

/// <summary>
/// A picture in the box X, Y, W, H. <see cref="Crop"/>, in the picture's own pixels, is the part shown;
/// without it the whole picture is shown (the box already has its proportions).
/// </summary>
public sealed record ImageElement(float X, float Y, float W, float H, ImageData Image) : Element
{
    public (float X, float Y, float W, float H)? Crop { get; init; }
}

/// <summary>An image file, read once: its bytes, media type and size in pixels.</summary>
public sealed record ImageData(byte[] Data, string MediaType, int Width, int Height, string Path);

public sealed class SlideLayout
{
    public const float Width = 1920;
    public const float Height = 1080;

    public required int Index { get; init; }
    public required Rgb Background { get; init; }
    public List<Element> Elements { get; } = [];
    public List<Diagnostic> Diagnostics { get; } = [];
    /// <summary>
    /// Laid out in this compilation, not taken from the cache: what changed. A slide that was not, with the same
    /// page number, draws the same picture as before (what the preview need not render again).
    /// </summary>
    public bool Fresh { get; init; }
    /// <summary>The number the slide carries (0: none, a skipped slide).</summary>
    public int PageNumber { get; init; }
    /// <summary>How many of the first elements are the theme's backdrop, drawn under the rest.</summary>
    public int Backdrop { get; set; }

    /// <summary>
    /// The steps of a slide marked <c>@build</c>, each the whole picture at that step (the last of
    /// <c>@build</c>, and the first of <c>@build(focus)</c>, is <see cref="Elements"/>); empty for a slide
    /// shown at once. Viewers step through them; a PDF or a sheet shows <see cref="Elements"/>.
    /// </summary>
    public List<IReadOnlyList<Element>> Steps { get; } = [];

    /// <summary>
    /// The parts of a built slide: the click each comes at (or takes the focus at), the box it covers, how
    /// it comes in. The preview numbers them; the HTML player and PowerPoint move them.
    /// </summary>
    public List<BuildPart> Parts { get; } = [];

    /// <summary>How the steps follow one another: parts come in, or the accent moves.</summary>
    public BuildMode Build { get; set; }

    /// <summary>The slide is marked <c>@skip</c>: left out of the talk, HTML and PDF, faint in the sheet.</summary>
    public bool Skipped { get; init; }

    /// <summary>The slide is marked <c>@handout</c>: not presented, but printed (in the PDF).</summary>
    public bool Handout { get; init; }

    /// <summary>The source span of each laid-out block, with its box: for going from the picture back to the text.</summary>
    public List<(TextSpan Span, float X, float Y, float W, float H)> Regions { get; } = [];
    /// <summary>What a click on the slide lands on: each block of text and each shape drawn, with the source it comes from.</summary>
    public List<Hit> Hits { get; } = [];

    /// <summary>
    /// The source a click at (<paramref name="x"/>, <paramref name="y"/>) lands on, or null on nothing: a block of
    /// text under it (the smallest, words being what a click means); else the shape drawn last under it, by its
    /// outline (inside a filled shape, within reach of a line); else the smallest item region round it.
    /// </summary>
    public TextSpan? SourceAt(float x, float y)
    {
        bool InBox(float bx, float by, float bw, float bh, float pad = 0) => x >= bx - pad && x <= bx + bw + pad && y >= by - pad && y <= by + bh + pad;
        var text = Hits.Where(h => h.Points is null && InBox(h.X, h.Y, h.W, h.H)).MinBy(h => h.W * h.H);
        if (text is not null) return text.Span;
        var shape = Hits.LastOrDefault(h => h.Points is { } p && InBox(h.X, h.Y, h.W, h.H, Reach(h)) && h.Contains(x, y, Reach(h)));
        if (shape is not null) return shape.Span;
        return Regions.Where(r => InBox(r.X, r.Y, r.W, r.H)).OrderBy(r => r.W * r.H).Select(r => (TextSpan?)r.Span).FirstOrDefault();
        static float Reach(Hit h) => MathF.Max(12, h.Stroke / 2 + 8);
    }
}

/// <summary>
/// Where a click lands: the source of what is drawn there and its box; for a shape, its outline too (the points,
/// closed and filled or a line of a width), so a click is judged by the shape and not by its box.
/// </summary>
public sealed record Hit(TextSpan Span, float X, float Y, float W, float H)
{
    public IReadOnlyList<(float X, float Y)>? Points { get; init; }
    public bool Filled { get; init; }
    public float Stroke { get; init; }

    /// <summary>Inside the filled outline, or within <paramref name="reach"/> of its line.</summary>
    public bool Contains(float x, float y, float reach)
    {
        if (Points is not { Count: > 0 } p) return x >= X && x <= X + W && y >= Y && y <= Y + H;
        if (Filled && p.Count >= 3)
        {
            var inside = false;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                if ((p[i].Y > y) != (p[j].Y > y) && x < (p[j].X - p[i].X) * (y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
            if (inside) return true;
        }
        for (var i = 1; i < p.Count + (Filled ? 1 : 0); i++)
        {
            var (a, b) = (p[i - 1], p[i % p.Count]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var t = dx == 0 && dy == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / (dx * dx + dy * dy), 0, 1);
            var (cx, cy) = (a.X + t * dx - x, a.Y + t * dy - y);
            if (cx * cx + cy * cy <= reach * reach) return true;
        }
        return p.Count == 1 && (p[0].X - x) * (p[0].X - x) + (p[0].Y - y) * (p[0].Y - y) <= reach * reach;
    }
}
