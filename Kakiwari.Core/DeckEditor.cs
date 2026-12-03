using Kakiwari.Syntax;

namespace Kakiwari;

/// <summary>
/// One change to a deck by whole slides: <c>replace</c> slide n with new text, <c>insert</c> text after
/// slide n (0: before the first), <c>delete</c> slide n, <c>move</c> slide n so that it becomes slide m.
/// Numbers are the slide numbers <c>kakiwari story</c> shows. New text is one or more top-level
/// blocks, slides or sections.
/// </summary>
public sealed record SlideOp(string Op, int Slide, string? Text = null, int To = 0);

/// <summary>
/// Edits a deck by slides rather than by strings: the unit an author thinks in. A slide's block is its
/// whole text, its comments above it and the blank lines after it, so moving one moves all of it.
/// </summary>
public static class DeckEditor
{
    public static (string? Text, string? Error) Apply(string text, IEnumerable<SlideOp> ops)
    {
        var step = 0;
        foreach (var op in ops)
        {
            step++;
            var (next, error) = Apply(text, op);
            if (error is not null) return (null, $"Operation {step} ({op.Op} {op.Slide}): {error}");
            text = next!;
        }
        return (text, null);
    }

    private static (string? Text, string? Error) Apply(string text, SlideOp op)
    {
        var tree = SyntaxTree.Parse(text);
        var blocks = tree.Root.ChildNodes().Select(n => n.ToFullString()).ToList();
        var tail = tree.Root.ChildTokens().Last().Green.ToFullString(); // trivia after the last block
        var slideAt = tree.Root.ChildNodes()
            .Select((n, i) => (n, i))
            .Where(p => p.n.TokenOf(SyntaxKind.KeywordToken)?.Text == "slide")
            .Select(p => p.i)
            .ToList();
        var count = slideAt.Count;

        int BlockOf(int slide) => slideAt[slide - 1];
        string? Check(int slide, bool allowZero = false) =>
            slide >= (allowZero ? 0 : 1) && slide <= count ? null : $"there is no slide {slide}; the deck has {count}.";

        switch (op.Op)
        {
            case "replace":
            {
                if (Check(op.Slide) is { } e) return (null, e);
                if (Blocks(op.Text) is not { } fresh) return (null, NewTextProblem);
                blocks[BlockOf(op.Slide)] = fresh;
                break;
            }
            case "insert":
            {
                if (Check(op.Slide, allowZero: true) is { } e) return (null, e);
                if (Blocks(op.Text) is not { } fresh) return (null, NewTextProblem);
                var at = op.Slide == 0 ? (count > 0 ? slideAt[0] : blocks.Count) : BlockOf(op.Slide) + 1;
                EndWithBlankLine(blocks, at - 1);
                blocks.Insert(at, fresh);
                break;
            }
            case "delete":
            {
                if (Check(op.Slide) is { } e) return (null, e);
                blocks.RemoveAt(BlockOf(op.Slide));
                break;
            }
            case "move":
            {
                if (Check(op.Slide) is { } e) return (null, e);
                if (op.To < 1 || op.To > count) return (null, $"`to` must be a slide number from 1 to {count}.");
                if (op.To == op.Slide) return (text, null);
                var from = BlockOf(op.Slide);
                var moved = blocks[from];
                blocks.RemoveAt(from);
                var rest = slideAt.Where(i => i != from).Select(i => i > from ? i - 1 : i).ToList();
                // Before the slide that will follow it; after the last slide when it becomes the last.
                var at = op.To <= rest.Count ? rest[op.To - 1] : rest[^1] + 1;
                if (op.To > rest.Count) EndWithBlankLine(blocks, at - 1);
                blocks.Insert(at, EndWithBlankLine(moved));
                break;
            }
            default:
                return (null, "the operation is `replace`, `insert`, `delete` or `move`.");
        }

        var result = string.Concat(blocks) + tail;
        return (result.TrimEnd('\r', '\n') + "\n", null);
    }

    /// <summary>
    /// Puts the slides in a new order, given as their present numbers: <c>[1, 4, 2, 3]</c>. Every number
    /// must appear exactly once, so a slide is never dropped by a slip. A <c>section</c> line travels
    /// with the slide right after it, so moving a section's first slide moves the section's heading too.
    /// Whatever stands before the first slide (the deck, a theme) and after the last stays where it is.
    /// </summary>
    public static (string? Text, string? Error) Reorder(string text, IReadOnlyList<int> order)
    {
        var tree = SyntaxTree.Parse(text);
        var nodes = tree.Root.ChildNodes().ToList();
        var tail = tree.Root.ChildTokens().Last().Green.ToFullString();
        string Word(SyntaxNode n) => n.TokenOf(SyntaxKind.KeywordToken)?.Text ?? "";

        var prefix = new List<string>();
        var units = new List<List<string>>();
        var pending = new List<string>();
        var i = 0;
        for (; i < nodes.Count && Word(nodes[i]) is not ("slide" or "section"); i++) prefix.Add(nodes[i].ToFullString());
        for (; i < nodes.Count; i++)
        {
            pending.Add(EndWithBlankLine(nodes[i].ToFullString()));
            if (Word(nodes[i]) == "slide")
            {
                units.Add(pending);
                pending = [];
            }
        }

        var count = units.Count;
        if (order.Count != count || order.Distinct().Count() != count || order.Any(n => n < 1 || n > count))
        {
            var missing = Enumerable.Range(1, count).Except(order).ToList();
            var repeated = order.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            var outside = order.Where(n => n < 1 || n > count).Distinct().ToList();
            var problems = new List<string>();
            if (missing.Count > 0) problems.Add("missing " + string.Join(", ", missing));
            if (repeated.Count > 0) problems.Add("repeated " + string.Join(", ", repeated));
            if (outside.Count > 0) problems.Add("no such slide " + string.Join(", ", outside));
            return (null, $"`order` must list every slide number from 1 to {count} exactly once ({string.Join("; ", problems)}). To remove a slide, use a `delete` in `slides`.");
        }

        if (prefix.Count > 0) prefix[^1] = EndWithBlankLine(prefix[^1]);
        var result = string.Concat(prefix) + string.Concat(order.Select(n => string.Concat(units[n - 1]))) + string.Concat(pending) + tail;
        return (result.TrimEnd('\r', '\n') + "\n", null);
    }

    private const string NewTextProblem =
        "`text` must be one or more whole slides (or sections), each starting at the left edge with `slide` or `section`.";

    /// <summary>New text as blocks: only slides and sections, ending with a blank line.</summary>
    private static string? Blocks(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tree = SyntaxTree.Parse(text);
        var words = tree.Root.ChildNodes().Select(n => n.TokenOf(SyntaxKind.KeywordToken)?.Text).ToList();
        if (words.Count == 0 || words.Any(w => w is not ("slide" or "section"))) return null;
        return text.Replace("\r\n", "\n").TrimEnd() + "\n\n";
    }

    private static string EndWithBlankLine(string block) =>
        block.EndsWith("\n\n", StringComparison.Ordinal) ? block : block.TrimEnd('\r', '\n') + "\n\n";

    private static void EndWithBlankLine(List<string> blocks, int index)
    {
        if (index >= 0 && index < blocks.Count) blocks[index] = EndWithBlankLine(blocks[index]);
    }
}
