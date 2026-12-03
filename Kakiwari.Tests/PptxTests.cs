using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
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
