using System.Collections.Immutable;

namespace Kakiwari.Syntax;

/// <summary>
/// Turns text into a green tree. The language is line-based and the tree follows indentation:
/// a line is a child of the nearest line above it that is indented less.
/// <list type="bullet">
/// <item>depth 0: <c>deck</c>, <c>section</c>, <c>slide</c> (a keyword line);</item>
/// <item>depth 1: a field or an item (keyword line), a bullet (<c>- …</c>), a table row (<c>| … |</c>)
/// or a code fence;</item>
/// <item>depth 2 and deeper: plain text (or a bullet) belonging to the line above.</item>
/// </list>
/// Nothing is lost: blank lines, comments and spaces are trivia, so the tree prints back to the text.
/// The parser never fails; what it cannot make sense of becomes a diagnostic.
/// </summary>
internal sealed class Parser
{
    private readonly string _text;
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly List<GreenTrivia> _pending = [];
    private int _position;

    private Parser(string text) => _text = text;

    public static (GreenNode Root, ImmutableArray<Diagnostic> Diagnostics) Parse(string text)
    {
        var parser = new Parser(text);
        var root = parser.ParseDocument();
        return (root, [.. parser._diagnostics]);
    }

    private sealed class LineBuilder(SyntaxKind kind, int indent, int depth)
    {
        public SyntaxKind Kind { get; } = kind;
        /// <summary>The first word of a keyword line.</summary>
        public string? Keyword { get; set; }
        public int Indent { get; } = indent;
        public int Depth { get; } = depth;
        public List<GreenElement> Elements { get; } = [];
        public List<LineBuilder> Children { get; } = [];

        public GreenNode Build()
        {
            var all = ImmutableArray.CreateBuilder<GreenElement>(Elements.Count + Children.Count);
            all.AddRange(Elements);
            foreach (var c in Children) all.Add(c.Build());
            return new GreenNode(Kind, all.MoveToImmutable());
        }
    }

    private LineBuilder? _lastLine;

    /// <summary>
    /// Blank lines after a line belong to it (trailing trivia), up to the first comment, which belongs
    /// to the line it introduces. So a slide's text, and with it its green node, does not change when a
    /// slide is inserted above or below it.
    /// </summary>
    private void GiveBlankLinesToPrevious()
    {
        if (_lastLine is null || _pending.Count == 0) return;
        var lineStart = 0;
        for (var i = 0; i < _pending.Count; i++)
        {
            if (_pending[i].Kind == SyntaxKind.CommentTrivia) break;
            if (_pending[i].Kind == SyntaxKind.EndOfLineTrivia) lineStart = i + 1;
        }
        if (lineStart == 0) return;
        var last = (GreenToken)_lastLine.Elements[^1];
        _lastLine.Elements[^1] = new GreenToken(last.Kind, last.Text, last.Leading, last.Trailing.AddRange(_pending.Take(lineStart)));
        _pending.RemoveRange(0, lineStart);
    }

    private GreenNode ParseDocument()
    {
        var top = new List<LineBuilder>();
        var stack = new List<LineBuilder>();

        while (_position < _text.Length)
        {
            var (lineStart, contentEnd, lineEnd) = NextLine();
            var line = _text[lineStart..contentEnd];
            var indent = CountIndent(line, lineStart);
            var body = line[indent..];

            if (body.Trim().Length == 0)
            {
                // Blank line: all trivia.
                if (line.Length > 0) _pending.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, line));
                AddLineEnd(contentEnd, lineEnd);
                continue;
            }

            if (body.StartsWith("//", StringComparison.Ordinal))
            {
                if (indent > 0) _pending.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, line[..indent]));
                _pending.Add(new GreenTrivia(SyntaxKind.CommentTrivia, body.TrimEnd()));
                var tail = body.Length - body.TrimEnd().Length;
                if (tail > 0) _pending.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, body[^tail..]));
                AddLineEnd(contentEnd, lineEnd);
                continue;
            }

            GiveBlankLinesToPrevious();
            while (stack.Count > 0 && stack[^1].Indent >= indent) stack.RemoveAt(stack.Count - 1);
            var parent = stack.Count > 0 ? stack[^1] : null;
            // The lines under a `panel` (a part of a `split` slide) are read as the lines under a slide are, and the lines
            // under the brief's `theme` as the lines under a theme file's: their depth starts again at 1, so a panel holds
            // fields, items, bullets, rows and code, and a theme its fields (`colors` and its roles under it).
            var depth = parent is null ? 0
                : parent.Kind == SyntaxKind.KeywordLine && parent.Depth == 1 && parent.Keyword is "panel" or "theme" ? 1
                : parent.Depth + 1;

            if (indent > 0) _pending.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, line[..indent]));
            if (depth == 0 && indent > 0)
            {
                _diagnostics.Add(Diagnostic.Error("KW102", "This line is indented but nothing above it can hold it.",
                    new TextSpan(lineStart, contentEnd - lineStart),
                    "Start the deck with `deck`, then `section` or `slide` at the left edge."));
            }

            LineBuilder builder;
            if (depth >= 1 && body.StartsWith("```", StringComparison.Ordinal))
            {
                builder = new LineBuilder(SyntaxKind.CodeBlock, indent, depth);
                AddToken(builder, SyntaxKind.FenceToken, body, lineStart + indent, contentEnd, lineEnd);
                ParseCodeLines(builder, indent, lineStart + indent);
            }
            else if (depth >= 1 && (body == "-" || body.StartsWith("- ", StringComparison.Ordinal)))
            {
                builder = new LineBuilder(SyntaxKind.BulletLine, indent, depth);
                AddWordAndValue(builder, SyntaxKind.DashToken, body, lineStart + indent, contentEnd, lineEnd);
            }
            else if (depth == 1 && body.StartsWith('|'))
            {
                builder = new LineBuilder(SyntaxKind.TableRow, indent, depth);
                AddToken(builder, SyntaxKind.TableRowToken, body, lineStart + indent, contentEnd, lineEnd);
            }
            else if (depth >= 2)
            {
                builder = new LineBuilder(SyntaxKind.TextLine, indent, depth);
                AddToken(builder, SyntaxKind.TextToken, body, lineStart + indent, contentEnd, lineEnd);
            }
            else
            {
                builder = new LineBuilder(SyntaxKind.KeywordLine, indent, depth) { Keyword = body.Split(' ', 2)[0] };
                AddWordAndValue(builder, SyntaxKind.KeywordToken, body, lineStart + indent, contentEnd, lineEnd);
            }

            if (parent is null) top.Add(builder);
            else parent.Children.Add(builder);
            stack.Add(builder);
            _lastLine = builder;
        }

        GiveBlankLinesToPrevious();
        var children = ImmutableArray.CreateBuilder<GreenElement>();
        foreach (var line in top) children.Add(line.Build());
        children.Add(new GreenToken(SyntaxKind.EndOfFileToken, "", [.. _pending], []));
        _pending.Clear();
        return new GreenNode(SyntaxKind.Document, children.ToImmutable());
    }

    /// <summary>The next physical line: its start, the end of its content, and the end after its line break.</summary>
    private (int Start, int ContentEnd, int End) NextLine()
    {
        var start = _position;
        var i = start;
        while (i < _text.Length && _text[i] is not ('\r' or '\n')) i++;
        var contentEnd = i;
        if (i < _text.Length && _text[i] == '\r') i++;
        if (i < _text.Length && _text[i] == '\n' && (i == contentEnd || _text[i - 1] == '\r')) i++;
        _position = i;
        return (start, contentEnd, i);
    }

    private int CountIndent(string line, int lineStart)
    {
        var n = 0;
        while (n < line.Length && line[n] is ' ' or '\t')
        {
            if (line[n] == '\t')
            {
                _diagnostics.Add(Diagnostic.Error("KW101", "A tab in the indentation.",
                    new TextSpan(lineStart + n, 1), "Indent with spaces: two per level."));
            }
            n++;
        }
        return n;
    }

    private void AddLineEnd(int contentEnd, int lineEnd)
    {
        if (lineEnd > contentEnd) _pending.Add(new GreenTrivia(SyntaxKind.EndOfLineTrivia, _text[contentEnd..lineEnd]));
    }

    private ImmutableArray<GreenTrivia> TakePending()
    {
        var leading = _pending.ToImmutableArray();
        _pending.Clear();
        return leading;
    }

    private ImmutableArray<GreenTrivia> Trailing(string spaces, int contentEnd, int lineEnd)
    {
        var trailing = ImmutableArray.CreateBuilder<GreenTrivia>();
        if (spaces.Length > 0) trailing.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, spaces));
        if (lineEnd > contentEnd) trailing.Add(new GreenTrivia(SyntaxKind.EndOfLineTrivia, _text[contentEnd..lineEnd]));
        return trailing.ToImmutable();
    }

    /// <summary>The whole rest of the line as one token, trailing spaces as trivia.</summary>
    private void AddToken(LineBuilder builder, SyntaxKind kind, string body, int bodyStart, int contentEnd, int lineEnd)
    {
        var trimmed = body.TrimEnd();
        builder.Elements.Add(new GreenToken(kind, trimmed, TakePending(),
            Trailing(body[trimmed.Length..], contentEnd, lineEnd)));
    }

    /// <summary>A first word (keyword or dash), then the rest of the line as a value token.</summary>
    private void AddWordAndValue(LineBuilder builder, SyntaxKind firstKind, string body, int bodyStart, int contentEnd, int lineEnd)
    {
        var trimmed = body.TrimEnd();
        var wordEnd = 0;
        while (wordEnd < trimmed.Length && trimmed[wordEnd] != ' ') wordEnd++;
        var word = trimmed[..wordEnd];
        var gapEnd = wordEnd;
        while (gapEnd < trimmed.Length && trimmed[gapEnd] == ' ') gapEnd++;

        if (gapEnd >= trimmed.Length)
        {
            builder.Elements.Add(new GreenToken(firstKind, word, TakePending(),
                Trailing(body[wordEnd..], contentEnd, lineEnd)));
            return;
        }

        builder.Elements.Add(new GreenToken(firstKind, word, TakePending(),
            [new GreenTrivia(SyntaxKind.WhitespaceTrivia, trimmed[wordEnd..gapEnd])]));
        builder.Elements.Add(new GreenToken(SyntaxKind.ValueToken, trimmed[gapEnd..], [],
            Trailing(body[trimmed.Length..], contentEnd, lineEnd)));
    }

    /// <summary>Raw lines up to the closing fence. The fence's own indentation is trivia on each line.</summary>
    private void ParseCodeLines(LineBuilder builder, int fenceIndent, int fenceStart)
    {
        while (_position < _text.Length)
        {
            var (lineStart, contentEnd, lineEnd) = NextLine();
            var line = _text[lineStart..contentEnd];
            var strip = 0;
            while (strip < fenceIndent && strip < line.Length && line[strip] == ' ') strip++;
            if (strip > 0) _pending.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, line[..strip]));
            var rest = line[strip..];

            if (rest.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                var lead = rest.Length - rest.TrimStart().Length;
                if (lead > 0) _pending.Add(new GreenTrivia(SyntaxKind.WhitespaceTrivia, rest[..lead]));
                AddToken(builder, SyntaxKind.FenceToken, rest[lead..], lineStart + strip + lead, contentEnd, lineEnd);
                return;
            }

            builder.Elements.Add(new GreenToken(SyntaxKind.CodeLineToken, rest, TakePending(),
                Trailing("", contentEnd, lineEnd)));
        }

        _diagnostics.Add(Diagnostic.Error("KW103", "This code block is never closed.",
            new TextSpan(fenceStart, 3), "End it with a line of ``` at the same indentation."));
    }
}
