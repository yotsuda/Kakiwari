using System.Collections.Immutable;

namespace Kakiwari.Syntax;

/// <summary>
/// A parsed document. <see cref="Parse(string, SyntaxTree?)"/> with the previous tree hands every
/// top-level block (deck, section, slide) whose text did not change to the new tree as the SAME green
/// node, so whatever was computed from that node can be kept: an edit to one slide lays out one slide.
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
        var (green, diagnostics) = Parser.Parse(text);
        var reused = 0;

        if (previous is not null)
        {
            var old = new Dictionary<string, GreenNode>(StringComparer.Ordinal);
            foreach (var child in previous.Green.Children)
            {
                if (child is GreenNode node) old.TryAdd(node.ToFullString(), node);
            }

            var children = green.Children.ToBuilder();
            for (var i = 0; i < children.Count; i++)
            {
                if (children[i] is GreenNode fresh && old.TryGetValue(fresh.ToFullString(), out var kept))
                {
                    children[i] = kept;
                    reused++;
                }
            }
            green = new GreenNode(SyntaxKind.Document, children.ToImmutable());
        }

        return new SyntaxTree(new SourceText(text), green, diagnostics, reused);
    }

    public string ToFullString() => Green.ToFullString();
}
