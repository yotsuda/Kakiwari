namespace Kakiwari.Tests;

public class DeckEditorTests
{
    private const string Deck = """
        deck d
          goal g

        // the opening
        slide text/statement
          point one

        section Middle

        slide text/statement
          point two

        slide text/statement
          point three

        """;

    private static List<string> Points(string text) =>
        Compilation.Create(text).Deck.Slides.Select(s => s.Field("point")!.Plain).ToList();

    private static string Apply(string text, params SlideOp[] ops)
    {
        var (result, error) = DeckEditor.Apply(text, ops);
        Assert.Null(error);
        return result!;
    }

    [Fact]
    public void Replace_a_slide_by_its_number()
    {
        var text = Apply(Deck, new SlideOp("replace", 2, "slide text/quote\n  point a quotation\n  by someone"));
        Assert.Equal(["one", "a quotation", "three"], Points(text));
        Assert.Contains("section Middle", text);
        Assert.Contains("// the opening", text);
    }

    [Fact]
    public void Insert_after_a_slide_or_at_the_front()
    {
        var text = Apply(Deck, new SlideOp("insert", 3, "slide text/statement\n  point four"), new SlideOp("insert", 0, "slide text/statement\n  point zero"));
        Assert.Equal(["zero", "one", "two", "three", "four"], Points(text));
        Assert.StartsWith("deck d", text);   // inserted before the first slide, after the brief
    }

    [Fact]
    public void Delete_and_move_keep_comments_with_their_slide()
    {
        var moved = Apply(Deck, new SlideOp("move", 1, To: 3));
        Assert.Equal(["two", "three", "one"], Points(moved));
        Assert.True(moved.IndexOf("// the opening", StringComparison.Ordinal) > moved.IndexOf("point three", StringComparison.Ordinal));

        var back = Apply(moved, new SlideOp("move", 3, To: 1));
        Assert.Equal(["one", "two", "three"], Points(back));

        var deleted = Apply(Deck, new SlideOp("delete", 2));
        Assert.Equal(["one", "three"], Points(deleted));
    }

    [Fact]
    public void One_slide_can_become_two()
    {
        var text = Apply(Deck, new SlideOp("replace", 3, "slide text/statement\n  point three a\n\nslide text/statement\n  point three b"));
        Assert.Equal(["one", "two", "three a", "three b"], Points(text));
    }

    [Theory]
    [InlineData("replace", 9, "slide text/statement\n  point x", "there is no slide 9")]
    [InlineData("replace", 1, "deck another", "must be one or more whole slides")]
    [InlineData("replace", 1, "  point indented", "must be one or more whole slides")]
    [InlineData("rename", 1, null, "the operation is")]
    public void Bad_operations_change_nothing(string op, int slide, string? text, string message)
    {
        var (result, error) = DeckEditor.Apply(Deck, [new SlideOp(op, slide, text)]);
        Assert.Null(result);
        Assert.Contains(message, error);
    }

    [Fact]
    public void Reorder_takes_the_new_order_as_present_numbers()
    {
        var (text, error) = DeckEditor.Reorder(Deck, [3, 1, 2]);
        Assert.Null(error);
        Assert.Equal(["three", "one", "two"], Points(text!));
        Assert.StartsWith("deck d", text);
        // The section heading travels with "two", the slide right after it.
        Assert.True(text!.IndexOf("section Middle", StringComparison.Ordinal) < text.IndexOf("point two", StringComparison.Ordinal));
        Assert.True(text.IndexOf("section Middle", StringComparison.Ordinal) > text.IndexOf("point one", StringComparison.Ordinal));
        Assert.Equal("Middle", Compilation.Create(text).Deck.Slides[2].Section?.Title);
        Assert.Equal(text, Syntax.SyntaxTree.Parse(text).ToFullString());
    }

    [Theory]
    [InlineData(new[] { 1, 2 }, "missing 3")]
    [InlineData(new[] { 1, 1, 2 }, "repeated 1")]
    [InlineData(new[] { 1, 2, 3, 4 }, "no such slide 4")]
    public void Reorder_refuses_an_order_that_drops_or_repeats_a_slide(int[] order, string message)
    {
        var (text, error) = DeckEditor.Reorder(Deck, order);
        Assert.Null(text);
        Assert.Contains(message, error);
    }

    [Fact]
    public void The_result_still_parses_back_to_itself()
    {
        var text = Apply(Deck, new SlideOp("move", 2, To: 1), new SlideOp("insert", 1, "slide text/statement\n  point new"), new SlideOp("delete", 4));
        Assert.Equal(text, Syntax.SyntaxTree.Parse(text).ToFullString());
        Assert.DoesNotContain("\n\n\n", text);
        Assert.Equal(["two", "new", "one"], Points(text));
    }
}
