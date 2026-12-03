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
    public void Layering_is_look_then_template_then_inline_theme_then_accent()
    {
        var c = Compile("""
            deck d
              look ink
              template t.kwt

            theme
              colors
                line #445566

            slide text/statement
              point p
            """, "theme\n  colors\n    accent #F5B041\n    line #112233\n  footer from the template\n");
        var t = c.Deck.Theme;
        Assert.Equal(Theme.Get("ink").Bg, t.Bg);               // look
        Assert.Equal(Rgb.Parse("#F5B041"), t.Accent);          // template
        Assert.Equal(Rgb.Parse("#445566"), t.Line);            // inline theme over template
        Assert.Equal("from the template", t.Footer);

        var accented = Compile("deck d\n  template t.kwt\n  accent #0B5394\n\nslide text/statement\n  point p");
        Assert.Equal(Rgb.Parse("#0B5394"), accented.Deck.Theme.Accent);
    }

    [Fact]
    public void Findings_in_a_template_point_at_the_template_line()
    {
        var deck = "deck d\n  template t.kwt\n\nslide text/statement\n  point p";
        var c = Compile(deck, "theme\n  colors\n    acent #112233\n    fg #EEEEEE\n");
        var unknown = Assert.Single(c.Diagnostics, d => d.Code == "KW201");
        Assert.StartsWith("t.kwt:3:", unknown.Message);
        Assert.Equal("Did you mean `accent`?", unknown.Hint);
        Assert.Equal(deck.IndexOf("t.kwt", StringComparison.Ordinal), unknown.Span.Start);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW205" && d.Message.StartsWith("fg on bg"));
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
        var c = Compile("theme\n  base field\n  footer x\n");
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
