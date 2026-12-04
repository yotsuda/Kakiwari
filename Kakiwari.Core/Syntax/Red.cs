namespace Kakiwari.Syntax;

/// <summary>
/// The red tree: a thin view over a green node that adds its parent and its absolute position. Red
/// nodes are made on demand as the tree is walked and are thrown away with the tree.
/// </summary>
public sealed class SyntaxNode
{
    private object?[]? _children;
    /// <summary>Where each child starts, made once: the sum of the widths before it.</summary>
    private int[]? _starts;
    private TextSpan? _span;

    internal SyntaxNode(SyntaxTree tree, GreenNode green, SyntaxNode? parent, int position)
    {
        Tree = tree;
        Green = green;
        Parent = parent;
        Position = position;
    }

    public SyntaxTree Tree { get; }

    public GreenNode Green { get; }

    public SyntaxNode? Parent { get; }

    /// <summary>Where the node starts, its leading trivia included.</summary>
    public int Position { get; }

    public SyntaxKind Kind => Green.Kind;

    public TextSpan FullSpan => new(Position, Green.FullWidth);

    /// <summary>From the first token's text to the last token's text: no trivia at either end.</summary>
    public TextSpan Span => _span ??= Measure();

    /// <summary>The first token's start to the last token's end, found by going down the first and the last child.</summary>
    private TextSpan Measure()
    {
        var first = Edge(this, fromEnd: false);
        if (first is null) return new TextSpan(Position, 0);
        return TextSpan.FromBounds(first.Span.Start, Edge(this, fromEnd: true)!.Span.End);
        static SyntaxToken? Edge(SyntaxNode node, bool fromEnd)
        {
            for (var k = 0; k < node.ChildCount; k++)
            {
                var child = node.ChildAt(fromEnd ? node.ChildCount - 1 - k : k);
                if (child is SyntaxToken token) return token;
                if (Edge((SyntaxNode)child, fromEnd) is { } found) return found;
            }
            return null;
        }
    }

    public int ChildCount => Green.Children.Length;

    /// <summary>A child as a node or a token, made once and kept.</summary>
    public object ChildAt(int index)
    {
        _children ??= new object?[Green.Children.Length];
        if (_children[index] is { } made) return made;

        if (_starts is null)
        {
            _starts = new int[Green.Children.Length];
            var at = Position;
            for (var i = 0; i < _starts.Length; i++) { _starts[i] = at; at += Green.Children[i].FullWidth; }
        }
        var position = _starts[index];

        object child = Green.Children[index] switch
        {
            GreenNode node => new SyntaxNode(Tree, node, this, position),
            GreenToken token => new SyntaxToken(this, token, position),
            _ => throw new InvalidOperationException("Trivia is not a child."),
        };
        _children[index] = child;
        return child;
    }

    public IEnumerable<object> Children()
    {
        for (var i = 0; i < ChildCount; i++) yield return ChildAt(i);
    }

    public IEnumerable<SyntaxNode> ChildNodes() => Children().OfType<SyntaxNode>();

    public IEnumerable<SyntaxToken> ChildTokens() => Children().OfType<SyntaxToken>();

    public IEnumerable<SyntaxToken> DescendantTokens()
    {
        foreach (var child in Children())
        {
            if (child is SyntaxToken token) yield return token;
            else foreach (var t in ((SyntaxNode)child).DescendantTokens()) yield return t;
        }
    }

    public IEnumerable<SyntaxNode> DescendantNodes()
    {
        foreach (var node in ChildNodes())
        {
            yield return node;
            foreach (var d in node.DescendantNodes()) yield return d;
        }
    }

    public SyntaxToken? FirstToken => DescendantTokens().Cast<SyntaxToken?>().FirstOrDefault();

    /// <summary>The token of this line node with the given kind, if it has one.</summary>
    public SyntaxToken? TokenOf(SyntaxKind kind) =>
        ChildTokens().Where(t => t.Kind == kind).Cast<SyntaxToken?>().FirstOrDefault();

    public string ToFullString() => Green.ToFullString();

    public override string ToString() => Tree.Text.ToString(Span);
}

public sealed class SyntaxToken
{
    internal SyntaxToken(SyntaxNode parent, GreenToken green, int position)
    {
        Parent = parent;
        Green = green;
        Position = position;
    }

    public SyntaxNode Parent { get; }

    public GreenToken Green { get; }

    public int Position { get; }

    public SyntaxKind Kind => Green.Kind;

    public string Text => Green.Text;

    public TextSpan Span => new(Position + Green.LeadingWidth, Green.Width);

    public TextSpan FullSpan => new(Position, Green.FullWidth);

    public override string ToString() => Text;
}
