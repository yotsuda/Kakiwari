using System.Globalization;
using System.Security;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using Kakiwari.Language;
using Kakiwari.Layout;
using SkiaSharp;

namespace Kakiwari.Render;

/// <summary>
/// The deck as an editable PowerPoint file. Every element of the layout becomes a native shape: boxes,
/// circles, polygons and arrows as shapes, pictures with their crop, and each block of text as one text
/// box holding the layout's own line breaks, line height and faces, so a person can open it in
/// PowerPoint and go on editing. Speaker notes come from each slide's <c>note</c>.
/// The package is made with the Open XML SDK; each part's XML is written here.
/// </summary>
public static class PptxWriter
{
    /// <summary>EMU per layout pixel: the 1920 px canvas is PowerPoint's 13.333 in (12,192,000 EMU) slide.</summary>
    private const long Emu = 6350;
    private const long SlideCx = 12192000, SlideCy = 6858000;

    private const string NsA = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsP = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly string Ns = $"xmlns:a=\"{NsA}\" xmlns:r=\"{NsR}\" xmlns:p=\"{NsP}\"";

    public static void Write(Compilation compilation, Stream output)
    {
        using var document = PresentationDocument.Create(output, PresentationDocumentType.Presentation);
        var deck = compilation.Deck;
        var fonts = compilation.Fonts;
        document.PackageProperties.Title = deck.Title;
        document.PackageProperties.Creator = "Kakiwari";

        // The deck's colors are the theme's: written as references to it, so that a change of the theme's colors in
        // PowerPoint (Design, Variants) repaints the slides, as it does a deck made there.
        _scheme = SchemeOf(deck.Theme);
        var presentation = document.AddPresentationPart();
        var master = presentation.AddNewPart<SlideMasterPart>();
        var theme = master.AddNewPart<ThemePart>();
        Feed(theme, ThemeXml(deck.Theme, fonts));
        presentation.AddPart(theme);
        var layout = master.AddNewPart<SlideLayoutPart>();
        layout.AddPart(master);
        Feed(layout, $"<p:sldLayout {Ns} preserve=\"1\"><p:cSld name=\"Kakiwari\">{EmptyTree}</p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
        var layouts = new List<SlideLayoutPart> { layout };
        // The theme's backdrops become layouts, one for each backdrop on its ground (the cover's, a divider's …),
        // so that PowerPoint shows them as the theme's and a slide made there can take one. A slide drawn on one
        // leaves its backdrop and its ground to the layout.
        var byBackdrop = new Dictionary<string, SlideLayoutPart>();
        var keyShapes = new Shapes(fonts, layout);
        SlideLayoutPart? LayoutOf(SlideLayout slide, string role)
        {
            if (slide.Backdrop == 0) return null;
            var backdrop = slide.Elements.Take(slide.Backdrop).ToList();
            var key = Hex(slide.Background) + string.Concat(backdrop.Select(e => keyShapes.Xml(e, 0)));
            if (byBackdrop.TryGetValue(key, out var found)) return found;
            var part = master.AddNewPart<SlideLayoutPart>();
            part.AddPart(master);
            var shapes = new Shapes(fonts, part);
            foreach (var e in backdrop) shapes.Add(e);
            var name = byBackdrop.Values.Count(v => v.Annotation<string>() == role) is var n and > 0 ? $"{role} {n + 1}" : role;
            part.AddAnnotation(role);
            Feed(part, $"<p:sldLayout {Ns} preserve=\"1\"><p:cSld name=\"Kakiwari {Escape(name)}\"><p:bg><p:bgPr>{Solid(slide.Background)}<a:effectLst/></p:bgPr></p:bg>"
                + EmptyTree.Replace("</p:spTree>", shapes + "</p:spTree>") + "</p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>");
            byBackdrop[key] = part;
            layouts.Add(part);
            return part;
        }

        var notesMaster = presentation.AddNewPart<NotesMasterPart>();
        var notesTheme = notesMaster.AddNewPart<ThemePart>();
        Feed(notesTheme, ThemeXml(deck.Theme, fonts));
        Feed(notesMaster, $"<p:notesMaster {Ns}><p:cSld>{EmptyTree}</p:cSld>{ColorMap}</p:notesMaster>");

        var slideIds = new StringBuilder();
        for (var i = 0; i < compilation.Slides.Count; i++)
        {
            var slidePart = presentation.AddNewPart<SlidePart>();
            var role = deck.Slides[i].Kind.Name is "cover" or "divider" or "closing" ? deck.Slides[i].Kind.Name : "base";
            var own = LayoutOf(compilation.Slides[i], role);
            slidePart.AddPart(own ?? layout);
            Feed(slidePart, SlideXml(compilation.Slides[i], fonts, slidePart, deck.Theme.Motion, own is not null));

            if (deck.Slides[i].Field("note") is { } note)
            {
                var notes = slidePart.AddNewPart<NotesSlidePart>();
                notes.AddPart(notesMaster);
                notes.AddPart(slidePart);
                Feed(notes, NotesXml(note.Plain, fonts));
            }
            slideIds.Append(CultureInfo.InvariantCulture, $"<p:sldId id=\"{256 + i}\" r:id=\"{presentation.GetIdOfPart(slidePart)}\"/>");
        }

        Feed(master, $"<p:sldMaster {Ns}><p:cSld>{EmptyTree}</p:cSld>{ColorMap}<p:sldLayoutIdLst>"
            + string.Concat(layouts.Select((l, k) => $"<p:sldLayoutId id=\"{2147483649L + k}\" r:id=\"{master.GetIdOfPart(l)}\"/>"))
            + "</p:sldLayoutIdLst></p:sldMaster>");

        Feed(presentation, $"<p:presentation {Ns} saveSubsetFonts=\"1\">"
            + $"<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"{presentation.GetIdOfPart(master)}\"/></p:sldMasterIdLst>"
            + $"<p:notesMasterIdLst><p:notesMasterId r:id=\"{presentation.GetIdOfPart(notesMaster)}\"/></p:notesMasterIdLst>"
            + $"<p:sldIdLst>{slideIds}</p:sldIdLst>"
            + $"<p:sldSz cx=\"{SlideCx}\" cy=\"{SlideCy}\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/>"
            + SectionsXml(compilation)
            + "</p:presentation>");
    }

    /// <summary>
    /// The deck's sections as PowerPoint's (the slide sorter groups the slides under their titles). Slides
    /// before the first section go under the deck's title, since PowerPoint puts every slide in a section
    /// once there is one.
    /// </summary>
    private static string SectionsXml(Compilation compilation)
    {
        var deck = compilation.Deck;
        if (deck.Sections.Count == 0) return "";
        var sb = new StringBuilder("<p:extLst><p:ext uri=\"{521415D9-36F7-43E2-AB2F-B90AF26B5E84}\">"
            + "<p14:sectionLst xmlns:p14=\"http://schemas.microsoft.com/office/powerpoint/2010/main\">");
        var groups = deck.Slides.Select((s, i) => (s.Section, Id: 256 + i)).GroupBy(t => t.Section).ToList();
        for (var g = 0; g < groups.Count; g++)
        {
            var name = groups[g].Key?.Title ?? (deck.Title.Length > 0 ? deck.Title : "Kakiwari");
            sb.Append(CultureInfo.InvariantCulture, $"<p14:section name=\"{System.Security.SecurityElement.Escape(name)}\" id=\"{{{g + 1:X8}-0000-4000-8000-000000000000}}\"><p14:sldIdLst>");
            foreach (var (_, id) in groups[g]) sb.Append(CultureInfo.InvariantCulture, $"<p14:sldId id=\"{id}\"/>");
            sb.Append("</p14:sldIdLst></p14:section>");
        }
        return sb.Append("</p14:sectionLst></p:ext></p:extLst>").ToString();
    }

    private const string EmptyTree =
        "<p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>"
        + "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr></p:spTree>";

    private const string ColorMap =
        "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" "
        + "accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>";

    // ---- a slide --------------------------------------------------------------------------------

    private sealed class Shapes(FontSet fonts, OpenXmlPart part)
    {
        private StringBuilder _xml = new();
        private readonly Dictionary<string, string> _images = [];
        private int _id = 2;

        public override string ToString() => _xml.ToString();

        /// <summary>One element as one shape's XML, with the given shape id; empty for an element that makes no shape of its own (a run inside a text box).</summary>
        public string Xml(Element e, int id)
        {
            var (saved, savedId) = (_xml, _id);
            (_xml, _id) = (new StringBuilder(), id);
            Add(e);
            var xml = _xml.ToString();
            (_xml, _id) = (saved, savedId);
            return xml;
        }

        public void Add(Element e)
        {
            switch (e)
            {
                case RectElement r:
                    var geometry = r.Radius > 0
                        ? $"<a:prstGeom prst=\"roundRect\"><a:avLst><a:gd name=\"adj\" fmla=\"val {(long)(r.Radius / MathF.Max(1, MathF.Min(r.W, r.H)) * 100000)}\"/></a:avLst></a:prstGeom>"
                        : "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>";
                    Shape("Rectangle", r.X, r.Y, r.W, r.H, geometry + Solid(r.Fill) + "<a:ln><a:noFill/></a:ln>");
                    break;

                case GradientElement g:
                    var stops = $"<a:gs pos=\"0\">{Color(g.Color, g.AlphaTop)}</a:gs><a:gs pos=\"100000\">{Color(g.Color, g.AlphaBottom)}</a:gs>";
                    Shape("Scrim", g.X, g.Y, g.W, g.H, "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>"
                        + $"<a:gradFill rotWithShape=\"1\"><a:gsLst>{stops}</a:gsLst><a:lin ang=\"5400000\" scaled=\"0\"/></a:gradFill><a:ln><a:noFill/></a:ln>");
                    break;

                case EllipseElement c:
                    Shape("Oval", c.Cx - c.R, c.Cy - c.R, 2 * c.R, 2 * c.R,
                        "<a:prstGeom prst=\"ellipse\"><a:avLst/></a:prstGeom>"
                        + (c.Alpha < 1 ? $"<a:solidFill>{Color(c.Fill, c.Alpha)}</a:solidFill>" : Solid(c.Fill)) + "<a:ln><a:noFill/></a:ln>");
                    break;

                case PolygonElement p:
                    Polygon(p);
                    break;

                case ShapeElement s:
                    Freeform(s);
                    break;

                case LineElement l:
                    Line(l);
                    break;

                case ImageElement i:
                    Picture(i);
                    break;

                case TextBox t:
                    Text(t);
                    break;

                case TextElement { Boxed: false } t:
                    // A run with no box of its own (a page number, a code line): one box, one line.
                    var lineHeight = t.Size * 1.25f;
                    var top = t.Baseline - (lineHeight - t.Size) / 2 - t.Size * 0.88f;
                    Text(new TextBox(t.X, top, fonts.Measure(t.Face, t.Size, t.Text), lineHeight, t.Size, false, [[new TextRun(t.Text, t.Face, t.Fill)]]));
                    break;
            }
        }

        private void Shape(string name, float x, float y, float w, float h, string properties, string body = "", bool textBox = false)
        {
            var id = _id++;
            _xml.Append(CultureInfo.InvariantCulture,
                $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name} {id}\"/><p:cNvSpPr{(textBox ? " txBox=\"1\"" : "")}/><p:nvPr/></p:nvSpPr>"
                + $"<p:spPr>{Xfrm(x, y, w, h)}{properties}</p:spPr>{body}</p:sp>");
        }

        private void Polygon(PolygonElement p)
        {
            var (minX, minY) = (p.Points.Min(q => q.X), p.Points.Min(q => q.Y));
            var (w, h) = (p.Points.Max(q => q.X) - minX, p.Points.Max(q => q.Y) - minY);
            var (cw, ch) = (E(w), E(h));
            var path = new StringBuilder();
            for (var k = 0; k < p.Points.Count; k++)
            {
                var pt = $"<a:pt x=\"{E(p.Points[k].X - minX)}\" y=\"{E(p.Points[k].Y - minY)}\"/>";
                path.Append(k == 0 ? $"<a:moveTo>{pt}</a:moveTo>" : $"<a:lnTo>{pt}</a:lnTo>");
            }
            Shape("Freeform", minX, minY, w, h,
                "<a:custGeom><a:avLst/><a:gdLst/><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"r\" b=\"b\"/>"
                + $"<a:pathLst><a:path w=\"{cw}\" h=\"{ch}\">{path}<a:close/></a:path></a:pathLst></a:custGeom>"
                + Solid(p.Fill) + "<a:ln><a:noFill/></a:ln>");
        }

        /// <summary>
        /// A gradient as PowerPoint draws one. A linear gradient spans the shape's box along its angle, so each
        /// stop is moved to where it falls between the box's first and last corner along the gradient's line.
        /// A radial one is a circle path from its center (`fillToRect`), its stops scaled from the gradient's
        /// radius to the farthest corner, where PowerPoint ends it.
        /// </summary>
        private static string GradientFill(Gradient g, float minX, float minY, float w, float h, float opacity)
        {
            var corners = new[] { (minX, minY), (minX + w, minY), (minX, minY + h), (minX + w, minY + h) };
            List<(float Pos, Rgb Color, float Alpha)> stops;
            string shade;
            if (g.Radial)
            {
                var reach = corners.Max(c => MathF.Sqrt(MathF.Pow(c.Item1 - g.X1, 2) + MathF.Pow(c.Item2 - g.Y1, 2)));
                var k = reach > 0 ? g.R / reach : 1;
                stops = g.Stops.Select(s => (Math.Clamp(s.Offset * k, 0, 1), s.Color, s.Alpha)).ToList();
                if (k < 1) stops.Add((1, g.Stops[^1].Color, g.Stops[^1].Alpha));
                long P(float v) => (long)Math.Round(Math.Clamp(v, 0, 1) * 100000);
                var (l, t) = ((g.X1 - minX) / w, (g.Y1 - minY) / h);
                shade = $"<a:path path=\"circle\"><a:fillToRect l=\"{P(l)}\" t=\"{P(t)}\" r=\"{P(1 - l)}\" b=\"{P(1 - t)}\"/></a:path>";
            }
            else
            {
                var (dx, dy) = (g.X2 - g.X1, g.Y2 - g.Y1);
                var length = MathF.Max(1e-3f, MathF.Sqrt(dx * dx + dy * dy));
                var (ux, uy) = (dx / length, dy / length);
                var along = corners.Select(c => ((c.Item1 - g.X1) * ux + (c.Item2 - g.Y1) * uy) / length).ToList();
                var (lo, hi) = (along.Min(), along.Max());
                var span = MathF.Max(1e-3f, hi - lo);
                stops = g.Stops.Select(s => (Math.Clamp((s.Offset - lo) / span, 0, 1), s.Color, s.Alpha)).ToList();
                var angle = (MathF.Atan2(dy, dx) * 180 / MathF.PI + 360) % 360;
                shade = $"<a:lin ang=\"{(long)Math.Round(angle * 60000)}\" scaled=\"0\"/>";
            }
            var list = string.Concat(stops.Select(s => $"<a:gs pos=\"{(long)Math.Round(s.Pos * 100000)}\">{Color(s.Color, s.Alpha * opacity)}</a:gs>"));
            return $"<a:gradFill rotWithShape=\"1\"><a:gsLst>{list}</a:gsLst>{shade}</a:gradFill>";
        }

        /// <summary>A drawing's shape as a freeform PowerPoint can edit: its outline, fill, line, dashes and arrowheads.</summary>
        private void Freeform(ShapeElement s)
        {
            var (minX, minY) = (s.Points.Min(q => q.X), s.Points.Min(q => q.Y));
            var (w, h) = (MathF.Max(0.01f, s.Points.Max(q => q.X) - minX), MathF.Max(0.01f, s.Points.Max(q => q.Y) - minY));
            var path = new StringBuilder();
            for (var k = 0; k < s.Points.Count; k++)
            {
                var pt = $"<a:pt x=\"{E(s.Points[k].X - minX)}\" y=\"{E(s.Points[k].Y - minY)}\"/>";
                path.Append(k == 0 ? $"<a:moveTo>{pt}</a:moveTo>" : $"<a:lnTo>{pt}</a:lnTo>");
            }
            if (s.Closed) path.Append("<a:close/>");
            string Fill(Rgb c) => s.Opacity < 1 ? $"<a:solidFill>{Color(c, s.Opacity)}</a:solidFill>" : Solid(c);
            // A gradient: PowerPoint lays a linear one across the shape's box, so the stops are moved to where
            // they fall along that box; a radial one is a path gradient from its center.
            var fill = s.Gradient is { } g ? GradientFill(g, minX, minY, w, h, s.Opacity) : s.Fill is { } f ? Fill(f) : "<a:noFill/>";
            var line = s.Stroke is { } stroke && s.StrokeWidth > 0
                ? $"<a:ln w=\"{E(s.StrokeWidth)}\">{(s.StrokeGradient is { } sg ? GradientFill(sg, minX, minY, w, h, s.Opacity) : Fill(stroke))}{(s.Dashed ? "<a:prstDash val=\"dash\"/>" : "")}<a:round/>"
                  + (s.ArrowStart ? "<a:headEnd type=\"triangle\" w=\"med\" len=\"med\"/>" : "")
                  + (s.ArrowEnd ? "<a:tailEnd type=\"triangle\" w=\"med\" len=\"med\"/>" : "") + "</a:ln>"
                : "<a:ln><a:noFill/></a:ln>";
            Shape("Freeform", minX, minY, w, h,
                "<a:custGeom><a:avLst/><a:gdLst/><a:ahLst/><a:cxnLst/><a:rect l=\"0\" t=\"0\" r=\"r\" b=\"b\"/>"
                + $"<a:pathLst><a:path w=\"{Math.Max(1, E(w))}\" h=\"{Math.Max(1, E(h))}\"{(s.Closed && s.Fill is not null ? "" : " fill=\"none\"")}>{path}</a:path></a:pathLst></a:custGeom>"
                + fill + line);
        }

        private void Line(LineElement l)
        {
            var id = _id++;
            var flip = (l.X2 < l.X1 ? " flipH=\"1\"" : "") + (l.Y2 < l.Y1 ? " flipV=\"1\"" : "");
            var (x, y) = (MathF.Min(l.X1, l.X2), MathF.Min(l.Y1, l.Y2));
            var (w, h) = (MathF.Abs(l.X2 - l.X1), MathF.Abs(l.Y2 - l.Y1));
            var arrow = l.Arrow ? "<a:tailEnd type=\"triangle\" w=\"med\" len=\"med\"/>" : "";
            _xml.Append(CultureInfo.InvariantCulture,
                $"<p:cxnSp><p:nvCxnSpPr><p:cNvPr id=\"{id}\" name=\"Line {id}\"/><p:cNvCxnSpPr/><p:nvPr/></p:nvCxnSpPr>"
                + $"<p:spPr><a:xfrm{flip}><a:off x=\"{E(x)}\" y=\"{E(y)}\"/><a:ext cx=\"{E(w)}\" cy=\"{E(h)}\"/></a:xfrm>"
                + $"<a:prstGeom prst=\"line\"><a:avLst/></a:prstGeom><a:ln w=\"{E(l.Width)}\">{Solid(l.Stroke)}{arrow}</a:ln></p:spPr></p:cxnSp>");
        }

        private void Picture(ImageElement i)
        {
            if (!_images.TryGetValue(i.Image.Path, out var rel))
            {
                var (data, type) = i.Image.MediaType switch
                {
                    "image/jpeg" => (i.Image.Data, ImagePartType.Jpeg),
                    "image/png" => (i.Image.Data, ImagePartType.Png),
                    _ => (ToPng(i.Image.Data), ImagePartType.Png), // WebP, GIF: PowerPoint is safest with PNG
                };
                var image = part switch
                {
                    SlidePart slide => slide.AddImagePart(type),
                    SlideLayoutPart layout => layout.AddImagePart(type),
                    _ => throw new InvalidOperationException("Images go on a slide or a layout."),
                };
                using (var s = new MemoryStream(data)) image.FeedData(s);
                rel = part.GetIdOfPart(image);
                _images[i.Image.Path] = rel;
            }
            var crop = "";
            if (i.Crop is var (cx, cy, cw, ch))
            {
                long P(float v) => (long)Math.Round(v * 100000);
                var (iw, ih) = ((float)i.Image.Width, (float)i.Image.Height);
                crop = $"<a:srcRect l=\"{P(cx / iw)}\" t=\"{P(cy / ih)}\" r=\"{P((iw - cx - cw) / iw)}\" b=\"{P((ih - cy - ch) / ih)}\"/>";
            }
            var id = _id++;
            _xml.Append(
                $"<p:pic><p:nvPicPr><p:cNvPr id=\"{id}\" name=\"Picture {id}\" descr=\"{Escape(Path.GetFileName(i.Image.Path))}\"/>"
                + "<p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>"
                + $"<p:blipFill><a:blip r:embed=\"{rel}\"/>{crop}<a:stretch><a:fillRect/></a:stretch></p:blipFill>"
                + $"<p:spPr>{Xfrm(i.X, i.Y, i.W, i.H)}<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></p:spPr></p:pic>");
        }

        /// <summary>
        /// One text box per block: the layout's lines as line breaks inside one paragraph, the layout's
        /// line height as exact spacing. Wrapping stays on so that edited text reflows; the box gets a
        /// little slack so PowerPoint's own metrics never wrap a line the layout kept whole.
        /// </summary>
        private void Text(TextBox t)
        {
            var slack = t.W * 0.04f + t.Size * 0.5f;
            var (x, w) = t.Center ? (t.X - slack / 2, t.W + slack) : (t.X, t.W + slack);
            var h = t.Lines.Count * t.LineHeight;
            var align = t.Center ? "ctr" : "l";
            var spacing = (long)Math.Round(t.LineHeight * 0.5 * 100); // px → pt (×0.5) → hundredths
            var size = (long)Math.Round(t.Size * 0.5 * 100);

            var runs = new StringBuilder();
            for (var k = 0; k < t.Lines.Count; k++)
            {
                if (k > 0) runs.Append(CultureInfo.InvariantCulture, $"<a:br>{RunProperties(t.Lines[k - 1].LastOrDefault(), size)}</a:br>");
                foreach (var run in t.Lines[k])
                    runs.Append(CultureInfo.InvariantCulture, $"<a:r>{RunProperties(run, size)}<a:t>{Escape(run.Text)}</a:t></a:r>");
            }
            var body = "<p:txBody><a:bodyPr wrap=\"square\" lIns=\"0\" tIns=\"0\" rIns=\"0\" bIns=\"0\" anchor=\"t\"><a:noAutofit/></a:bodyPr><a:lstStyle/>"
                + $"<a:p><a:pPr algn=\"{align}\"><a:lnSpc><a:spcPts val=\"{spacing}\"/></a:lnSpc><a:spcBef><a:spcPts val=\"0\"/></a:spcBef></a:pPr>{runs}</a:p></p:txBody>";
            Shape("TextBox", x, t.Y, w, h, "<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/>", body, textBox: true);
        }

        private string RunProperties(TextRun run, long size)
        {
            var bold = (run.Face is FaceKind.Bold or FaceKind.Head ? " b=\"1\"" : "") + (run.Shift > 0 ? " baseline=\"30000\"" : run.Shift < 0 ? " baseline=\"-25000\"" : "");
            var latin = Escape(fonts.Family(run.Face));
            var ea = Escape(run.Face == FaceKind.Mono ? fonts.SansFamily : fonts.Family(run.Face));
            return $"<a:rPr lang=\"ja-JP\" altLang=\"en-US\" sz=\"{size}\"{bold} dirty=\"0\">{Solid(run.Fill)}"
                + $"<a:latin typeface=\"{latin}\"/><a:ea typeface=\"{ea}\"/><a:cs typeface=\"{latin}\"/></a:rPr>";
        }
    }

    /// <param name="onLayout">The slide's backdrop and ground are its layout's: neither is written on the slide.</param>
    private static string SlideXml(SlideLayout slide, FontSet fonts, SlidePart part, Motion motion, bool onLayout)
    {
        var shapes = new Shapes(fonts, part);
        string drawn, timing = "";
        var skip = onLayout ? slide.Backdrop : 0;
        var steps = slide.Steps.Select(s => (IReadOnlyList<Element>)s.Skip(skip).ToList()).ToList();
        if (slide.Steps.Count < 2)
        {
            foreach (var e in slide.Elements.Skip(skip)) shapes.Add(e);
            drawn = shapes.ToString();
        }
        else
        {
            // A built slide: every shape any step shows, and on each click the ones that come and go.
            var (elements, order, clicks) = Plan(steps, e => shapes.Xml(e, 0));
            var spid = new int[elements.Count];
            var xml = new StringBuilder();
            for (var k = 0; k < order.Count; k++)
            {
                spid[order[k]] = k + 2;
                xml.Append(shapes.Xml(elements[order[k]], k + 2));
            }
            drawn = xml.ToString();
            var plain = elements.Select((e, s) => (e, s)).Where(x => shapes.Xml(x.e, 0).StartsWith("<p:sp>", StringComparison.Ordinal)).Select(x => spid[x.s]).ToHashSet();
            var cues = clicks.Select(c =>
            {
                var arriving = Transition.Entering(slide, c.Step, motion).ToDictionary<Transition.Arrival, Element, Transition.Arrival>(a => a.Element, a => a, ReferenceEqualityComparer.Instance);
                return c.Events.Select(x => new Cue(spid[x.Shape], x.Show, EffectOf(slide, motion, x.Show, arriving.GetValueOrDefault(elements[x.Shape])))).ToList();
            }).ToList();
            timing = Timing(cues, plain);
        }
        var tree = EmptyTree.Replace("</p:spTree>", drawn + "</p:spTree>");
        var hidden = slide.Skipped ? " show=\"0\"" : "";  // @skip: a hidden slide, kept but not shown
        var ground = onLayout ? "" : $"<p:bg><p:bgPr>{Solid(slide.Background)}<a:effectLst/></p:bgPr></p:bg>";
        return $"<p:sld {Ns}{hidden}><p:cSld>{ground}{tree}</p:cSld>"
            + $"<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>{timing}</p:sld>";
    }

    /// <summary>
    /// A PowerPoint effect: its preset (1 is Appear / Disappear, which needs nothing more), the filter that
    /// draws it, how long it takes and when it starts after the click, and for a float how far it rises
    /// (as a fraction of the slide's height).
    /// </summary>
    private sealed record Effect(int Preset, int Subtype, string? Filter, int Duration, int Delay, double Rise = 0)
    {
        public static readonly Effect Instant = new(1, 0, null, 0, 0);
    }

    private sealed record Cue(int Spid, bool Show, Effect Effect);

    /// <summary>
    /// The nearest effect PowerPoint has to how the motion theme moves a shape. A column's wipe from its axis
    /// looks like growing; a rise is "Float In"; a pie's sweep has no faithful equivalent (PowerPoint's Wheel
    /// turns round each shape's own center), so a slice fades in. Under <c>@build(focus)</c> the shapes swap
    /// by fading; under a theme without movement everything appears at once.
    /// </summary>
    private static Effect EffectOf(SlideLayout slide, Motion motion, bool show, Transition.Arrival? arrival)
    {
        if (motion.Duration == 0) return Effect.Instant;
        if (slide.Build == BuildMode.Focus) return new Effect(10, 0, "fade", Math.Max(1, motion.Crossfade), 0);
        if (!show || arrival is null) return Effect.Instant;
        var (dur, delay) = (arrival.Duration, arrival.Delay);
        return arrival.Part.Entrance switch
        {
            Entrance.WipeUp => new Effect(22, 4, "wipe(up)", dur, delay),
            Entrance.WipeRight => new Effect(22, 8, "wipe(right)", dur, delay),
            Entrance.WipeDown => new Effect(22, 1, "wipe(down)", dur, delay),
            Entrance.Rise => new Effect(42, 0, "fade", dur, delay, motion.Rise / SlideLayout.Height),
            _ => new Effect(10, 0, "fade", dur, delay),
        };
    }

    /// <summary>
    /// The shapes of a built slide and what each click does to them. The first step's elements are on the
    /// slide from the start; each later step is matched against the shapes there (same element, same
    /// shape XML), and a click shows what it adds and hides what it drops. A shape that comes back is shown
    /// again rather than drawn twice. A new shape goes just above the shape drawn before it in its step,
    /// so the stacking is the step's own. <c>@build</c> only adds; <c>@build(focus)</c> swaps the parts
    /// whose colors change.
    /// </summary>
    private static (List<Element> Elements, List<int> Order, List<(int Step, List<(int Shape, bool Show)> Events)> Clicks) Plan(
        IReadOnlyList<IReadOnlyList<Element>> steps, Func<Element, string> key)
    {
        var elements = new List<Element>();
        var keys = new List<string>();
        var visible = new List<bool>();
        var order = new List<int>();
        foreach (var e in steps[0])
        {
            var xml = key(e);
            if (xml.Length == 0) continue;
            elements.Add(e); keys.Add(xml); visible.Add(true); order.Add(elements.Count - 1);
        }

        var clicks = new List<(int, List<(int, bool)>)>();
        for (var k = 1; k < steps.Count; k++)
        {
            var used = new HashSet<int>();
            var events = new List<(int, bool)>();
            var at = -1;
            foreach (var e in steps[k])
            {
                var wanted = key(e);
                if (wanted.Length == 0) continue;
                int Find(bool shown)
                {
                    for (var s = 0; s < keys.Count; s++)
                        if (visible[s] == shown && keys[s] == wanted && !used.Contains(s)) return s;
                    return -1;
                }
                var s = Find(true);
                if (s < 0) s = Find(false);
                if (s < 0)
                {
                    elements.Add(e); keys.Add(wanted); visible.Add(false);
                    s = elements.Count - 1;
                    order.Insert(at + 1, s);
                }
                used.Add(s);
                at = order.IndexOf(s);
                if (!visible[s]) events.Add((s, true));
            }
            for (var s = 0; s < elements.Count; s++)
                if (visible[s] && !used.Contains(s)) events.Add((s, false));
            foreach (var (s, show) in events) visible[s] = show;
            if (events.Count > 0) clicks.Add((k, events));
        }
        return (elements, order, clicks);
    }

    /// <summary>
    /// The clicks as PowerPoint animations: each click one group of effects that start together (or a
    /// stagger apart), on the shapes by id. <paramref name="plain"/> are the ids of ordinary shapes
    /// (<c>p:sp</c>), which PowerPoint also lists in the build list.
    /// </summary>
    private static string Timing(List<List<Cue>> clicks, HashSet<int> plain)
    {
        var id = 3; // 1 is the root, 2 the main sequence
        var groups = new Dictionary<int, int>();
        var builds = new StringBuilder();
        var sequence = new StringBuilder();
        // Smooth start and end (PowerPoint's own easing), close to the HTML player's curve.
        const string Smooth = " accel=\"40000\" decel=\"60000\"";
        string Target(int spid) => $"<p:tgtEl><p:spTgt spid=\"{spid}\"/></p:tgtEl>";
        string Visibility(int spid, bool show, int delay) =>
            $"<p:set><p:cBhvr><p:cTn id=\"{id++}\" dur=\"1\" fill=\"hold\"><p:stCondLst><p:cond delay=\"{delay}\"/></p:stCondLst></p:cTn>"
            + $"{Target(spid)}<p:attrNameLst><p:attrName>style.visibility</p:attrName></p:attrNameLst></p:cBhvr>"
            + $"<p:to><p:strVal val=\"{(show ? "visible" : "hidden")}\"/></p:to></p:set>";
        string Filter(int spid, bool show, Effect e) =>
            $"<p:animEffect transition=\"{(show ? "in" : "out")}\" filter=\"{e.Filter}\"><p:cBhvr><p:cTn id=\"{id++}\" dur=\"{e.Duration}\"{Smooth}/>{Target(spid)}</p:cBhvr></p:animEffect>";
        string Coordinate(int spid, string name, string from, string to, Effect e) =>
            $"<p:anim calcmode=\"lin\" valueType=\"num\"><p:cBhvr additive=\"base\"><p:cTn id=\"{id++}\" dur=\"{e.Duration}\"{Smooth} fill=\"hold\"/>"
            + $"{Target(spid)}<p:attrNameLst><p:attrName>{name}</p:attrName></p:attrNameLst></p:cBhvr>"
            + $"<p:tavLst><p:tav tm=\"0\"><p:val><p:strVal val=\"{from}\"/></p:val></p:tav><p:tav tm=\"100000\"><p:val><p:strVal val=\"{to}\"/></p:val></p:tav></p:tavLst></p:anim>";

        foreach (var click in clicks)
        {
            var (outer, inner) = (id++, id++);
            var effects = new StringBuilder();
            for (var n = 0; n < click.Count; n++)
            {
                var (spid, show, e) = click[n];
                var group = groups.GetValueOrDefault(spid);
                groups[spid] = group + 1;
                if (plain.Contains(spid)) builds.Append($"<p:bldP spid=\"{spid}\" grpId=\"{group}\" animBg=\"1\"/>");
                var effect = id++;
                // An entrance shows the shape, then draws it in; an exit draws it out, then hides it.
                var behaviors = e.Preset == 1 ? Visibility(spid, show, 0)
                    : show ? Visibility(spid, true, 0) + Filter(spid, true, e)
                        + (e.Rise > 0 ? Coordinate(spid, "ppt_x", "#ppt_x", "#ppt_x", e)
                            + Coordinate(spid, "ppt_y", $"#ppt_y+{e.Rise.ToString("0.####", CultureInfo.InvariantCulture)}", "#ppt_y", e) : "")
                    : Filter(spid, false, e) + Visibility(spid, false, Math.Max(0, e.Duration - 1));
                effects.Append(
                    $"<p:par><p:cTn id=\"{effect}\" presetID=\"{e.Preset}\" presetClass=\"{(show ? "entr" : "exit")}\" presetSubtype=\"{e.Subtype}\" fill=\"hold\" grpId=\"{group}\" nodeType=\"{(n == 0 ? "clickEffect" : "withEffect")}\">"
                    + $"<p:stCondLst><p:cond delay=\"{e.Delay}\"/></p:stCondLst><p:childTnLst>{behaviors}</p:childTnLst></p:cTn></p:par>");
            }
            sequence.Append(
                $"<p:par><p:cTn id=\"{outer}\" fill=\"hold\"><p:stCondLst><p:cond delay=\"indefinite\"/></p:stCondLst><p:childTnLst>"
                + $"<p:par><p:cTn id=\"{inner}\" fill=\"hold\"><p:stCondLst><p:cond delay=\"0\"/></p:stCondLst><p:childTnLst>{effects}</p:childTnLst></p:cTn></p:par>"
                + "</p:childTnLst></p:cTn></p:par>");
        }
        if (sequence.Length == 0) return "";
        const string slide = "<p:tgtEl><p:sldTgt/></p:tgtEl>";
        return "<p:timing><p:tnLst><p:par><p:cTn id=\"1\" dur=\"indefinite\" restart=\"never\" nodeType=\"tmRoot\"><p:childTnLst>"
            + $"<p:seq concurrent=\"1\" nextAc=\"seek\"><p:cTn id=\"2\" dur=\"indefinite\" nodeType=\"mainSeq\"><p:childTnLst>{sequence}</p:childTnLst></p:cTn>"
            + $"<p:prevCondLst><p:cond evt=\"onPrev\" delay=\"0\">{slide}</p:cond></p:prevCondLst><p:nextCondLst><p:cond evt=\"onNext\" delay=\"0\">{slide}</p:cond></p:nextCondLst></p:seq>"
            + "</p:childTnLst></p:cTn></p:par></p:tnLst>"
            + (builds.Length > 0 ? $"<p:bldLst>{builds}</p:bldLst>" : "")
            + "</p:timing>";
    }

    private static string NotesXml(string note, FontSet fonts)
    {
        var paragraphs = string.Concat(note.Split('\n').Select(line =>
            $"<a:p><a:r><a:rPr lang=\"ja-JP\" altLang=\"en-US\" dirty=\"0\"><a:latin typeface=\"{Escape(fonts.SansFamily)}\"/><a:ea typeface=\"{Escape(fonts.SansFamily)}\"/></a:rPr><a:t>{Escape(line)}</a:t></a:r></a:p>"));
        var image = "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Slide Image\"/><p:cNvSpPr><a:spLocks noGrp=\"1\" noRot=\"1\" noChangeAspect=\"1\"/></p:cNvSpPr>"
            + "<p:nvPr><p:ph type=\"sldImg\"/></p:nvPr></p:nvSpPr><p:spPr><a:xfrm><a:off x=\"381000\" y=\"685800\"/><a:ext cx=\"6096000\" cy=\"3429000\"/></a:xfrm></p:spPr></p:sp>";
        var text = "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Notes\"/><p:cNvSpPr><a:spLocks noGrp=\"1\"/></p:cNvSpPr><p:nvPr><p:ph type=\"body\" idx=\"1\"/></p:nvPr></p:nvSpPr>"
            + "<p:spPr><a:xfrm><a:off x=\"685800\" y=\"4343400\"/><a:ext cx=\"5486400\" cy=\"4114800\"/></a:xfrm></p:spPr>"
            + $"<p:txBody><a:bodyPr/><a:lstStyle/>{paragraphs}</p:txBody></p:sp>";
        return $"<p:notes {Ns}><p:cSld>{EmptyTree.Replace("</p:spTree>", image + text + "</p:spTree>")}</p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:notes>";
    }

    /// <summary>The deck's look as an Office theme: its colors in the scheme and its faces as the theme fonts, so edits in PowerPoint keep to them.</summary>
    /// <summary>
    /// The theme's six accents: the palette's five colors and the inverse page's emphasis, the deck's emphasis
    /// first, so what is added in PowerPoint keeps to them; `mono` fills the five with tints of its one color.
    /// </summary>
    private static List<Rgb> AccentsOf(Theme t)
    {
        var hues = t.Hues;
        return (hues.OrderNames.Count > 0
            ? hues.OrderNames.Select((n, i) => i == 0 ? t.Accent : hues.Area(n)!.Value).ToList()
            : Enumerable.Range(0, 5).Select(i => t.Accent.Mix(t.Bg, 0.14 * i)).ToList()).Append(t.InvAccent).ToList();
    }

    /// <summary>The theme's colors in the file being written, by value, as the references that stand for them.</summary>
    [ThreadStatic] private static Dictionary<Rgb, string>? _scheme;

    /// <summary>
    /// What stands for each of the theme's colors in a slide: the accents first, then the text and the background
    /// (tx1, bg1) and the subtext and the surface (tx2, bg2); then each one's tints as Kakiwari makes them, `-light`
    /// and `-pale` (PowerPoint's tint, the share of the color kept) and `-dark` (its shade). A color the theme does
    /// not hold (a fade, a color written as #RRGGBB) keeps its value.
    /// </summary>
    private static Dictionary<Rgb, string> SchemeOf(Theme t)
    {
        var slots = AccentsOf(t).Select((c, i) => ($"accent{i + 1}", c))
            .Concat([("tx1", t.Fg), ("bg1", t.Bg), ("tx2", t.Muted), ("bg2", t.Bg2)]).ToList();
        var map = new Dictionary<Rgb, string>();
        foreach (var (key, c) in slots) map.TryAdd(c, $"<a:schemeClr val=\"{key}\"/>");
        foreach (var (key, c) in slots)
        {
            map.TryAdd(Hues.Tinted(c, "light"), $"<a:schemeClr val=\"{key}\"><a:tint val=\"55000\"/></a:schemeClr>");
            map.TryAdd(Hues.Tinted(c, "pale"), $"<a:schemeClr val=\"{key}\"><a:tint val=\"25000\"/></a:schemeClr>");
            map.TryAdd(Hues.Tinted(c, "dark"), $"<a:schemeClr val=\"{key}\"><a:shade val=\"65000\"/></a:schemeClr>");
        }
        return map;
    }

    private static string ThemeXml(Theme t, FontSet fonts)
    {
        string C(string name, Rgb c) => $"<a:{name}><a:srgbClr val=\"{Hex(c)}\"/></a:{name}>";
        var Accents = AccentsOf(t);
        string Font(string family) => $"<a:latin typeface=\"{Escape(family)}\"/><a:ea typeface=\"{Escape(family)}\"/><a:cs typeface=\"{Escape(family)}\"/>";
        const string fill = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";
        const string line = "<a:ln w=\"6350\"><a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill></a:ln>";
        const string effect = "<a:effectStyle><a:effectLst/></a:effectStyle>";
        return $"<a:theme xmlns:a=\"{NsA}\" name=\"Kakiwari\"><a:themeElements>"
            + "<a:clrScheme name=\"Kakiwari\">"
            + C("dk1", t.Fg) + C("lt1", t.Bg) + C("dk2", t.Muted) + C("lt2", t.Bg2)
            + string.Concat(Accents.Select((c, i) => C($"accent{i + 1}", c))) + C("hlink", t.Accent) + C("folHlink", t.Muted)
            + "</a:clrScheme>"
            + $"<a:fontScheme name=\"Kakiwari\"><a:majorFont>{Font(fonts.Family(FaceKind.Head))}</a:majorFont><a:minorFont>{Font(fonts.SansFamily)}</a:minorFont></a:fontScheme>"
            + "<a:fmtScheme name=\"Kakiwari\">"
            + $"<a:fillStyleLst>{fill}{fill}{fill}</a:fillStyleLst><a:lnStyleLst>{line}{line}{line}</a:lnStyleLst>"
            + $"<a:effectStyleLst>{effect}{effect}{effect}</a:effectStyleLst><a:bgFillStyleLst>{fill}{fill}{fill}</a:bgFillStyleLst>"
            + "</a:fmtScheme></a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";
    }

    // ---- helpers --------------------------------------------------------------------------------

    private static void Feed(OpenXmlPart part, string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + xml));
        part.FeedData(stream);
    }

    private static long E(float px) => (long)Math.Round(px * Emu);

    private static string Xfrm(float x, float y, float w, float h) =>
        $"<a:xfrm><a:off x=\"{E(x)}\" y=\"{E(y)}\"/><a:ext cx=\"{E(MathF.Max(w, 0))}\" cy=\"{E(MathF.Max(h, 0))}\"/></a:xfrm>";

    private static string Hex(Rgb c) => c.Hex[1..];

    private static string Solid(Rgb c) => $"<a:solidFill>{Clr(c)}</a:solidFill>";

    /// <summary>A color as the file writes it: a reference to the theme's color it is (or a tint or shade of it), else its value.</summary>
    private static string Clr(Rgb c) => _scheme is not null && _scheme.TryGetValue(c, out var reference) ? reference : $"<a:srgbClr val=\"{Hex(c)}\"/>";

    private static string Color(Rgb c, float alpha)
    {
        var a = $"<a:alpha val=\"{(long)Math.Round(Math.Clamp(alpha, 0, 1) * 100000)}\"/>";
        var clr = Clr(c);
        // The opacity goes inside the color, after its tint or shade: <a:schemeClr val="accent2"><a:tint …/><a:alpha …/></a:schemeClr>.
        return clr.EndsWith("/>", StringComparison.Ordinal) && !clr.Contains("><", StringComparison.Ordinal)
            ? clr[..^2] + ">" + a + (clr.StartsWith("<a:schemeClr", StringComparison.Ordinal) ? "</a:schemeClr>" : "</a:srgbClr>")
            : clr.Replace("</a:schemeClr>", a + "</a:schemeClr>");
    }

    private static string Escape(string s) => SecurityElement.Escape(s) ?? "";

    private static byte[] ToPng(byte[] data)
    {
        using var bitmap = SKBitmap.Decode(data);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
