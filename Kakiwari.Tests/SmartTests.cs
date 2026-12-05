using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

/// <summary>The outline form and changing a diagram's kind by one word, the content kept (what SmartArt does in PowerPoint).</summary>
public class SmartTests
{
    private const string Outline = "  point p\n  - Write\n    the point first\n  - Measure\n    real fonts\n  - Fix\n    what it finds\n";

    private static Compilation Compile(string text) => Compilation.Create(text);

    public static TheoryData<string> Gallery => Data(Spec.GalleryKinds);
    public static TheoryData<string> AllKinds => Data(Spec.KindIds);

    private static TheoryData<string> Data(IEnumerable<string> values)
    {
        var data = new TheoryData<string>();
        foreach (var v in values) data.Add(v);
        return data;
    }

    [Theory]
    [MemberData(nameof(Gallery))]
    public void One_outline_lays_out_as_every_kind_that_draws_items(string kind)
    {
        var c = Compile($"slide {kind}\n{Outline}");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code is "KW315");
        Assert.Equal(["Write", "Measure", "Fix"], c.Deck.Slides[0].Items.Select(i => i.Head.Plain));
    }

    /// <summary>
    /// The promise of one content for every kind: whatever a slide holds, changing its kind brings no
    /// error. What the kind does not draw is reported as not shown; too few or too many items, as advice.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllKinds))]
    public void Any_content_under_any_kind_is_no_error(string kind)
    {
        var contents = new[]
        {
            "",
            "  point p\n",
            "  point p\n  sub s\n  body b\n  center c\n  by someone\n  unit %\n",
            "  point p\n  - A\n",
            "  point p\n  - A 1\n  - B 2\n  - C 3\n",
            "  point p\n  - A\n    text\n    - A1\n      - A11\n  - B\n    - B1\n",
            "  point p\n" + string.Concat(Enumerable.Range(1, 14).Select(i => $"  - item {i}\n")),
            "  point p\n  | a | b |\n  | 1 | 2 |\n  - x\n  - y\n",
            "  point p\n  ```\n  code\n  ```\n  - x #a\n  - y #b\n  edge a -> b\n",
        };
        foreach (var content in contents)
        {
            var c = Compile($"section S\n\nslide {kind}\n{content}");
            Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error && d.Code != "KW301");
        }
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void Every_kinds_example_is_clean(string kind)
    {
        var example = Spec.Kind(kind)!.Example;
        var c = Compile(kind == "deck/divider" ? example : "section S\n\n" + example);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info && d.Code is not ("KW401" or "KW209")));
    }

    [Fact]
    public void Item_words_are_gone_an_item_is_a_bullet()
    {
        var c = Compile("slide process/cycle\n  point p\n  stage One\n  - Two\n");
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW201");
        Assert.Contains("- <label>", d.Hint);
        Assert.Single(c.Deck.Slides[0].Items);
    }

    [Fact]
    public void What_a_kind_does_not_draw_is_kept_and_reported_as_not_shown()
    {
        var c = Compile("slide text/statement\n  point p\n  center c\n  - A\n  - B\n");
        Assert.Equal(2, c.Diagnostics.Count(d => d.Code == "KW211" && d.Severity == Severity.Info));
        Assert.Equal(2, c.Deck.Slides[0].Items.Count);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW211" && Compile("slide relation/venn\n  point p\n  center c\n  - A\n  - B\n").Diagnostics.Any(x => x.Code == "KW211"));
    }

    [Fact]
    public void A_kicker_goes_over_the_headline_and_tags_under_it()
    {
        var c = Compile("slide list/cards\n  kicker 4 / 8 | 2021年頃〜 | Windows\n  point The point\n  tags 公式 @key | Web API | 現役\n  - A\n  - B\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        float Y(string s) => texts.First(t => t.Text == s).Baseline;
        Assert.True(Y("4 / 8") < Y("The point") && Y("The point") < Y("Web API") && Y("Web API") < Y("A"));
        Assert.Equal(Y("4 / 8"), Y("Windows"));                     // one line
        var pills = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.Radius > 10).ToList();
        Assert.Equal(3, pills.Count);
        Assert.Single(pills, p => p.Fill == c.Deck.Theme.Accent);    // 公式 @key
        Assert.Contains(Compile("slide text/statement\n  point p\n  tags a | b\n").Diagnostics, d => d.Code == "KW211");
    }

    [Fact]
    public void Marks_are_read_off_the_end_of_a_line_and_checked()
    {
        var c = Compile("slide list/cards @todo(finish)\n  point p\n  - A @key\n  - B @muted\n  - mail a@b.com\n  - C @kye\n  | r | 1 | @key\n");
        var items = c.Deck.Slides[0].Items;
        Assert.Equal(["A", "B", "mail a@b.com", "C"], items.Select(i => i.Head.Plain));
        Assert.Equal([Emphasis.Key, Emphasis.Muted, Emphasis.None, Emphasis.None], items.Select(i => i.Emphasis));
        Assert.Equal("Did you mean `@key`?", Assert.Single(c.Diagnostics, d => d.Code == "KW201").Hint);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW212" && d.Message == "To do: finish" && d.Severity == Severity.Warning);
        Assert.Equal(Emphasis.Key, MarkList.EmphasisOf(c.Deck.Slides[0].RowMarks[0]));
        Assert.Contains(Compile("slide list/cards @key\n  point p\n  - A\n  - B\n").Diagnostics, d => d.Code == "KW203");
    }

    [Theory]
    [MemberData(nameof(Gallery))]
    public void A_key_item_takes_the_accent_under_every_kind(string kind)
    {
        // A gantt's rows need periods to be drawn (its own test marks one); a radial's first item is its hub, always lit.
        // A figure of list/stats is the item's own line, its label under it.
        var body = kind switch
        {
            "process/gantt" => "  - One\n    2020 – 2022\n  - Two\n    2021 –\n  - Three\n    2019 – 2023\n  - Four\n    2022 –\n",
            "list/stats" => "  - 1\n    One\n  - 2\n    Two\n  - 3\n    Three\n  - 4\n    Four\n",
            _ => "  - One 1\n  - Two 2\n  - Three 3\n  - Four 4\n",
        };
        var target = kind switch { "relation/radial" => "  - Two", "list/stats" => "  - 1", _ => "  - One" };
        var at = body.IndexOf('\n', body.IndexOf(target, StringComparison.Ordinal));
        var plain = Compile($"slide {kind}\n  point p\n{body}");
        var keyed = Compile($"slide {kind}\n  point p\n{body[..at]} @key{body[at..]}");
        Assert.DoesNotContain(keyed.Diagnostics, d => d.Severity == Severity.Error);
        // The mark changes how the slide is drawn: every kind that draws items shows it.
        Assert.NotEqual(Kakiwari.Render.SvgRenderer.Render(plain.Slides[0], plain.Fonts), Kakiwari.Render.SvgRenderer.Render(keyed.Slides[0], keyed.Fonts));
    }

    [Fact]
    public void A_build_shows_the_parts_one_by_one_and_never_moves_them()
    {
        var c = Compile("slide list/cards @build\n  point p\n  - A\n  - B @step(0)\n  - C\n");
        var layout = c.Slides[0];
        var cards = layout.Elements.OfType<RectElement>().Where(r => r.H > 100).ToList();
        Assert.Equal(3, layout.Steps.Count);                                                  // B from the start, then A, then C
        Assert.Equal(layout.Elements, layout.Steps[^1]);
        Assert.Single(layout.Steps[0].OfType<RectElement>().Where(r => r.H > 100));
        Assert.Contains(layout.Steps[0], e => e is TextElement { Text: "p" });                // the headline is there from the start
        Assert.Contains(layout.Steps[0], e => e is TextElement { Text: "B" });
        Assert.DoesNotContain(layout.Steps[0], e => e is TextElement { Text: "A" });
        Assert.Contains(layout.Steps[1], e => e is TextElement { Text: "A" });
        Assert.DoesNotContain(layout.Steps[1], e => e is TextElement { Text: "C" });
        // Every element of every step is an element of the last: nothing moves.
        Assert.All(layout.Steps, s => Assert.All(s, e => Assert.Contains(e, layout.Elements)));
    }

    [Fact]
    public void A_build_knows_where_each_part_is_and_its_click()
    {
        var c = Compile("slide list/cards @build\n  point p\n  - A\n  - B @step(0)\n  - C @step(5)\n");
        var parts = c.Slides[0].Parts;
        Assert.Equal([1, 0, 2], parts.Select(p => p.Step));             // clicks counted in order, whatever the numbers written
        var card = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.H > 100).OrderBy(r => r.X).First();
        Assert.True(parts[0].X <= card.X + 1 && parts[0].X + parts[0].W >= card.X + card.W - 1);   // A's box is the first card
        Assert.True(parts[0].X + parts[0].W <= parts[2].X);              // side by side, not overlapping
        Assert.Empty(Compile("slide list/cards\n  point p\n  - A\n").Slides[0].Parts);
    }

    [Fact]
    public void The_motion_theme_is_chosen_once_for_the_deck()
    {
        Assert.Same(Motion.Calm, Compile("slide text/statement\n  point p\n").Deck.Theme.Motion);   // the default
        Assert.Same(Motion.Lively, Compile("deck d\n  theme plain\n    motion lively\n\nslide text/statement\n  point p\n").Deck.Theme.Motion);
        Assert.Same(Motion.None, Compile("deck d\n  theme plain\n    motion none\n\nslide text/statement\n  point p\n").Deck.Theme.Motion);
        // A line of the look beside the theme, not under it: said, with where it goes.
        Assert.Contains(Compile("deck d\n  theme plain\n  motion none\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code == "KW201");
        var wrong = Compile("deck d\n  theme plain\n    motion livly\n\nslide text/statement\n  point p\n").Diagnostics.Single(d => d.Code == "KW206");
        Assert.Contains("lively", wrong.Hint);
    }

    [Theory]
    [InlineData("chart/column\n  point p\n  - a 1\n  - b 2 @key\n", Entrance.WipeUp)]
    [InlineData("chart/bar\n  point p\n  - a 1\n  - b 2 @key\n", Entrance.WipeRight)]
    [InlineData("chart/pie\n  point p\n  - a 1\n  - b 2 @key\n", Entrance.Sweep)]
    [InlineData("list/cards\n  point p\n  - a\n  - b @key\n", Entrance.Rise)]
    [InlineData("process/steps\n  point p\n  - a\n  - b @key\n", Entrance.WipeRight)]
    public void Each_kind_brings_its_parts_in_its_own_way(string slide, Entrance entrance)
    {
        var layout = Compile("slide " + slide.Insert(slide.IndexOf('\n'), " @build")).Slides[0];
        Assert.Equal(BuildMode.Reveal, layout.Build);
        Assert.All(layout.Parts, p => Assert.Equal(entrance, p.Entrance));
        Assert.Equal([false, true], layout.Parts.Select(p => p.Key));
        if (entrance == Entrance.Sweep)   // a slice turns round the pie's center, inside both slices' boxes
            Assert.All(layout.Parts, p => Assert.InRange(p.Cx, p.X - 1, p.X + p.W + 1));
    }

    [Fact]
    public void A_part_comes_in_over_time_and_lands_where_it_was_laid_out()
    {
        var layout = Compile("slide chart/column @build\n  point p\n  - a 1\n  - b 2 @key\n").Slides[0];
        var arrivals = Transition.Entering(layout, 2, Motion.Calm);
        Assert.NotEmpty(arrivals);
        Assert.All(arrivals, a => Assert.Equal((int)(Motion.Calm.Duration * Motion.Calm.KeyFactor), a.Duration));   // the key takes longer
        Assert.Equal((int)(Motion.Calm.Duration * Motion.Calm.KeyFactor), Transition.Length(layout, 2, Motion.Calm));
        // At the click a column is not yet uncovered; half way it is partly; at the end it stands as laid out.
        var start = Transition.Frame(layout, 2, 0, Motion.Calm).Where(f => arrivals.Any(a => ReferenceEquals(a.Element, f.Element))).ToList();
        Assert.All(start, f => Assert.Equal(0, f.Pose.Clip!.Value.H, 0.01));
        var middle = Transition.Frame(layout, 2, 300, Motion.Calm).First(f => ReferenceEquals(f.Element, arrivals[0].Element)).Pose;
        Assert.InRange(middle.Clip!.Value.H, 1, arrivals[0].Part.H + 12);
        Assert.All(Transition.Frame(layout, 2, 2000, Motion.Calm), f => Assert.Equal(Pose.Still, f.Pose));
        Assert.Equal(layout.Steps[2], Transition.Frame(layout, 2, 2000, Motion.Calm).Select(f => f.Element));
        // Without movement nothing takes time.
        Assert.Equal(0, Transition.Length(layout, 2, Motion.None));
        // Lively: parts of one click follow one another.
        var together = Compile("slide list/cards @build\n  point p\n  - a @step(1)\n  - b @step(1)\n").Slides[0];
        Assert.Equal([0, Motion.Lively.Stagger], Transition.Entering(together, 1, Motion.Lively).Select(a => a.Delay).Distinct());
    }

    [Fact]
    public void A_focus_step_fades_in_over_the_step_before()
    {
        var layout = Compile("slide process/steps @build(focus)\n  point p\n  - a\n  - b\n").Slides[0];
        Assert.Equal(BuildMode.Focus, layout.Build);
        Assert.Equal(Motion.Calm.Crossfade, Transition.Length(layout, 1, Motion.Calm));
        var frame = Transition.Frame(layout, 1, 150, Motion.Calm).ToList();
        Assert.Equal(layout.Steps[0].Count + layout.Steps[1].Count, frame.Count);
        Assert.All(frame.Skip(layout.Steps[0].Count), f => Assert.InRange(f.Pose.Alpha, 0.01f, 0.99f));
    }

    [Fact]
    public void A_focus_build_moves_the_accent_and_nothing_else()
    {
        var c = Compile("slide list/cards @build(focus)\n  point p\n  - A\n  - B\n  - C\n");
        var steps = c.Slides[0].Steps;
        Assert.Equal(4, steps.Count);                                                          // all, then each in turn
        var accent = c.Deck.Theme.Accent;
        static List<RectElement> Cards(IReadOnlyList<Element> s) => s.OfType<RectElement>().Where(r => r.H > 100).ToList();
        Assert.DoesNotContain(Cards(steps[0]), r => r.Fill == accent);
        for (var k = 1; k <= 3; k++)
        {
            var cards = Cards(steps[k]);
            Assert.Equal(k - 1, cards.FindIndex(r => r.Fill == accent));
            Assert.Equal(Cards(steps[0]).Select(r => (r.X, r.Y, r.W, r.H)), cards.Select(r => (r.X, r.Y, r.W, r.H)));
        }
    }

    [Theory]
    [InlineData("slide chart/table @build\n  point p\n  | a | b |\n  | 1 | 2 |\n  | 3 | 4 |\n", 3)]
    [InlineData("slide layout/split @build\n  point p\n  panel text/plain\n    body left\n  panel text/plain\n    body right\n", 3)]
    [InlineData("slide chart/column @build\n  point p\n  - x 1\n  - y 2\n", 3)]
    [InlineData("slide text/plain @build\n  point p\n  - one\n  - two\n", 3)]
    public void Rows_panels_bars_and_bullets_are_parts(string text, int steps)
    {
        var layout = Compile(text).Slides[0];
        Assert.Equal(steps, layout.Steps.Count);
        Assert.True(layout.Steps[0].Count < layout.Steps[1].Count && layout.Steps[1].Count < layout.Steps[2].Count);
    }

    [Fact]
    public void A_bare_kind_name_is_suggested_with_its_category()
    {
        var c = Compile("slide pie\n  point p\n");
        Assert.Equal("Did you mean `chart/pie`?", Assert.Single(c.Diagnostics, d => d.Code == "KW201").Hint);
        Assert.Equal("Did you mean `relation/venn`?", Assert.Single(Compile("slide process/venn\n  point p\n").Diagnostics, d => d.Code == "KW201").Hint);
    }
    [Fact]
    public void Nested_bullets_are_a_tree()
    {
        var root = Assert.Single(Compile("slide hierarchy/tree\n  point p\n  - Root\n    - A\n      - A1\n    - B\n").Deck.Slides[0].Items);
        Assert.Equal(["A", "B"], root.Children.Select(n => n.Head.Plain));
        Assert.Equal("A1", root.Children[0].Children.Single().Head.Plain);
    }

    [Fact]
    public void A_radial_without_a_center_turns_on_its_first_item()
    {
        var c = Compile("slide relation/radial\n  point p\n  - Hub\n  - One\n  - Two\n  - Three\n");
        var hub = c.Slides[0].Elements.OfType<EllipseElement>().Single();
        Assert.Equal(SlideLayouter.W / 2, hub.Cx, 1);
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "Hub" && MathF.Abs(t.X + 30 - hub.Cx) < hub.R);
        Assert.Equal(3, c.Slides[0].Elements.OfType<RectElement>().Count(r => r.Radius == 10));
    }

    [Fact]
    public void Venn_circles_stay_inside_the_slide_and_overlap()
    {
        var c = Compile("slide relation/venn\n  point p\n  center Both\n  - A\n  - B\n  - C\n");
        var circles = c.Slides[0].Elements.OfType<EllipseElement>().ToList();
        Assert.Equal(3, circles.Count);
        Assert.All(circles, e => Assert.True(e.Alpha < 1));
        // Nothing in the band under the frame: the circles take it too, short of the slide's foot.
        Assert.InRange(circles.Max(e => e.Cy + e.R), SlideLayouter.SafeBottom, SlideLayouter.H - 56 + 1);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW301");
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "Both");
        // A source set in the band: they keep to the frame.
        var sourced = Compile("slide relation/venn\n  point p\n  source Somewhere, 2026\n  center Both\n  - A\n  - B\n  - C\n");
        Assert.All(sourced.Slides[0].Elements.OfType<EllipseElement>(), e => Assert.InRange(e.Cy + e.R, 0, SlideLayouter.SafeBottom + 1));
    }

    [Theory]
    [InlineData(3, "Kakiwari")]
    [InlineData(3, "共通の芯")]
    [InlineData(2, "Both of them")]
    public void The_shared_words_stand_inside_every_circle(int sets, string center)
    {
        var items = string.Concat(Enumerable.Range(1, sets).Select(i => $"  - Set {i}\n"));
        var c = Compile($"slide relation/venn\n  point p\n  center {center}\n{items}");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW307");
        var circles = c.Slides[0].Elements.OfType<EllipseElement>().ToList();
        var words = c.Slides[0].Elements.OfType<TextElement>().Where(t => center.Contains(t.Text.Trim())).ToList();
        Assert.NotEmpty(words);
        foreach (var t in words)
        {
            var width = c.Fonts.Measure(t.Face, t.Size, t.Text);
            // The four corners of the run's box (ascent above the baseline, a little below it).
            var corners = new[] { (t.X, t.Baseline - t.Size * 0.88f), (t.X + width, t.Baseline - t.Size * 0.88f), (t.X, t.Baseline + t.Size * 0.12f), (t.X + width, t.Baseline + t.Size * 0.12f) };
            foreach (var circle in circles)
            foreach (var (x, y) in corners)
                Assert.True((x - circle.Cx) * (x - circle.Cx) + (y - circle.Cy) * (y - circle.Cy) <= circle.R * circle.R,
                    $"'{t.Text}' leaves a circle at ({x:0}, {y:0})");
        }
    }

    [Fact]
    public void The_shared_words_keep_the_large_size_and_the_circles_make_room()
    {
        var c = Compile("slide relation/venn\n  point p\n  center Kakiwari\n  - A\n  - B\n  - C\n");
        var word = c.Slides[0].Elements.OfType<TextElement>().Single(t => t.Text == "Kakiwari");
        Assert.Equal(SlideLayouter.BaseSub.Size, word.Size);   // venn is not set larger
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void Shared_words_too_long_for_any_overlap_are_reported()
    {
        var c = Compile("slide relation/venn\n  point p\n  center Supercalifragilisticexpialidocious\n  - A\n  - B\n  - C\n");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW307" && d.Message.Contains("share"));
    }

    [Fact]
    public void Chevrons_point_on()
    {
        var c = Compile("slide process/chevron\n  point p\n  - A\n  - B\n  - C\n");
        var arrows = c.Slides[0].Elements.OfType<PolygonElement>().ToList();
        Assert.Equal(3, arrows.Count);
        Assert.True(arrows[0].Points.Min(p => p.X) < arrows[1].Points.Min(p => p.X));
        Assert.Equal(5, arrows[0].Points.Count);   // the first has a flat back
        Assert.Equal(6, arrows[1].Points.Count);   // the others are notched
    }
}
