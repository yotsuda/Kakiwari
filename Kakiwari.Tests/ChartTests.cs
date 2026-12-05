using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class ChartTests
{
    private static Compilation Compile(string text) => Compilation.Create(text);

    [Fact]
    public void A_chart_or_diagram_on_a_ruled_page_stands_on_a_clear_ground()
    {
        // A notebook's rules cross the room: it is laid in the slide's ground over them, under the gridlines or connectors.
        const string slides = "slide chart/column\n  point p\n  - A 1\n  - B 2\n\nslide chart/table\n  point p\n  | a | b |\n  | x | 1 |\n"
            + "\nslide process/steps\n  point p\n  - a\n  - b\n  - c\n\nslide process/timeline\n  point p\n  - 2024 a\n  - 2025 b\n"
            + "\nslide hierarchy/tree\n  point p\n  - a\n    - b\n    - c\n";
        foreach (var (look, cleared) in new[] { ("notebook", true), ("plain", false) })
        {
            var c = Compilation.Create($"deck d\n  theme {look}\n\n{slides}");
            foreach (var (slide, k) in c.Slides.Select((s, k) => (s, k)))
            {
                var ground = slide.Elements.Skip(slide.Backdrop).OfType<RectElement>().FirstOrDefault(r => r.Fill == slide.Background && r.W > 1000);
                Assert.True(cleared == ground is not null, $"{look} {c.Deck.Slides[k].Kind.Id}");
            }
        }
        // The ground is not what the slide measures: the steps stand as high on the ruled page as on the plain one.
        float StepY(string look) => Compilation.Create($"deck d\n  theme {look}\n\n{slides}").Slides[2].Elements.OfType<TextElement>().Single(t => t.Text == "b").Baseline;
        Assert.Equal(StepY("plain"), StepY("notebook"), 1f);
    }

    [Fact]
    public void A_chart_given_a_table_reads_it_as_its_data()
    {
        // Two columns: one series, a point a row, the row's mark on its point.
        var one = Compile("slide chart/column\n  point p\n  | year | sales |\n  | 2024 | 6.1 |\n  | 2025 | 8.4 |\n  | 2026 | 12.4 | @key\n");
        Assert.DoesNotContain(one.Diagnostics, d => d.Code is "KW211" or "KW204" or "KW202");
        var series = Assert.Single(one.Deck.Slides[0].Series);
        Assert.Equal(["2024", "2025", "2026"], series.Points.Select(p => p.Label));
        Assert.Equal(12.4, series.Points[2].Value);
        Assert.Equal(Emphasis.Key, series.Points[2].Emphasis);
        // More columns: a series per column after the first, named by the header.
        var two = Compile("slide chart/line\n  point p\n  | month | customers | tickets |\n  | Jan | 100 | 100 |\n  | Feb | 104 | 109 |\n  | Mar | 109 | 1,210 |\n");
        Assert.DoesNotContain(two.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        Assert.Equal(["customers", "tickets"], two.Deck.Slides[0].Series.Select(s => s.Name.Plain));
        Assert.Equal([100, 109, 1210], two.Deck.Slides[0].Series[1].Points.Select(p => p.Value));
        // A table slide keeps its rows as a table.
        Assert.Equal(4, Compile("slide chart/table\n  point p\n  | a | b |\n  | x | 1 |\n  | y | 2 |\n  | z | 3 |\n").Deck.Slides[0].Rows.Count);
    }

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
    public void Only_the_key_category_takes_the_accent()
    {
        var c = Compile("slide chart/column\n  point p\n  - A 1\n  - B 3 @key\n  - C 2");
        var accent = c.Deck.Theme.Accent;
        var bars = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.H > 10 && r.W > 50).ToList();
        Assert.Equal(3, bars.Count);
        Assert.Single(bars, b => b.Fill == accent);
        Assert.Equal(bars.Max(b => b.H), bars.Single(b => b.Fill == accent).H);   // B, the largest
    }

    [Fact]
    public void An_item_that_is_not_a_data_point_is_reported_on_its_line_and_left_out()
    {
        var c = Compile("slide chart/column\n  point p\n  - A 1\n  - B many\n");
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW202");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(3, c.Tree.Text.GetLinePosition(d.Span.Start).Line);
        Assert.Single(c.Deck.Slides[0].Series[0].Points);
        Assert.Equal(1200.5, Compile("slide chart/column\n  point p\n  - A 1,200.5").Deck.Slides[0].Series[0].Points[0].Value);
    }

    [Fact]
    public void Items_with_bullets_under_them_are_series()
    {
        var c = Compile("slide chart/line\n  point p\n  - a\n    - X 1\n    - Y 2\n  - b\n    - X 2\n    - Y 1");
        Assert.Equal(["a", "b"], c.Deck.Slides[0].Series.Select(s => s.Name.Plain));
        Assert.All(c.Deck.Slides[0].Series, s => Assert.Equal(2, s.Points.Count));
    }

    [Fact]
    public void Too_much_text_is_counted_against_the_decks_language()
    {
        // 300 letters: past what a Japanese slide holds, within an English one's 400.
        var items = string.Join("\n", Enumerable.Range(0, 10).Select(i => "  - " + new string('a', 29) + i));
        bool Warned(string lang) => Compile($"deck d\n  lang {lang}\n\nslide text/plain\n  point p\n{items}\n").Diagnostics.Any(d => d.Code == "KW404");
        Assert.True(Warned("ja"));
        Assert.False(Warned("en"));
    }

    [Fact]
    public void Crowded_labels_are_reported()
    {
        var many = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"  - a long category name number {i} {i}"));
        var crowded = Compile($"slide chart/column\n  point p\n{many}");
        Assert.Contains(crowded.Diagnostics, d => d.Code == "KW307");
    }

    [Theory]
    [InlineData("column")]
    [InlineData("bar")]
    [InlineData("line")]
    public void Every_chart_lays_out_several_series(string kind)
    {
        var c = Compile($"slide chart/{kind}\n  point p\n  - a\n    - X 1\n    - Y 2\n  - b\n    - X 2\n    - Y 1");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "b");   // the legend
    }

    [Fact]
    public void A_table_column_is_never_narrower_than_its_widest_word()
    {
        var c = Compile("slide chart/table\n  point p\n  | 項目 | 説明 | もう一つの説明 |\n  | ランタイム | とても長い説明の文章がここに入って、何行にも折り返される | 同じくらい長い説明の文章がここに入って、何行にも折り返される |");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW315");
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "ランタイム");
    }

    [Fact]
    public void Values_are_written_as_given_and_the_axis_by_its_step()
    {
        var texts = Compile("slide chart/bar\n  point p\n  - a 343\n  - b 7.8").Slides[0].Elements.OfType<TextElement>().Select(t => t.Text).ToList();
        Assert.Contains("343", texts);
        Assert.Contains("7.8", texts);
        Assert.DoesNotContain("343.0", texts);
    }

    [Fact]
    public void A_pie_draws_a_slice_per_point_and_its_share()
    {
        var c = Compile("slide chart/pie\n  point p\n  - A 50 @key\n  - B 30\n  - C 20");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        var slices = c.Slides[0].Elements.OfType<PolygonElement>().ToList();
        Assert.Equal(3, slices.Count);
        Assert.Single(slices, s => s.Fill == c.Deck.Theme.Accent);
        var texts = c.Slides[0].Elements.OfType<TextElement>().Select(t => t.Text).ToList();
        Assert.Contains("50%", texts);
        Assert.Contains("20%", texts);
    }

    [Fact]
    public void A_table_without_rows_shows_the_data_or_the_items()
    {
        var data = Compile("slide chart/table\n  point p\n  - a\n    - X 1\n    - Y 2\n  - b\n    - X 3\n    - Y 4");
        var texts = data.Slides[0].Elements.OfType<TextElement>().Select(t => t.Text).ToList();
        Assert.Contains("a", texts);
        Assert.Contains("4", texts);

        var items = Compile("slide chart/table\n  point p\n  - Measures\n    real widths\n  - Explains\n    every finding");
        Assert.DoesNotContain(items.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        Assert.Contains(items.Slides[0].Elements, e => e is TextElement t && t.Text.Contains("every"));
    }
}
