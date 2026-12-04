using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class LookTests
{
    private const string Body = """

        slide deck/cover
          point A title that runs to two lines on the cover
          sub What it is about

        slide deck/divider
          point A section

        slide list/cards
          point Three things side by side
          - One
            a line under it
          - Two
          - Three

        slide deck/closing
          point The ask
        """;

    /// <summary>A deck with the look and the palette written out as the editor would.</summary>
    private static Compilation Deck(string look, string palette)
    {
        var head = $"deck d\n  theme {look}\n  colors\n";
        var edit = ColorsEditor.Preset(head, 2, palette)!.Value;
        return Compilation.Create(head + edit.Text + Body);
    }

    [Fact]
    public void A_preset_theme_brings_its_palette_and_draws_its_backdrops_under_the_slides()
    {
        var c = Compilation.Create("deck d\n  theme studio\n" + Body);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity == Severity.Error));
        Assert.Equal(Theme.Get("slate").Bg, c.Deck.Theme.Bg);
        Assert.All(c.Slides, s => Assert.True(s.Backdrop > 0));
        // A plain deck has none.
        Assert.All(Compilation.Create("deck d\n" + Body).Slides, s => Assert.Equal(0, s.Backdrop));
        // An unknown theme is named, with what there is.
        Assert.Contains(Compilation.Create("deck d\n  theme studoi\n" + Body).Diagnostics, d => d.Code == "KW206" && d.Hint!.Contains("`studio`"));
    }

    [Fact]
    public void A_theme_block_draws_its_own_backdrop_or_none()
    {
        var own = Compilation.Create("deck d\n  theme horizon\n\ntheme\n  backdrop base\n    ```svg\n    <svg viewBox=\"0 0 1920 1080\"><rect x=\"0\" y=\"0\" width=\"40\" height=\"1080\" fill=\"color3\"/></svg>\n    ```\n  backdrop cover\n" + Body);
        Assert.Empty(own.Diagnostics.Where(d => d.Severity == Severity.Error));
        Assert.Equal(0, own.Slides[0].Backdrop);                       // `backdrop cover` with nothing under it: none
        var cards = own.Slides[2];
        Assert.Equal(1, cards.Backdrop);
        Assert.Equal(own.Deck.Theme.Hues.Area("color3"), Fill(cards.Elements[0]));
    }

    private static Rgb? Fill(Element e) => e switch
    {
        RectElement r => r.Fill,
        ShapeElement s => s.Fill,
        PolygonElement p => p.Fill,
        EllipseElement el => el.Fill,
        _ => null,
    };

    private static float Opacity(Element e) => e is ShapeElement s ? s.Opacity : 1;

    [Fact]
    public void Every_theme_with_every_palette_keeps_its_backdrop_out_of_the_way()
    {
        var problems = new List<string>();
        foreach (var look in Looks.Names)
            foreach (var palette in Hues.Names)
            {
                var c = Deck(look, palette);
                var tones = new[] { "base", "surface", "base", "emphasis" };   // cover, divider, cards, closing
                for (var i = 0; i < c.Slides.Count; i++)
                {
                    var slide = c.Slides[i];
                    var p = c.Deck.Theme.For(tones[i]);
                    foreach (var e in slide.Elements.Take(slide.Backdrop))
                    {
                        var b = e.Box;
                        var inEdges = b.X + b.W <= 96 || b.X >= 1824 || b.Y + b.H <= 40 || b.Y >= 1050;
                        if (inEdges || Fill(e) is not { } fill) continue;
                        // Farther in, a wash: faint against the ground, and the text and the subtext read on it.
                        var seen = slide.Background.Mix(fill, Opacity(e));
                        var faint = Rgb.Contrast(seen, slide.Background) < 1.3;
                        var reads = Rgb.Contrast(seen, p.Fg) >= 4.5 && Rgb.Contrast(seen, p.Muted) >= 4.5;
                        if (!faint || !reads)
                            problems.Add($"{look}/{palette} slide {i + 1}: {e.GetType().Name} at {b.X:0},{b.Y:0} {b.W:0}x{b.H:0} {seen} (faint {faint}, reads {reads})");
                    }
                }
                if (c.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } error) problems.Add($"{look}/{palette}: {error.Message}");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
