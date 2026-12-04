using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class PaletteTests
{
    private static List<RectElement> Rects(Compilation c, int slide = 0) => c.Slides[slide].Elements.OfType<RectElement>().ToList();

    [Fact]
    public void Every_preset_reads_and_its_five_are_told_apart_by_name()
    {
        var problems = new List<string>();
        foreach (var name in Hues.Names)
        {
            var t = Theme.Get(name);
            void Need(string what, Rgb a, Rgb b, double floor)
            {
                if (Rgb.Contrast(a, b) < floor) problems.Add($"{name}: {what} {Rgb.Contrast(a, b):0.00} < {floor}");
            }
            Need("text/background", t.Fg, t.Bg, 7);
            Need("text/surface", t.Fg, t.Bg2, 4.5);
            Need("subtext/background", t.Muted, t.Bg, 4.5);
            Need("subtext/surface", t.Muted, t.Bg2, 4.5);
            Need("emphasis/background", t.Accent, t.Bg, 3);
            Need("on-emphasis/emphasis", t.OnAccent, t.Accent, 4.5);
            var inverse = t.For("inverse");                                       // the page the other way round
            Need("inv-emphasis/text", inverse.Accent, inverse.Bg, 3);
            Need("words on inv-emphasis", inverse.OnAccent, inverse.Accent, 4.5);
            Need("subtext on the inverse page", inverse.Muted, inverse.Bg, 4.5);
            var names = Hues.SlotNames.Select(s => Hues.NameOf(t.Hues.Area(s)!.Value)).ToList();
            if (names.Distinct().Count() != Hues.Size) problems.Add($"{name}: five names {string.Join(",", names)}");
            if (Rgb.Distance(t.Fg, t.Accent) < 25) problems.Add($"{name}: text and emphasis alike");
            // Red, blue and green are the colors words are named in (夕焼けは**赤い**{red}): they read as words (KW215 otherwise).
            // Yellow and orange never do, nor a pale palette's (calm, sakura): those are for areas.
            if (name is not ("calm" or "sakura"))
                foreach (var s in Hues.SlotNames.Skip(1))
                    if (t.Hues.Area(s) is { } c && Hues.NameOf(c) is "red" or "blue" or "green" && Rgb.Contrast(c, t.Bg) < 3)
                        problems.Add($"{name}: {Hues.NameOf(c)} {c} as words {Rgb.Contrast(c, t.Bg):0.00}");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Colors_written_from_a_preset_are_that_preset_and_a_color_outside_the_five_is_reported()
    {
        // A preset written out is the preset: its grounds, its text, its emphasis.
        static string Block(string preset) => "deck d\n  theme plain\n    colors\n" + string.Concat(Hues.Preset(preset)!.Select(l => $"      {l.Role} {l.Color.Hex}\n"));
        var field = Compilation.Create(Block("field") + "\nslide text/statement\n  point p\n");
        Assert.Equal(Theme.Get("field").Bg, field.Deck.Theme.Bg);
        Assert.Equal(Theme.Get("field").Fg, field.Deck.Theme.Fg);
        Assert.Equal(Theme.Get("field").Accent, field.Deck.Theme.Accent);
        Assert.DoesNotContain(field.Diagnostics, d => d.Code is "KW205" or "KW206");
        var ink = Compilation.Create(Block("ink") + "\nslide text/statement\n  point p\n");
        Assert.True(ink.Deck.Theme.Bg.Luminance < 0.05);   // ink is the dark one
        // No colors written: paper.
        Assert.Equal(Theme.Get("paper").Bg, Compilation.Create("slide text/statement\n  point p\n").Deck.Theme.Bg);
        // A name the five lack is its standard tone, and the step outside the palette is reported; a role never is.
        var teal = Compilation.Create(Block("classic") + "\nslide list/cards\n  point p\n  - A @color(teal)\n  - B @color(color2)\n");
        Assert.Single(teal.Diagnostics, d => d.Code == "KW206" && d.Message.Contains("`teal`"));
        var bar = teal.Slides[0].Elements.OfType<RectElement>().First(r => r.H <= 10 && r.W > 100);
        Assert.Equal(teal.Deck.Theme.Hues.Color("teal"), bar.Fill);
        Assert.Equal(5, Hues.Get("classic")!.OrderNames.Count);
        // A preset is written with the inverse page's emphasis right under the emphasis.
        Assert.Equal(["background", "text", "emphasis", "inv-emphasis", "color2", "color3", "color4", "color5"], Hues.Preset("classic")!.Select(l => l.Role).ToList());
        // `@fixed` is the editor's: the deck reads the color as written.
        Assert.DoesNotContain(Compilation.Create("deck d\n  theme plain\n    colors\n      emphasis #1B3A6B @fixed\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Severity == Severity.Error);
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
        Assert.Contains(Rects(cards), r => r.Fill == cards.Deck.Theme.Hues.Color("red"));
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
