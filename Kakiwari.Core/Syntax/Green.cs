using System.Collections.Immutable;
using System.Text;

namespace Kakiwari.Syntax;

/// <summary>
/// The green tree: immutable, with no parent and no position, only widths. A green node does not know
/// where it stands, so an edit that leaves a slide's text alone can hand the very same node to the next
/// tree, and everything computed from that node (its layout above all) is still valid.
/// </summary>
public abstract class GreenElement
{
    protected GreenElement(SyntaxKind kind) => Kind = kind;

    public SyntaxKind Kind { get; }

    public abstract int FullWidth { get; }

    public abstract void WriteTo(StringBuilder builder);

    public string ToFullString()
    {
        var builder = new StringBuilder(FullWidth);
        WriteTo(builder);
        return builder.ToString();
    }
}

public sealed class GreenTrivia(SyntaxKind kind, string text) : GreenElement(kind)
{
    public string Text { get; } = text;

    public override int FullWidth => Text.Length;

    public override void WriteTo(StringBuilder builder) => builder.Append(Text);
}

public sealed class GreenToken : GreenElement
{
    public GreenToken(SyntaxKind kind, string text, ImmutableArray<GreenTrivia> leading, ImmutableArray<GreenTrivia> trailing)
        : base(kind)
    {
        Text = text;
        Leading = leading;
        Trailing = trailing;
        LeadingWidth = leading.Sum(t => t.FullWidth);
        TrailingWidth = trailing.Sum(t => t.FullWidth);
    }

    public string Text { get; }

    public ImmutableArray<GreenTrivia> Leading { get; }

    public ImmutableArray<GreenTrivia> Trailing { get; }

    public int LeadingWidth { get; }

    public int TrailingWidth { get; }

    public int Width => Text.Length;

    public override int FullWidth => LeadingWidth + Text.Length + TrailingWidth;

    public override void WriteTo(StringBuilder builder)
    {
        foreach (var t in Leading) t.WriteTo(builder);
        builder.Append(Text);
        foreach (var t in Trailing) t.WriteTo(builder);
    }
}

public sealed class GreenNode : GreenElement
{
    public GreenNode(SyntaxKind kind, ImmutableArray<GreenElement> children) : base(kind)
    {
        Children = children;
        FullWidth = children.Sum(c => c.FullWidth);
    }

    public ImmutableArray<GreenElement> Children { get; }

    public override int FullWidth { get; }

    public override void WriteTo(StringBuilder builder)
    {
        foreach (var c in Children) c.WriteTo(builder);
    }
}
