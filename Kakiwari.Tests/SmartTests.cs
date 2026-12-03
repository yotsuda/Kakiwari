using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

/// <summary>The outline form and changing a diagram's kind by one word, the content kept (what SmartArt does in PowerPoint).</summary>
public class SmartTests
{
    private const string Outline = "  point p\n  - Write\n    the point first\n  - Measure\n    real fonts\n  - Fix\n    what it finds\n";

    private static Compilation Compile(string text) => Compilation.Create(text);

    [Theory]
    [InlineData("cards")]
    [InlineData("steps")]
    [InlineData("chevron")]
    [InlineData("cycle")]
    [InlineData("radial")]
    [InlineData("venn")]
    [InlineData("pyramid")]
    [InlineData("funnel")]
    [InlineData("tree")]
    [InlineData("timeline")]
    [InlineData("number")]
    public void One_outline_lays_out_as_every_diagram(string kind)
    {
        var c = Compile($"slide {kind}\n{Outline}");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code is "KW301" or "KW315");
        Assert.Equal(["Write", "Measure", "Fix"], c.Deck.Slides[0].Items.Select(i => i.Head.Plain));
    }

    [Fact]
    public void Item_words_of_one_diagram_are_items_on_another()
    {
        var c = Compile("slide cycle\n  point p\n  card One\n  card Two\n  step Three\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW201");
        Assert.Equal(3, c.Deck.Slides[0].Items.Count);
    }

    [Fact]
    public void Nested_bullets_are_a_tree()
    {
        var root = Assert.Single(Compile("slide tree\n  point p\n  - Root\n    - A\n      - A1\n    - B\n").Deck.Slides[0].Items);
        Assert.Equal(["A", "B"], root.Children.Select(n => n.Head.Plain));
        Assert.Equal("A1", root.Children[0].Children.Single().Head.Plain);
    }

    [Fact]
    public void A_radial_without_a_center_turns_on_its_first_item()
    {
        var c = Compile("slide radial\n  point p\n  - Hub\n  - One\n  - Two\n  - Three\n");
        var hub = c.Slides[0].Elements.OfType<EllipseElement>().Single();
        Assert.Equal(SlideLayouter.W / 2, hub.Cx, 1);
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "Hub" && MathF.Abs(t.X + 30 - hub.Cx) < hub.R);
        Assert.Equal(3, c.Slides[0].Elements.OfType<RectElement>().Count(r => r.Radius == 10));
    }

    [Fact]
    public void Venn_circles_stay_inside_the_slide_and_overlap()
    {
        var c = Compile("slide venn\n  point p\n  center Both\n  - A\n  - B\n  - C\n");
        var circles = c.Slides[0].Elements.OfType<EllipseElement>().ToList();
        Assert.Equal(3, circles.Count);
        Assert.All(circles, e => Assert.True(e.Alpha < 1));
        Assert.All(circles, e => Assert.InRange(e.Cy + e.R, 0, SlideLayouter.SafeBottom + 1));
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW301");
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "Both");
    }

    [Theory]
    [InlineData(3, "Kakiwari")]
    [InlineData(3, "共通の芯")]
    [InlineData(2, "Both of them")]
    public void The_shared_words_stand_inside_every_circle(int sets, string center)
    {
        var items = string.Concat(Enumerable.Range(1, sets).Select(i => $"  - Set {i}\n"));
        var c = Compile($"slide venn\n  point p\n  center {center}\n{items}");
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
        var c = Compile("slide venn\n  point p\n  center Kakiwari\n  - A\n  - B\n  - C\n");
        var word = c.Slides[0].Elements.OfType<TextElement>().Single(t => t.Text == "Kakiwari");
        Assert.Equal(SlideLayouter.Sub.Size, word.Size);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void Shared_words_too_long_for_any_overlap_are_reported()
    {
        var c = Compile("slide venn\n  point p\n  center Supercalifragilisticexpialidocious\n  - A\n  - B\n  - C\n");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW307" && d.Message.Contains("share"));
    }

    [Fact]
    public void Chevrons_point_on()
    {
        var c = Compile("slide chevron\n  point p\n  - A\n  - B\n  - C\n");
        var arrows = c.Slides[0].Elements.OfType<PolygonElement>().ToList();
        Assert.Equal(3, arrows.Count);
        Assert.True(arrows[0].Points.Min(p => p.X) < arrows[1].Points.Min(p => p.X));
        Assert.Equal(5, arrows[0].Points.Count);   // the first has a flat back
        Assert.Equal(6, arrows[1].Points.Count);   // the others are notched
    }
}
