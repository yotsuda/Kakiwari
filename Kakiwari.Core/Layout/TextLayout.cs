using Kakiwari.Language;

namespace Kakiwari.Layout;

public sealed record TextStyle(float Size, bool Bold = false, float Leading = 1.5f, bool Head = false)
{
    public float LineHeight => Size * Leading;
}

public enum Wrap
{
    /// <summary>Fill each line, then pull words down if the last line would hold only a word or two.</summary>
    Pretty,
    /// <summary>Lines of even length, for headlines: the narrowest width that keeps the line count.</summary>
    Balance,
    /// <summary>Never wrap (code).</summary>
    None,
}

public sealed record Run(string Text, InlineStyle Style, float X, float Width);

public sealed record LaidLine(IReadOnlyList<Run> Runs, float Width);

public sealed class TextBlock
{
    public required IReadOnlyList<LaidLine> Lines { get; init; }
    public required TextStyle Style { get; init; }
    public float Height => Lines.Count * Style.LineHeight;
    public float Width => Lines.Count == 0 ? 0 : Lines.Max(l => l.Width);
    /// <summary>The last line holds only a word or two and no narrower measure would fix it.</summary>
    public bool Orphan { get; init; }
    /// <summary>A word (or a Japanese phrase) was wider than the line and had to be broken inside.</summary>
    public bool Broken { get; init; }
}

/// <summary>
/// Line breaking for Japanese and Latin text together. A Japanese line may break between any two
/// characters except where kinsoku forbids it (no 、。」 at a line start, no 「（ at a line end); a Latin
/// line breaks at spaces; a run of Latin letters is never split unless it alone is wider than the line.
/// </summary>
public static class TextLayout
{
    private const string NoLineStart = "、。，．・：；？！ー）」』】〕〉》｝］〟’”ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶ々〻‐゠–〜…‥ﾞﾟ)]},.:;!?%";
    private const string NoLineEnd = "（「『【〔〈《｛［〝‘“([{";

    private enum AtomKind { Cjk, Latin, Space }

    private sealed record Atom(string Text, InlineStyle Style, AtomKind Kind, float Width);

    /// <summary>Atoms that must stay on one line; <see cref="SpaceBefore"/> is the space that precedes it, if any.</summary>
    private sealed record Group(List<Atom> Atoms, float Width, Atom? SpaceBefore);

    /// <summary>A headline's text is the head face; elsewhere strong text is the body's bold.</summary>
    public static FaceKind FaceOf(InlineStyle style, TextStyle text) =>
        style.HasFlag(InlineStyle.Code) ? FaceKind.Mono
        : text.Head ? FaceKind.Head
        : style.HasFlag(InlineStyle.Strong) || text.Bold ? FaceKind.Bold
        : FaceKind.Regular;

    public static TextBlock Typeset(Para para, TextStyle style, float maxWidth, Wrap wrap, FontSet fonts)
    {
        var groups = Groups(para, style, fonts);
        if (groups.Count == 0) return new TextBlock { Lines = [new LaidLine([], 0)], Style = style };

        if (wrap == Wrap.None) return new TextBlock { Lines = [Line(groups, style, fonts)], Style = style };

        var lines = Greedy(groups, maxWidth, style, fonts, out var broken);
        var orphan = false;

        if (wrap == Wrap.Balance && lines.Count > 1)
        {
            float lo = maxWidth * 0.4f, hi = maxWidth;
            for (var i = 0; i < 14; i++)
            {
                var mid = (lo + hi) / 2;
                // A narrower measure counts only if it breaks no word that the full measure kept whole.
                var attempt = Greedy(groups, mid, style, fonts, out var b);
                if (attempt.Count == lines.Count && (broken || !b)) hi = mid; else lo = mid;
            }
            lines = Greedy(groups, hi, style, fonts, out broken);
        }

        if (lines.Count > 1 && IsShort(lines[^1], style))
        {
            var fixedLines = lines;
            for (var k = 1; k <= 12; k++)
            {
                var attempt = Greedy(groups, maxWidth * (1 - k * 0.025f), style, fonts, out var b);
                if (attempt.Count != lines.Count || (b && !broken)) break;
                if (!IsShort(attempt[^1], style)) { fixedLines = attempt; break; }
            }
            lines = fixedLines;
            orphan = IsShort(lines[^1], style);
        }

        return new TextBlock { Lines = lines, Style = style, Orphan = orphan, Broken = broken };
    }

    /// <summary>The natural width of a line of text, unwrapped.</summary>
    public static float NaturalWidth(Para para, TextStyle style, FontSet fonts) =>
        Typeset(para, style, float.MaxValue, Wrap.None, fonts).Width;

    /// <summary>The widest piece the text is never broken inside (a word, a phrase): the least width it can be set in without KW315.</summary>
    public static float WidestPiece(Para para, TextStyle style, FontSet fonts) =>
        Groups(para, style, fonts).Select(g => g.Width).DefaultIfEmpty(0).Max();

    private static bool IsShort(LaidLine line, TextStyle style) => line.Width < style.Size * 2.6f;

    private static List<LaidLine> Greedy(List<Group> groups, float maxWidth, TextStyle style, FontSet fonts, out bool broken)
    {
        broken = false;
        var lines = new List<LaidLine>();
        var current = new List<Group>();
        float x = 0;
        var queue = new Queue<Group>(groups);

        while (queue.Count > 0)
        {
            var g = queue.Dequeue();
            var space = current.Count == 0 || g.SpaceBefore is null ? 0 : g.SpaceBefore.Width;

            if (current.Count > 0 && x + space + g.Width > maxWidth)
            {
                lines.Add(Line(current, style, fonts));
                current = [];
                x = 0;
                space = 0;
            }

            if (current.Count == 0 && g.Width > maxWidth && Pieces(g, style, fonts) is { Count: > 1 } pieces)
            {
                // Wider than a whole line: break it up. Every split makes smaller pieces, so this ends;
                // a piece that cannot be split any further takes a line of its own even if it is too wide.
                broken = true;
                var rest = queue.ToList();
                queue = new Queue<Group>(pieces.Concat(rest));
                continue;
            }

            current.Add(current.Count == 0 ? g with { SpaceBefore = null } : g);
            x += space + g.Width;
        }

        if (current.Count > 0) lines.Add(Line(current, style, fonts));
        return lines;
    }

    /// <summary>
    /// A group too wide for its line, broken into smaller groups: by characters keeping kinsoku, then by
    /// characters ignoring it, then a single word by its letters. One piece back means it cannot be split.
    /// </summary>
    private static List<Group> Pieces(Group g, TextStyle style, FontSet fonts)
    {
        if (g.Atoms.Count > 1)
        {
            var kept = SplitKeepingKinsoku(g);
            return kept.Count > 1 ? kept : g.Atoms.Select(a => new Group([a], a.Width, null)).ToList();
        }
        return SplitChars(g.Atoms[0], style, fonts);
    }

    /// <summary>A phrase broken into characters, still never putting 、。」 at a line start or 「（ at a line end.</summary>
    private static List<Group> SplitKeepingKinsoku(Group g)
    {
        var pieces = new List<List<Atom>>();
        foreach (var a in g.Atoms)
        {
            var glue = pieces.Count > 0 && (NoLineStart.Contains(a.Text[0]) || NoLineEnd.Contains(pieces[^1][^1].Text[^1]));
            if (glue) pieces[^1].Add(a); else pieces.Add([a]);
        }
        return pieces.Select(p => new Group(p, p.Sum(a => a.Width), null)).ToList();
    }

    private static List<Group> SplitChars(Atom atom, TextStyle style, FontSet fonts)
    {
        var face = FaceOf(atom.Style, style);
        var list = new List<Group>();
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(atom.Text);
        while (e.MoveNext())
        {
            var t = e.GetTextElement();
            list.Add(new Group([new Atom(t, atom.Style, atom.Kind, fonts.Measure(face, style.Size, t))], fonts.Measure(face, style.Size, t), null));
        }
        return list;
    }

    private static LaidLine Line(List<Group> groups, TextStyle style, FontSet fonts)
    {
        var runs = new List<Run>();
        var sb = new System.Text.StringBuilder();
        InlineStyle? runStyle = null;
        float runX = 0, x = 0;

        void Add(Atom a)
        {
            if (runStyle != a.Style)
            {
                if (sb.Length > 0) runs.Add(new Run(sb.ToString(), runStyle!.Value, runX, x - runX));
                sb.Clear();
                runStyle = a.Style;
                runX = x;
            }
            sb.Append(a.Text);
            x += a.Width;
        }

        foreach (var g in groups)
        {
            if (g.SpaceBefore is { } s) Add(s);
            foreach (var a in g.Atoms) Add(a);
        }
        if (sb.Length > 0) runs.Add(new Run(sb.ToString(), runStyle!.Value, runX, x - runX));
        return new LaidLine(runs, x);
    }

    private static List<Group> Groups(Para para, TextStyle style, FontSet fonts)
    {
        var atoms = new List<Atom>();
        foreach (var inline in para.Inlines)
        {
            var face = FaceOf(inline.Style, style);
            var text = inline.Text;
            var i = 0;
            while (i < text.Length)
            {
                var start = i;
                AtomKind kind;
                if (text[i] == ' ')
                {
                    while (i < text.Length && text[i] == ' ') i++;
                    kind = AtomKind.Space;
                }
                else if (IsCjk(text, i))
                {
                    i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? 2 : 1;
                    kind = AtomKind.Cjk;
                }
                else
                {
                    while (i < text.Length && text[i] != ' ' && !IsCjk(text, i)) i++;
                    kind = AtomKind.Latin;
                }
                var t = text[start..i];
                atoms.Add(new Atom(t, inline.Style, kind, fonts.Measure(face, style.Size, t)));
            }
        }

        var groups = new List<Group>();
        var current = new List<Atom>();
        Atom? pendingSpace = null;
        Atom? spaceForCurrent = null;

        void Close()
        {
            if (current.Count > 0) groups.Add(new Group(current, current.Sum(a => a.Width), spaceForCurrent));
            current = [];
            spaceForCurrent = null;
        }

        for (var k = 0; k < atoms.Count; k++)
        {
            var a = atoms[k];
            if (a.Kind == AtomKind.Space)
            {
                Close();
                pendingSpace = a;
                continue;
            }
            if (current.Count > 0 && CanBreak(current[^1], a)) Close();
            if (current.Count == 0)
            {
                spaceForCurrent = pendingSpace;
                pendingSpace = null;
            }
            current.Add(a);
        }
        Close();
        return groups;
    }

    /// <summary>
    /// Between two Japanese characters a line breaks only between phrases (文節), the way a reader
    /// parses it: after punctuation, before an opening bracket, and where a particle meets kanji or
    /// katakana (崩れの|原因は、|測らずに|見積もる). A phrase too long for the line is still broken
    /// between characters by <see cref="Greedy"/>, so this never makes text overflow.
    /// </summary>
    private static bool CanBreak(Atom before, Atom after)
    {
        if (NoLineStart.Contains(after.Text[0])) return false;
        if (NoLineEnd.Contains(before.Text[^1])) return false;
        if (before.Kind != AtomKind.Cjk && after.Kind != AtomKind.Cjk) return false;
        if (before.Kind != AtomKind.Cjk || after.Kind != AtomKind.Cjk) return true;

        var b = before.Text[^1];
        var a = after.Text[0];
        if ("、。，．！？：；」』）】〕〉》".Contains(b)) return true;
        if (NoLineEnd.Contains(a)) return true;
        return IsHiragana(b) && !IsHiragana(a) && Particles.Contains(b);
    }

    /// <summary>
    /// Kana that end a phrase: particles and the endings of a verb's connective forms. A phrase ends
    /// where one of them meets a kanji or katakana (原因は|式で|測らずに|見積もり), and not in the middle
    /// of a word written in kana and kanji (はみ出し, 組み直す).
    /// </summary>
    private const string Particles = "はがをにでとのもへやかねよなてば";

    private static bool IsHiragana(char c) => c is >= 'ぁ' and <= 'ゟ';

    private static bool IsCjk(string text, int i)
    {
        var c = text[i];
        if (char.IsHighSurrogate(c)) return true;
        return c is >= '⺀' and <= '⿟'
            or >= '　' and <= 'ヿ'
            or >= 'ㇰ' and <= 'ㇿ'
            or >= '㐀' and <= '䶿'
            or >= '一' and <= '鿿'
            or >= '豈' and <= '﫿'
            or >= '＀' and <= '￯';
    }
}
