using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class SplitTests
{
    private static Compilation Compile(string text) => Compilation.Create(text);

    private const string VennAndText = """
        slide layout/split
          point p
          widths 60 40
          panel relation/venn
            center Both
            - A
            - B
          panel text/plain
            body Words beside the diagram.
            - one
            - two
        """;

    [Theory]
    [InlineData("slide text/plain\n  point p\n  body After\n  - one\n  - two\n", false)]
    [InlineData("slide text/plain\n  point p\n  - one\n  - two\n  body After\n", true)]
    [InlineData("slide layout/split\n  point p\n  panel relation/venn\n    - A\n    - B\n  panel text/plain\n    - one\n    - two\n    body After\n", true)]
    public void A_body_stands_where_it_is_written_among_the_bullets(string text, bool below)
    {
        var words = Compile(text).Slides[0].Elements.OfType<TextElement>().ToList();
        var body = words.Single(t => t.Text == "After").Baseline;
        Assert.Equal(below, body > words.Single(t => t.Text == "two").Baseline);
    }

    [Fact]
    public void Split_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "split.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }

    [Fact]
    public void Each_panel_is_read_as_a_slide_of_its_kind()
    {
        var c = Compile(VennAndText);
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        var panels = c.Deck.Slides[0].Panels;
        Assert.Equal(["relation/venn", "text/plain"], panels.Select(p => p.Kind.Id));
        Assert.Equal("Both", panels[0].Field("center")!.Plain);
        Assert.Equal(["A", "B"], panels[0].Items.Select(i => i.Head.Plain));
        Assert.Equal(2, panels[1].Items.Count);
    }

    [Fact]
    public void Each_panel_stays_in_its_column()
    {
        var c = Compile(VennAndText);
        // 60:40 of the content width less one 64 px gap.
        var room = SlideLayouter.ContentWidth - 64;
        var split = SlideLayouter.Margin + room * 0.6f;
        var circles = c.Slides[0].Elements.OfType<EllipseElement>().Where(e => e.Alpha < 1).ToList();   // the Venn circles, not the bullets
        Assert.Equal(2, circles.Count);
        Assert.All(circles, e => Assert.True(e.Cx + e.R <= split + 1, "a circle crosses into the text column"));
        var words = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text.StartsWith("Words"));
        Assert.True(words.X >= split + 64 - 1);
    }

    [Theory]
    [InlineData("  panel\n    - a\n  panel text/plain\n    body b", "needs a kind")]
    [InlineData("  panel deck/cover\n    point t\n  panel text/plain\n    body b", "cannot be a panel")]
    [InlineData("  panel vennn\n    - a\n  panel text/plain\n    body b", "Did you mean `relation/venn`?")]
    [InlineData("  widths 1 2 3\n  panel text/plain\n    body a\n  panel text/plain\n    body b", "one positive number per panel")]
    public void Bad_panels_are_reported(string body, string expected)
    {
        var c = Compile("slide layout/split\n  point p\n" + body);
        Assert.Contains(c.Diagnostics, d => d.Severity == Severity.Error && ((d.Message + d.Hint).Contains(expected)));
    }

    [Fact]
    public void A_panel_overflows_at_its_own_foot()
    {
        var bullets = string.Concat(Enumerable.Range(1, 16).Select(i => $"    - line {i} that goes on long enough to wrap in a narrow column\n"));
        var c = Compile($"slide layout/split\n  point p\n  panel text/plain\n{bullets}  panel text/plain\n    body short\n");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW301");
    }

    [Fact]
    public void Splits_with_different_panels_are_not_a_monotonous_run()
    {
        string Split(string a, string b) => $"slide layout/split\n  point p\n  panel {a}\n    - x\n    - y\n  panel {b}\n    - x\n    - y\n\n";
        var varied = Compile(Split("list/cards", "process/steps") + Split("relation/venn", "process/cycle") + Split("hierarchy/pyramid", "process/chevron"));
        Assert.DoesNotContain(varied.Diagnostics, d => d.Code == "KW405");
        var same = Compile(Split("list/cards", "process/steps") + Split("list/cards", "process/steps") + Split("list/cards", "process/steps"));
        Assert.Contains(same.Diagnostics, d => d.Code == "KW405");
    }
}
