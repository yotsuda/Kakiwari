using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Kakiwari.Layout;
using Kakiwari.Render;

namespace Kakiwari.Tests;

public class PptxTests
{
    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples");

    public static TheoryData<string> Decks => new()
    {
        "kakiwari.kwr",
        Path.Combine("acme", "review.kwr"),
        Path.Combine("images", "images.kwr"),
        "diagrams.kwr",
        "charts.kwr",
        "code.kwr",
        "smart.kwr",
        "split.kwr",
        "marks.kwr",
        "build.kwr",
        "drawing.kwr",
    };

    private static MemoryStream Export(string relative, out Compilation compilation)
    {
        var path = Path.Combine(Samples, relative);
        compilation = Compilation.Create(File.ReadAllText(path), path);
        var stream = new MemoryStream();
        PptxWriter.Write(compilation, stream);
        stream.Position = 0;
        return stream;
    }

    [Theory]
    [MemberData(nameof(Decks))]
    public void Every_sample_exports_to_a_valid_presentation(string deck)
    {
        using var stream = Export(deck, out var compilation);
        using var document = PresentationDocument.Open(stream, false);
        var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document)
            .Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
        Assert.Equal(compilation.Slides.Count, document.PresentationPart!.SlideParts.Count());
    }

    [Fact]
    public void The_deck_s_colors_are_written_as_the_theme_s()
    {
        // The emphasis, the text, the background and a tint of a palette color are references to the theme's colors,
        // so PowerPoint's Design > Variants repaints them; a color of the author's own keeps its value.
        var c = Compilation.Create("deck d\n\nslide picture/drawing\n  point A **strong** word\n  ```svg\n  <svg viewBox=\"0 0 400 200\">\n  <rect x=\"0\" y=\"0\" width=\"100\" height=\"100\" fill=\"color2-light\"/>\n  <rect x=\"150\" y=\"0\" width=\"100\" height=\"100\" fill=\"color3-dark\" opacity=\"0.5\"/>\n  <rect x=\"300\" y=\"0\" width=\"100\" height=\"100\" fill=\"#123456\"/>\n  </svg>\n  ```\n");
        using var stream = new MemoryStream();
        PptxWriter.Write(c, stream);
        stream.Position = 0;
        using var document = PresentationDocument.Open(stream, false);
        var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document)
            .Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
        var slide = document.PresentationPart!.SlideParts.Single().Slide;
        Assert.NotNull(slide);
        var xml = slide.OuterXml;
        Assert.Contains("schemeClr val=\"accent1\"", xml);                                             // the strong word: the emphasis
        Assert.Contains("schemeClr val=\"tx1\"", xml);                                                  // the text
        Assert.Contains("<a:schemeClr val=\"accent2\"><a:tint val=\"55000\" /></a:schemeClr>", xml);   // color2-light
        Assert.Contains("<a:schemeClr val=\"accent3\"><a:shade val=\"65000\" /><a:alpha val=\"50000\" /></a:schemeClr>", xml);   // color3-dark, half seen
        Assert.Contains("srgbClr val=\"123456\"", xml);                                                // the author's own
        Assert.Contains("schemeClr val=\"bg1\"", slide.CommonSlideData!.Background!.OuterXml);
    }

    [Fact]
    public void A_theme_s_backdrops_become_layouts_the_slides_stand_on()
    {
        var c = Compilation.Create("deck d\n  theme horizon\n\nslide deck/cover\n  point Title\n\nslide text/statement\n  point One\n\nslide text/statement\n  point Two\n\nslide deck/closing\n  point Ask\n");
        using var stream = new MemoryStream();
        PptxWriter.Write(c, stream);
        stream.Position = 0;
        using var document = PresentationDocument.Open(stream, false);
        var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document)
            .Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
        var master = document.PresentationPart!.SlideMasterParts.Single();
        var names = master.SlideLayoutParts.Select(l => l.SlideLayout?.CommonSlideData?.Name?.Value).ToList();
        // The plain layout, and one for each backdrop the deck draws on: cover, base (both statements), closing.
        Assert.Equal(["Kakiwari", "Kakiwari base", "Kakiwari closing", "Kakiwari cover"], names.Order().ToList());
        foreach (var part in document.PresentationPart.SlideParts)
        {
            Assert.NotNull(part.Slide);
            Assert.Null(part.Slide.CommonSlideData!.Background);               // the ground is the layout's
            var layout = part.SlideLayoutPart?.SlideLayout?.CommonSlideData?.Name?.Value;
            Assert.NotNull(layout);
            Assert.NotEqual("Kakiwari", layout);
        }
    }

    [Fact]
    public void Text_stays_one_editable_box_per_block_with_the_layout_line_breaks()
    {
        using var stream = Export("kakiwari.kwr", out _);
        using var document = PresentationDocument.Open(stream, false);
        var slides = document.PresentationPart!.Presentation!.SlideIdList!.Elements<DocumentFormat.OpenXml.Presentation.SlideId>()
            .Select(id => (SlidePart)document.PresentationPart!.GetPartById(id.RelationshipId!)).ToList();

        var statement = slides[2].Slide!.OuterXml;   // the statement: one point over two lines
        Assert.Contains("崩れの原因は、", statement);
        Assert.Contains("<a:br>", statement);
        Assert.Contains("txBox=\"1\"", statement);

        var notes = slides[3].NotesSlidePart?.NotesSlide?.InnerText;
        Assert.Contains("今日の私の作り方", notes);
    }

    [Fact]
    public void Sections_become_powerpoint_sections()
    {
        var stream = new MemoryStream();
        PptxWriter.Write(Compilation.Create("deck Talk\n\nslide deck/cover\n  point Talk\n\nsection Why\n\nslide text/statement\n  point a\n\nsection How\n\nslide text/statement\n  point b\n\nslide text/statement\n  point c\n"), stream);
        stream.Position = 0;
        using var document = PresentationDocument.Open(stream, false);
        var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document).Select(e => e.Description).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(5)));
        var xml = document.PresentationPart!.Presentation!.OuterXml;
        Assert.Matches("<p14:section name=\"Talk\".*sldId id=\"256\".*<p14:section name=\"Why\".*sldId id=\"257\".*<p14:section name=\"How\".*sldId id=\"258\".*sldId id=\"259\"", xml);
    }

    [Fact]
    public void Builds_become_clicks_and_a_skipped_slide_a_hidden_one()
    {
        const string text = "deck d\n\nslide list/cards @build\n  point p\n  - A\n  - B\n  - C\n\n"
            + "slide process/steps @build(focus)\n  point q\n  - X\n  - Y\n\nslide text/plain @skip\n  point r\n";
        static List<DocumentFormat.OpenXml.Presentation.Slide> Slides(string text)
        {
            var stream = new MemoryStream();
            PptxWriter.Write(Compilation.Create(text), stream);
            stream.Position = 0;
            var document = PresentationDocument.Open(stream, false);
            var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document)
                .Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}").ToList();
            Assert.True(errors.Count == 0, string.Join("\n", errors.Take(10)));
            return document.PresentationPart!.Presentation!.SlideIdList!.Elements<DocumentFormat.OpenXml.Presentation.SlideId>()
                .Select(id => ((SlidePart)document.PresentationPart!.GetPartById(id.RelationshipId!)).Slide!).ToList();
        }
        static int Clicks(string xml) => xml.Split("delay=\"indefinite\"").Length - 1;
        static List<string> Ids(string xml) => System.Text.RegularExpressions.Regex.Matches(xml, "<p:cNvPr id=\"(\\d+)\"").Select(m => m.Groups[1].Value).ToList();
        var slides = Slides(text);

        var reveal = slides[0].OuterXml;
        Assert.Equal(3, Clicks(reveal));                         // A, then B, then C
        Assert.DoesNotContain("presetClass=\"exit\"", reveal);  // a reveal only adds
        Assert.Equal(Ids(Slides(text.Replace(" @build\n", "\n"))[0].OuterXml), Ids(reveal));   // the same shapes as the slide shown at once
        var targets = System.Text.RegularExpressions.Regex.Matches(reveal, "spTgt spid=\"(\\d+)\"").Select(m => m.Groups[1].Value);
        Assert.All(targets, t => Assert.Contains(t, Ids(reveal)));   // every effect is on a shape that is there

        var focus = slides[1].OuterXml;
        Assert.Equal(2, Clicks(focus));                          // the accent on X, then on Y
        Assert.Contains("presetClass=\"exit\"", focus);         // the shapes whose colors change are swapped

        Assert.Null(slides[0].Show);
        Assert.False(slides[2].Show!.Value);                     // @skip: kept, as a hidden slide
    }

    [Fact]
    public void The_motion_theme_chooses_the_powerpoint_effects()
    {
        static string Reveal(string motion)
        {
            var stream = new MemoryStream();
            PptxWriter.Write(Compilation.Create($"deck d\n  theme plain\n    motion {motion}\n\nslide chart/column @build\n  point p\n  - a 1\n  - b 2 @key\n\nslide list/cards @build\n  point q\n  - A\n  - B\n"), stream);
            stream.Position = 0;
            using var document = PresentationDocument.Open(stream, false);
            var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document).Select(e => e.Description).ToList();
            Assert.True(errors.Count == 0, string.Join("\n", errors.Take(5)));
            return string.Concat(document.PresentationPart!.SlideParts.Select(p => p.Slide!.OuterXml));
        }
        var calm = Reveal("calm");
        Assert.Contains("filter=\"wipe(up)\"", calm);        // the columns grow from their axis
        Assert.Contains($"dur=\"{(int)(Motion.Calm.Duration * Motion.Calm.KeyFactor)}\"", calm);   // the key takes longer
        Assert.Contains("#ppt_y+" + (Motion.Calm.Rise / 1080).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture), calm);   // the cards float in
        var none = Reveal("none");
        Assert.DoesNotContain("animEffect", none);           // everything appears at once
        Assert.Contains("presetID=\"1\"", none);
    }

    [Fact]
    public void Powers_gradients_and_faded_lines_are_valid_powerpoint()
    {
        var stream = new MemoryStream();
        PptxWriter.Write(Compilation.Create("slide text/statement\n  point 1/λ^4^ and H~2~O\n\nslide picture/drawing\n  point p\n  ```svg\n  <svg viewBox=\"0 0 100 40\">\n    <defs><linearGradient id=\"f\"><stop offset=\"0\" stop-color=\"blue\"/><stop offset=\"1\" stop-color=\"blue\" stop-opacity=\"0\"/></linearGradient><radialGradient id=\"g\"><stop offset=\"0\" stop-color=\"yellow\"/><stop offset=\"1\" stop-color=\"orange\"/></radialGradient></defs>\n    <circle cx=\"20\" cy=\"20\" r=\"15\" fill=\"url(#g)\"/>\n    <line x1=\"40\" y1=\"20\" x2=\"95\" y2=\"20\" stroke=\"url(#f)\" stroke-width=\"3\" marker-end=\"url(#a)\"/>\n  </svg>\n  ```\n"), stream);
        stream.Position = 0;
        using var document = PresentationDocument.Open(stream, false);
        var errors = new OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(document).Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Take(5)));
        var xml = string.Concat(document.PresentationPart!.SlideParts.Select(p => p.Slide!.OuterXml));
        Assert.Contains("baseline=\"30000\"", xml);
        Assert.Contains("<a:path path=\"circle\">", xml);
        Assert.Matches("<a:ln [^>]*><a:gradFill", xml);
    }

    [Fact]
    public void Pictures_keep_their_crop()
    {
        using var stream = Export(Path.Combine("images", "images.kwr"), out _);
        using var document = PresentationDocument.Open(stream, false);
        var photo = document.PresentationPart!.SlideParts.First(p => p.Slide!.OuterXml.Contains("写真の上でも"));
        Assert.Contains("<a:srcRect", photo.Slide!.OuterXml);
        Assert.Contains("<a:gradFill", photo.Slide!.OuterXml);
        Assert.Single(photo.ImageParts);
    }
}
