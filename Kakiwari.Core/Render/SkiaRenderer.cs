using Kakiwari.Language;
using Kakiwari.Layout;
using SkiaSharp;

namespace Kakiwari.Render;

/// <summary>PNG, PDF and the contact sheet, painted from the same layout as the SVG.</summary>
public static class SkiaRenderer
{
    /// <param name="step">A step of a built slide: its elements are painted instead of the last picture.</param>
    public static void Paint(SKCanvas canvas, SlideLayout slide, FontSet fonts, int? step = null)
    {
        using var paint = new SKPaint { IsAntialias = true };
        paint.Color = Color(slide.Background);
        canvas.DrawRect(0, 0, SlideLayout.Width, SlideLayout.Height, paint);

        var elements = step is { } n && n < slide.Steps.Count ? slide.Steps[n] : slide.Elements;
        foreach (var e in elements) PaintElement(canvas, e, fonts, paint);
    }

    private static void PaintElement(SKCanvas canvas, Element e, FontSet fonts, SKPaint paint)
    {
        {
            switch (e)
            {
                case RectElement r:
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = Color(r.Fill);
                    if (r.Radius > 0) canvas.DrawRoundRect(r.X, r.Y, r.W, r.H, r.Radius, r.Radius, paint);
                    else canvas.DrawRect(r.X, r.Y, r.W, r.H, paint);
                    break;
                case LineElement l:
                    var (x2, y2) = (l.X2, l.Y2);
                    paint.Color = Color(l.Stroke);
                    if (l.Arrow)
                    {
                        var (head, sx, sy) = l.ArrowGeometry();
                        (x2, y2) = (sx, sy);
                        paint.Style = SKPaintStyle.Fill;
                        using (var arrow = Polygon(head)) canvas.DrawPath(arrow, paint);
                    }
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = l.Width;
                    canvas.DrawLine(l.X1, l.Y1, x2, y2, paint);
                    paint.Style = SKPaintStyle.Fill;
                    break;
                case PolygonElement p:
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = Color(p.Fill);
                    using (var polygon = Polygon(p.Points)) canvas.DrawPath(polygon, paint);
                    break;
                case ShapeElement s:
                {
                    var (pts, heads) = s.WithArrows();
                    var alpha = (byte)Math.Round(s.Opacity * 255);
                    using var path = new SKPath();
                    path.MoveTo(pts[0].X, pts[0].Y);
                    foreach (var q in pts.Skip(1)) path.LineTo(q.X, q.Y);
                    if (s.Closed) path.Close();
                    if (s.Fill is { } fill)
                    {
                        paint.Style = SKPaintStyle.Fill;
                        paint.Color = Color(fill).WithAlpha(alpha);
                        using var shader = s.Gradient is { } g ? Shader(g, s.Opacity) : null;
                        paint.Shader = shader;
                        canvas.DrawPath(path, paint);
                        paint.Shader = null;
                    }
                    if (s.Stroke is { } stroke && s.StrokeWidth > 0)
                    {
                        paint.Style = SKPaintStyle.Stroke;
                        paint.StrokeWidth = s.StrokeWidth;
                        paint.StrokeJoin = SKStrokeJoin.Round;
                        paint.Color = Color(stroke).WithAlpha(alpha);
                        using var dash = s.Dashed ? SKPathEffect.CreateDash([s.StrokeWidth * 3, s.StrokeWidth * 2], 0) : null;
                        paint.PathEffect = dash;
                        using var strokeShader = s.StrokeGradient is { } sg ? Shader(sg, s.Opacity) : null;
                        paint.Shader = strokeShader;
                        canvas.DrawPath(path, paint);
                        paint.Shader = null;
                        paint.PathEffect = null;
                        if (s.StrokeGradient is { } hg) paint.Color = Color(hg.Stops[^1].Color).WithAlpha(alpha);
                        paint.Style = SKPaintStyle.Fill;
                        foreach (var head in heads)
                            using (var h = Polygon(head)) canvas.DrawPath(h, paint);
                    }
                    paint.Style = SKPaintStyle.Fill;
                    break;
                }
                case EllipseElement c:
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = Color(c.Fill).WithAlpha((byte)Math.Round(c.Alpha * 255));
                    canvas.DrawCircle(c.Cx, c.Cy, c.R, paint);
                    break;
                case TextElement t:
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = Color(t.Fill);
                    var x = t.X;
                    foreach (var (face, part) in fonts.Segments(t.Face, t.Text))
                    {
                        using var font = new SKFont(fonts.Face(face), t.Size);
                        canvas.DrawText(part, x, t.Baseline, font, paint);
                        x += fonts.Measure(face, t.Size, part);
                    }
                    break;
                case ImageElement i:
                    using (var image = SKImage.FromEncodedData(i.Image.Data))
                    {
                        if (image is null) break;
                        var dest = SKRect.Create(i.X, i.Y, i.W, i.H);
                        using var sampling = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
                        if (i.Crop is var (cx, cy, cw, ch)) canvas.DrawImage(image, SKRect.Create(cx, cy, cw, ch), dest, sampling);
                        else canvas.DrawImage(image, dest, sampling);
                    }
                    break;
                case GradientElement g:
                    using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, g.Y), new SKPoint(0, g.Y + g.H),
                               [Color(g.Color).WithAlpha((byte)(g.AlphaTop * 255)), Color(g.Color).WithAlpha((byte)(g.AlphaBottom * 255))],
                               SKShaderTileMode.Clamp))
                    using (var fill = new SKPaint { Shader = shader, IsAntialias = true })
                    {
                        canvas.DrawRect(g.X, g.Y, g.W, g.H, fill);
                    }
                    break;
            }
        }
    }

    public static byte[] Png(SlideLayout slide, FontSet fonts, float scale = 1, int? step = null)
    {
        var info = new SKImageInfo((int)(SlideLayout.Width * scale), (int)(SlideLayout.Height * scale));
        using var surface = SKSurface.Create(info);
        surface.Canvas.Scale(scale);
        Paint(surface.Canvas, slide, fonts, step);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static void Pdf(IReadOnlyList<SlideLayout> slides, FontSet fonts, Stream output)
    {
        using var document = SKDocument.CreatePdf(output);
        const float scale = 0.5f; // 960 × 540 pt pages
        foreach (var slide in slides)
        {
            var canvas = document.BeginPage(SlideLayout.Width * scale, SlideLayout.Height * scale);
            canvas.Scale(scale);
            Paint(canvas, slide, fonts);
            document.EndPage();
        }
        document.Close();
    }

    /// <summary>
    /// Every slide on one image, numbered, with a red mark on any slide that has an error: the whole deck
    /// at a glance, which is how its author (an AI looking at one picture) checks rhythm and balance.
    /// </summary>
    public static byte[] ContactSheet(IReadOnlyList<SlideLayout> slides, FontSet fonts, int columns = 4, float thumb = 0.25f)
    {
        const float gap = 24, label = 36;
        var tw = SlideLayout.Width * thumb;
        var th = SlideLayout.Height * thumb;
        var rows = Math.Max(1, (slides.Count + columns - 1) / columns);
        var width = (int)(gap + columns * (tw + gap));
        var height = (int)(gap + rows * (th + label + gap));

        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0x30, 0x33, 0x38));
        using var text = new SKFont(fonts.Regular, 22);
        using var paint = new SKPaint { IsAntialias = true };

        for (var i = 0; i < slides.Count; i++)
        {
            var x = gap + (i % columns) * (tw + gap);
            var y = gap + (i / columns) * (th + label + gap);
            canvas.Save();
            canvas.Translate(x, y + label);
            canvas.Scale(thumb);
            canvas.ClipRect(SKRect.Create(SlideLayout.Width, SlideLayout.Height));
            Paint(canvas, slides[i], fonts);
            if (slides[i].Skipped)
            {
                // Kept in the deck, out of the talk: faint, like a hidden slide in PowerPoint.
                paint.Color = new SKColor(0x30, 0x33, 0x38, 0xB0);
                canvas.DrawRect(0, 0, SlideLayout.Width, SlideLayout.Height, paint);
            }
            canvas.Restore();

            var errors = slides[i].Diagnostics.Count(d => d.Severity == Severity.Error);
            var warnings = slides[i].Diagnostics.Count(d => d.Severity == Severity.Warning);
            var head = slides[i].Handout ? $"{i + 1}  handout" : slides[i].Skipped ? $"{i + 1}  skip" : $"{i + 1}";
            paint.Color = new SKColor(0xE6, 0xE6, 0xE6);
            canvas.DrawText(head, x, y + 26, text, paint);
            if (errors + warnings > 0)
            {
                paint.Color = errors > 0 ? new SKColor(0xF2, 0x5C, 0x54) : new SKColor(0xF2, 0xB1, 0x34);
                canvas.DrawText(errors > 0 ? $"{errors} error{(errors > 1 ? "s" : "")}" : $"{warnings} warning{(warnings > 1 ? "s" : "")}",
                    x + 24 + fonts.Measure(FaceKind.Regular, 22, head), y + 26,text, paint);
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 4;
                canvas.DrawRect(x - 2, y + label - 2, tw + 4, th + 4, paint);
                paint.Style = SKPaintStyle.Fill;
            }
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKPath Polygon(IReadOnlyList<(float X, float Y)> points)
    {
        var path = new SKPath();
        path.MoveTo(points[0].X, points[0].Y);
        for (var i = 1; i < points.Count; i++) path.LineTo(points[i].X, points[i].Y);
        path.Close();
        return path;
    }

    private static SKColor Color(Rgb c) => new(c.R, c.G, c.B);

    private static SKShader Shader(Gradient g, float opacity)
    {
        var colors = g.Stops.Select(s => Color(s.Color).WithAlpha((byte)Math.Round(s.Alpha * opacity * 255))).ToArray();
        var positions = g.Stops.Select(s => s.Offset).ToArray();
        return g.Radial
            ? SKShader.CreateRadialGradient(new SKPoint(g.X1, g.Y1), Math.Max(0.5f, g.R), colors, positions, SKShaderTileMode.Clamp)
            : SKShader.CreateLinearGradient(new SKPoint(g.X1, g.Y1), new SKPoint(g.X2, g.Y2), colors, positions, SKShaderTileMode.Clamp);
    }
}
