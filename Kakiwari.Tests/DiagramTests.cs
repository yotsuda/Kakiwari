using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class DiagramTests
{
    private static Compilation Compile(string text) => Compilation.Create(text);

    private const string Tree = """
        slide tree
          point p
          node Root
            weekly
            node Left
              node A
              node B
            node Right
        """;

    [Fact]
    public void Diagrams_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "diagrams.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }

    [Fact]
    public void Nodes_nest_by_indentation_and_other_lines_are_text()
    {
        var root = Assert.Single(Compile(Tree).Deck.Slides[0].Items);
        Assert.Equal("Root", root.Head.Plain);
        Assert.Equal("weekly", Assert.Single(root.Body).Plain);
        Assert.Equal(["Left", "Right"], root.Children.Select(c => c.Head.Plain));
        Assert.Equal(["A", "B"], root.Children[0].Children.Select(c => c.Head.Plain));
        Assert.Equal("A", Tree.Substring(root.Children[0].Children[0].Head.Span.Start, 1));
    }

    [Fact]
    public void A_parent_stands_centered_over_its_children()
    {
        var c = Compile(Tree);
        var boxes = c.Slides[0].Elements.OfType<RectElement>().ToList();
        float CenterOf(string label)
        {
            var text = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text == label);
            var box = boxes.First(b => text.X >= b.X && text.X <= b.X + b.W && text.Baseline >= b.Y && text.Baseline <= b.Y + b.H);
            return box.X + box.W / 2;
        }
        Assert.Equal((CenterOf("A") + CenterOf("B")) / 2, CenterOf("Left"), 1);
        Assert.Equal((CenterOf("Left") + CenterOf("Right")) / 2, CenterOf("Root"), 1);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
    }

    [Fact]
    public void A_crowded_tree_is_reported()
    {
        var leaves = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"    node Leaf {i}"));
        var c = Compile($"slide tree\n  point p\n  node Root\n{leaves}");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void A_tall_tree_overflows_like_anything_else()
    {
        var text = string.Join("\n", Enumerable.Range(0, 6).Select(i => new string(' ', 2 + 2 * i) + $"node Level {i}\n" + new string(' ', 4 + 2 * i) + "a line of text under the label"));
        var c = Compile("slide tree\n  point p\n" + text);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW301");
    }

    [Fact]
    public void Timeline_events_sit_in_order_on_one_line()
    {
        var c = Compile("slide timeline\n  point p\n  event 2026\n    Start\n  event 2027\n    Middle\n    more\n  event 2028\n    End");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
        var dots = c.Slides[0].Elements.OfType<EllipseElement>().ToList();
        Assert.Equal(3, dots.Count);
        Assert.Single(dots.Select(d => d.Cy).Distinct());
        Assert.True(dots[0].Cx < dots[1].Cx && dots[1].Cx < dots[2].Cx);
    }

    [Fact]
    public void Cycle_joins_each_stage_to_the_next_with_an_arrow()
    {
        var c = Compile("slide cycle\n  point p\n  stage One\n  stage Two\n  stage Three\n  stage Four");
        var arrows = c.Slides[0].Elements.OfType<LineElement>().Where(l => l.Arrow).ToList();
        Assert.Equal(4, arrows.Count);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
    }

    [Fact]
    public void Matrix_quadrants_overflow_at_their_own_edge()
    {
        var fits = Compile("slide matrix\n  point p\n  quadrant A\n  quadrant B\n  quadrant C\n  quadrant D");
        Assert.DoesNotContain(fits.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
        var lines = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"    line {i} of a quadrant that says far too much"));
        var full = Compile($"slide matrix\n  point p\n  quadrant A\n{lines}\n  quadrant B\n  quadrant C\n  quadrant D");
        Assert.Contains(full.Diagnostics, d => d.Code == "KW301");
        Assert.Equal(1, Compile("slide matrix\n  point p\n  quadrant A\n  quadrant B\n  quadrant C").Diagnostics.Count(d => d.Code == "KW204"));
    }

    [Fact]
    public void Pyramid_narrows_upward_and_funnel_downward()
    {
        static float TopWidth(Compilation c, int band)
        {
            var p = c.Slides[0].Elements.OfType<PolygonElement>().ElementAt(band).Points;
            return p[1].X - p[0].X;
        }
        var pyramid = Compile("slide pyramid\n  point p\n  level A\n  level B\n  level C");
        var funnel = Compile("slide funnel\n  point p\n  level A\n  level B\n  level C");
        Assert.True(TopWidth(pyramid, 0) < TopWidth(pyramid, 2));
        Assert.True(TopWidth(funnel, 0) > TopWidth(funnel, 2));
        var crowded = Compile("slide pyramid\n  point p\n  level A label far too long to sit inside the narrow top band\n  level B");
        Assert.Contains(crowded.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void Timeline_needs_two_events()
    {
        var c = Compile("slide timeline\n  point p\n  event 2026\n    Only");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW204");
    }
}
