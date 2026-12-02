namespace Kakiwari.Syntax;

/// <summary>A range of characters in a source text: <see cref="Start"/> and <see cref="Length"/>.</summary>
public readonly record struct TextSpan(int Start, int Length)
{
    public int End => Start + Length;

    public static TextSpan FromBounds(int start, int end) => new(start, end - start);

    public bool Contains(int position) => position >= Start && position < End;

    public bool IntersectsOrTouches(TextSpan other) => other.Start <= End && Start <= other.End;

    public override string ToString() => $"[{Start}..{End})";
}

/// <summary>Zero-based line and column.</summary>
public readonly record struct LinePosition(int Line, int Character);

/// <summary>The text of a document with its line starts, for turning offsets into lines and back.</summary>
public sealed class SourceText
{
    private readonly int[] _lineStarts;

    public SourceText(string text)
    {
        Text = text;
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                starts.Add(i + 1);
            }
            else if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }
        _lineStarts = [.. starts];
    }

    public string Text { get; }

    public int Length => Text.Length;

    public int LineCount => _lineStarts.Length;

    public int LineStart(int line) => _lineStarts[Math.Clamp(line, 0, _lineStarts.Length - 1)];

    public LinePosition GetLinePosition(int position)
    {
        position = Math.Clamp(position, 0, Text.Length);
        var index = Array.BinarySearch(_lineStarts, position);
        var line = index >= 0 ? index : ~index - 1;
        return new LinePosition(line, position - _lineStarts[line]);
    }

    public int GetPosition(LinePosition position)
    {
        if (position.Line >= _lineStarts.Length) return Text.Length;
        return Math.Min(_lineStarts[position.Line] + position.Character, Text.Length);
    }

    public string ToString(TextSpan span) => Text.Substring(span.Start, span.Length);
}
