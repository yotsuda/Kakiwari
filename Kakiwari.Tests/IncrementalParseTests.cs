using Kakiwari.Syntax;

namespace Kakiwari.Tests;

/// <summary>
/// The tree parsed again only round an edit must be the very tree a whole parse gives: the same nodes,
/// tokens and trivia, and the same findings. Random edits on every sample, each checked against a whole parse.
/// </summary>
public class IncrementalParseTests
{
    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples");

    public static IEnumerable<object[]> Decks() =>
        Directory.GetFiles(Samples, "*.kwr", SearchOption.AllDirectories).Select(f => new object[] { Path.GetRelativePath(Samples, f) });

    private static bool Same(GreenElement a, GreenElement b, out string where)
    {
        where = "";
        if (a.Kind != b.Kind || a.FullWidth != b.FullWidth) { where = $"{a.Kind}/{b.Kind} width {a.FullWidth}/{b.FullWidth}"; return false; }
        switch (a, b)
        {
            case (GreenToken x, GreenToken y):
                if (x.Text != y.Text || !x.Leading.Select(t => (t.Kind, t.Text)).SequenceEqual(y.Leading.Select(t => (t.Kind, t.Text)))
                    || !x.Trailing.Select(t => (t.Kind, t.Text)).SequenceEqual(y.Trailing.Select(t => (t.Kind, t.Text)))) { where = $"token \"{x.Text}\" / \"{y.Text}\""; return false; }
                return true;
            case (GreenNode x, GreenNode y):
                if (x.Children.Length != y.Children.Length) { where = $"{x.Kind}: {x.Children.Length} / {y.Children.Length} children"; return false; }
                for (var i = 0; i < x.Children.Length; i++) if (!Same(x.Children[i], y.Children[i], out where)) return false;
                return true;
            default:
                return false;
        }
    }

    [Theory]
    [MemberData(nameof(Decks))]
    public void Parsing_again_round_an_edit_gives_what_a_whole_parse_gives(string deck)
    {
        var original = File.ReadAllText(Path.Combine(Samples, deck)).Replace("\r\n", "\n");
        // The same edits every run (a string's hash code changes from run to run), ten runs of them.
        for (var seed = 0; seed < 10; seed++) EditAndCompare(original, new Random(deck.Sum(c => c) * 31 + seed), seed);
    }

    private static void EditAndCompare(string text, Random random, int seed)
    {
        string[] inserts = ["x", " ", "\n", "\n\n", "  ", "-", "- item\n", "```", "```\n", "\n```\n", "// note\n", "slide text/statement\n  point p\n", "|", "空", "\t", "section S\n"];
        var tree = SyntaxTree.Parse(text);
        var incremental = 0;
        for (var n = 0; n < 300; n++)
        {
            var at = random.Next(text.Length + 1);
            text = random.Next(3) switch
            {
                0 when text.Length > 0 => text.Remove(Math.Min(at, text.Length - 1), Math.Min(random.Next(1, 8), text.Length - Math.Min(at, text.Length - 1))),
                _ => text.Insert(at, inserts[random.Next(inserts.Length)]),
            };
            var next = SyntaxTree.Parse(text, tree);
            var whole = SyntaxTree.Parse(text);
            Assert.Equal(text, next.ToFullString());
            Assert.True(Same(next.Green, whole.Green, out var where), $"seed {seed}, edit {n} at {at}: {where}");
            Assert.True(whole.Diagnostics.Select(d => (d.Code, d.Span.Start, d.Span.Length)).Order().SequenceEqual(next.Diagnostics.Select(d => (d.Code, d.Span.Start, d.Span.Length)).Order()),
                $"seed {seed}, edit {n} at {at}: findings {string.Join(",", whole.Diagnostics.Select(d => $"{d.Code}@{d.Span.Start}").Order())} / {string.Join(",", next.Diagnostics.Select(d => $"{d.Code}@{d.Span.Start}").Order())}");
            if (next.ReusedBlocks > 0) incremental++;
            tree = next;
        }
        Assert.True(incremental > 100, $"only {incremental} of 300 edits kept old blocks");
    }

    [Fact]
    public void An_edit_in_one_slide_keeps_every_other_block_as_it_was()
    {
        var text = "deck d\n\nslide text/statement\n  point one\n\nslide text/statement\n  point two\n\nslide text/statement\n  point three\n";
        var tree = SyntaxTree.Parse(text);
        var next = SyntaxTree.Parse(text.Replace("point two", "point twoo"), tree);
        Assert.Same(tree.Green.Children[0], next.Green.Children[0]);
        Assert.Same(tree.Green.Children[3], next.Green.Children[3]);
        Assert.NotSame(tree.Green.Children[2], next.Green.Children[2]);
        // Slides reordered (the preview's drag): the moved ones are still the old nodes, so their layouts are kept.
        static string Slide(int i) => $"slide text/statement\n  point {i}\n\n";
        var six = "deck d\n\n" + string.Concat(Enumerable.Range(1, 6).Select(Slide));
        var before = SyntaxTree.Parse(six);
        var reordered = SyntaxTree.Parse("deck d\n\n" + string.Concat(new[] { 6, 2, 3, 4, 5, 1 }.Select(Slide)), before);
        Assert.Same(before.Green.Children[6], reordered.Green.Children[1]);   // slide 6, now first
        Assert.Same(before.Green.Children[3], reordered.Green.Children[3]);
    }
}
