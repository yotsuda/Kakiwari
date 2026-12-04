using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class DrawingTests
{
    private static Compilation Drawing(string svg, string marks = "") =>
        Compilation.Create($"deck d\n  lang en\n\nslide picture/drawing{marks}\n  point p\n  ```svg\n" + string.Join("\n", svg.Split('\n').Select(l => "  " + l)) + "\n  ```\n");

    [Fact]
    public void A_built_drawing_s_steps_are_named_by_the_words_its_labels_show()
    {
        var c = Drawing("<svg viewBox=\"0 0 400 200\">\n<g><rect x=\"0\" y=\"0\" width=\"100\" height=\"100\"/></g>\n<g><text x=\"200\" y=\"100\" font-size=\"24\">**3 次**{red}：ちょうどよい</text></g>\n</svg>", " @build");
        var story = Report.Story(c);
        Assert.Contains("1 group 1 · 2 3 次：ちょうどよい", story);
        Assert.DoesNotContain("**", story);
    }

    [Fact]
    public void Words_in_a_named_color_are_drawn_readable_on_what_they_sit_on()
    {
        // notebook's color4 is a pale yellow: as a line it shows, as words on the page it would not.
        var c = Compilation.Create("deck d\n  lang en\n  theme notebook\n\nslide picture/drawing\n  point p\n  ```svg\n  <svg viewBox=\"0 0 400 200\">\n"
            + "  <line x1=\"10\" y1=\"70\" x2=\"190\" y2=\"70\" stroke=\"color4\" stroke-width=\"4\"/>\n"
            + "  <text x=\"10\" y=\"40\" font-size=\"24\" fill=\"color4\">pale named</text>\n"
            + "  <rect x=\"200\" y=\"100\" width=\"190\" height=\"90\" fill=\"text\"/>\n"
            + "  <text x=\"210\" y=\"150\" font-size=\"24\">on dark</text>\n  </svg>\n  ```\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW323");
        var theme = c.Deck.Theme;
        var words = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var named = words.Single(t => t.Text == "pale named").Fill;
        Assert.NotEqual(c.Slides[0].Elements.OfType<ShapeElement>().First(s => s.Stroke is not null).Stroke, named);   // the line keeps the slot's own color
        Assert.True(Rgb.Contrast(named, theme.Bg) >= 3);
        Assert.True(named.B < named.R, $"{named}");                         // still a yellow, only darker
        Assert.True(Rgb.Contrast(words.Single(t => t.Text == "on dark").Fill, theme.Fg) >= 3);
    }

    [Fact]
    public void Shapes_and_words_are_fitted_under_the_headline_in_the_deck_s_colors()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<rect x=\"0\" y=\"0\" width=\"50\" height=\"50\" fill=\"blue\"/>\n<line x1=\"50\" y1=\"25\" x2=\"100\" y2=\"25\" stroke=\"emphasis\" stroke-width=\"2\" marker-end=\"url(#a)\"/>\n<text x=\"75\" y=\"45\" font-size=\"6\" text-anchor=\"middle\">Light</text>\n</svg>");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        var shapes = c.Slides[0].Elements.OfType<ShapeElement>().ToList();
        var theme = c.Deck.Theme;
        Assert.Equal(theme.Hues.Color("blue"), shapes[0].Fill);
        Assert.True(shapes[1].ArrowEnd && shapes[1].Stroke == theme.Accent);
        var box = shapes[0].Box;
        Assert.InRange(box.W, 600, 900);                 // scaled: half of a drawing as wide as the slide allows
        Assert.Contains(c.Slides[0].Elements, e => e is TextBox);   // the words stay text, editable in PowerPoint
    }

    [Fact]
    public void A_label_off_the_drawing_on_another_too_small_or_lost_is_reported()
    {
        var c = Drawing("<svg viewBox=\"0 0 400 200\">\n<text x=\"390\" y=\"20\" font-size=\"20\">Far too far</text>\n<text x=\"10\" y=\"100\" font-size=\"20\">One</text>\n<text x=\"12\" y=\"104\" font-size=\"20\">Two</text>\n<text x=\"10\" y=\"190\" font-size=\"3\">tiny</text>\n<rect x=\"200\" y=\"120\" width=\"190\" height=\"70\" fill=\"text\"/>\n<text x=\"220\" y=\"160\" font-size=\"20\" fill=\"#333333\">dark on dark</text>\n<line x1=\"0\" y1=\"60\" x2=\"200\" y2=\"60\" stroke=\"text\"/>\n<text x=\"20\" y=\"66\" font-size=\"20\">crossed</text>\n</svg>");
        var codes = c.Diagnostics.Select(d => d.Code).ToList();
        Assert.Contains("KW320", codes);
        Assert.Contains("KW321", codes);
        Assert.Contains("KW322", codes);
        Assert.Contains("KW323", codes);
        Assert.Equal(2, codes.Count(x => x == "KW321"));   // the overlap and the line through a label
        // Each finding points at the line it is about.
        var tiny = c.Diagnostics.First(d => d.Code == "KW322");
        Assert.Contains("tiny", c.Tree.Text.Text.Substring(tiny.Span.Start, tiny.Span.Length));
    }

    [Fact]
    public void Broken_svg_unknown_colors_and_elements_are_reported_at_their_lines()
    {
        var broken = Drawing("<svg viewBox=\"0 0 10 10\">\n<rect x=\"0\" y=\"0\" width=\"5\" height=\"5\">\n</svg>");
        var error = Assert.Single(broken.Diagnostics, d => d.Code == "KW202");
        Assert.Equal(Severity.Error, error.Severity);
        var odd = Drawing("<svg viewBox=\"0 0 10 10\">\n<rect width=\"5\" height=\"5\" fill=\"skyish\"/>\n<image href=\"a.png\"/>\n</svg>");
        Assert.Contains(odd.Diagnostics, d => d.Code == "KW325");
        Assert.Contains(odd.Diagnostics, d => d.Code == "KW324");
        Assert.Contains(Compilation.Create("slide picture/drawing\n  point p\n").Diagnostics, d => d.Code == "KW204");
    }

    [Fact]
    public void Paths_transforms_and_arcs_become_points()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 100\">\n<g transform=\"translate(50 0)\">\n<path d=\"M 0 0 L 10 0 Q 20 10 10 20 A 10 10 0 0 1 0 20 Z\" fill=\"green\"/>\n</g>\n</svg>");
        var shape = Assert.Single(c.Slides[0].Elements.OfType<ShapeElement>());
        Assert.True(shape.Closed);
        Assert.True(shape.Points.Count > 30);   // the curve and the arc flattened
        var plain = Drawing("<svg viewBox=\"0 0 100 100\">\n<path d=\"M 0 0 L 10 0 Q 20 10 10 20 A 10 10 0 0 1 0 20 Z\" fill=\"green\"/>\n</svg>");
        var moved = shape.Points[0].X - plain.Slides[0].Elements.OfType<ShapeElement>().Single().Points[0].X;
        Assert.True(moved > 100);   // 50 units to the right, scaled
    }

    [Fact]
    public void Gradients_stay_gradients_and_areas_keep_their_true_tone()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<defs>\n<linearGradient id=\"sky\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"blue\"/><stop offset=\"100%\" stop-color=\"#FFFFFF\"/></linearGradient>\n<radialGradient id=\"glow\"><stop offset=\"0\" stop-color=\"yellow\"/><stop offset=\"1\" stop-color=\"yellow\" stop-opacity=\"0\"/></radialGradient>\n</defs>\n<rect width=\"100\" height=\"40\" fill=\"url(#sky)\"/>\n<circle cx=\"80\" cy=\"10\" r=\"8\" fill=\"url(#glow)\"/>\n<circle cx=\"80\" cy=\"10\" r=\"4\" fill=\"yellow\"/>\n<rect y=\"40\" width=\"100\" height=\"10\" fill=\"green-light\"/>\n</svg>");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        var shapes = c.Slides[0].Elements.OfType<ShapeElement>().ToList();
        var sky = shapes[0].Gradient!;
        Assert.False(sky.Radial);
        Assert.True(sky.Y2 > sky.Y1 && sky.X1 == sky.X2);           // top to bottom over the rectangle
        Assert.Equal(Rgb.Parse("#FFFFFF"), sky.Stops[^1].Color);
        Assert.True(shapes[1].Gradient!.Radial && shapes[1].Gradient!.Stops[^1].Alpha == 0);
        var hues = c.Deck.Theme.Hues;
        Assert.Equal(hues.Area("yellow"), shapes[2].Fill);          // a sunny yellow, not darkened as a line would be
        Assert.Equal(hues.Area("green")!.Value.Mix(new Rgb(255, 255, 255), 0.45), shapes[3].Fill);
        Assert.Contains("radialGradient", Kakiwari.Render.SvgRenderer.Render(c.Slides[0], c.Fonts));
    }

    [Fact]
    public void A_label_across_the_edge_of_a_filled_shape_is_reported_inside_it_is_not()
    {
        static IEnumerable<string> Codes(string text) => Drawing($"<svg viewBox=\"0 0 400 200\">\n<rect x=\"100\" y=\"50\" width=\"200\" height=\"100\" fill=\"blue-pale\"/>\n{text}\n</svg>").Diagnostics.Select(d => d.Code);
        Assert.Contains("KW321", Codes("<text x=\"250\" y=\"100\" font-size=\"20\">half in, half out</text>"));
        Assert.DoesNotContain("KW321", Codes("<text x=\"120\" y=\"100\" font-size=\"20\">inside</text>"));
        Assert.DoesNotContain("KW321", Codes("<text x=\"120\" y=\"190\" font-size=\"20\">below</text>"));
    }

    [Fact]
    public void A_tspan_can_be_raised_for_a_power()
    {
        var c = Drawing("<svg viewBox=\"0 0 400 100\">\n<text x=\"20\" y=\"60\" font-size=\"30\">1/λ<tspan baseline-shift=\"super\">4</tspan> of it</text>\n</svg>");
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var power = texts.Single(t => t.Text == "4");
        var body = texts.First(t => t.Text.StartsWith("1/", StringComparison.Ordinal));
        Assert.True(power.Baseline < body.Baseline && power.Size < body.Size);
        Assert.True(texts.Single(t => t.Text.Contains("of")).X > power.X);   // the line goes on after it
    }

    [Fact]
    public void A_shape_past_the_viewbox_is_reported()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<circle cx=\"50\" cy=\"50\" r=\"30\" fill=\"blue\"/>\n</svg>");
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW320");
        Assert.Contains("shape", d.Message);
    }

    [Fact]
    public void A_cover_can_carry_a_drawing_on_its_right()
    {
        var c = Compilation.Create("deck d\n  lang en\n\nslide deck/cover\n  point A title that is long enough to wrap\n  ```svg\n  <svg viewBox=\"0 0 100 100\">\n    <circle cx=\"50\" cy=\"50\" r=\"50\" fill=\"orange\"/>\n  </svg>\n  ```\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code is "KW211" || d.Severity is Severity.Error or Severity.Warning);
        var art = Assert.Single(c.Slides[0].Elements.OfType<ShapeElement>());
        var title = c.Slides[0].Elements.OfType<TextElement>().First();
        Assert.True(art.Box.X > SlideLayout.Width / 2 - 50);
        Assert.True(c.Slides[0].Elements.OfType<TextElement>().All(t => t.X < art.Box.X));
    }

    [Fact]
    public void A_few_short_steps_are_set_larger_but_never_over_the_headline()
    {
        var few = Compilation.Create("slide process/steps\n  point p\n  - Write\n    a line\n  - Check\n    a line\n");
        var many = Compilation.Create("slide process/steps\n  point p\n" + string.Concat(Enumerable.Range(1, 5).Select(i => $"  - Step {i}\n    one line of text\n    and another line\n    and a third one\n")));
        static float Size(Compilation c, string start) => c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text.StartsWith(start, StringComparison.Ordinal)).Size;
        Assert.True(Size(few, "a line") > SlideLayouter.BaseBody.Size);
        Assert.True(Size(few, "Write") < SlideLayouter.Head.Size);
        Assert.True(Size(many, "one line") < Size(few, "a line"));   // the fuller slide grows less
        Assert.DoesNotContain(few.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning && d.Code != "KW401");
    }

    [Fact]
    public void Powers_and_indexes_are_set_small_raised_or_lowered_and_written_ones_too()
    {
        var c = Compilation.Create("slide text/statement\n  point 1/λ^4^ and H~2~O and CO₂\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW318");   // ₂ is set as a lowered 2, not looked up in the face
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var line = texts.First(t => t.Text.StartsWith("1/", StringComparison.Ordinal));
        var power = texts.Single(t => t.Text == "4");
        var indexes = texts.Where(t => t.Text == "2").ToList();
        Assert.True(power.Baseline < line.Baseline && power.Size < line.Size);
        Assert.Equal(2, indexes.Count);
        Assert.All(indexes, i => Assert.True(i.Baseline > line.Baseline));
        Assert.Contains(c.Slides[0].Elements.OfType<TextBox>().SelectMany(b => b.Lines).SelectMany(l => l), r => r.Shift == 1 && r.Text == "4");
        Assert.Contains("1/λ^ 4^", Compilation.Create("slide text/statement\n  point 1/λ^ 4^\n").Slides[0].Elements.OfType<TextElement>().Select(t => t.Text).Aggregate("", (a, b) => a + b));   // with a space it is text
    }

    [Fact]
    public void Beside_a_key_a_color_that_means_something_fades_instead_of_going_grey()
    {
        var c = Compilation.Create("slide chart/column\n  point p\n  - violet 9 @color(purple)\n  - blue 6 @color(blue) @key\n  - plain 3\n");
        var bars = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.W > 40 && r.H > 10).ToList();
        var theme = c.Deck.Theme;
        var purple = theme.Hues.Color("purple")!.Value;
        Assert.Equal(purple.Mix(theme.Bg, 0.6), bars[0].Fill);              // faded, still purple
        Assert.Equal(theme.Hues.Color("blue"), bars[1].Fill);
        Assert.Equal(theme.Muted.Mix(theme.Bg, 0.45), bars[2].Fill);       // nothing to keep: grey
    }

    [Fact]
    public void A_line_can_fade_along_its_length()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 20\">\n<defs><linearGradient id=\"f\"><stop offset=\"0\" stop-color=\"blue\"/><stop offset=\"1\" stop-color=\"blue\" stop-opacity=\"0\"/></linearGradient></defs>\n<line x1=\"0\" y1=\"10\" x2=\"100\" y2=\"10\" stroke=\"url(#f)\" stroke-width=\"4\"/>\n</svg>");
        var line = Assert.Single(c.Slides[0].Elements.OfType<ShapeElement>());
        Assert.NotNull(line.StrokeGradient);
        Assert.True(line.StrokeGradient!.X2 > line.StrokeGradient.X1);   // along the line, though the line has no height
        Assert.Contains("stroke=\"url(#", Kakiwari.Render.SvgRenderer.Render(c.Slides[0], c.Fonts));
    }

    [Fact]
    public void A_lead_line_stands_under_any_headline_and_short_cards_stand_tall()
    {
        var c = Compilation.Create("slide list/cards\n  point The point\n  sub The lead\n  - A\n    a\n  - B\n    b\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW211");
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var head = texts.First(t => t.Text.StartsWith("The point", StringComparison.Ordinal));
        var lead = texts.First(t => t.Text == "The lead");
        Assert.True(lead.Baseline > head.Baseline && lead.Size < head.Size);
        var card = c.Slides[0].Elements.OfType<RectElement>().First(r => r.W > 300);
        Assert.True(card.H > 400);   // two one-line cards stand tall, not a thin strip
        Assert.Contains(Compilation.Create("slide text/quote\n  point q\n  sub s\n").Diagnostics, d => d.Code == "KW211");   // a quote has no lead
    }

    [Fact]
    public void A_name_the_six_lack_is_its_standard_tone_in_a_drawing_too_and_reported()
    {
        // paper has no teal: teal-light is the standard teal, lightened, and the step outside the palette is reported;
        // the same color written as #RRGGBB is meant, and is not.
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<rect width=\"100\" height=\"50\" fill=\"teal-light\"/>\n</svg>");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW206" && d.Message.Contains("`teal`"));
        Assert.DoesNotContain(Drawing("<svg viewBox=\"0 0 100 50\">\n<rect width=\"100\" height=\"50\" fill=\"#9FD8D8\"/>\n</svg>").Diagnostics, d => d.Code == "KW206");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW325");
        Assert.Equal(Hues.Reference["teal"].Mix(new Rgb(255, 255, 255), 0.45), c.Slides[0].Elements.OfType<ShapeElement>().Single().Fill);
    }

    [Fact]
    public void An_inverse_page_takes_the_text_for_its_ground_and_the_background_for_its_words()
    {
        var c = Compilation.Create("slide text/statement\n  tone inverse\n  point A **claim**\n\nslide text/statement\n  point Another\n");
        var t = c.Deck.Theme;
        Assert.Equal(t.Fg, c.Slides[0].Background);                         // the text's color is the ground
        Assert.Equal(t.Bg, c.Slides[1].Background);
        var words = c.Slides[0].Elements.OfType<TextElement>().First(e => e.Text.StartsWith('A'));
        Assert.Equal(t.Bg, words.Fill);                                    // the background's color writes on it
        Assert.Contains(c.Slides[0].Elements.OfType<TextElement>(), e => e.Text.Contains("claim") && e.Fill == t.InvAccent);
        Assert.True(Rgb.Contrast(t.InvAccent, t.Fg) >= 3);
        // In a dark deck the inverse page is a light one.
        var dark = Compilation.Create("deck d\n  theme plain\n    colors\n      background #15181D\n      text #ECE9E2\n\nslide text/statement\n  tone inverse\n  point A claim\n");
        Assert.True(dark.Slides[0].Background.Luminance > 0.5);
        Assert.DoesNotContain(dark.Diagnostics, d => d.Code == "KW205");
    }

    [Fact]
    public void On_a_handout_slide_the_quieted_bars_fade_half_as_far()
    {
        // trials8: on the printed supplement the bars beside the key were too faint to read.
        const string chart = "slide chart/bar\n  point p\n  - Blue 9.4 @key @color(blue)\n  - Green 2.6 @color(green)\n";
        Rgb Bar(string marks) => Compilation.Create(chart.Replace("chart/bar", "chart/bar" + marks)).Slides[0].Elements.OfType<RectElement>()
            .Where(r => r.W > 40 && r.H > 10).OrderBy(r => r.Y).Last().Fill;
        var bg = Theme.Get("paper").Bg;
        Assert.True(Rgb.Contrast(Bar(" @handout"), bg) > Rgb.Contrast(Bar(""), bg));
    }

    [Fact]
    public void Words_in_a_color_that_sinks_into_the_slide_are_reported()
    {
        // trials10: `**青い光**{blue}` on an inverse page drew ocean's deep blue on the navy ground, unreported.
        const string deck = "deck d\n  theme horizon\n\nslide text/statement\n  tone inverse\n  point The air scatters **blue light**{blue}\n\nslide text/statement\n  point The air scatters **blue light**{blue}\n";
        var c = Compilation.Create(deck);
        var sunk = Assert.Single(c.Diagnostics, d => d.Code == "KW215");
        Assert.True(sunk.Span.Start < deck.IndexOf("slide text/statement\n  point", StringComparison.Ordinal));   // the inverse page's, not the light one's
        Assert.DoesNotContain(Compilation.Create(deck.Replace("{blue}", "")).Diagnostics, d => d.Code == "KW215");   // strong: the page's own emphasis
    }

    [Fact]
    public void A_polygon_that_crosses_itself_is_reported()
    {
        // trials8: a beam of light drawn with its corners out of order came out as a bow tie.
        var bow = Drawing("<svg viewBox=\"0 0 400 200\">\n<polygon points=\"40,80 360,40 40,120 360,160\" fill=\"orange\"/>\n</svg>");
        Assert.Contains(bow.Diagnostics, d => d.Code == "KW326");
        var beam = Drawing("<svg viewBox=\"0 0 400 200\">\n<polygon points=\"40,80 360,40 360,160 40,120\" fill=\"orange\"/>\n</svg>");
        Assert.DoesNotContain(beam.Diagnostics, d => d.Code == "KW326");
    }

    [Fact]
    public void A_relation_keeps_its_sides_on_one_line()
    {
        // trials10: 「2⁴ = 16 倍」 broke between 「2⁴」 and 「= 16 倍」.
        var c = Compilation.Create("slide list/cards\n  point p\n  - Half the wavelength\n    scattered 2^4^ = 16 times as much\n  - B\n    b\n  - C\n    c\n  - D\n    d\n");
        var lines = c.Slides[0].Elements.OfType<TextElement>().Select(t => t.Text).ToList();
        Assert.DoesNotContain(lines, l => l.StartsWith("= 16") || l.StartsWith("="));
    }

    [Fact]
    public void A_color_has_a_dark_tint_as_it_has_light_and_pale_ones()
    {
        var c = Drawing("<svg viewBox=\"0 0 400 200\">\n<rect x=\"0\" y=\"0\" width=\"100\" height=\"100\" fill=\"blue-dark\"/>\n<rect x=\"150\" y=\"0\" width=\"100\" height=\"100\" fill=\"color2-dark\"/>\n<rect x=\"300\" y=\"0\" width=\"100\" height=\"100\" fill=\"blue-light\"/>\n</svg>");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code is "KW325" or "KW206");
        var hues = c.Deck.Theme.Hues;
        var fills = c.Slides[0].Elements.OfType<ShapeElement>().Select(s => s.Fill).ToList();
        Assert.Equal(hues.Area("blue")!.Value.Mix(new Rgb(0, 0, 0), 0.35), fills[0]);
        Assert.Equal(hues.Area("color2")!.Value.Mix(new Rgb(0, 0, 0), 0.35), fills[1]);
        Assert.Equal(hues.Area("blue")!.Value.Mix(new Rgb(255, 255, 255), 0.45), fills[2]);
        Assert.True(Hues.IsColor("emphasis-dark") && Hues.IsColor("teal-pale") && !Hues.IsColor("-dark"));
    }

    [Fact]
    public void Words_on_every_sample_are_clicked_where_they_are_drawn()
    {
        // A body moved after it was drawn (a short diagram set a little above the middle) moves what a click lands on with it.
        var samples = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples");
        var deck = "slide relation/compare\n  point Short and long\n  - Blue\n    short waves\n    quick\n  - Red\n    long waves\n    slow\n";
        foreach (var (name, text, path) in Directory.GetFiles(samples, "*.kwr", SearchOption.AllDirectories).Select(f => (Path.GetFileName(f), File.ReadAllText(f), (string?)f)).Append(("compare", deck, null)))
        {
            var c = Compilation.Create(text, path);
            for (var i = 0; i < c.Slides.Count; i++)
            {
                var boxes = c.Slides[i].Elements.OfType<TextBox>().ToList();
                foreach (var hit in c.Slides[i].Hits.Where(h => h.Points is null))
                    Assert.True(boxes.Any(b => MathF.Abs(b.X - hit.X) < 1 && MathF.Abs(b.Y - hit.Y) < 1),
                        $"{name} slide {i + 1}: the words of line {c.Tree.Text.GetLinePosition(hit.Span.Start).Line + 1} are clicked at y {hit.Y:0}, drawn elsewhere");
            }
        }
    }


    [Fact]
    public void What_is_said_about_a_color_on_strong_words_is_said_at_the_color()
    {
        // Outside the palette (KW206) and sinking into its slide (KW215): over the `{…}`, not the whole headline it is in,
        // which runs over two lines here.
        var deck = "deck d\n  theme plain\n    colors\n      background #1A1416\n      text #ECE9E2\n      emphasis #C06485\n\n"
            + "slide text/statement\n  point 同じ太陽の光なのに、\n    昼の空は**青く**{blue}、夕焼けは**赤い**{red}\n\n"
            + "slide text/statement\n  tone inverse\n  point **青い光**{#7CC0FF}をよく散らす\n";
        var c = Compilation.Create(deck);
        var said = c.Diagnostics.Where(d => d.Code is "KW206" or "KW215").Select(d => (d.Code, deck.Substring(d.Span.Start, d.Span.Length))).ToList();
        Assert.Contains(("KW206", "{red}"), said);
        Assert.All(said, s => Assert.Matches(@"^\{[^}]+\}$", s.Item2));
        Assert.Contains(("KW215", "{#7CC0FF}"), said);
    }


    [Fact]
    public void A_click_on_the_slide_lands_on_the_source_of_what_is_there()
    {
        // Several elements on one line, as an AI often writes them; a diagonal line whose box is mostly empty.
        const string deck = "slide picture/drawing\n  point Light through the air\n  ```svg\n  <svg viewBox=\"0 0 400 200\"><circle cx=\"60\" cy=\"100\" r=\"30\" fill=\"yellow\"/><rect x=\"200\" y=\"80\" width=\"120\" height=\"40\" fill=\"blue\"/>\n  <line x1=\"100\" y1=\"20\" x2=\"380\" y2=\"190\" stroke=\"red\" stroke-width=\"4\"/>\n  </svg>\n  ```\n";
        var c = Compilation.Create(deck);
        var slide = c.Slides[0];
        string? Source(float x, float y) => slide.SourceAt(x, y) is { } s ? deck[s.Start..] : null;
        var shapes = slide.Elements.OfType<ShapeElement>().ToList();
        var (circle, rect, line) = (shapes[0], shapes[1], shapes[2]);
        var head = slide.Elements.OfType<TextElement>().First(t => t.Text.StartsWith("Light"));
        Assert.StartsWith("Light through", Source(head.Box.X + 10, head.Box.Y + head.Box.H / 2));
        // Each element at its own tag, though they share a line.
        Assert.StartsWith("<circle", Source(circle.Box.X + circle.Box.W / 2, circle.Box.Y + circle.Box.H / 2));
        Assert.StartsWith("<rect", Source(rect.Box.X + rect.Box.W - 6, rect.Box.Y + rect.Box.H - 6));   // clear of the line across its other corner
        // By outlines, not boxes: the corner of the circle's box is not the circle; the line is found near it only.
        Assert.False(Source(circle.Box.X + 2, circle.Box.Y + 2)?.StartsWith("<circle") ?? false);
        var (a, b) = (line.Points[0], line.Points[^1]);
        Assert.StartsWith("<line", Source((a.X + b.X) / 2, (a.Y + b.Y) / 2 + 5));
        Assert.False(Source(line.Box.X + line.Box.W - 10, line.Box.Y + 10)?.StartsWith("<line") ?? false);   // its box's empty corner
        // A cached slide moved down the file still lands where it now is.
        var moved = Compilation.Create("slide text/statement\n  point first\n\n" + deck, previous: c);
        var at = moved.Slides[1].SourceAt(rect.Box.X + rect.Box.W - 6, rect.Box.Y + rect.Box.H - 6)!.Value;
        Assert.StartsWith("<rect", moved.Tree.Text.Text[at.Start..]);
    }

    [Fact]
    public void A_line_breaks_before_an_arrow_not_inside_the_phrase_after_it()
    {
        // trials8: 「青い光をよく散らす→昼の空は青い」 broke as 「…散らす→昼の／空は青い」.
        var c = Compilation.Create("slide process/steps\n  point p\n  - 太陽の光\n    いろいろな色が混ざっている\n  - 空気の粒\n    青い光をよく散らす→昼の空は青い\n  - 夕方の光\n    長い道のりで青が散りきる→赤が残る\n");
        var lines = c.Slides[0].Elements.OfType<TextElement>().Select(t => t.Text).ToList();
        Assert.DoesNotContain(lines, l => l.EndsWith("→") || l.EndsWith("昼の"));
        Assert.Contains(lines, l => l.StartsWith("→昼の空は青い"));
    }

    private const string Waves = "slide relation/compare\n  point Blue and red differ in the length of their waves\n"
        + "  - Blue light @color(blue)\n    short waves\n    ```svg\n    <svg viewBox=\"0 0 300 100\"><path d=\"M0 50 Q 15 10 30 50 T 60 50 T 90 50 T 120 50 T 150 50 T 180 50 T 210 50 T 240 50 T 270 50 T 300 50\" stroke=\"currentColor\" stroke-width=\"4\" fill=\"none\"/></svg>\n    ```\n"
        + "  - Red light @color(red)\n    long waves\n    ```svg\n    <svg viewBox=\"0 0 300 100\"><path d=\"M0 50 Q 37 10 75 50 T 150 50 T 225 50 T 300 50\" stroke=\"currentColor\" stroke-width=\"4\" fill=\"none\"/></svg>\n    ```\n";

    [Fact]
    public void Items_side_by_side_carry_small_drawings_in_their_own_color()
    {
        var c = Compilation.Create(Waves);
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        var hues = c.Deck.Theme.Hues;
        var waves = c.Slides[0].Elements.OfType<ShapeElement>().ToList();
        Assert.Equal(2, waves.Count);
        Assert.Equal([hues.Color("blue"), hues.Color("red")], waves.Select(w => w.Stroke).ToList());   // currentColor: the item's color
        Assert.Equal(waves[0].Box.Y, waves[1].Box.Y, 1);                                            // at one height, side by side
        // The drawing sits under the heading and over the words, though written after them.
        var words = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text.StartsWith("short"));
        Assert.True(waves[0].Box.Y + waves[0].Box.H < words.Box.Y);
        Assert.DoesNotContain(c.Slides[0].Elements.OfType<TextElement>(), t => t.Text.Contains("<svg"));   // not set as code
    }

    [Fact]
    public void A_compared_side_keeps_its_own_color()
    {
        // trials8: blue light and red light, both `@key`, each `@color`; both rules came out in the emphasis.
        var c = Compilation.Create("slide relation/compare\n  point p\n  - Blue light @key @color(blue)\n    short waves\n  - Red light @key @color(red)\n    long waves\n");
        var hues = c.Deck.Theme.Hues;
        var rules = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.H == 6).Select(r => r.Fill).ToList();
        Assert.Equal([hues.Color("blue")!.Value, hues.Color("red")!.Value], rules);
    }

    [Fact]
    public void A_glow_that_fades_out_has_no_edge_to_cut_a_label()
    {
        // The report: a sun's glow (a radial gradient to clear) was taken as a filled shape's edge across "太陽".
        const string glow = "<svg viewBox=\"0 0 400 200\">\n<defs><radialGradient id=\"g\"><stop offset=\"0\" stop-color=\"#FFE9A0\" stop-opacity=\"0.9\"/><stop offset=\"1\" stop-color=\"#FFE9A0\" stop-opacity=\"0\"/></radialGradient></defs>\n<circle cx=\"100\" cy=\"100\" r=\"70\" fill=\"url(#g)\"/>\n<text x=\"100\" y=\"175\" font-size=\"28\" text-anchor=\"middle\" fill=\"text\">太陽の光</text>\n</svg>";
        Assert.DoesNotContain(Drawing(glow).Diagnostics, d => d.Code == "KW321");
        // A solid disc still has an edge.
        Assert.Contains(Drawing(glow.Replace("fill=\"url(#g)\"", "fill=\"orange\"")).Diagnostics, d => d.Code == "KW321");
    }

    [Fact]
    public void A_statement_draws_its_kicker_over_itself()
    {
        var c = Compilation.Create("slide text/statement\n  kicker Think about it\n  point What color is the sky on the Moon?\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW211");
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var kicker = texts.First(t => t.Text.Contains("Think"));
        var point = texts.First(t => t.Text.Contains("What"));
        Assert.True(kicker.Box.Y < point.Box.Y);
        Assert.Equal(c.Deck.Theme.Accent, kicker.Fill);
    }

    [Fact]
    public void Under_build_each_top_level_group_is_a_step()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<g>\n<circle cx=\"10\" cy=\"25\" r=\"8\" fill=\"orange\"/>\n</g>\n<g data-step=\"3\">\n<circle cx=\"50\" cy=\"25\" r=\"8\" fill=\"blue\"/>\n</g>\n<g data-step=\"2\">\n<circle cx=\"90\" cy=\"25\" r=\"8\" fill=\"red\"/>\n</g>\n</svg>", " @build");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW213");
        var steps = c.Slides[0].Steps.Select(s => s.OfType<ShapeElement>().Count()).ToList();
        Assert.Equal([0, 1, 2, 3], steps);
        var second = c.Slides[0].Steps[2].OfType<ShapeElement>().Select(s => s.Fill).ToList();
        Assert.Contains(c.Deck.Theme.Hues.Color("red"), second);   // data-step 2 before 3
    }
}
