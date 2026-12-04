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
    public void A_palette_written_into_a_deck_changes_its_colors_and_not_its_theme()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kw palette " + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            // A deck on horizon with colors of its own, one of them fixed: recolored as sakura.
            var deck = Path.Combine(dir, "deck.kwr");
            File.WriteAllText(deck, "deck d\n  theme horizon\n    colors\n      background #F1F5F8\n      text #102230\n      color2 #00A86B @fixed\n  time 5m\n\nslide text/statement\n  point p\n");
            DeckTools.Palette(from: "sakura", path: deck, sheet: false).ToList();
            var after = File.ReadAllText(deck);
            Assert.Contains("  theme horizon\n", after);
            Assert.Contains("\n      background #FBF6F7\n", after);   // sakura's
            Assert.Contains("\n      color2 #00A86B @fixed\n", after);
            Assert.Contains("  time 5m\n", after);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(after, "^    colors$", System.Text.RegularExpressions.RegexOptions.Multiline));

            // A deck whose theme has no colors: they go under it; one with no theme: a `theme plain` with them at the end of the brief.
            var bare = Path.Combine(dir, "bare.kwr");
            File.WriteAllText(bare, "deck d\n  theme arc\n\nslide text/statement\n  point p\n");
            DeckTools.Palette(from: "night", path: bare, sheet: false).ToList();
            var colored = File.ReadAllText(bare);
            Assert.StartsWith("deck d\n  theme arc\n    colors\n      background #0F1726\n", colored);
            Assert.Contains("\n\nslide text/statement", colored);
            var none = Path.Combine(dir, "none.kwr");
            File.WriteAllText(none, "deck d\n  time 5m\n\nslide text/statement\n  point p\n");
            DeckTools.Palette(from: "ink", path: none, sheet: false).ToList();
            Assert.StartsWith("deck d\n  time 5m\n  theme plain\n    colors\n      background #15181D\n", File.ReadAllText(none));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* a moment later */ }
        }
    }


    [Fact]
    public void The_palette_tool_lists_the_presets_and_builds_one_around_the_colors_given()
    {
        string Said(IEnumerable<ModelContextProtocol.Protocol.ContentBlock> blocks) => string.Concat(blocks.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(b => b.Text));
        var list = Said(DeckTools.Palette());
        Assert.All(Kakiwari.Language.Hues.Names, n => Assert.Contains($"### {n}:", list));
        Assert.Contains("The default palette of the theme horizon (it goes with any theme)", list);

        // A brand color too light to carry words on a light ground: kept, reported, and a deeper one of its hue offered.
        var built = Said(DeckTools.Palette([new PaletteColor("emphasis", "#00A86B")], sheet: false));
        Assert.Contains("emphasis #00A86B @fixed", built);
        Assert.Contains("## Next", built);
        // The block goes into a deck as it is, and the colors made stand on the ground.
        var block = System.Text.RegularExpressions.Regex.Match(built, "```kakiwari\n(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        var c = Compilation.Create("deck d\n  theme plain\n" + block + "\nslide text/statement\n  point p\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        foreach (var slot in new[] { "color2", "color3", "color4", "color5" })
            Assert.True(Kakiwari.Language.Rgb.Contrast(c.Deck.Theme.Hues.Area(slot)!.Value, c.Deck.Theme.Bg) >= 2.95, $"{slot} made too faint");

        // On a dark ground the brand color reads: nothing to offer.
        var dark = Said(DeckTools.Palette([new PaletteColor("background", "#101418"), new PaletteColor("emphasis", "#00A86B")], sheet: false));
        Assert.DoesNotContain("## Next", dark);
        Assert.Contains("from `", dark);
        Assert.Contains("not a role", Said(DeckTools.Palette([new PaletteColor("accent", "#00A86B")])));
    }


    [Fact]
    public void A_new_deck_is_opened_in_VS_Code_when_the_server_was_given_its_command()
    {
        if (!OperatingSystem.IsWindows()) return;
        // A stand-in for code.cmd, in a folder with a space as VS Code's is: it writes down what it was given.
        var dir = Path.Combine(Path.GetTempPath(), "kw open " + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var said = Path.Combine(dir, "said.txt");
        var code = Path.Combine(dir, "code.cmd");
        File.WriteAllText(code, $"@echo %* > \"{said}\"\r\n");
        var deck = Path.Combine(dir, "deck.kwr");
        var before = DeckTools.OpenInCode;
        DeckTools.OpenInCode = code;
        try
        {
            var first = DeckTools.ProposeDeck(deck, "deck d\n\nslide text/statement\n  point One\n", sheet: false).OfType<ModelContextProtocol.Protocol.TextContentBlock>().First().Text;
            Assert.Contains("(opened in VS Code)", first);
            for (var n = 0; n < 50 && !File.Exists(said); n++) Thread.Sleep(100);
            var args = File.ReadAllText(said).Trim();
            Assert.Contains("--reuse-window", args);
            Assert.Contains(deck, args);
            // Written again: not opened again.
            File.Delete(said);
            var second = DeckTools.ProposeDeck(deck, "deck d\n\nslide text/statement\n  point Two\n", sheet: false).OfType<ModelContextProtocol.Protocol.TextContentBlock>().First().Text;
            Assert.DoesNotContain("opened in VS Code", second);
            Thread.Sleep(500);
            Assert.False(File.Exists(said));
            Assert.Contains("do not open it yourself", DeckTools.Instructions);
        }
        finally
        {
            DeckTools.OpenInCode = before;
            try { Directory.Delete(dir, true); } catch { /* a moment later */ }
        }
    }


    [Fact]
    public void The_guide_comes_in_parts_each_small_enough_to_read_at_once()
    {
        // trials7: the guide and the reference together (56 KB) went past a tool's output and had to be read again.
        var parts = new[] { "write", "kinds", "reference" }.ToDictionary(p => p, DeckTools.ReadGuide);
        Assert.All(parts.Values, text => Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(text), 5_000, 25_000));
        Assert.Contains("## 1. The brief", parts["write"]);
        Assert.Contains("### Themes", parts["write"]);
        Assert.DoesNotContain("## 3.", parts["write"]);
        Assert.Contains("## 3. Pick the kind", parts["kinds"]);
        Assert.Contains("## 4. Fill in the content", parts["kinds"]);
        Assert.StartsWith("# Reference", parts["reference"]);
        // Nothing of the guide is lost between the two.
        var guide = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "docs", "GUIDE_FOR_LLM.md")).Replace("\r\n", "\n");
        foreach (var heading in guide.Split('\n').Where(l => l.StartsWith("## ")))
            Assert.True(parts["write"].Contains(heading) || parts["kinds"].Contains(heading), heading);
    }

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
        Assert.Contains("# Reference", DeckTools.ReadGuide("reference"));
    }
}
