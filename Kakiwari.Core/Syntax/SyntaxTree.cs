using System.Collections.Immutable;

namespace Kakiwari.Syntax;

/// <summary>
/// A parsed document. <see cref="Parse(string, SyntaxTree?)"/> with the previous tree parses again only
/// the top-level blocks (deck, section, slide) round the edit and hands every other one to the new tree as
/// the SAME green node, so whatever was computed from that node can be kept: an edit to one slide parses and
/// lays out one slide.
/// </summary>
public sealed class SyntaxTree
{
    private SyntaxNode? _root;

    private SyntaxTree(SourceText text, GreenNode green, ImmutableArray<Diagnostic> diagnostics, int reused)
    {
        Text = text;
        Green = green;
        Diagnostics = diagnostics;
        ReusedBlocks = reused;
    }

    public SourceText Text { get; }

    public GreenNode Green { get; }

    public ImmutableArray<Diagnostic> Diagnostics { get; }

    /// <summary>How many top-level blocks came over from the previous tree unchanged.</summary>
    public int ReusedBlocks { get; }

    public SyntaxNode Root => _root ??= new SyntaxNode(this, Green, null, 0);

    public static SyntaxTree Parse(string text, SyntaxTree? previous = null)
    {
        if (previous is not null && Reparse(text, previous) is { } incremental) return incremental;
        var (green, diagnostics) = Parser.Parse(text);
        var reused = 0;
        if (previous is not null) (green, reused) = ReuseByText(green, previous.Green, 0, green.Children.Length - 1);
        return new SyntaxTree(new SourceText(text), green, diagnostics, reused);
    }

    /// <summary>
    /// The new text parsed again only where it changed: the top-level blocks round the edit (one more on each
    /// side, since an edit at a block's edge can join or split blocks) are parsed afresh from the new text and
    /// put in place of the old ones; the blocks before and after are the old green nodes. Null where that cannot
    /// be trusted to give what a whole parse gives: an unclosed fence before other blocks (it would take them in),
    /// or trivia left over at the end of the part parsed (comments that belong to the block after it).
    /// </summary>
    private static SyntaxTree? Reparse(string text, SyntaxTree previous)
    {
        var old = previous.Text.Text;
        if (ReferenceEquals(old, text) || old == text) return new SyntaxTree(previous.Text, previous.Green, previous.Diagnostics, previous.Green.Children.Length - 1);
        // What changed: the text between the common head and the common tail.
        var head = 0;
        var limit = Math.Min(old.Length, text.Length);
        while (head < limit && old[head] == text[head]) head++;
        var tail = 0;
        while (tail < limit - head && old[old.Length - 1 - tail] == text[text.Length - 1 - tail]) tail++;
        var (oldChangeEnd, delta) = (old.Length - tail, text.Length - old.Length);

        // The blocks, with where each starts; the last child is the end-of-file token.
        var children = previous.Green.Children;
        var blocks = children.Length - 1;
        if (blocks < 1) return null;
        var starts = new int[children.Length + 1];
        for (var i = 0; i < children.Length; i++) starts[i + 1] = starts[i] + children[i].FullWidth;
        int BlockAt(int position)
        {
            var i = Array.BinarySearch(starts, 0, blocks + 1, position);
            return Math.Clamp(i >= 0 ? i : ~i - 1, 0, blocks - 1);
        }
        var first = Math.Max(0, BlockAt(Math.Max(0, head - 1)) - 1);
        var last = BlockAt(Math.Max(head, oldChangeEnd - 1)) + 1;
        // A block that starts indented (an error, KW102) can join the line above it: the part runs on to blocks at the left edge.
        while (first > 0 && Indented(children[first])) first--;
        while (last + 1 < blocks && Indented(children[last + 1])) last++;
        // Reaching the last block (typing at the end of the deck), the part runs to the end of the file, its end included.
        var toEnd = last >= blocks - 1 || oldChangeEnd >= starts[blocks];
        if (toEnd) last = blocks - 1;
        var start = starts[first];
        var oldEnd = toEnd ? old.Length : starts[last + 1];
        var newEnd = oldEnd + delta;
        if (newEnd < start || head < start) return null;

        var (part, partDiagnostics) = Parser.Parse(text[start..newEnd]);
        // Before other blocks, the part must end as a whole parse would: nothing left for an end-of-file, no fence left open.
        if (!toEnd && (part.Children[^1].FullWidth != 0 || partDiagnostics.Any(d => d.Code == "KW103"))) return null;

        var (fresh, reused) = ReuseByText(part, previous.Green, 0, part.Children.Length - 1, onlyIfMany: true);
        fresh = KeepUnchanged(fresh, children, first, last, ref reused);
        var spliced = ImmutableArray.CreateBuilder<GreenElement>();
        for (var i = 0; i < first; i++) spliced.Add(children[i]);
        for (var i = 0; i < fresh.Children.Length - (toEnd ? 0 : 1); i++) spliced.Add(fresh.Children[i]);
        if (!toEnd) for (var i = last + 1; i < children.Length; i++) spliced.Add(children[i]);
        var green = new GreenNode(SyntaxKind.Document, spliced.ToImmutable());
        if (green.FullWidth != text.Length) return null;

        // The old findings before the part as they were, those after it moved by the edit, the part's own in place.
        var diagnostics = previous.Diagnostics.Where(d => d.Span.End <= start)
            .Concat(partDiagnostics.Select(d => d with { Span = new TextSpan(d.Span.Start + start, d.Span.Length) }))
            .Concat(previous.Diagnostics.Where(d => d.Span.Start >= oldEnd).Select(d => d with { Span = new TextSpan(d.Span.Start + delta, d.Span.Length) }))
            .ToImmutableArray();
        return new SyntaxTree(new SourceText(text), green, diagnostics, first + reused + (toEnd ? 0 : blocks - last - 1));
    }

    /// <summary>Whether a block's first line is indented: the last of its first token's leading trivia is the indentation.</summary>
    private static bool Indented(GreenElement block)
    {
        while (block is GreenNode node && node.Children.Length > 0) block = node.Children[0];
        return block is GreenToken { Leading: { Length: > 0 } leading } && leading[^1].Kind == SyntaxKind.WhitespaceTrivia;
    }

    /// <summary>
    /// The blocks parsed again that came out as they were (the one on each side of the edit, parsed only to be
    /// safe, and any untouched block in the part): the old node again, matched from the front and from the back.
    /// </summary>
    private static GreenNode KeepUnchanged(GreenNode fresh, ImmutableArray<GreenElement> old, int first, int last, ref int reused)
    {
        var parts = fresh.Children.ToBuilder();
        var count = parts[^1].Kind == SyntaxKind.EndOfFileToken ? parts.Count - 1 : parts.Count;
        static bool Alike(GreenElement a, GreenElement b) => ReferenceEquals(a, b) || a.FullWidth == b.FullWidth && a.ToFullString() == b.ToFullString();
        var front = 0;
        for (; front < count && first + front <= last; front++)
        {
            if (!Alike(parts[front], old[first + front])) break;
            if (!ReferenceEquals(parts[front], old[first + front])) { parts[front] = old[first + front]; reused++; }
        }
        for (var back = 0; count - 1 - back >= front && last - back >= first + front; back++)
        {
            var (i, j) = (count - 1 - back, last - back);
            if (!Alike(parts[i], old[j])) break;
            if (!ReferenceEquals(parts[i], old[j])) { parts[i] = old[j]; reused++; }
        }
        return new GreenNode(SyntaxKind.Document, parts.ToImmutable());
    }

    /// <summary>
    /// The blocks <paramref name="from"/> to <paramref name="to"/> of a fresh parse replaced by old blocks of the
    /// same text where there are such (a slide moved, the slides reordered): the same green node, and with it
    /// its layout. With <paramref name="onlyIfMany"/>, done only for a part of more than a few blocks, where it
    /// pays for writing the old blocks out.
    /// </summary>
    private static (GreenNode Green, int Reused) ReuseByText(GreenNode fresh, GreenNode previous, int from, int to, bool onlyIfMany = false)
    {
        if (onlyIfMany && to - from <= 3) return (fresh, 0);
        var old = new Dictionary<string, GreenNode>(StringComparer.Ordinal);
        foreach (var child in previous.Children)
            if (child is GreenNode node) old.TryAdd(node.ToFullString(), node);
        var children = fresh.Children.ToBuilder();
        var reused = 0;
        for (var i = from; i < to && i < children.Count; i++)
        {
            if (children[i] is GreenNode node && old.TryGetValue(node.ToFullString(), out var kept))
            {
                children[i] = kept;
                reused++;
            }
        }
        return (new GreenNode(SyntaxKind.Document, children.ToImmutable()), reused);
    }

    public string ToFullString() => Green.ToFullString();
}
