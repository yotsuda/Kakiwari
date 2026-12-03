using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class DrawingTests
{
    private static Compilation Drawing(string svg, string marks = "") =>
        Compilation.Create($"deck d\n  lang en\n\nslide picture/drawing{marks}\n  point p\n  ```svg\n" + string.Join("\n", svg.Split('\n').Select(l => "  " + l)) + "\n  ```\n");

    [Fact]
    public void Shapes_and_words_are_fitted_under_the_headline_in_the_deck_s_colors()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<rect x=\"0\" y=\"0\" width=\"50\" height=\"50\" fill=\"blue\"/>\n<line x1=\"50\" y1=\"25\" x2=\"100\" y2=\"25\" stroke=\"accent\" stroke-width=\"2\" marker-end=\"url(#a)\"/>\n<text x=\"75\" y=\"45\" font-size=\"6\" text-anchor=\"middle\">Light</text>\n</svg>");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        var shapes = c.Slides[0].Elements.OfType<ShapeElement>().ToList();
        var theme = c.Deck.Theme;
        Assert.Equal(theme.Hues.On(theme.Bg, theme.Fg).Color("blue"), shapes[0].Fill);
        Assert.True(shapes[1].ArrowEnd && shapes[1].Stroke == theme.Accent);
        var box = shapes[0].Box;
        Assert.InRange(box.W, 600, 900);                 // scaled: half of a drawing as wide as the slide allows
        Assert.Contains(c.Slides[0].Elements, e => e is TextBox);   // the words stay text, editable in PowerPoint
    }

    [Fact]
    public void A_label_off_the_drawing_on_another_too_small_or_lost_is_reported()
    {
        var c = Drawing("<svg viewBox=\"0 0 400 200\">\n<text x=\"390\" y=\"20\" font-size=\"20\">Far too far</text>\n<text x=\"10\" y=\"100\" font-size=\"20\">One</text>\n<text x=\"12\" y=\"104\" font-size=\"20\">Two</text>\n<text x=\"10\" y=\"190\" font-size=\"3\">tiny</text>\n<rect x=\"200\" y=\"120\" width=\"190\" height=\"70\" fill=\"fg\"/>\n<text x=\"220\" y=\"160\" font-size=\"20\">dark on dark</text>\n<line x1=\"0\" y1=\"60\" x2=\"200\" y2=\"60\" stroke=\"fg\"/>\n<text x=\"20\" y=\"66\" font-size=\"20\">crossed</text>\n</svg>");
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
    public void Under_build_each_top_level_group_is_a_step()
    {
        var c = Drawing("<svg viewBox=\"0 0 100 50\">\n<g>\n<circle cx=\"10\" cy=\"25\" r=\"8\" fill=\"orange\"/>\n</g>\n<g data-step=\"3\">\n<circle cx=\"50\" cy=\"25\" r=\"8\" fill=\"blue\"/>\n</g>\n<g data-step=\"2\">\n<circle cx=\"90\" cy=\"25\" r=\"8\" fill=\"red\"/>\n</g>\n</svg>", " @build");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW213");
        var steps = c.Slides[0].Steps.Select(s => s.OfType<ShapeElement>().Count()).ToList();
        Assert.Equal([0, 1, 2, 3], steps);
        var second = c.Slides[0].Steps[2].OfType<ShapeElement>().Select(s => s.Fill).ToList();
        Assert.Contains(c.Deck.Theme.Hues.On(c.Deck.Theme.Bg, c.Deck.Theme.Fg).Color("red"), second);   // data-step 2 before 3
    }
}
