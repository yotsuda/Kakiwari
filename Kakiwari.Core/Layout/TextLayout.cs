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

public sealed record Run(string Text, InlineStyle Style, float X, float Width)
{
    /// <summary>The color <c>**text**{blue}</c> names, as written.</summary>
    public string? Color { get; init; }
}

public sealed record LaidLine(IReadOnlyList<Run> Runs, float Width);

public sealed class TextBlock
{
    public required IReadOnlyList<LaidLine> Lines { get; init; }
    public required TextStyle Style { get; init; }
    /// <summary>The measure the block was set to: the room a code listing among the lines has to fit.</summary>
    public float Room { get; init; }
    public float Height => Lines.Count * Style.LineHeight;
    public float Width => Lines.Count == 0 ? 0 : Lines.Max(l => l.Width);
    /// <summary>The last line holds only a word or two and no narrower measure would fix it.</summary>
    public bool Orphan { get; init; }
    /// <summary>A word (or a Japanese phrase) was wider than the line and had to be broken inside.</summary>
    public bool Broken => Torn is not null;
    /// <summary>The word or phrase that was broken inside, as written; null if none was.</summary>
    public string? Torn { get; init; }
    /// <summary>The lines as set, joined by " / ": how the text broke.</summary>
    public string Set => string.Join(" / ", Lines.Select(l => string.Concat(l.Runs.Select(r => r.Text)).Trim()));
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

    /// <summary>
    /// How freely a line may break before an atom. <see cref="Free"/>: between phrases (文節) or Latin
    /// words, where a reader expects it. <see cref="Phrase"/>: inside a phrase too long for its line, at a
    /// seam a reader still accepts (誰が|どう|気づくか, 公開|API). <see cref="Char"/>: anywhere kinsoku
    /// allows, splitting a word (気|づく, 10|社): the last resort, reported as KW315. <see cref="Never"/>: kinsoku.
    /// </summary>
    private const int Never = 0, Char = 1, Phrase = 2, Free = 3;

    /// <param name="Level">How freely a line may break before this atom.</param>
    /// <param name="Space">The space before it, if any.</param>
    /// <param name="Keep">The strong run it belongs to, if that run is short enough to keep on one line (-1: none).</param>
    private sealed record Atom(string Text, InlineStyle Style, AtomKind Kind, float Width)
    {
        public int Level { get; init; } = Free;
        public Atom? Space { get; init; }
        public int Keep { get; init; } = -1;
        public string? Color { get; init; }
        /// <summary>Where it starts in the paragraph's text.</summary>
        public int Offset { get; init; }
    }

    /// <summary>Atoms that must stay on one line; <see cref="SpaceBefore"/> is the space that precedes it, if any.</summary>
    private sealed record Group(List<Atom> Atoms, float Width, Atom? SpaceBefore);

    /// <summary>A strong run this long or shorter (in characters) is kept on one line when it can be: the accent is not torn.</summary>
    private const int KeepStrong = 12;

    /// <summary>A headline's text is the head face; elsewhere strong text is the body's bold.</summary>
    /// <summary>How much smaller a raised or lowered run (`^4^`, `~2~`) is set than its line.</summary>
    public const float ScriptScale = 0.62f;

    private static float SizeOf(InlineStyle inline, TextStyle style) =>
        (inline & (InlineStyle.Super | InlineStyle.Sub)) != 0 ? style.Size * ScriptScale : style.Size;

    public static FaceKind FaceOf(InlineStyle style, TextStyle text) =>
        style.HasFlag(InlineStyle.Code) ? FaceKind.Mono
        : text.Head ? FaceKind.Head
        : style.HasFlag(InlineStyle.Strong) || text.Bold ? FaceKind.Bold
        : FaceKind.Regular;

    public static TextBlock Typeset(Para para, TextStyle style, float maxWidth, Wrap wrap, FontSet fonts)
    {
        var groups = Groups(para, style, fonts);
        if (groups.Count == 0) return new TextBlock { Lines = [new LaidLine([], 0)], Style = style, Room = maxWidth };

        if (wrap == Wrap.None) return new TextBlock { Lines = [Line(groups, style, fonts)], Style = style, Room = maxWidth };

        var lines = Greedy(groups, maxWidth, style, fonts, out var torn);
        var orphan = false;

        if (wrap == Wrap.Balance && lines.Count > 1)
        {
            float lo = maxWidth * 0.4f, hi = maxWidth;
            for (var i = 0; i < 14; i++)
            {
                var mid = (lo + hi) / 2;
                // A narrower measure counts only if it breaks no word that the full measure kept whole.
                var attempt = Greedy(groups, mid, style, fonts, out var b);
                if (attempt.Count == lines.Count && (torn is not null || b is null)) hi = mid; else lo = mid;
            }
            lines = Greedy(groups, hi, style, fonts, out torn);
        }

        if (lines.Count > 1 && IsShort(lines[^1], style))
        {
            var fixedLines = lines;
            for (var k = 1; k <= 12; k++)
            {
                var attempt = Greedy(groups, maxWidth * (1 - k * 0.025f), style, fonts, out var b);
                if (attempt.Count != lines.Count || (b is not null && torn is null)) break;
                if (!IsShort(attempt[^1], style)) { fixedLines = attempt; break; }
            }
            lines = fixedLines;
            orphan = IsShort(lines[^1], style);
        }

        return new TextBlock { Lines = lines, Style = style, Orphan = orphan, Torn = torn, Room = maxWidth };
    }

    /// <summary>The natural width of a line of text, unwrapped.</summary>
    public static float NaturalWidth(Para para, TextStyle style, FontSet fonts) =>
        Typeset(para, style, float.MaxValue, Wrap.None, fonts).Width;

    /// <summary>The widest piece the text is never broken inside (a word, a phrase): the least width it can be set in without KW315.</summary>
    public static float WidestPiece(Para para, TextStyle style, FontSet fonts) =>
        Groups(para, style, fonts).SelectMany(g => Split(g, Phrase)).Select(g => g.Width).DefaultIfEmpty(0).Max();

    private static bool IsShort(LaidLine line, TextStyle style) => line.Width < style.Size * 2.6f;

    /// <summary>
    /// How much wider than its measure a line may come out and still count as fitting: a hair, below anything seen.
    /// A width worked out to exactly a run of words (five characters' room for a five-character word) comes out a
    /// fraction above or below it as one machine or another does the arithmetic; without it, Linux broke words
    /// that Windows kept whole.
    /// </summary>
    private const float FitSlack = 0.5f;

    private static List<LaidLine> Greedy(List<Group> groups, float maxWidth, TextStyle style, FontSet fonts, out string? torn)
    {
        maxWidth += FitSlack;
        torn = null;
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

            if (current.Count == 0 && g.Width > maxWidth && Pieces(g, style, fonts, out var inside) is { Count: > 1 } pieces)
            {
                // Wider than a whole line: break it up, at the seams of a phrase if it has any, else inside
                // a word. Every split makes smaller pieces, so this ends; a piece that cannot be split any
                // further takes a line of its own even if it is too wide.
                if (inside) torn ??= TextOf(g);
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
    /// A group too wide for its line, broken into smaller groups: at the seams of a phrase (not torn), else
    /// by characters keeping kinsoku, else every letter on its own (torn). One piece back means it cannot be split.
    /// </summary>
    private static List<Group> Pieces(Group g, TextStyle style, FontSet fonts, out bool torn)
    {
        var phrases = Split(g, Phrase);
        torn = phrases.Count <= 1;
        if (!torn) return phrases;
        var chars = Split(g, Char);
        if (chars.Count > 1) return chars;
        var letters = new List<Group>();
        foreach (var a in g.Atoms)
        {
            var face = FaceOf(a.Style, style);
            var e = System.Globalization.StringInfo.GetTextElementEnumerator(a.Text);
            var first = true;
            while (e.MoveNext())
            {
                var t = e.GetTextElement();
                var w = fonts.Measure(face, SizeOf(a.Style, style), t);
                var space = !first ? null : letters.Count == 0 ? g.SpaceBefore : a.Space;
                letters.Add(new Group([new Atom(t, a.Style, a.Kind, w) { Color = a.Color }], w, space));
                first = false;
            }
        }
        return letters;
    }

    /// <summary>A group cut before every atom a line may break before at <paramref name="level"/> or more freely.</summary>
    private static List<Group> Split(Group g, int level)
    {
        var pieces = new List<List<Atom>>();
        foreach (var a in g.Atoms)
            if (pieces.Count > 0 && a.Level < level) pieces[^1].Add(a); else pieces.Add([a]);
        return pieces.Select((p, i) => Make(p, i == 0 ? g.SpaceBefore : p[0].Space)).ToList();
    }

    private static string TextOf(Group g) =>
        string.Concat(g.Atoms.Select((a, i) => (i > 0 && a.Space is not null ? " " : "") + a.Text));

    private static Group Make(List<Atom> atoms, Atom? spaceBefore)
    {
        float w = 0;
        for (var i = 0; i < atoms.Count; i++) w += atoms[i].Width + (i > 0 ? atoms[i].Space?.Width ?? 0 : 0);
        return new Group(atoms, w, spaceBefore);
    }

    private static LaidLine Line(List<Group> groups, TextStyle style, FontSet fonts)
    {
        var runs = new List<Run>();
        var sb = new System.Text.StringBuilder();
        InlineStyle? runStyle = null;
        string? runColor = null;
        float runX = 0, x = 0;

        void Add(Atom a)
        {
            if (runStyle != a.Style || runColor != a.Color)
            {
                if (sb.Length > 0) runs.Add(new Run(sb.ToString(), runStyle!.Value, runX, x - runX) { Color = runColor });
                sb.Clear();
                runStyle = a.Style;
                runColor = a.Color;
                runX = x;
            }
            sb.Append(a.Text);
            x += a.Width;
        }

        foreach (var g in groups)
        {
            if (g.SpaceBefore is { } s) Add(s);
            for (var i = 0; i < g.Atoms.Count; i++)
            {
                if (i > 0 && g.Atoms[i].Space is { } inner) Add(inner);
                Add(g.Atoms[i]);
            }
        }
        if (sb.Length > 0) runs.Add(new Run(sb.ToString(), runStyle!.Value, runX, x - runX) { Color = runColor });
        return new LaidLine(runs, x);
    }

    private static List<Group> Groups(Para para, TextStyle style, FontSet fonts)
    {
        var atoms = new List<Atom>();
        var offset = 0;
        for (var n = 0; n < para.Inlines.Count; n++)
        {
            var inline = para.Inlines[n];
            var face = FaceOf(inline.Style, style);
            var keep = inline.Style.HasFlag(InlineStyle.Strong) && inline.Text.Trim().Length <= KeepStrong ? n : -1;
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
                atoms.Add(new Atom(t, inline.Style, kind, fonts.Measure(face, SizeOf(inline.Style, style), t)) { Keep = kind == AtomKind.Space ? -1 : keep, Color = inline.Color, Offset = offset + start });
            }
            offset += text.Length;
        }
        var phrases = atoms.Count(a => a.Kind == AtomKind.Cjk) > 1 ? Phrases.Starts(string.Concat(para.Inlines.Select(i => i.Text))) : null;

        // Each word or character learns how freely a line may break before it; groups end where it is free.
        var groups = new List<Group>();
        var current = new List<Atom>();
        Atom? space = null;
        foreach (var a in atoms)
        {
            if (a.Kind == AtomKind.Space) { space ??= a; continue; }
            var level = current.Count == 0 && groups.Count == 0 ? Free : Level(current.Count > 0 ? current[^1] : groups[^1].Atoms[^1], a, space is not null, phrases);
            if (level == Free && current.Count > 0) { groups.Add(Make(current, current[0].Space)); current = []; }
            current.Add(a with { Level = level, Space = space });
            space = null;
        }
        if (current.Count > 0) groups.Add(Make(current, current[0].Space));
        return groups;
    }

    private const string Closing = "、。，．！？：；」』）】〕〉》";

    /// <summary>
    /// How freely a line may break between two words or characters, the way a reader parses the text.
    /// Between Japanese characters: freely between phrases (文節), after punctuation, before an opening
    /// bracket, and where a particle meets kanji or katakana (崩れの|原因は、|測らずに|見積もる); inside a
    /// phrase only at its seams, where kana meets kanji or a particle meets kana (誰が|どう|気づくか); never
    /// between a kanji and its kana ending (気|づく). A Latin word or a number in Japanese text is a word of
    /// its phrase, space or no space: it keeps its particle and its counter (CSS から, 10 社, 4つ), and a line
    /// breaks before it after a particle (受注が|10 社). A short strong run stays on one line if it can.
    /// Between kana and kanji the rules are weighed against BudouX's model (<see cref="Phrases"/>).
    /// </summary>
    private static int Level(Atom before, Atom after, bool spaced, bool[]? phrases)
    {
        var b = before.Text[^1];
        var a = after.Text[0];
        if (NoLineStart.Contains(a) || NoLineEnd.Contains(b)) return Never;
        // A power or an index stays with what it is on (λ⁴, H₂O).
        if ((after.Style & (InlineStyle.Super | InlineStyle.Sub)) != 0) return Never;
        // An arrow joins two thoughts (散らす→昼の空は青い): a line breaks before it, and it leads the next line.
        // `2⁴ = 16`, `x ∝ 1/λ⁴`: a relation keeps its sides with it; the line breaks there only if it must.
        if (Relations.Contains(a) || Relations.Contains(b)) return Phrase;
        if (Arrows.Contains(b)) return Never;
        if (Arrows.Contains(a)) return before.Keep >= 0 && before.Keep == after.Keep ? Phrase : Free;
        int level;
        if (before.Kind == AtomKind.Latin && after.Kind == AtomKind.Latin)
            level = spaced ? Free : Never;
        else if (before.Kind == AtomKind.Latin)   // a Latin word, then Japanese
            level = NoLineEnd.Contains(a) ? Free : IsHiragana(a) || char.IsDigit(b) ? Char : Phrase;
        else if (after.Kind == AtomKind.Latin)    // Japanese, then a Latin word
            level = Closing.Contains(b) || IsHiragana(b) && Particles.Contains(b) ? Free : Phrase;
        else if (Closing.Contains(b) || NoLineEnd.Contains(a))
            level = Free;
        // `の` between two nouns ties them into one noun phrase (空気の粒, 光の色): a line breaks there only
        // when the phrase is too long for its line, after another particle (光と|空気の粒が) if it can.
        else if (b == 'の' && !IsHiragana(a) && !char.IsDigit(a))
            level = Phrase;
        else
        {
            level = IsHiragana(b) && !IsHiragana(a) ? (Particles.Contains(b) ? Free : Phrase)
                : IsHiragana(b) && Particles.Contains(b) ? Phrase
                : !IsHiragana(a) && IsKatakana(b) != IsKatakana(a) ? Phrase
                : Char;
            // The model reads phrases the kana rules cannot see, such as one that starts with kana (誰が|どう|気づくか).
            // Where it finds a phrase the line breaks freely; where the rules alone would, and it finds none, only at need.
            if (phrases is not null)
                level = phrases[after.Offset] ? Free : level == Free ? Phrase : level;
        }
        return level == Free && before.Keep >= 0 && before.Keep == after.Keep ? Phrase : level;
    }

    private static bool IsKatakana(char c) => c is >= 'ァ' and <= 'ヿ';

    private const string Arrows = "→←⇒⇐↔⟶⟵";
    private const string Relations = "=≠≈≒∝<>≤≥＝";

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
