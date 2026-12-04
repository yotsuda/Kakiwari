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
        var head = $"deck d\n  theme {look}\n    colors\n";
        var edit = ColorsEditor.Preset(head, 2, palette)!.Value;
        return Compilation.Create(head + edit.Text + Body);
    }

    [Fact]
    public void A_slide_too_full_beside_the_headline_column_is_laid_out_wide()
    {
        // band: a short slide keeps its headline in the band; one with a line of code wider than beside it goes wide,
        // the headline at the top, over the band made thin.
        const string head = "deck d\n  theme band\n\n";
        var fits = Compilation.Create(head + "slide list/cards\n  point Short\n  - One\n  - Two\n");
        var wide = Compilation.Create(head + "slide text/code\n  point Long lines\n  ```csharp\n  var reused = Reuse(green, previous.Green, everything, that, was, kept, from, the, last, tree);\n  ```\n");
        Assert.DoesNotContain(wide.Diagnostics, d => d.Code is "KW301" or "KW302");
        float HeadlineLeft(Compilation c) => c.Slides[0].Elements.OfType<TextBox>().First().X;
        float BandWidth(Compilation c) => c.Slides[0].Elements.Take(c.Slides[0].Backdrop).OfType<ShapeElement>().Max(s => s.Box.X + s.Box.W);
        Assert.True(BandWidth(fits) > 600 && HeadlineLeft(fits) < 600, "the headline on the band");
        Assert.True(BandWidth(wide) < 100 && HeadlineLeft(wide) >= Frame.Default.Left, "the band thin, the headline at the top");
    }


    [Fact]
    public void A_theme_does_not_make_a_slide_overflow_that_plain_holds()
    {
        // Every slide of every sample, under every theme: what fits plain fits there (a slide too full beside a
        // headline column is laid out wide).
        var samples = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples");
        static string WithTheme(string text, string look)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            var at = lines.FindIndex(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^  theme \S+\s*$"));
            if (at >= 0) lines[at] = "  theme " + look;
            else if (lines.FindIndex(l => l.StartsWith("deck", StringComparison.Ordinal)) is var deck and >= 0) lines.Insert(deck + 1, "  theme " + look);
            return string.Join("\n", lines);
        }
        static HashSet<int> Over(Compilation c) => c.Diagnostics.Where(d => d.Code is "KW301" or "KW302" or "KW311")
            .Select(d => c.Deck.Slides.FindIndex(s => s.Node.Span.Contains(d.Span.Start))).Where(i => i >= 0).ToHashSet();
        foreach (var file in Directory.GetFiles(samples, "*.kwr", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var plain = Over(Compilation.Create(WithTheme(text, "plain"), file));
            foreach (var look in Looks.Names)
            {
                var c = Compilation.Create(WithTheme(text, look), file);
                var extra = Over(c).Except(plain).ToList();
                Assert.True(extra.Count == 0, $"{Path.GetFileName(file)} under {look}: slide {string.Join(", ", extra.Select(i => i + 1))} overflows");
            }
        }
    }

    [Fact]
    public void A_cover_with_no_byline_may_use_the_bottom_margin()
    {
        // No footer and no page number on a cover: a sub low on it is not an overflow; with a byline under it, it is kept clear of it.
        const string art = "  ```svg\n  <svg viewBox=\"0 0 600 640\"><rect width=\"600\" height=\"640\" fill=\"color2\"/></svg>\n  ```\n";
        // The frame `stage` gave its cover before: the title low, the sub in the bottom margin.
        var low = "deck d\n  theme plain\n    frame cover 128 470 1792 920\n\nslide deck/cover\n  point 空はなぜ青く、夕焼けはなぜ赤いのか\n  sub 太陽の光と空気の粒の話\n" + art;
        var c = Compilation.Create(low);
        var sub = c.Slides[0].Elements.OfType<TextBox>().ElementAt(1);
        Assert.True(sub.Y + sub.LineHeight > SlideLayouter.SafeBottom + 32, $"the sub should sit low for this test: {sub.Y}");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW301");
        var withBy = Compilation.Create(low.Replace("  sub 太陽の光と空気の粒の話\n", "  sub 太陽の光と空気の粒の話\n  by 理科\n"));
        Assert.Contains(withBy.Diagnostics, d => d.Code == "KW301");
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
        var own = Compilation.Create("deck d\n  theme horizon\n    backdrop base\n      ```svg\n      <svg viewBox=\"0 0 1920 1080\"><rect x=\"0\" y=\"0\" width=\"40\" height=\"1080\" fill=\"color3\"/></svg>\n      ```\n    backdrop cover\n" + Body);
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
        // What a slide says lies in its frame (beside a headline column on a band of color, the part right of it)
        // and in the band at the bottom where the page number and the source go. A backdrop is free outside
        // those; inside them it is only a wash, faint against the ground, the text and the subtext reading on it.
        static bool Meets((float X, float Y, float W, float H) a, (float L, float T, float R, float B) r) =>
            a.X < r.R && a.X + a.W > r.L && a.Y < r.B && a.Y + a.H > r.T;
        var problems = new List<string>();
        var roles = new[] { "cover", "divider", "base", "closing" };
        var tones = new[] { "base", "surface", "base", "emphasis" };
        foreach (var look in Looks.Names)
            foreach (var palette in Hues.Names)
            {
                var c = Deck(look, palette);
                var theme = c.Deck.Theme;
                for (var i = 0; i < c.Slides.Count; i++)
                {
                    var slide = c.Slides[i];
                    var p = theme.For(tones[i]);
                    var f = theme.FrameOf(roles[i]);
                    var left = roles[i] == "base" && theme.Headline is { Side: true, Ground: not null } h ? f.Left + h.Width : f.Left;
                    var kept = new List<(float L, float T, float R, float B)> { (left, f.Top, f.Right, f.Bottom) };
                    if (roles[i] != "cover") kept.Add((left, 960, 1792, 1030));
                    foreach (var e in slide.Elements.Take(slide.Backdrop))
                    {
                        var b = e.Box;
                        var color = Fill(e) ?? (e as ShapeElement)?.Stroke;
                        // A design may stand a little into a corner of the frame (arc's circle): a twenty-fifth of it at most.
                        static float Within((float X, float Y, float W, float H) a, (float L, float T, float R, float B) r) =>
                            MathF.Max(0, MathF.Min(a.X + a.W, r.R) - MathF.Max(a.X, r.L)) * MathF.Max(0, MathF.Min(a.Y + a.H, r.B) - MathF.Max(a.Y, r.T));
                        if (color is not { } ink || kept.All(r => Within(b, r) <= (r.R - r.L) * (r.B - r.T) / 25)) continue;
                        var seen = slide.Background.Mix(ink, Opacity(e));
                        var faint = Rgb.Contrast(seen, slide.Background) < 1.3;
                        // A hairline (a notebook's rule) is crossed by the words, not read on: it need only be faint.
                        var hairline = MathF.Min(b.W, b.H) <= 3;
                        var reads = hairline || Rgb.Contrast(seen, p.Fg) >= 4.5 && Rgb.Contrast(seen, p.Muted) >= 4.5;
                        if (!faint || !reads)
                            problems.Add($"{look}/{palette} slide {i + 1}: {e.GetType().Name} at {b.X:0},{b.Y:0} {b.W:0}x{b.H:0} {seen} (faint {faint}, reads {reads})");
                    }
                }
                if (c.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } error) problems.Add($"{look}/{palette}: {error.Message}");
            }
        Assert.True(problems.Count == 0, string.Join("\n", problems.Take(40)));
    }

    [Fact]
    public void A_theme_block_frames_its_slides_and_places_its_headline()
    {
        var c = Compilation.Create("deck d\n  theme plain\n    frame base 400 128 1792 920\n    headline side 480\n    backdrop base\n      ```svg\n      <svg viewBox=\"0 0 1920 1080\"><rect x=\"0\" y=\"0\" width=\"320\" height=\"1080\" fill=\"color2\"/></svg>\n      ```\n\nslide list/cards\n  point Three things\n  - One\n  - Two\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        Assert.Equal(400, texts.First(t => t.Text.StartsWith("Three")).Box.X, 1);
        Assert.True(texts.First(t => t.Text == "One").Box.X >= 880);
        Assert.Contains(Compilation.Create("deck d\n  theme plain\n    frame base 900 128 400 920\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code == "KW206");
        Assert.Contains(Compilation.Create("deck d\n  theme plain\n    headline left\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code == "KW206");
    }

    [Fact]
    public void A_mistake_in_a_backdrop_of_ones_own_is_reported_once()
    {
        // A color no one knows, in a backdrop drawn under every content slide: one finding, at its line.
        const string deck = "deck d\n  theme plain\n    backdrop base\n      ```svg\n      <svg viewBox=\"0 0 1920 1080\"><rect x=\"0\" y=\"0\" width=\"40\" height=\"1080\" fill=\"skyblu\"/><circle cx=\"1920\" cy=\"0\" r=\"300\" fill=\"color2\"/></svg>\n      ```\n\nslide text/statement\n  point one\n\nslide text/statement\n  point two\n";
        var c = Compilation.Create(deck);
        var unknown = Assert.Single(c.Diagnostics, d => d.Code == "KW325");
        Assert.Contains("skyblu", deck.Substring(unknown.Span.Start, unknown.Span.Length));
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW320");   // past the slide's edge on purpose: not reported
        // Not well-formed: reported, once.
        Assert.Single(Compilation.Create(deck.Replace("</svg>", "")).Diagnostics, d => d.Code == "KW202");
        // The presets say nothing of themselves.
        Assert.DoesNotContain(Compilation.Create("deck d\n  theme arc\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code is "KW320" or "KW325" or "KW202");
    }

    [Fact]
    public void An_empty_colors_block_is_the_theme_s_palette_to_the_editor()
    {
        const string deck = "deck d\n  theme horizon\n    colors\n\nslide text/statement\n  point p\n";
        Assert.Equal(("ocean", true), ColorsEditor.PresetOf(deck, 2, "ocean"));
        Assert.Equal("paper", ColorsEditor.StepPreset(deck, 2, 1, "ocean").Name);   // the next after ocean, alphabetically
    }

    [Fact]
    public void A_side_headline_stands_in_a_column_and_the_content_beside_it()
    {
        foreach (var look in Looks.Names.Where(n => Looks.Get(n)!.Headline.Side))
        {
            var c = Compilation.Create($"deck d\n  theme {look}\n\nslide list/cards\n  kicker Step one\n  point Three things side by side\n  sub What they share\n  - One\n    a line\n  - Two\n  - Three\n");
            var theme = c.Deck.Theme;
            var column = theme.Headline;
            var f = theme.FrameOf("base");
            var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
            var head = texts.First(t => t.Text.StartsWith("Three things"));
            Assert.True(head.Box.X + head.Box.W <= f.Left + column.Width, look);                        // the headline in its column
            var card = texts.First(t => t.Text == "One");
            Assert.True(card.Box.X >= f.Left + column.Width, look);                                     // the content beside it
            Assert.True(Rgb.Contrast(head.Fill, column.Ground is { } g ? theme.For("base").Named(g)!.Value : c.Slides[0].Background) >= 4.5, look);
            Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        }
    }
}
