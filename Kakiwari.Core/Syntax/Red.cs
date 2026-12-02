namespace Kakiwari.Syntax;

/// <summary>
/// The red tree: a thin view over a green node that adds its parent and its absolute position. Red
/// nodes are made on demand as the tree is walked and are thrown away with the tree.
/// </summary>
public sealed class SyntaxNode
{
    private object?[]? _children;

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
    public TextSpan Span
    {
        get
        {
            var tokens = DescendantTokens().ToList();
            if (tokens.Count == 0) return new TextSpan(Position, 0);
            return TextSpan.FromBounds(tokens[0].Span.Start, tokens[^1].Span.End);
        }
    }

    public int ChildCount => Green.Children.Length;

    /// <summary>A child as a node or a token, made once and kept.</summary>
    public object ChildAt(int index)
    {
        _children ??= new object?[Green.Children.Length];
        if (_children[index] is { } made) return made;

        var position = Position;
        for (var i = 0; i < index; i++) position += Green.Children[i].FullWidth;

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
