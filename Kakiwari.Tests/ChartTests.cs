using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class ChartTests
{
    private static Compilation Compile(string text) => Compilation.Create(text);

    [Fact]
    public void Charts_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "charts.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }

    [Theory]
    [InlineData(0, 12.4, 0, 12.5, 2.5)]
    [InlineData(0, 38, 0, 40, 10)]
    [InlineData(0, 480, 0, 500, 100)]
    [InlineData(-3, 7, -4, 8, 2)]
    public void The_axis_runs_in_round_steps(double low, double high, double axisLow, double axisHigh, double step)
    {
        Assert.Equal((axisLow, axisHigh, step), SlideLayouter.NiceScale(low, high));
    }

    [Fact]
    public void Only_the_highlighted_category_takes_the_accent()
    {
        var c = Compile("slide chart\n  point p\n  highlight B\n  series s\n    A 1\n    B 3\n    C 2");
        var accent = c.Deck.Theme.Accent;
        var bars = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.H > 10 && r.W > 50).ToList();
        Assert.Equal(3, bars.Count);
        Assert.Single(bars, b => b.Fill == accent);
        Assert.Equal(bars.Max(b => b.H), bars.Single(b => b.Fill == accent).H);   // B, the largest
    }

    [Fact]
    public void A_value_that_is_not_a_number_is_an_error_on_its_line()
    {
        var text = "slide chart\n  point p\n  series s\n    A 1\n    B many\n";
        var c = Compile(text);
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW202");
        Assert.Equal(4, c.Tree.Text.GetLinePosition(d.Span.Start).Line);
        Assert.Equal(1200.5, Compile("slide chart\n  point p\n  series s\n    A 1,200.5").Deck.Slides[0].Series[0].Points[0].Value);
    }

    [Fact]
    public void Unknown_highlight_and_crowded_labels_are_reported()
    {
        var c = Compile("slide chart\n  point p\n  highlight Z\n  series s\n    A 1\n    B 2");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW206" && d.Message.Contains("Z"));

        var many = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"    a long category name number {i} {i}"));
        var crowded = Compile($"slide chart\n  point p\n  series s\n{many}");
        Assert.Contains(crowded.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void Every_type_lays_out_several_series()
    {
        foreach (var type in new[] { "column", "bar", "line" })
        {
            var c = Compile($"slide chart\n  point p\n  type {type}\n  series a\n    X 1\n    Y 2\n  series b\n    X 2\n    Y 1");
            Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
            Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "b");   // the legend
        }
    }
}
