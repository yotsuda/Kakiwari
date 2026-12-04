using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class ThemeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kakiwari-theme-" + Guid.NewGuid().ToString("N"));

    public ThemeTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples");

    private Compilation Compile(string deck, string? template = null)
    {
        if (template is not null) File.WriteAllText(Path.Combine(_dir, "t.kwt"), template);
        var path = Path.Combine(_dir, "deck.kwr");
        return Compilation.Create(deck, path);
    }

    [Fact]
    public void Template_sample_is_clean_and_framed()
    {
        var path = Path.Combine(Samples, "acme", "review.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
        Assert.Equal("Noto Serif JP", c.Deck.Theme.HeadFamily);
        Assert.Equal(Rgb.Parse("#1B3A6B"), c.Deck.Theme.Accent);

        var content = c.Slides[2];
        Assert.Contains(content.Elements, e => e is ImageElement);                                // the logo
        Assert.Contains(content.Elements, e => e is TextElement t && t.Text.Contains("社外秘"));  // the footer
        Assert.Contains(content.Elements, e => e is TextElement t && t.Text.Contains("結果"));    // the section label

        var closing = c.Slides[^1];
        var logo = Assert.Single(closing.Elements.OfType<ImageElement>());
        Assert.NotEqual(content.Elements.OfType<ImageElement>().Single().Image.Path, logo.Image.Path);       // the inverse logo
    }

    [Fact]
    public void Layering_is_template_then_the_brief_s_colors_then_the_deck_s_theme()
    {
        var c = Compile("""
            deck d
              template t.kwt

            theme
              colors
                line #445566

            slide text/statement
              point p
            """, "theme\n  colors\n    background #15181D\n    emphasis #F5B041\n    line #112233\n  footer from the template\n");
        var t = c.Deck.Theme;
        Assert.Equal(Rgb.Parse("#15181D"), t.Bg);              // the template's colors
        Assert.True(t.Fg.Luminance > 0.5);                     // the text made to read on the template's dark ground
        Assert.Equal(Rgb.Parse("#445566"), t.Line);            // the deck's theme over the template
        Assert.Equal("from the template", t.Footer);

        // The brief's colors over the template's; the deck's own theme over both.
        var corporate = Compile("deck d\n  template t.kwt\n  colors\n    background #EEF1EC\n\ntheme\n  colors\n    emphasis #0B5394\n    color2 yellow\n\nslide list/cards\n  point p\n  - A @color(yellow)\n");
        Assert.Equal(Rgb.Parse("#EEF1EC"), corporate.Deck.Theme.Bg);
        Assert.Equal(Rgb.Parse("#0B5394"), corporate.Deck.Theme.Accent);   // dark enough to stand as it is
        Assert.Equal(Hues.Reference["yellow"], corporate.Deck.Theme.Hues.Area("yellow"));   // a color by name, in its standard tone
        Assert.Equal(Hues.Reference["yellow"], corporate.Deck.Theme.Hues.Area("color2"));
        Assert.Equal(5, Hues.SlotNames.Select(s => corporate.Deck.Theme.Hues.Area(s)).Distinct().Count());   // the other three made to go with them
        Assert.DoesNotContain(corporate.Diagnostics, d => d.Code == "KW206");
    }

    [Fact]
    public void A_name_is_a_color_of_the_five_only_if_one_is_that_color()
    {
        // Five greens: `green` is the greenest of them; `blue` is no green renamed, but the standard blue.
        var greens = Compile("deck d\n  colors\n    emphasis #1E6B3A\n    color2 #2E8B57\n    color3 #3CB371\n    color4 #6B8E23\n    color5 #228B22\n\nslide text/statement\n  point p");
        var hues = greens.Deck.Theme.Hues;
        Assert.Contains(hues.Area("green")!.Value, Hues.SlotNames.Select(s => hues.Area(s)!.Value));
        Assert.Equal(Hues.Reference["blue"], hues.Area("blue"));
        Assert.Equal(Hues.Reference["red"], hues.Color("red"));   // lines and words take the same color as areas
        // A role is always its own color.
        Assert.Equal(Rgb.Parse("#2E8B57"), hues.Area("color2"));
    }

    [Fact]
    public void The_five_are_the_same_on_every_slide_whatever_its_tone()
    {
        var c = Compile("deck d\n  colors\n    emphasis #C0502A\n    color4 #E8B33F\n\nslide text/statement\n  point p\n\nslide text/statement\n  tone inverse\n  point q");
        var t = c.Deck.Theme;
        foreach (var tone in new[] { "base", "surface", "inverse" })
            Assert.Equal(Rgb.Parse("#E8B33F"), t.For(tone).Hues.Color("color4"));
        Assert.Equal(Rgb.Parse("#C0502A"), t.For("surface").Accent);
        Assert.Equal(t.InvAccent, t.For("inverse").Accent);               // the inverse page's own emphasis, defined once
    }

    [Fact]
    public void One_color_written_makes_the_rest_go_with_it()
    {
        // A corporate navy alone: the other four made around the wheel, its complement first; the inverse page's emphasis from it.
        var one = Compile("theme\n  colors\n    emphasis #1B3A6B\n\nslide text/statement\n  point p");
        var hues = one.Deck.Theme.Hues;
        Assert.Equal(Rgb.Parse("#1B3A6B"), one.Deck.Theme.Accent);
        Assert.Equal(5, Hues.SlotNames.Select(s => hues.Area(s)).Distinct().Count());
        Assert.True(Rgb.Contrast(one.Deck.Theme.InvAccent, one.Deck.Theme.Fg) >= 3);
        var navy = Rgb.Parse("#1B3A6B").ToHsl().H;
        var second = hues.Area(hues.OrderNames[1])!.Value.ToHsl().H;
        Assert.True(Math.Abs(((second - navy) % 360 + 540) % 360 - 180) >= 175);   // 180° away: the complement
        Assert.Equal(Rgb.Parse("#1B3A6B"), hues.Area("blue"));   // the navy answers to blue, the color it is
        Assert.DoesNotContain(one.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");

        // A dark ground alone: the text turns light, the muted text and the second ground follow, all readable.
        var dark = Compile("theme\n  colors\n    background #102030\n\nslide text/statement\n  point p");
        var t = dark.Deck.Theme;
        Assert.True(Rgb.Contrast(t.Fg, t.Bg) >= 7 && t.Fg.Luminance > 0.5);
        Assert.True(Rgb.Contrast(t.Muted, t.Bg) >= 4.5 && Rgb.Contrast(t.Muted, t.Bg2) >= 4.5);
        Assert.DoesNotContain(dark.Diagnostics, d => d.Code == "KW205");
    }

    [Fact]
    public void Findings_in_a_template_point_at_the_template_line()
    {
        var deck = "deck d\n  template t.kwt\n\nslide text/statement\n  point p";
        var c = Compile(deck, "theme\n  colors\n    emphsis #112233\n    background #FFFFFF @fixed\n    text #EEEEEE @fixed\n");
        var unknown = Assert.Single(c.Diagnostics, d => d.Code == "KW201");
        Assert.StartsWith("t.kwt:3:", unknown.Message);
        Assert.Equal("Did you mean `emphasis`?", unknown.Hint);
        Assert.Equal(deck.IndexOf("t.kwt", StringComparison.Ordinal), unknown.Span.Start);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW205" && d.Message.StartsWith("`text` on `background`"));
    }

    [Fact]
    public void Missing_template_and_missing_font_are_reported()
    {
        var c = Compile("deck d\n  template nowhere.kwt\n\nslide text/statement\n  point p");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW209");

        var fonts = Compile("theme\n  fonts\n    head No Such Family 123\n\nslide text/statement\n  point p");
        var missing = Assert.Single(fonts.Diagnostics, d => d.Code == "KW210");
        Assert.Contains("No Such Family 123", missing.Message);
        Assert.Equal(Theme.DefaultSans, fonts.Fonts.Family(FaceKind.Head));
    }

    [Fact]
    public void A_theme_file_alone_is_not_a_broken_deck()
    {
        var c = Compile("theme\n  colors\n    background #EEF1EC\n  footer x\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info);
    }

    [Fact]
    public void Section_label_follows_a_renamed_section_through_the_cache()
    {
        var text = "theme\n  section-label on\n\nsection Before\n\nslide text/statement\n  point p\n";
        var first = Compile(text);
        var renamed = Compilation.Create(text.Replace("Before", "After"), Path.Combine(_dir, "deck.kwr"), first);
        Assert.Equal(1, renamed.LaidOut);
        Assert.Contains(renamed.Slides[0].Elements, e => e is TextElement t && t.Text.Contains("After"));
    }
}
