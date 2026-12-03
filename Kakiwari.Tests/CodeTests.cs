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

    [Fact]
    public void Code_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "code.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }
}
