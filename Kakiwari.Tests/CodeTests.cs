using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class CodeTests
{
    private static List<(string Text, CodeToken Kind)> Line(string code, string language) =>
        CodeHighlighter.Highlight([code], language)[0];

    [Fact]
    public void Keywords_strings_comments_and_numbers_are_told_apart()
    {
        var runs = Line("var x = \"if\" + 42; // done", "csharp");
        Assert.Contains(("var", CodeToken.Keyword), runs);
        Assert.Contains(("\"if\"", CodeToken.String), runs);      // a keyword inside a string stays a string
        Assert.Contains(("42", CodeToken.Number), runs);
        Assert.Equal(("// done", CodeToken.Comment), runs[^1]);
        Assert.Equal("var x = \"if\" + 42; // done", string.Concat(runs.Select(r => r.Text)));
    }

    [Fact]
    public void A_diff_marks_added_and_removed_lines_and_tints_them()
    {
        var lines = CodeHighlighter.Highlight(["@@ -1,3 +1,2 @@", " const doc = find(id);", "-if (doc.owner !== user) throw;", "+return save(doc);"], "diff");
        Assert.Equal(CodeToken.Comment, lines[0][0].Kind);
        Assert.Equal(CodeToken.Plain, lines[1][0].Kind);
        Assert.Equal(CodeToken.Removed, lines[2][0].Kind);
        Assert.Equal(CodeToken.Added, lines[3][0].Kind);

        var c = Compilation.Create("slide text/code\n  point p\n  ```diff\n   keep\n  -gone\n  +new\n  ```\n");
        // One tint for each changed line, under its text, besides the block's own surface.
        Assert.Equal(2, c.Slides[0].Elements.OfType<RectElement>().Count(r => r.H < 100));
    }

    [Fact]
    public void An_http_message_shows_its_method_headers_and_body()
    {
        var lines = CodeHighlighter.Highlight(["HTTP/1.1 200 OK", "Content-Type: text/html", "", "<html>"], "http");
        Assert.Equal(("HTTP/1.1", CodeToken.Keyword), lines[0][0]);
        Assert.Equal((" 200", CodeToken.Number), lines[0][1]);
        Assert.Equal(("Content-Type:", CodeToken.Keyword), lines[1][0]);
        Assert.Equal(CodeToken.Plain, lines[3][0].Kind);
    }

    [Fact]
    public void Block_comments_carry_over_lines()
    {
        var lines = CodeHighlighter.Highlight(["a /* start", "still comment", "end */ b"], "js");
        Assert.All(lines[1], r => Assert.Equal(CodeToken.Comment, r.Kind));
        Assert.Equal(CodeToken.Plain, lines[2][^1].Kind);
        Assert.Equal("b", lines[2][^1].Text.Trim());
    }

    [Fact]
    public void An_unknown_language_is_plain_and_kakiwari_marks_its_first_word()
    {
        Assert.Equal([("int main() { return 0; }", CodeToken.Plain)], Line("int main() { return 0; }", "cobol"));
        var kw = Line("  point a claim", "kakiwari");
        Assert.Contains(("point", CodeToken.Keyword), kw);
        Assert.DoesNotContain(("claim", CodeToken.Keyword), kw);
    }

    [Fact]
    public void A_fence_inside_a_side_is_code_and_reports_a_line_too_wide()
    {
        var wide = new string('x', 90);
        var c = Compilation.Create($"slide relation/compare\n  point p\n  - Before\n    ```python\n    x = 1\n    {wide}\n    ```\n  - After\n    - plain\n");
        var before = c.Deck.Slides[0].Items[0];
        var code = Assert.Single(before.Body, b => b.Code is not null).Code!;
        Assert.Equal("python", code.Language);
        Assert.Equal(["x = 1", wide], code.Lines);
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW302");
        Assert.Equal(5, c.Tree.Text.GetLinePosition(d.Span.Start).Line);
    }

    private const string Listing = """
        ```python
        def validate(pem: str, trust_store: Path) -> None:
            chain = load_chain(pem)
            verify_path(chain, trust_store)   # same check as the gateway
        ```
        """;

    private static string SplitWith(string widths, string code) =>
        $"slide layout/split\n  point p\n{widths}  panel text/code\n{string.Join("\n", code.TrimEnd().Split('\n').Select(l => "    " + l.TrimEnd('\r')))}\n  panel text/plain\n    - one\n    - two\n";

    private static List<float> CodeSizes(Compilation c) =>
        c.Slides[0].Elements.OfType<TextElement>().Where(t => t.Face == FaceKind.Mono).Select(t => t.Size).Distinct().ToList();

    [Fact]
    public void A_listing_a_little_too_wide_is_set_smaller_as_a_whole()
    {
        // 55 of 100 is too narrow for the commented line at the full size, wide enough at a smaller one.
        var c = Compilation.Create(SplitWith("  widths 55 45\n", Listing));
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW302");
        var size = Assert.Single(CodeSizes(c));                   // every line at one size: columns stay aligned
        Assert.True(size < SlideLayouter.Mono.Size, $"{size}");
    }

    [Fact]
    public void A_code_panel_without_widths_takes_what_its_widest_line_needs()
    {
        var code = string.Join("\n", Listing.Split('\n').Where(l => !l.Contains('#')));
        var c = Compilation.Create(SplitWith("", code));
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW302");
        Assert.Equal([SlideLayouter.Mono.Size], CodeSizes(c));
        // Halves would have set it smaller.
        Assert.True(CodeSizes(Compilation.Create(SplitWith("  widths 1 1\n", code)))[0] < SlideLayouter.Mono.Size);
    }

    [Fact]
    public void A_line_too_wide_even_set_smaller_names_the_share_its_panel_needs()
    {
        var c = Compilation.Create(SplitWith("  widths 40 60\n", "```\nx = " + new string('y', 70) + "\n```\n"));
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW302");
        Assert.Contains("`widths`", d.Hint);
    }

    [Fact]
    public void Code_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "code.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }
}
