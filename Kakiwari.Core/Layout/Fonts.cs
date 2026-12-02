using System.Collections.Concurrent;
using SkiaSharp;

namespace Kakiwari.Layout;

/// <summary>
/// The typefaces text is measured and drawn with. The preview names the same families, so a width the
/// layout computed is the width the preview shows. If the preferred family is missing a fallback is
/// used and <see cref="Fallback"/> says so: measurements then hold for this machine only.
/// </summary>
public sealed class FontSet
{
    public static readonly string[] SansCandidates = ["Noto Sans JP", "BIZ UDPGothic", "Yu Gothic UI", "Meiryo", "Hiragino Sans"];
    public static readonly string[] MonoCandidates = ["Cascadia Mono", "Consolas", "Menlo", "DejaVu Sans Mono"];

    private static readonly Lazy<FontSet> s_default = new(() => new FontSet());

    private readonly ConcurrentDictionary<(int Face, float Size, string Text), float> _widths = new();
    private readonly SKTypeface[] _faces;

    private FontSet()
    {
        (Regular, SansFamily, var exact) = Match(SansCandidates, SKFontStyle.Normal);
        (Bold, _, _) = Match([SansFamily], SKFontStyle.Bold);
        (Mono, MonoFamily, _) = Match(MonoCandidates, SKFontStyle.Normal);
        Fallback = !exact;
        _faces = [Regular, Bold, Mono];
    }

    public static FontSet Default => s_default.Value;

    public SKTypeface Regular { get; }
    public SKTypeface Bold { get; }
    public SKTypeface Mono { get; }
    public string SansFamily { get; }
    public string MonoFamily { get; }

    /// <summary>True when the first choice of sans was not installed.</summary>
    public bool Fallback { get; }

    public SKTypeface Face(FaceKind face) => _faces[(int)face];

    public string Family(FaceKind face) => face == FaceKind.Mono ? MonoFamily : SansFamily;

    public float Measure(FaceKind face, float size, string text)
    {
        if (text.Length == 0) return 0;
        return _widths.GetOrAdd(((int)face, size, text), key =>
        {
            float width = 0;
            foreach (var (f, part) in Segments((FaceKind)key.Face, key.Text))
            {
                using var paint = new SKPaint { Typeface = _faces[(int)f], TextSize = key.Size };
                width += paint.MeasureText(part);
            }
            return width;
        });
    }

    /// <summary>
    /// The text cut where the face lacks a glyph: those characters go to the sans face (a monospaced
    /// face has no kana). The preview's font-family list falls back the same way, to the same face.
    /// </summary>
    public IEnumerable<(FaceKind Face, string Text)> Segments(FaceKind face, string text)
    {
        if (face != FaceKind.Mono)
        {
            yield return (face, text);
            yield break;
        }
        var start = 0;
        FaceKind? current = null;
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var element = e.GetTextElement();
            var has = Mono.ContainsGlyph(char.ConvertToUtf32(element, 0));
            var f = has ? FaceKind.Mono : FaceKind.Regular;
            if (current is { } c && c != f)
            {
                yield return (c, text[start..e.ElementIndex]);
                start = e.ElementIndex;
            }
            current = f;
        }
        if (current is { } last) yield return (last, text[start..]);
    }

    private static (SKTypeface Face, string Family, bool Exact) Match(string[] families, SKFontStyle style)
    {
        for (var i = 0; i < families.Length; i++)
        {
            var face = SKFontManager.Default.MatchFamily(families[i], style);
            if (face is not null && string.Equals(face.FamilyName, families[i], StringComparison.OrdinalIgnoreCase))
                return (face, face.FamilyName, i == 0);
        }
        var fallback = SKTypeface.FromFamilyName(null, style);
        return (fallback, fallback.FamilyName, false);
    }
}

public enum FaceKind { Regular = 0, Bold = 1, Mono = 2 }
