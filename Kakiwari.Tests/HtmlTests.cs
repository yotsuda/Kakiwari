using Kakiwari.Render;

namespace Kakiwari.Tests;

public class HtmlTests
{
    [Fact]
    public void One_file_with_every_slide_and_its_text_outlined()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "kakiwari.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        var html = HtmlWriter.Write(c);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Equal(c.Slides.Count, html.Split("<section class=\"slide\">").Length - 1);
        Assert.DoesNotContain("<text ", html);          // no dependence on the reader's fonts
        Assert.Contains("<path d=\"M", html);
        Assert.Contains("崩れの原因は、", html);        // the words stay, for search and screen readers
        Assert.DoesNotContain("src=\"http", html);      // nothing fetched from elsewhere
        Assert.Contains("<title>Kakiwari：AI が組むスライド</title>", html);
        // The words are an aria-label, not an SVG <title>, which a browser floats as a tooltip over the slides.
        Assert.Single(html.Split("<title>")[1..]);
        Assert.Contains("aria-label=\"", html);
    }

    [Fact]
    public void The_preview_svg_keeps_text_as_text()
    {
        var c = Compilation.Create("slide text/statement\n  point A claim");
        Assert.Contains("<text ", SvgRenderer.Render(c.Slides[0], c.Fonts));
    }
}
