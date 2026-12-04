using System.Globalization;
using System.Text;
using Kakiwari.Layout;
using SkiaSharp;

namespace Kakiwari.Render;

/// <summary>
/// A slide as SVG, for the preview. Every run of text is placed where the layout measured it, in the same
/// family, with kerning off, so the browser draws the lines the layout broke, at the widths it measured.
/// </summary>
public static class SvgRenderer
{
    /// <param name="outlineText">
    /// Text as the outlines of its glyphs instead of <c>&lt;text&gt;</c>: for a file read on machines that may
    /// not have the faces (the HTML export). The words are kept in the SVG's aria-label for screen readers and search.
    /// </param>
    /// <param name="step">A step of a built slide (<see cref="SlideLayout.Steps"/>): its elements are drawn instead of the last picture.</param>
    /// <param name="wrap">Elements to put each in a group with these attributes (the HTML marks what comes in on a click, to move it).</param>
    public static string Render(SlideLayout slide, FontSet fonts, bool outlineText = false, int? step = null,
        IReadOnlyDictionary<Element, string>? wrap = null)
    {
        var sb = new StringBuilder();
        // The words go in aria-label, not a <title>: a browser shows an SVG's title as a tooltip wherever the
        // pointer rests, which would float over the slides while presenting.
        var label = "";
        if (outlineText)
        {
            var words = slide.Elements.OfType<TextBox>().Select(b => string.Join(" ", b.Lines.Select(l => string.Concat(l.Select(r => r.Text)))));
            label = $" role=\"img\" aria-label=\"{Escape(string.Join(" / ", words))}\"";
        }
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {SlideLayout.Width} {SlideLayout.Height}\" width=\"{SlideLayout.Width}\" height=\"{SlideLayout.Height}\" style=\"font-kerning:none;font-feature-settings:normal\"{label}>");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"{SlideLayout.Width}\" height=\"{SlideLayout.Height}\" fill=\"{slide.Background.Hex}\"/>");

        var gradients = 0;
        var elements = step is { } k && k < slide.Steps.Count ? slide.Steps[k] : slide.Elements;
        foreach (var e in elements)
        {
            var group = wrap is not null && wrap.TryGetValue(e, out var attributes) ? attributes : null;
            if (group is not null) sb.Append("<g ").Append(group).Append('>');
            Draw(sb, e, slide, fonts, outlineText, ref gradients);
            if (group is not null) sb.Append("</g>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static void Draw(StringBuilder sb, Element e, SlideLayout slide, FontSet fonts, bool outlineText, ref int gradients)
    {
        {
            switch (e)
            {
                case RectElement r:
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<rect x=\"{F(r.X)}\" y=\"{F(r.Y)}\" width=\"{F(r.W)}\" height=\"{F(r.H)}\" rx=\"{F(r.Radius)}\" fill=\"{r.Fill.Hex}\"/>");
                    break;
                case LineElement l:
                    var (x2, y2) = (l.X2, l.Y2);
                    if (l.Arrow)
                    {
                        var (head, sx, sy) = l.ArrowGeometry();
                        (x2, y2) = (sx, sy);
                        sb.Append(CultureInfo.InvariantCulture, $"<polygon points=\"{Points(head)}\" fill=\"{l.Stroke.Hex}\"/>");
                    }
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<line x1=\"{F(l.X1)}\" y1=\"{F(l.Y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\" stroke=\"{l.Stroke.Hex}\" stroke-width=\"{F(l.Width)}\"/>");
                    break;
                case PolygonElement p:
                    sb.Append(CultureInfo.InvariantCulture, $"<polygon points=\"{Points(p.Points)}\" fill=\"{p.Fill.Hex}\"/>");
                    break;
                case ShapeElement s:
                {
                    var (pts, heads) = s.WithArrows();
                    var d = "M" + string.Join(" L", pts.Select(q => $"{F(q.X)} {F(q.Y)}")) + (s.Closed ? " Z" : "");
                    var strokeRef = s.Stroke?.Hex ?? "none";
                    if (s.StrokeGradient is { } sg)
                    {
                        var sid = $"k{slide.Index}g{gradients++}";
                        var sstops = string.Concat(sg.Stops.Select(t => $"<stop offset=\"{F(t.Offset)}\" stop-color=\"{t.Color.Hex}\" stop-opacity=\"{F(t.Alpha)}\"/>"));
                        sb.Append(sg.Radial
                            ? $"<defs><radialGradient id=\"{sid}\" gradientUnits=\"userSpaceOnUse\" cx=\"{F(sg.X1)}\" cy=\"{F(sg.Y1)}\" r=\"{F(sg.R)}\">{sstops}</radialGradient></defs>"
                            : $"<defs><linearGradient id=\"{sid}\" gradientUnits=\"userSpaceOnUse\" x1=\"{F(sg.X1)}\" y1=\"{F(sg.Y1)}\" x2=\"{F(sg.X2)}\" y2=\"{F(sg.Y2)}\">{sstops}</linearGradient></defs>");
                        strokeRef = $"url(#{sid})";
                    }
                    var stroke = s.Stroke is { } && s.StrokeWidth > 0
                        ? $" stroke=\"{strokeRef}\" stroke-width=\"{F(s.StrokeWidth)}\" stroke-linejoin=\"round\"{(s.Dashed ? $" stroke-dasharray=\"{F(s.StrokeWidth * 3)} {F(s.StrokeWidth * 2)}\"" : "")}"
                        : "";
                    var opacity = s.Opacity < 1 ? $" opacity=\"{F(s.Opacity)}\"" : "";
                    var fillRef = s.Fill is { } f ? f.Hex : "none";
                    if (s.Gradient is { } g)
                    {
                        var gid = $"k{slide.Index}g{gradients++}";
                        var stops = string.Concat(g.Stops.Select(t => $"<stop offset=\"{F(t.Offset)}\" stop-color=\"{t.Color.Hex}\" stop-opacity=\"{F(t.Alpha)}\"/>"));
                        sb.Append(g.Radial
                            ? $"<defs><radialGradient id=\"{gid}\" gradientUnits=\"userSpaceOnUse\" cx=\"{F(g.X1)}\" cy=\"{F(g.Y1)}\" r=\"{F(g.R)}\">{stops}</radialGradient></defs>"
                            : $"<defs><linearGradient id=\"{gid}\" gradientUnits=\"userSpaceOnUse\" x1=\"{F(g.X1)}\" y1=\"{F(g.Y1)}\" x2=\"{F(g.X2)}\" y2=\"{F(g.Y2)}\">{stops}</linearGradient></defs>");
                        fillRef = $"url(#{gid})";
                    }
                    sb.Append(CultureInfo.InvariantCulture, $"<path d=\"{d}\" fill=\"{fillRef}\"{stroke}{opacity}/>");
                    foreach (var head in heads)
                        sb.Append(CultureInfo.InvariantCulture, $"<polygon points=\"{Points(head)}\" fill=\"{(s.StrokeGradient is { } hg ? hg.Stops[^1].Color : s.Stroke!.Value).Hex}\"{opacity}/>");
                    break;
                }
                case EllipseElement c:
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<circle cx=\"{F(c.Cx)}\" cy=\"{F(c.Cy)}\" r=\"{F(c.R)}\" fill=\"{c.Fill.Hex}\"{(c.Alpha < 1 ? $" fill-opacity=\"{F(c.Alpha)}\"" : "")}/>");
                    break;
                case TextElement t when outlineText:
                    var gx = t.X;
                    foreach (var (face, part) in fonts.Segments(t.Face, t.Text))
                    {
                        using var paint = new SKPaint { Typeface = fonts.Face(face), TextSize = t.Size, IsAntialias = true };
                        using var outline = paint.GetTextPath(part, gx, t.Baseline);
                        var data = outline.ToSvgPathData();
                        if (data.Length > 0) sb.Append(CultureInfo.InvariantCulture, $"<path d=\"{data}\" fill=\"{t.Fill.Hex}\"/>");
                        gx += fonts.Measure(face, t.Size, part);
                    }
                    break;
                case TextElement t:
                    // A face without a glyph falls back to the body face, as FontSet.Segments measured it.
                    var family = t.Face is FaceKind.Mono or FaceKind.Head
                        ? $"{Escape(fonts.Family(t.Face))}','{Escape(fonts.SansFamily)}"
                        : Escape(fonts.SansFamily);
                    var weight = t.Face is FaceKind.Bold or FaceKind.Head ? 700 : 400;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<text x=\"{F(t.X)}\" y=\"{F(t.Baseline)}\" font-family=\"'{family}'\" font-size=\"{F(t.Size)}\" font-weight=\"{weight}\" fill=\"{t.Fill.Hex}\" xml:space=\"preserve\">{Escape(t.Text)}</text>");
                    break;
                case ImageElement i:
                    var href = $"data:{i.Image.MediaType};base64,{Convert.ToBase64String(i.Image.Data)}";
                    if (i.Crop is var (cx, cy, cw, ch))
                    {
                        // The crop as a viewport onto the whole picture: exactly what Skia's source rectangle draws.
                        sb.Append(CultureInfo.InvariantCulture,
                            $"<svg x=\"{F(i.X)}\" y=\"{F(i.Y)}\" width=\"{F(i.W)}\" height=\"{F(i.H)}\" viewBox=\"{F(cx)} {F(cy)} {F(cw)} {F(ch)}\" preserveAspectRatio=\"none\"><image width=\"{i.Image.Width}\" height=\"{i.Image.Height}\" href=\"{href}\"/></svg>");
                    }
                    else
                    {
                        sb.Append(CultureInfo.InvariantCulture,
                            $"<image x=\"{F(i.X)}\" y=\"{F(i.Y)}\" width=\"{F(i.W)}\" height=\"{F(i.H)}\" preserveAspectRatio=\"none\" href=\"{href}\"/>");
                    }
                    break;
                case GradientElement g:
                    // Ids carry the slide's index: the preview puts every slide's SVG in one document.
                    var id = $"k{slide.Index}g{gradients++}";
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<defs><linearGradient id=\"{id}\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"{g.Color.Hex}\" stop-opacity=\"{F(g.AlphaTop)}\"/><stop offset=\"1\" stop-color=\"{g.Color.Hex}\" stop-opacity=\"{F(g.AlphaBottom)}\"/></linearGradient></defs>");
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<rect x=\"{F(g.X)}\" y=\"{F(g.Y)}\" width=\"{F(g.W)}\" height=\"{F(g.H)}\" fill=\"url(#{id})\"/>");
                    break;
            }
        }
    }

    private static string Points(IEnumerable<(float X, float Y)> points) => string.Join(" ", points.Select(p => $"{F(p.X)},{F(p.Y)}"));

    private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
