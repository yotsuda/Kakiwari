using Kakiwari.Mcp;
using ModelContextProtocol.Protocol;

namespace Kakiwari.Tests;

public class McpTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kakiwari-mcp-" + Guid.NewGuid().ToString("N"));
    private string Deck => Path.Combine(_dir, "deck.kwr");

    public McpTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Good = "deck d\n  audience a\n  goal g\n\nslide text/statement\n  point A short claim\n";

    private static string Text(IEnumerable<ContentBlock> blocks) => string.Join("\n", blocks.OfType<TextContentBlock>().Select(b => b.Text));

    [Fact]
    public void A_deck_with_an_error_is_not_written()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"    line {i}"));
        var result = DeckTools.ProposeDeck(Deck, text: $"slide text/plain\n  point p\n  body first\n{lines}\n").ToList();
        Assert.StartsWith("Nothing written", Text(result));
        Assert.Contains("KW301", Text(result));
        Assert.False(File.Exists(Deck));
    }

    [Fact]
    public void A_refused_new_deck_is_fixed_by_edits_not_by_sending_it_again()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"    line {i}"));
        var refused = Text(DeckTools.ProposeDeck(Deck, text: $"slide text/plain\n  point p\n  body first\n{lines}\n"));
        Assert.Contains("in slide 1 (text/plain): p", refused);   // where, in the author's terms
        Assert.Contains("| ", refused);
        Assert.False(File.Exists(Deck));

        var fixedUp = DeckTools.ProposeDeck(Deck, edits: [new DeckEdit("  body first\n" + lines + "\n", "  body first\n")]).ToList();
        Assert.StartsWith("Written", Text(fixedUp));
        Assert.Equal("slide text/plain\n  point p\n  body first\n", File.ReadAllText(Deck));

        // Written: the next edits apply to the file again.
        Assert.StartsWith("Written", Text(DeckTools.ProposeDeck(Deck, edits: [new DeckEdit("body first", "body second")])));
        Assert.Contains("body second", File.ReadAllText(Deck));
    }

    [Fact]
    public void A_clean_deck_is_written_and_shown()
    {
        var result = DeckTools.ProposeDeck(Deck, text: Good).ToList();
        Assert.StartsWith("Written", Text(result));
        Assert.Equal(Good, File.ReadAllText(Deck));
        Assert.Single(result.OfType<ImageContentBlock>());
        Assert.Contains("A short claim", Text(result));   // the story
    }

    [Fact]
    public void Edits_must_match_once_and_leave_the_file_alone_otherwise()
    {
        DeckTools.ProposeDeck(Deck, text: Good + "\nslide text/statement\n  point A short claim\n", sheet: false).ToList();
        var before = File.ReadAllText(Deck);

        var missing = Text(DeckTools.ProposeDeck(Deck, edits: [new DeckEdit("no such text", "x")]));
        Assert.Contains("was not found", missing);
        var twice = Text(DeckTools.ProposeDeck(Deck, edits: [new DeckEdit("A short claim", "x")]));
        Assert.Contains("occurs 2 times", twice);
        Assert.Equal(before, File.ReadAllText(Deck));

        var all = Text(DeckTools.ProposeDeck(Deck, edits: [new DeckEdit("A short claim", "Another claim", All: true)], sheet: false));
        Assert.StartsWith("Written", all);
        Assert.DoesNotContain("A short claim", File.ReadAllText(Deck));
    }

    [Fact]
    public void Slides_can_be_replaced_and_reordered_by_number()
    {
        DeckTools.ProposeDeck(Deck, text: Good + "\nslide text/statement\n  point Second\n\nslide text/statement\n  point Third\n", sheet: false).ToList();

        var replaced = Text(DeckTools.ProposeDeck(Deck, slides: [new DeckSlideOp("replace", 2, "slide text/quote\n  point A quotation\n  by Someone")], sheet: false));
        Assert.StartsWith("Written", replaced);
        var reordered = Text(DeckTools.ProposeDeck(Deck, order: [3, 1, 2], sheet: false));
        Assert.StartsWith("Written", reordered);
        Assert.Equal(["Third", "A short claim", "A quotation"], Compilation.Create(File.ReadAllText(Deck)).Deck.Slides.Select(s => s.Field("point")!.Plain));

        var before = File.ReadAllText(Deck);
        Assert.Contains("missing", Text(DeckTools.ProposeDeck(Deck, order: [1, 2])));
        Assert.Contains("not both", Text(DeckTools.ProposeDeck(Deck, order: [1, 2, 3], slides: [new DeckSlideOp("delete", 1)])));
        Assert.Equal(before, File.ReadAllText(Deck));
    }

    [Fact]
    public void Read_and_export_work_on_the_written_deck()
    {
        DeckTools.ProposeDeck(Deck, text: Good, sheet: false).ToList();
        var read = DeckTools.ReadDeck(Deck);
        Assert.Contains("## Story", read);
        Assert.Contains("```kakiwari", read);

        foreach (var format in new[] { "pptx", "html", "pdf" })
        {
            Assert.StartsWith("Wrote", DeckTools.Export(Deck, format));
            Assert.True(new FileInfo(Path.ChangeExtension(Deck, "." + format)).Length > 0);
        }
        Assert.StartsWith("There is no format", DeckTools.Export(Deck, "key"));
        Assert.Contains("# Reference", DeckTools.ReadGuide());
    }
}
