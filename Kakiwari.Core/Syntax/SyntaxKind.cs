namespace Kakiwari.Syntax;

public enum SyntaxKind
{
    None,

    // Trivia: everything that is not a token, kept so that the tree prints back to the exact text.
    WhitespaceTrivia,
    EndOfLineTrivia,
    /// <summary>A whole-line comment, <c>// …</c>, without its line end.</summary>
    CommentTrivia,

    // Tokens
    /// <summary>The first word of a line under <c>deck</c>, <c>section</c> or <c>slide</c>, or at the top.</summary>
    KeywordToken,
    /// <summary>The rest of a keyword line or a bullet, after the space.</summary>
    ValueToken,
    /// <summary>The <c>-</c> that starts a bullet line.</summary>
    DashToken,
    /// <summary>A whole table row, <c>| a | b |</c>.</summary>
    TableRowToken,
    /// <summary>A code fence, <c>```lang</c> or <c>```</c>.</summary>
    FenceToken,
    /// <summary>One raw line inside a code fence.</summary>
    CodeLineToken,
    /// <summary>A line of plain text under an item or a field.</summary>
    TextToken,
    EndOfFileToken,

    // Nodes
    Document,
    /// <summary><c>keyword value</c>, with its indented lines as children.</summary>
    KeywordLine,
    /// <summary><c>- text</c>.</summary>
    BulletLine,
    TableRow,
    CodeBlock,
    /// <summary>A line of plain text: the body of an item, or more lines of a field.</summary>
    TextLine,
}

public static class SyntaxFacts
{
    public static bool IsTrivia(this SyntaxKind kind) =>
        kind is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia or SyntaxKind.CommentTrivia;
}
