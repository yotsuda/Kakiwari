using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class PaletteTests
{
    private static List<RectElement> Rects(Compilation c, int slide = 0) => c.Slides[slide].Elements.OfType<RectElement>().ToList();

    [Fact]
    public void A_chosen_palette_gives_the_accent_and_an_unknown_one_is_reported()
    {
        var cool = Compilation.Create("deck d\n  palette cool\n\nslide text/statement\n  point p\n");
        Assert.Equal(Hues.Get("cool")!.On(cool.Deck.Theme.Bg, cool.Deck.Theme.Fg).Order[0], cool.Deck.Theme.Accent);
        var own = Compilation.Create("deck d\n  palette cool\n  accent #884422\n\nslide text/statement\n  point p\n");
        Assert.Equal(Rgb.Parse("#884422"), own.Deck.Theme.Accent);   // a written accent wins
        Assert.Contains(Compilation.Create("deck d\n  palette coool\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code == "KW206" && d.Hint!.Contains("`cool`"));
    }

    [Fact]
    public void Series_take_the_palette_s_colors_and_a_keyed_series_the_accent()
    {
        const string text = "slide chart/column\n  point p\n  - A\n    - x 1\n    - y 2\n  - B\n    - x 3\n    - y 4\n";
        var c = Compilation.Create(text);
        var bars = Rects(c).Where(r => r.H > 10 && r.W > 40).Select(r => r.Fill).Distinct().ToList();
        Assert.True(bars.Count >= 2);
        Assert.DoesNotContain(bars, b => b == c.Deck.Theme.Muted.Mix(c.Deck.Theme.Bg, 0.45));

        // The trial: `@key` on the second series did nothing, the first stayed in the accent.
        var keyed = Compilation.Create(text.Replace("  - B\n", "  - B @key\n"));
        var accent = keyed.Deck.Theme.Accent;
        var xs = Rects(keyed).Where(r => r.Fill == accent && r.H > 10 && r.W > 40).ToList();
        Assert.Equal(2, xs.Count);   // B's two bars
    }

    [Fact]
    public void A_color_mark_paints_a_point_an_item_or_a_row_any_color()
    {
        var c = Compilation.Create("slide chart/column\n  point p\n  - x 1 @color(#123456)\n  - y 2\n");
        Assert.Contains(Rects(c), r => r.Fill == Rgb.Parse("#123456"));
        var cards = Compilation.Create("slide list/cards\n  point p\n  - A @color(red)\n  - B\n");
        Assert.Contains(Rects(cards), r => r.Fill == cards.Deck.Theme.Hues.On(cards.Deck.Theme.Bg, cards.Deck.Theme.Fg).Color("red"));
        Assert.Contains(Compilation.Create("slide list/cards\n  point p\n  - A @color(sky)\n").Diagnostics, d => d.Code == "KW206");
    }

    [Fact]
    public void Several_slices_can_be_the_key()
    {
        var c = Compilation.Create("slide chart/pie\n  point p\n  - a 30 @key\n  - b 20 @key\n  - c 50\n");
        Assert.Equal(2, c.Slides[0].Elements.OfType<PolygonElement>().Count(p => p.Fill == c.Deck.Theme.Accent));
    }

    [Fact]
    public void Strong_words_can_have_a_color_of_their_own()
    {
        var c = Compilation.Create("slide text/statement\n  point The **blue**{blue} light and the **red**{#AA0000} one\n");
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        Assert.Equal(Rgb.Parse("#AA0000"), texts.First(t => t.Text == "red").Fill);
        Assert.NotEqual(texts.First(t => t.Text == "red").Fill, texts.First(t => t.Text == "blue").Fill);
        Assert.DoesNotContain(texts, t => t.Text.Contains('{'));
    }

    [Fact]
    public void A_table_can_share_its_width_as_written()
    {
        static float FirstColumnX(Compilation c) => c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text == "two").X;
        const string text = "slide chart/table\n  point p\n  | one | two |\n  | a | b |\n";
        var even = Compilation.Create(text);
        var wide = Compilation.Create(text.Replace("  | one", "  widths 70 30\n  | one"));
        Assert.True(FirstColumnX(wide) > FirstColumnX(even));
        Assert.Contains(Compilation.Create(text.Replace("  | one", "  widths 70\n  | one")).Diagnostics, d => d.Code == "KW206");
    }

    [Fact]
    public void A_fan_runs_down_unless_told_otherwise()
    {
        const string text = "slide process/flow\n  point p\n  - W #w\n  - A #a\n  - B #b\n  - C #c\n  - D #d\n  - E #e\n  edge w -> a\n  edge w -> b\n  edge w -> c\n  edge w -> d\n  edge w -> e\n";
        var c = Compilation.Create(text);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW301");
        var a = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text == "A");
        var e = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text == "E");
        Assert.Equal(a.Baseline, e.Baseline);   // side by side
    }

    [Fact]
    public void A_built_line_grows_point_by_point()
    {
        var c = Compilation.Create("slide chart/line @build\n  point p\n  - Q1 1\n  - Q2 2\n  - Q3 3\n");
        // Click by click: one point and no line, then two points and one stretch, then all.
        static int Stretches(IReadOnlyList<Element> step) => step.OfType<LineElement>().Count(l => l.Y1 != l.Y2 && l.X1 != l.X2);
        Assert.Equal([0, 0, 1, 2], c.Slides[0].Steps.Select(Stretches));
        Assert.Equal([0, 1, 2, 3], c.Slides[0].Steps.Select(s => s.OfType<EllipseElement>().Count()));
    }
}
