using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari.Layout;

/// <summary>
/// <c>picture/drawing</c>: what no kind draws (light through the air, a machine's parts), written as SVG in
/// a <c>```svg</c> fence. Kakiwari does not paste it as a picture: it reads the shapes and the words, fits the
/// drawing under the headline, sets the words in the deck's faces and measures them, names colors from the
/// palette, and writes every shape as a shape PowerPoint can edit. Then it checks what a drawing by hand
/// gets wrong: a label that leaves the drawing, labels on top of each other, words too small to read from
/// the back, words that do not stand out from what they sit on.
/// </summary>
public sealed partial class SlideLayouter
{
    /// <summary>Below this a label is hard to read from the back of a room (body text is 32).</summary>
    private const float SmallestLabel = 20;

    private sealed record Paint(string? Fill, string? Stroke, float StrokeWidth, float Opacity, bool Dashed,
        bool ArrowStart, bool ArrowEnd, float FontSize, bool Bold, string Anchor, string Baseline);

    private readonly record struct Affine(float A, float B, float C, float D, float E, float F)
    {
        public static Affine Identity => new(1, 0, 0, 1, 0, 0);
        public (float X, float Y) Apply(float x, float y) => (A * x + C * y + E, B * x + D * y + F);
        public Affine Then(Affine m) => new(          // this first, then m
            m.A * A + m.C * B, m.B * A + m.D * B,
            m.A * C + m.C * D, m.B * C + m.D * D,
            m.A * E + m.C * F + m.E, m.B * E + m.D * F + m.F);
        public float Scale => MathF.Sqrt(MathF.Abs(A * D - B * C));
    }

    private sealed class DrawingState
    {
        public required CodeListing Code;
        public XElement? Root;
        public required (float X, float Y, float W, float H) Frame;
        public readonly List<(float X, float Y, float W, float H, TextSpan Span, Rgb Ink, float Size, string? Fill)> Labels = [];
        public readonly List<(ShapeElement Shape, int Index)> Filled = [];
        public readonly List<ShapeElement> Stroked = [];
        public readonly HashSet<string> Reported = [];
    }

    private void Drawing()
    {
        var top = Headline();
        if (_slide.Code is not { } code) return;
        var caption = Typeset(_slide.Field("caption"), Small, AreaWidth, Wrap.Balance);
        var captionH = caption.Count > 0 ? 20 + Sum(caption) : 0;
        if (DrawingIn(code, AreaLeft, top, AreaWidth, AreaBottom - top - captionH) is var (_, y0, _, h) && caption.Count > 0)
            Draw(caption, AreaLeft, y0 + h + 20, _p.Muted, _slide.Field("caption")!.Span);
    }

    /// <summary>
    /// The SVG in the fence, fitted into the box (centered, its proportions kept), checked; the box it took,
    /// or null when the fence is not SVG. A drawing slide puts it under the headline, a cover beside the title.
    /// </summary>
    private (float X, float Y, float W, float H)? DrawingIn(CodeListing code, float left, float top, float width, float height)
    {
        if (ParseSvg(code, _out.Diagnostics) is not { } svg) return null;
        var (vx, vy, vw, vh) = ViewBox(svg);
        var scale = MathF.Min(width / vw, height / vh);
        var (w, h) = (vw * scale, vh * scale);
        var x0 = left + (width - w) / 2;
        var y0 = top + (height - h) / 2;
        var state = new DrawingState { Code = code, Frame = (x0, y0, w, h), Root = svg };
        var matrix = new Affine(scale, 0, 0, scale, x0 - vx * scale, y0 - vy * scale);
        var paint = new Paint(null, null, 1, 1, false, false, false, 16, false, "start", "auto");

        // The top-level groups are the parts of a build, in the order written (or `data-step`).
        foreach (var child in svg.Elements())
        {
            if (child.Name.LocalName == "g")
                using (Part(SpanOf(child, code))) DrawSvg(child, matrix, paint, state);
            else
                DrawSvg(child, matrix, paint, state);
        }
        CheckLabels(state, scale);
        Region(code.Span, x0, y0, w, h);
        return (x0, y0, w, h);
    }

    /// <summary>
    /// The theme's backdrop for this kind of slide (base, cover, divider, closing; none on a photo), drawn first,
    /// under everything, over the whole slide, in this slide's colors. What it says about itself is not the
    /// slide's to report: the presets are held to their rules by tests.
    /// </summary>
    private void Backdrop()
    {
        var role = RoleOf(_slide);
        if (role is null || !deck.Theme.Backdrops.TryGetValue(role, out var code)) return;
        if (ParseSvg(code, code.Span.Length > 0 ? _out.Diagnostics : []) is not { } svg) return;
        var (vx, vy, vw, vh) = ViewBox(svg);
        var (sx, sy) = (W / vw, H / vh);
        var state = new DrawingState { Code = code, Frame = (0, 0, W, H), Root = svg };
        var matrix = new Affine(sx, 0, 0, sy, -vx * sx, -vy * sy);
        var paint = new Paint(null, null, 1, 1, false, false, false, 16, false, "start", "auto");
        var findings = _out.Diagnostics.Count;
        foreach (var child in svg.Elements()) DrawSvg(child, matrix, paint, state);
        // A backdrop runs past the slide's edges and under its words on purpose: of what the drawing checks say, only
        // its mistakes are kept (a color not known, one outside the palette), and only for a backdrop written in the
        // deck or its template; the presets are held to their rules by tests.
        var said = _out.Diagnostics.Skip(findings).Where(d => code.Span.Length > 0 && d.Code is "KW202" or "KW204" or "KW206" or "KW325").ToList();
        _out.Diagnostics.RemoveRange(findings, _out.Diagnostics.Count - findings);
        _out.Diagnostics.AddRange(said);
        _out.Backdrop = _out.Elements.Count;
    }

    /// <summary>
    /// Whether a filled shape has an edge to see: not when the shape is faint, nor when its gradient fades out
    /// toward it (a glow: a radial gradient whose last stop is nearly clear; a linear one with a clear end).
    /// </summary>
    private static bool SeenEdge(ShapeElement s)
    {
        if (s.Opacity < 0.3f) return false;
        if (s.Gradient is not { Stops.Count: > 0 } g) return true;
        var edge = g.Radial ? g.Stops[^1].Alpha : MathF.Min(g.Stops[0].Alpha, g.Stops[^1].Alpha);
        return edge * s.Opacity >= 0.3f;
    }

    /// <summary>Whether two edges of a closed outline, not next to each other, cross.</summary>
    private static bool CrossesItself(List<(float X, float Y)> p)
    {
        var n = p.Count;
        if (n < 4) return false;
        static float Cross((float X, float Y) o, (float X, float Y) a, (float X, float Y) b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        static bool Meet((float X, float Y) a, (float X, float Y) b, (float X, float Y) c, (float X, float Y) d) =>
            Cross(a, b, c) * Cross(a, b, d) < 0 && Cross(c, d, a) * Cross(c, d, b) < 0;
        for (var i = 0; i < n; i++)
            for (var j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1) continue;   // the first and the last edge meet at the first corner
                if (Meet(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n])) return true;
            }
        return false;
    }

    /// <summary>The fence read as SVG, or the reason it cannot be, at its line.</summary>
    private static XElement? ParseSvg(CodeListing code, List<Diagnostic> diagnostics)
    {
        if (code.Language != "svg")
        {
            diagnostics.Add(Diagnostic.Warning("KW204", "A drawing is written as SVG in a ```svg fence; this one is not drawn.", code.Span,
                "Open the fence with ```svg and put one <svg viewBox=\"0 0 800 450\"> … </svg> in it."));
            return null;
        }
        try
        {
            var root = XElement.Parse(string.Join("\n", code.Lines), LoadOptions.SetLineInfo);
            if (root.Name.LocalName == "svg") return root;
            diagnostics.Add(Diagnostic.Error("KW202", $"The drawing's outer element is <{root.Name.LocalName}>; it should be <svg>.", code.LineSpans[0]));
        }
        catch (XmlException e)
        {
            var line = Math.Clamp(e.LineNumber - 1, 0, code.LineSpans.Count - 1);
            diagnostics.Add(Diagnostic.Error("KW202", $"The drawing is not well-formed SVG: {e.Message}", code.LineSpans.Count > 0 ? code.LineSpans[line] : code.Span,
                "Every tag closed (<line … />), attribute values in quotes, & written &amp;."));
        }
        return null;
    }

    /// <summary>The source lines an element covers: from its tag to the last line of what is inside it.</summary>
    private static TextSpan SpanOf(XElement e, CodeListing code)
    {
        static int Line(XObject o) => ((IXmlLineInfo)o).HasLineInfo() ? ((IXmlLineInfo)o).LineNumber : 1;
        var first = Math.Clamp(Line(e) - 1, 0, code.LineSpans.Count - 1);
        var last = Math.Clamp(e.DescendantNodes().Select(Line).Append(Line(e)).Max() - 1, first, code.LineSpans.Count - 1);
        if (e.DescendantNodes().Any() && last + 1 < code.LineSpans.Count && code.Lines[last + 1].Trim().StartsWith("</", StringComparison.Ordinal)) last++;
        return code.LineSpans.Count == 0 ? code.Span : TextSpan.FromBounds(code.LineSpans[first].Start, code.LineSpans[last].End);
    }

    private static (float X, float Y, float W, float H) ViewBox(XElement svg)
    {
        var box = Numbers(svg.Attribute("viewBox")?.Value);
        if (box.Count == 4 && box[2] > 0 && box[3] > 0) return (box[0], box[1], box[2], box[3]);
        var w = Length(svg.Attribute("width")?.Value) ?? 800;
        var h = Length(svg.Attribute("height")?.Value) ?? 450;
        return (0, 0, w, h);
    }

    /// <summary>The steps of a built drawing: its top-level groups, by <c>data-step</c> or in the order written.</summary>
    private static List<(TextSpan Span, int Step, bool Key, string Label)> DrawingUnits(Slide slide)
    {
        if (slide.Code is not { } code || ParseSvg(code, []) is not { } svg) return [];
        return svg.Elements().Where(e => e.Name.LocalName == "g").Select((g, i) =>
        {
            var step = int.TryParse(g.Attribute("data-step")?.Value, out var n) && n >= 0 ? n : i + 1;
            // A label's words as the audience reads them: `**3 次**{red}` is "3 次".
            var label = g.Attribute("id")?.Value
                ?? (g.Descendants().FirstOrDefault(d => d.Name.LocalName == "text")?.Value.Trim() is { Length: > 0 } words ? Binder.ParsePara(words, default).Plain : null)
                ?? $"group {i + 1}";
            return (SpanOf(g, code), step, false, label);
        }).ToList();
    }

    /// <summary>
    /// An element drawn; then what a click on it lands on is narrowed from the lines it covers to its own tag (its
    /// line and column), so that of several elements on one line each is found where it is written.
    /// </summary>
    private void DrawSvg(XElement e, Affine m, Paint inherited, DrawingState state)
    {
        var before = _out.Hits.Count;
        DrawSvgElement(e, m, inherited, state);
        var lines = SpanOf(e, state.Code);
        var tag = TagOf(e, state.Code);
        for (var i = before; i < _out.Hits.Count; i++)
            if (_out.Hits[i].Span == lines) _out.Hits[i] = _out.Hits[i] with { Span = tag };
    }

    /// <summary>Where an element's tag starts in the source: its `&lt;`, at the line and column the XML reader saw it.</summary>
    private static TextSpan TagOf(XElement e, CodeListing code)
    {
        var info = (IXmlLineInfo)e;
        if (!info.HasLineInfo() || code.LineSpans.Count == 0) return SpanOf(e, code);
        var line = Math.Clamp(info.LineNumber - 1, 0, code.LineSpans.Count - 1);
        var column = Math.Max(0, info.LinePosition - 2);   // the reader's position is the name's, one past the `<`
        var lineSpan = code.LineSpans[line];
        // A line that is not its own text (a template's, shown at the deck's `template` line) keeps the line's start.
        return column < lineSpan.Length ? new TextSpan(lineSpan.Start + column, 1) : new TextSpan(lineSpan.Start, 1);
    }

    private void DrawSvgElement(XElement e, Affine m, Paint inherited, DrawingState state)
    {
        var name = e.Name.LocalName;
        if (name is "defs" or "title" or "desc" or "metadata" or "style" or "marker" or "clipPath" or "mask" or "linearGradient" or "radialGradient" or "symbol") return;
        var span = SpanOf(e, state.Code);
        var paint = PaintOf(e, inherited);
        if (e.Attribute("transform")?.Value is { } t) m = Transform(t, span).Then(m);
        var scale = m.Scale;

        switch (name)
        {
            case "g" or "a" or "svg":
                foreach (var child in e.Elements()) DrawSvg(child, m, paint, state);
                return;

            case "rect":
            {
                float x = N(e, "x"), y = N(e, "y"), w = N(e, "width"), h = N(e, "height");
                var rx = Length(e.Attribute("rx")?.Value) ?? Length(e.Attribute("ry")?.Value) ?? 0;
                rx = MathF.Min(rx, MathF.Min(w, h) / 2);
                var pts = new List<(float, float)>();
                if (rx <= 0) pts.AddRange([(x, y), (x + w, y), (x + w, y + h), (x, y + h)]);
                else
                {
                    Arc(pts, x + w - rx, y + rx, rx, rx, -90, 0);
                    Arc(pts, x + w - rx, y + h - rx, rx, rx, 0, 90);
                    Arc(pts, x + rx, y + h - rx, rx, rx, 90, 180);
                    Arc(pts, x + rx, y + rx, rx, rx, 180, 270);
                }
                Shape(pts, true, m, paint, span, state, defaultFill: true);
                return;
            }

            case "circle" or "ellipse":
            {
                float cx = N(e, "cx"), cy = N(e, "cy");
                var (rx, ry) = name == "circle" ? (N(e, "r"), N(e, "r")) : (N(e, "rx"), N(e, "ry"));
                var pts = new List<(float, float)>();
                Arc(pts, cx, cy, rx, ry, 0, 360, 72);
                pts.RemoveAt(pts.Count - 1);
                Shape(pts, true, m, paint, span, state, defaultFill: true);
                return;
            }

            case "line":
                Shape([(N(e, "x1"), N(e, "y1")), (N(e, "x2"), N(e, "y2"))], false, m, paint with { Stroke = paint.Stroke ?? "text" }, span, state, defaultFill: false);
                return;

            case "polyline" or "polygon":
            {
                var v = Numbers(e.Attribute("points")?.Value);
                var pts = Enumerable.Range(0, v.Count / 2).Select(i => (v[2 * i], v[2 * i + 1])).ToList();
                if (pts.Count >= 2)
                    Shape(pts, name == "polygon", m, name == "polyline" ? paint with { Stroke = paint.Stroke ?? "text" } : paint, span, state, defaultFill: name == "polygon");
                // Points out of order around the shape make a bow tie: valid SVG, never what was meant.
                if (name == "polygon" && CrossesItself(pts))
                    _out.Diagnostics.Add(Diagnostic.Warning("KW326", "This polygon crosses itself (a bow tie): its points are not in order around its outline.", span,
                        "List the corners in order going round the shape, clockwise or not; swapping the last two often does it."));
                return;
            }

            case "path":
                foreach (var (pts, closed) in PathPoints(e.Attribute("d")?.Value ?? "", span))
                    if (pts.Count >= 2) Shape(pts, closed, m, paint, span, state, defaultFill: true);
                return;

            case "text":
                DrawSvgText(e, m, paint, span, state);
                return;

            default:
                if (state.Reported.Add(name))
                    _out.Diagnostics.Add(Diagnostic.Info("KW324", $"<{name}> is not drawn: a drawing is made of rect, circle, ellipse, line, polyline, polygon, path, text and g.", span,
                        name == "image" ? "Put a picture on a `picture/image` or `picture/figure` slide." : null));
                return;
        }
    }

    private void Shape(List<(float X, float Y)> local, bool closed, Affine m, Paint paint, TextSpan span, DrawingState state, bool defaultFill)
    {
        var gradient = paint.Fill is { } f0 ? GradientOf(f0, local, m, span, state) : null;
        // An area keeps the palette's true tone (a sunny yellow); a line is darkened to stand out, as words are.
        var fill = gradient?.Mean ?? (paint.Fill is "none" ? null : SvgColor(paint.Fill ?? (defaultFill ? "text" : "none"), span, state, area: true));
        var strokeGradient = paint.Stroke is { } s0 ? GradientOf(s0, local, m, span, state) : null;
        var stroke = strokeGradient?.Mean ?? (paint.Stroke is null or "none" ? null : SvgColor(paint.Stroke, span, state));
        if (fill is null && stroke is null) return;
        var points = local.Select(p => m.Apply(p.X, p.Y)).ToList();
        var shape = new ShapeElement(points, closed, fill, stroke, paint.StrokeWidth * m.Scale)
        {
            Opacity = paint.Opacity, Dashed = paint.Dashed, ArrowStart = paint.ArrowStart, ArrowEnd = paint.ArrowEnd, Gradient = gradient, StrokeGradient = strokeGradient,
        };
        // Past the viewBox a browser would cut the shape off; Kakiwari draws it whole, over the slide's edge or
        // its text, so it is reported.
        var (fx, fy, fw, fh) = state.Frame;
        var outside = MathF.Max(MathF.Max(fx - points.Min(p => p.X), points.Max(p => p.X) - (fx + fw)), MathF.Max(fy - points.Min(p => p.Y), points.Max(p => p.Y) - (fy + fh)));
        if (outside > 2 && state.Reported.Add("outside " + span.Start))
            _out.Diagnostics.Add(Diagnostic.Warning("KW320", $"This shape runs {MathF.Ceiling(outside / m.Scale):0} units past the drawing's edge (its viewBox); it is not cut off there.", span,
                "Bring it inside the viewBox, or widen the viewBox."));
        if (fill is not null && closed) state.Filled.Add((shape, _out.Elements.Count));
        if (span.Length > 0)
        {
            var b = shape.Box;
            _out.Hits.Add(new Hit(span, b.X, b.Y, b.W, b.H) { Points = points, Filled = fill is not null && closed, Stroke = stroke is null ? 0 : shape.StrokeWidth });
        }
        if (stroke is not null) state.Stroked.Add(shape);
        _out.Elements.Add(shape);
    }

    /// <summary>
    /// <c>fill="url(#sky)"</c>: the linear or radial gradient it names, its stops (from a gradient it links to
    /// with <c>href</c> if it has none), placed in the slide's space: by the shape's box (the default,
    /// <c>objectBoundingBox</c>) or in the drawing's units (<c>userSpaceOnUse</c>).
    /// </summary>
    private Gradient? GradientOf(string fill, List<(float X, float Y)> local, Affine m, TextSpan span, DrawingState state)
    {
        if (Regex.Match(fill.Trim(), @"^url\(\s*['""]?#([^)'""\s]+)['""]?\s*\)") is not { Success: true } url) return null;
        XElement? Find(string id) => state.Root?.Descendants().FirstOrDefault(d => d.Attribute("id")?.Value == id);
        if (Find(url.Groups[1].Value) is not { } g || g.Name.LocalName is not ("linearGradient" or "radialGradient")) return null;
        var stopsFrom = g;
        for (var hops = 0; hops < 4 && !stopsFrom.Elements().Any(e => e.Name.LocalName == "stop"); hops++)
        {
            var href = stopsFrom.Attributes().FirstOrDefault(a => a.Name.LocalName == "href")?.Value.TrimStart('#');
            if (href is null || Find(href) is not { } next) break;
            stopsFrom = next;
        }
        var stops = new List<(float, Rgb, float)>();
        foreach (var s in stopsFrom.Elements().Where(e => e.Name.LocalName == "stop"))
        {
            var style = s.Attribute("style")?.Value ?? "";
            var color = s.Attribute("stop-color")?.Value ?? Regex.Match(style, @"stop-color\s*:\s*([^;]+)").Groups[1].Value;
            var opacity = s.Attribute("stop-opacity")?.Value ?? Regex.Match(style, @"stop-opacity\s*:\s*([^;]+)").Groups[1].Value;
            if (SvgColor(color.Length > 0 ? color : "black", span, state, area: true) is not { } c) continue;
            stops.Add((Math.Clamp(Fraction(s.Attribute("offset")?.Value, 0), 0, 1), c, Math.Clamp(Fraction(opacity, 1), 0, 1)));
        }
        if (stops.Count == 0) return null;
        if (stops.Count == 1) stops.Add((1, stops[0].Item2, stops[0].Item3));

        var user = g.Attribute("gradientUnits")?.Value == "userSpaceOnUse";
        var (minX, minY) = (local.Min(q => q.X), local.Min(q => q.Y));
        var (w, h) = (local.Max(q => q.X) - minX, local.Max(q => q.Y) - minY);
        (float X, float Y) At(string xName, string yName, float dx, float dy)
        {
            var x = Fraction(g.Attribute(xName)?.Value, dx);
            var y = Fraction(g.Attribute(yName)?.Value, dy);
            return user ? m.Apply(x, y) : m.Apply(minX + x * w, minY + y * h);
        }
        if (g.Name.LocalName == "linearGradient")
        {
            var (a, b) = (At("x1", "y1", 0, 0), At("x2", "y2", 1, 0));
            return new Gradient(false, a.X, a.Y, b.X, b.Y, 0, stops);
        }
        var center = At("cx", "cy", 0.5f, 0.5f);
        var r = Fraction(g.Attribute("r")?.Value, 0.5f) * (user ? 1 : MathF.Max(w, h)) * m.Scale;
        return new Gradient(true, center.X, center.Y, center.X, center.Y, r, stops);
    }

    /// <summary>A number or a percentage (<c>40%</c> is 0.4); <paramref name="fallback"/> when missing.</summary>
    private static float Fraction(string? text, float fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        var t = text.Trim();
        var percent = t.EndsWith('%');
        return Length(percent ? t[..^1] : t) is { } v ? (percent ? v / 100 : v) : fallback;
    }

    private void DrawSvgText(XElement e, Affine m, Paint paint, TextSpan span, DrawingState state)
    {
        // A <tspan> with its own x, y or dy starts a line of its own; one without them is a run in its line,
        // raised or lowered by `baseline-shift="super"` / `"sub"` (λ⁴, H₂O) and set smaller.
        static bool Placed(XElement t) => t.Attribute("x") is not null || t.Attribute("y") is not null || t.Attribute("dy") is not null;
        List<(string Text, Paint Paint, int Shift)> Runs(XElement el, Paint p)
        {
            var runs = new List<(string, Paint, int)>();
            foreach (var node in el.Nodes())
            {
                if (node is XText t) runs.Add((Regex.Replace(t.Value, @"\s+", " "), p, 0));
                else if (node is XElement { Name.LocalName: "tspan" } ts)
                {
                    var shift = (ts.Attribute("baseline-shift")?.Value ?? Regex.Match(ts.Attribute("style")?.Value ?? "", @"baseline-shift\s*:\s*([^;]+)").Groups[1].Value).Trim() switch
                    {
                        "super" => 1, "sub" => -1, _ => 0,
                    };
                    runs.Add((Regex.Replace(ts.Value, @"\s+", " "), PaintOf(ts, p), shift));
                }
            }
            if (runs.Count > 0) runs[0] = (runs[0].Item1.TrimStart(), runs[0].Item2, runs[0].Item3);
            if (runs.Count > 0) runs[^1] = (runs[^1].Item1.TrimEnd(), runs[^1].Item2, runs[^1].Item3);
            return runs.Where(r => r.Item1.Length > 0).ToList();
        }

        var lines = new List<(List<(string Text, Paint Paint, int Shift)> Runs, float X, float Y, Paint Paint)>();
        float x = N(e, "x"), y = N(e, "y");
        if (e.Elements().Any(c => c.Name.LocalName == "tspan" && Placed(c)))
            foreach (var line in e.Elements().Where(c => c.Name.LocalName == "tspan"))
            {
                x = Length(line.Attribute("x")?.Value) ?? x;
                y = Length(line.Attribute("y")?.Value) ?? y + (Length(line.Attribute("dy")?.Value) ?? 0);
                var p = PaintOf(line, paint);
                lines.Add((Runs(line, p), x, y, p));
            }
        else
            lines.Add((Runs(e, paint), x, y, paint));

        foreach (var (runs, lx, ly, p) in lines.Where(l => l.Runs.Count > 0))
        {
            var size = p.FontSize * m.Scale;
            var laid = runs.Select(r =>
            {
                var style = new TextStyle(r.Paint.FontSize * m.Scale * (r.Shift != 0 ? 0.62f : 1), Bold: r.Paint.Bold, Leading: 1.2f);
                return (Run: r, Style: style, Block: TextLayout.Typeset(Binder.ParsePara(r.Text, span), style, float.MaxValue, Wrap.None, fonts));
            }).ToList();
            var width = laid.Sum(r => r.Block.Width);
            var (sx, sy) = m.Apply(lx, ly);
            sy += p.Baseline switch { "middle" or "central" => size * 0.35f, "hanging" or "text-before-edge" => size * 0.8f, _ => 0 };
            var left = p.Anchor switch { "middle" => sx - width / 2, "end" => sx - width, _ => sx };
            var at = left;
            var ink = _p.Fg;
            var ground = GroundUnder(state, left + width / 2, sy - size * 0.33f);
            foreach (var (run, style, block) in laid)
            {
                var baseline = sy - run.Shift * size * (run.Shift > 0 ? 0.42f : 0.18f);
                var fill = run.Paint.Fill is null or "none" ? "text" : run.Paint.Fill;
                var runInk = SvgColor(fill, span, state) ?? _p.Fg;
                // A color named, not given: the words keep its hue, as dark (or light) as reading them needs; the ink
                // of words (text, subtext) gives way to the ink that reads on what they sit on, as on a filled box.
                if (Rgb.Contrast(runInk, ground) < LabelContrast && IsNamedInk(fill))
                    runInk = fill.Trim() is "text" or "subtext" ? InkOn(ground) : Theme.ReadableOn(runInk, ground, LabelContrast);
                if (run.Shift == 0) ink = runInk;
                Draw(block, at, baseline - Baseline(0, style), runInk, span);
                at += block.Width;
            }
            state.Labels.Add((left, sy - size * 0.88f, width, size * 1.1f, span, ink, size, e.Attribute("fill")?.Value));
        }
    }

    private static string Collapse(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>How far a drawing's words must stand from what they sit on.</summary>
    private const double LabelContrast = 3;

    /// <summary>What a point of a drawing sits on: the last filled shape under it, else the slide.</summary>
    private Rgb GroundUnder(DrawingState state, float x, float y)
    {
        var under = state.Filled.LastOrDefault(f => Inside(f.Shape.Points, x, y)).Shape;
        return under is { Fill: { } g } ? (under.Opacity < 1 ? g.Mix(_p.Bg, 1 - under.Opacity) : g) : _p.Bg;
    }

    /// <summary>
    /// Words written in a color by its name (a palette hue, a slot, a role for words): what is asked is the hue,
    /// so it is made readable. A value given (<c>#RRGGBB</c>, <c>rgb()</c>, black, white) and the grounds
    /// (background, surface, line) are drawn as written and reported if they read poorly.
    /// </summary>
    private static bool IsNamedInk(string fill) =>
        fill.Trim() is var v && !v.StartsWith('#') && !v.StartsWith("rgb(", StringComparison.Ordinal)
        && v is not ("black" or "white" or "currentColor" or "background" or "surface" or "line" or "inv-emphasis");

    /// <summary>The checks a hand-made drawing needs: words off the drawing, on each other, too small, or lost on what they sit on.</summary>
    private void CheckLabels(DrawingState state, float scale)
    {
        var (fx, fy, fw, fh) = state.Frame;
        var labels = state.Labels;
        for (var i = 0; i < labels.Count; i++)
        {
            var l = labels[i];
            var over = MathF.Max(MathF.Max(fx - l.X, l.X + l.W - (fx + fw)), MathF.Max(fy - l.Y, l.Y + l.H - (fy + fh)));
            if (over > 2)
                _out.Diagnostics.Add(Diagnostic.Warning("KW320", $"This label runs {MathF.Ceiling(over / scale):0} units past the drawing's edge (its viewBox) and is cut off in the slide's space.", l.Span,
                    "Move it inside, shorten it, or widen the viewBox."));
            if (l.Size < SmallestLabel - 0.5f)
                _out.Diagnostics.Add(Diagnostic.Warning("KW322", $"This label is set at {l.Size:0} px on the slide; below {SmallestLabel:0} it is hard to read from the back (body text is 32).", l.Span,
                    $"Make it font-size=\"{MathF.Ceiling(SmallestLabel / scale)}\" or more in the drawing's units, or give the drawing a smaller viewBox."));
            for (var j = 0; j < i; j++)
            {
                var o = labels[j];
                var ox = MathF.Min(l.X + l.W, o.X + o.W) - MathF.Max(l.X, o.X);
                var oy = MathF.Min(l.Y + l.H, o.Y + o.H) - MathF.Max(l.Y, o.Y);
                if (ox > 2 && oy > 2)
                {
                    _out.Diagnostics.Add(Diagnostic.Warning("KW321", "This label overlaps another one.", l.Span,
                        $"Move one of them about {MathF.Ceiling(MathF.Min(ox, oy) / scale):0} units apart."));
                    break;
                }
            }
            // A line through the words (an arrow drawn across its own label).
            var (bx, by, bw, bh) = (l.X + 3, l.Y + 3, l.W - 6, l.H - 6);
            if (bw > 0 && bh > 0 && state.Stroked.FirstOrDefault(s => Crosses(s, bx, by, bw, bh)) is { } crossing)
                _out.Diagnostics.Add(Diagnostic.Warning("KW321", "A line runs through this label.", l.Span,
                    "Move the label off the line (above it, or beside its end), or route the line around it."));
            // Half on a shape and half off it: the edge of a filled area cuts the words (inside it or clear of it is fine).
            else if (bw > 0 && bh > 0 && state.Filled.FirstOrDefault(f => SeenEdge(f.Shape) && Crosses(f.Shape with { Closed = true }, bx, by, bw, bh)).Shape is not null)
                _out.Diagnostics.Add(Diagnostic.Warning("KW321", "This label lies across the edge of a filled shape.", l.Span,
                    "Put it wholly inside the shape or wholly outside it."));
            // What the label sits on: the last filled shape under its middle, else the slide.
            var ground = GroundUnder(state, l.X + l.W / 2, l.Y + l.H / 2);
            var ratio = Rgb.Contrast(l.Ink, ground);
            if (ratio < LabelContrast)
            {
                var role = Rgb.Contrast(_p.Fg, ground) >= Rgb.Contrast(_p.Bg, ground) ? "text" : "background";
                var readable = Theme.ReadableOn(l.Ink, ground);
                var darker = Rgb.Contrast(new Rgb(0, 0, 0), ground) >= Rgb.Contrast(new Rgb(255, 255, 255), ground) ? "darker" : "lighter";
                // Its own fill written: that is replaced; inherited (from a group): one is written on the element.
                Fix FillFix(string title, string value) => l.Fill is { } written
                    ? new Fix(title, $@"\bfill\s*=\s*([""']){Regex.Escape(written)}\1", $"fill=\"{value}\"")
                    : new Fix(title, @"<text\b", $"<text fill=\"{value}\"");
                _out.Diagnostics.Add(Diagnostic.Warning("KW323", $"This label reads poorly: {l.Ink} on {ground} is {ratio:0.0}:1 (3:1 at least).", l.Span,
                    $"Write it in fill=\"{role}\", or in a {darker} color of its hue: {readable}.") with
                {
                    Fixes = [FillFix($"Write it in fill=\"{role}\"", role), FillFix($"Make it {darker}: {readable} (same hue)", readable.ToString())],
                });
            }
        }
    }

    /// <summary>Whether a stroked outline crosses the box: a segment with an end in it, or cutting one of its sides.</summary>
    private static bool Crosses(ShapeElement s, float x, float y, float w, float h)
    {
        var pts = s.Points;
        var count = s.Closed ? pts.Count : pts.Count - 1;
        for (var i = 0; i < count; i++)
        {
            var (a, b) = (pts[i], pts[(i + 1) % pts.Count]);
            if (SegmentHitsBox(a.X, a.Y, b.X, b.Y, x, y, w, h)) return true;
        }
        return false;
    }

    /// <summary>Liang–Barsky: whether the segment has any part inside the box.</summary>
    private static bool SegmentHitsBox(float x1, float y1, float x2, float y2, float x, float y, float w, float h)
    {
        float t0 = 0, t1 = 1, dx = x2 - x1, dy = y2 - y1;
        foreach (var (p, q) in new[] { (-dx, x1 - x), (dx, x + w - x1), (-dy, y1 - y), (dy, y + h - y1) })
        {
            if (p == 0) { if (q < 0) return false; continue; }
            var r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
        }
        return true;
    }

    private static bool Inside(IReadOnlyList<(float X, float Y)> poly, float x, float y)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > y) != (poly[j].Y > y) && x < (poly[j].X - poly[i].X) * (y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    // ---- reading SVG ----------------------------------------------------------------------------

    private Paint PaintOf(XElement e, Paint p)
    {
        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in e.Attributes()) props[a.Name.LocalName] = a.Value.Trim();
        if (props.TryGetValue("style", out var style))
            foreach (var decl in style.Split(';', StringSplitOptions.RemoveEmptyEntries))
                if (decl.Split(':', 2) is [var k, var v]) props[k.Trim()] = v.Trim();
        string? Get(string k) => props.TryGetValue(k, out var v) && v.Length > 0 && v != "inherit" ? v : null;

        var opacity = p.Opacity;
        foreach (var k in new[] { "opacity", "fill-opacity", "stroke-opacity" })
            if (Get(k) is { } o && float.TryParse(o, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) opacity *= Math.Clamp(f, 0, 1);
        var weight = Get("font-weight");
        return p with
        {
            Fill = Get("fill") ?? p.Fill,
            Stroke = Get("stroke") ?? p.Stroke,
            StrokeWidth = Length(Get("stroke-width")) ?? p.StrokeWidth,
            Opacity = opacity,
            Dashed = Get("stroke-dasharray") is { } dash ? dash != "none" : p.Dashed,
            ArrowStart = Get("marker-start") is { } ms ? ms != "none" : p.ArrowStart,
            ArrowEnd = Get("marker-end") is { } me ? me != "none" : p.ArrowEnd,
            FontSize = Length(Get("font-size")) ?? p.FontSize,
            Bold = weight is null ? p.Bold : weight is "bold" or "bolder" || (int.TryParse(weight, out var wv) && wv >= 600),
            Anchor = Get("text-anchor") ?? p.Anchor,
            Baseline = Get("dominant-baseline") ?? Get("alignment-baseline") ?? p.Baseline,
        };
    }

    /// <summary>
    /// A color as a drawing writes it: a palette color (<c>blue</c>), a role (<c>text</c>, <c>emphasis</c>),
    /// <c>#RRGGBB</c> or <c>#RGB</c>, <c>rgb(r, g, b)</c>, <c>black</c>, <c>white</c> or <c>currentColor</c>.
    /// </summary>
    private Rgb? SvgColor(string value, TextSpan span, DrawingState state, bool area = false)
    {
        var v = value.Trim();
        if (state.Reported.Add("palette " + v) && Binder.NotInPalette(v, deck.Theme.Hues, span) is { } outside) _out.Diagnostics.Add(outside);
        if (area && _p.Area(v) is { } tone) return tone;
        if (v is "none" or "transparent") return null;
        if (v is "currentColor") return _itemColor ?? _p.Fg;
        if (v is "black") return new Rgb(0, 0, 0);
        if (v is "white") return new Rgb(255, 255, 255);
        if (v.Length == 4 && v[0] == '#' && Rgb.TryParse($"#{v[1]}{v[1]}{v[2]}{v[2]}{v[3]}{v[3]}", out var shortHex)) return shortHex;
        if (Regex.Match(v, @"^rgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)$") is { Success: true } rgb)
            return new Rgb((byte)Math.Min(255, int.Parse(rgb.Groups[1].Value)), (byte)Math.Min(255, int.Parse(rgb.Groups[2].Value)), (byte)Math.Min(255, int.Parse(rgb.Groups[3].Value)));
        if (_p.Named(v) is { } named) return named;
        if (state.Reported.Add("color " + v))
            _out.Diagnostics.Add(Diagnostic.Warning("KW325", $"`{v}` is not a color Kakiwari knows; it is drawn in the text color.", span,
                "A palette color (" + string.Join(", ", Hues.ColorNames) + "), a role (text, subtext, emphasis, color2 … color5, inv-emphasis, background, surface, line), #RRGGBB, black or white."));
        return _p.Fg;
    }

    private Affine Transform(string text, TextSpan span)
    {
        var m = Affine.Identity;
        foreach (Match t in Regex.Matches(text, @"(\w+)\s*\(([^)]*)\)"))
        {
            var a = Numbers(t.Groups[2].Value);
            float A(int i, float d = 0) => i < a.Count ? a[i] : d;
            var step = t.Groups[1].Value switch
            {
                "translate" => new Affine(1, 0, 0, 1, A(0), A(1)),
                "scale" => new Affine(A(0, 1), 0, 0, A(1, A(0, 1)), 0, 0),
                "rotate" => Rotate(A(0), A(1), A(2)),
                "matrix" when a.Count == 6 => new Affine(a[0], a[1], a[2], a[3], a[4], a[5]),
                _ => Affine.Identity,
            };
            m = step.Then(m);   // the rightmost transform applies first
        }
        return m;

        static Affine Rotate(float deg, float cx, float cy)
        {
            var r = deg * MathF.PI / 180;
            var (c, s) = (MathF.Cos(r), MathF.Sin(r));
            return new Affine(1, 0, 0, 1, -cx, -cy).Then(new Affine(c, s, -s, c, 0, 0)).Then(new Affine(1, 0, 0, 1, cx, cy));
        }
    }

    private static float N(XElement e, string name) => Length(e.Attribute(name)?.Value) ?? 0;

    private static float? Length(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = Regex.Match(text.Trim(), @"^[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?");
        return m.Success && float.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static List<float> Numbers(string? text) => text is null ? [] :
        Regex.Matches(text, @"[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?").Select(m => float.Parse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToList();

    /// <summary>Points along an elliptical arc from <paramref name="from"/> to <paramref name="to"/> degrees.</summary>
    private static void Arc(List<(float, float)> pts, float cx, float cy, float rx, float ry, float from, float to, int segments = 8)
    {
        for (var i = 0; i <= segments; i++)
        {
            var a = (from + (to - from) * i / segments) * MathF.PI / 180;
            pts.Add((cx + rx * MathF.Cos(a), cy + ry * MathF.Sin(a)));
        }
    }

    /// <summary>A path's subpaths as points: lines kept, curves and arcs flattened.</summary>
    private static List<(List<(float X, float Y)> Points, bool Closed)> PathPoints(string d, TextSpan span)
    {
        var result = new List<(List<(float, float)>, bool)>();
        var tokens = Regex.Matches(d, @"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?").Select(m => m.Value).ToList();
        var current = new List<(float X, float Y)>();
        float x = 0, y = 0, sx = 0, sy = 0;
        (float X, float Y)? lastControl = null;
        var cmd = 'M';
        var i = 0;
        float Next() => i < tokens.Count && !char.IsLetter(tokens[i][0]) ? float.Parse(tokens[i++], NumberStyles.Float, CultureInfo.InvariantCulture) : float.NaN;
        bool HasNumber() => i < tokens.Count && !char.IsLetter(tokens[i][0]);
        void Flush(bool closed)
        {
            if (current.Count >= 2) result.Add((current, closed));
            current = [];
        }
        void Curve((float X, float Y) p0, (float X, float Y) c1, (float X, float Y) c2, (float X, float Y) p3)
        {
            for (var k = 1; k <= 32; k++)
            {
                var t = k / 32f;
                var u = 1 - t;
                current.Add((u * u * u * p0.X + 3 * u * u * t * c1.X + 3 * u * t * t * c2.X + t * t * t * p3.X,
                             u * u * u * p0.Y + 3 * u * u * t * c1.Y + 3 * u * t * t * c2.Y + t * t * t * p3.Y));
            }
        }

        while (i < tokens.Count)
        {
            if (char.IsLetter(tokens[i][0])) cmd = tokens[i++][0];
            var rel = char.IsLower(cmd);
            float ox = rel ? x : 0, oy = rel ? y : 0;
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    Flush(false);
                    (x, y) = (ox + Next(), oy + Next());
                    (sx, sy) = (x, y);
                    current.Add((x, y));
                    cmd = rel ? 'l' : 'L';   // further pairs are lines
                    lastControl = null;
                    break;
                case 'L':
                    (x, y) = (ox + Next(), oy + Next());
                    current.Add((x, y));
                    lastControl = null;
                    break;
                case 'H':
                    x = ox + Next();
                    current.Add((x, y));
                    lastControl = null;
                    break;
                case 'V':
                    y = (rel ? y : 0) + Next();
                    current.Add((x, y));
                    lastControl = null;
                    break;
                case 'C':
                {
                    var c1 = (ox + Next(), oy + Next());
                    var c2 = (ox + Next(), oy + Next());
                    var p = (ox + Next(), oy + Next());
                    if (current.Count == 0) current.Add((x, y));
                    Curve((x, y), c1, c2, p);
                    lastControl = c2;
                    (x, y) = p;
                    break;
                }
                case 'S':
                {
                    var c1 = lastControl is { } lc ? (2 * x - lc.X, 2 * y - lc.Y) : (x, y);
                    var c2 = (ox + Next(), oy + Next());
                    var p = (ox + Next(), oy + Next());
                    if (current.Count == 0) current.Add((x, y));
                    Curve((x, y), c1, c2, p);
                    lastControl = c2;
                    (x, y) = p;
                    break;
                }
                case 'Q' or 'T':
                {
                    var q = char.ToUpperInvariant(cmd) == 'Q' ? (ox + Next(), oy + Next())
                        : lastControl is { } lc ? (2 * x - lc.X, 2 * y - lc.Y) : (x, y);
                    var p = (ox + Next(), oy + Next());
                    if (current.Count == 0) current.Add((x, y));
                    Curve((x, y), (x + 2f / 3 * (q.Item1 - x), y + 2f / 3 * (q.Item2 - y)), (p.Item1 + 2f / 3 * (q.Item1 - p.Item1), p.Item2 + 2f / 3 * (q.Item2 - p.Item2)), p);
                    lastControl = q;
                    (x, y) = p;
                    break;
                }
                case 'A':
                {
                    float rx = MathF.Abs(Next()), ry = MathF.Abs(Next()), phi = Next(), large = Next(), sweep = Next();
                    var p = (X: ox + Next(), Y: oy + Next());
                    if (current.Count == 0) current.Add((x, y));
                    ArcTo(current, x, y, rx, ry, phi, large != 0, sweep != 0, p.X, p.Y);
                    (x, y) = p;
                    lastControl = null;
                    break;
                }
                case 'Z':
                    Flush(true);
                    (x, y) = (sx, sy);
                    lastControl = null;
                    break;
                default:
                    i++;
                    break;
            }
            if (float.IsNaN(x) || float.IsNaN(y)) break;   // numbers ran out: the rest of the path is not drawn
            if (char.ToUpperInvariant(cmd) == 'Z' && HasNumber()) cmd = 'L';
        }
        Flush(false);
        return result;
    }

    /// <summary>An SVG arc (endpoint form) flattened into points, after the conversion in the SVG spec, F.6.5.</summary>
    private static void ArcTo(List<(float X, float Y)> pts, float x1, float y1, float rx, float ry, float phiDeg, bool large, bool sweep, float x2, float y2)
    {
        if (rx == 0 || ry == 0) { pts.Add((x2, y2)); return; }
        var phi = phiDeg * MathF.PI / 180;
        var (cos, sin) = (MathF.Cos(phi), MathF.Sin(phi));
        var dx = (x1 - x2) / 2;
        var dy = (y1 - y2) / 2;
        var x1p = cos * dx + sin * dy;
        var y1p = -sin * dx + cos * dy;
        var lambda = x1p * x1p / (rx * rx) + y1p * y1p / (ry * ry);
        if (lambda > 1) { rx *= MathF.Sqrt(lambda); ry *= MathF.Sqrt(lambda); }
        var num = rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p;
        var den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
        var coef = (large == sweep ? -1 : 1) * MathF.Sqrt(MathF.Max(0, num / den));
        var cxp = coef * rx * y1p / ry;
        var cyp = -coef * ry * x1p / rx;
        var cx = cos * cxp - sin * cyp + (x1 + x2) / 2;
        var cy = sin * cxp + cos * cyp + (y1 + y2) / 2;
        static float Angle(float ux, float uy, float vx, float vy)
        {
            var a = MathF.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
            return a;
        }
        var t1 = Angle(1, 0, (x1p - cxp) / rx, (y1p - cyp) / ry);
        var dt = Angle((x1p - cxp) / rx, (y1p - cyp) / ry, (-x1p - cxp) / rx, (-y1p - cyp) / ry);
        if (!sweep && dt > 0) dt -= 2 * MathF.PI;
        else if (sweep && dt < 0) dt += 2 * MathF.PI;
        var segments = Math.Max(8, (int)MathF.Ceiling(MathF.Abs(dt) / (MathF.PI / 120)));   // 1.5° each: no facets on a wide arc
        for (var k = 1; k <= segments; k++)
        {
            var t = t1 + dt * k / segments;
            var (ex, ey) = (rx * MathF.Cos(t), ry * MathF.Sin(t));
            pts.Add((cos * ex - sin * ey + cx, sin * ex + cos * ey + cy));
        }
    }
}
