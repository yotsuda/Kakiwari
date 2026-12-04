using Kakiwari.Syntax;

namespace Kakiwari.Tests;

public class SyntaxTests
{
    private const string Deck = """
        // a comment
        deck Title
          audience Someone

        slide list/cards
          point Three things
          - One
            First line
            - a bullet
          - Two
            Second
          ```
          ignored
          ```

        """;

    [Theory]
    [InlineData(Deck)]
    [InlineData("")]
    [InlineData("deck x")]
    [InlineData("deck x\r\n  palette ink\r\n\r\nslide text/statement  \r\n  point a  b\t\r\n")]
    [InlineData("  indented first\n\tslide\n```never closed")]
    public void Tree_prints_back_to_the_exact_text(string text)
    {
        var tree = SyntaxTree.Parse(text);
        Assert.Equal(text, tree.ToFullString());
    }

    [Fact]
    public void Lines_nest_by_indentation()
    {
        var tree = SyntaxTree.Parse(Deck);
        var blocks = tree.Root.ChildNodes().ToList();
        Assert.Equal(2, blocks.Count);
        var slide = blocks[1];
        Assert.Equal("slide", slide.TokenOf(SyntaxKind.KeywordToken)!.Text);
        Assert.Equal("list/cards", slide.TokenOf(SyntaxKind.ValueToken)!.Text);

        var kinds = slide.ChildNodes().Select(n => n.Kind).ToList();
        Assert.Equal([SyntaxKind.KeywordLine, SyntaxKind.BulletLine, SyntaxKind.BulletLine, SyntaxKind.CodeBlock], kinds);
        var card = slide.ChildNodes().ElementAt(1);
        Assert.Equal([SyntaxKind.TextLine, SyntaxKind.BulletLine], card.ChildNodes().Select(n => n.Kind));
    }

    [Fact]
    public void Spans_point_at_the_text()
    {
        var tree = SyntaxTree.Parse(Deck);
        var point = tree.Root.DescendantTokens().First(t => t.Text == "Three things");
        Assert.Equal("Three things", tree.Text.ToString(point.Span));
        var position = tree.Text.GetLinePosition(point.Span.Start);
        Assert.Equal(5, position.Line);
    }

    [Fact]
    public void Unchanged_blocks_are_the_same_green_nodes()
    {
        var first = SyntaxTree.Parse(Deck);
        var edited = SyntaxTree.Parse(Deck.Replace("Second", "Second, edited"), first);

        var before = first.Green.Children.OfType<GreenNode>().ToList();
        var after = edited.Green.Children.OfType<GreenNode>().ToList();
        Assert.Same(before[0], after[0]);       // the deck block: untouched
        Assert.NotSame(before[1], after[1]);    // the slide: edited
        Assert.Equal(1, edited.ReusedBlocks);
    }

    [Fact]
    public void Tabs_and_open_fences_are_reported_not_thrown()
    {
        var tree = SyntaxTree.Parse("slide text/code\n\tpoint x\n  ```\n  never closed");
        Assert.Contains(tree.Diagnostics, d => d.Code == "KW101");
        Assert.Contains(tree.Diagnostics, d => d.Code == "KW103");
    }
}
