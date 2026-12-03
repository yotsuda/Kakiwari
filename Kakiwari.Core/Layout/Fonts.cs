using System.Collections.Concurrent;
using Kakiwari.Language;
using SkiaSharp;

namespace Kakiwari.Layout;

/// <summary>
/// The typefaces text is measured and drawn with. The preview names the same families, so a width the
/// layout computed is the width the preview shows. A family that is not installed falls back to the
/// first installed default and is listed in <see cref="Missing"/>: measurements then hold for this
/// machine only.
/// </summary>
public sealed class FontSet
{
    public static readonly string[] SansCandidates = [Theme.DefaultSans, "BIZ UDPGothic", "Yu Gothic UI", "Meiryo", "Hiragino Sans"];
    public static readonly string[] MonoCandidates = [Theme.DefaultMono, "Consolas", "Menlo", "DejaVu Sans Mono"];

    private static readonly ConcurrentDictionary<(string Head, string Body, string Mono), FontSet> s_sets = new();

    private readonly ConcurrentDictionary<(int Face, float Size, string Text), float> _widths = new();
    private readonly SKTypeface[] _faces;
    private readonly string[] _families;

    private FontSet(string head, string body, string mono)
    {
        var missing = new List<string>();
        var (regular, bodyFamily) = Match(body, SansCandidates, SKFontStyle.Normal, missing);
        var (bold, _) = Match(bodyFamily, SansCandidates, SKFontStyle.Bold, missing);
        var (headFace, headFamily) = Match(head, SansCandidates, SKFontStyle.Bold, missing);
        var (monoFace, monoFamily) = Match(mono, MonoCandidates, SKFontStyle.Normal, missing);
        _faces = [regular, bold, monoFace, headFace];
        _families = [bodyFamily, bodyFamily, monoFamily, headFamily];
        Missing = missing.Distinct().ToList();
    }

    public static FontSet Default => For(Theme.DefaultSans, Theme.DefaultSans, Theme.DefaultMono);

    public static FontSet For(string head, string body, string mono) =>
        s_sets.GetOrAdd((head, body, mono), key => new FontSet(key.Head, key.Body, key.Mono));

    public static FontSet For(Theme theme) => For(theme.HeadFamily, theme.BodyFamily, theme.MonoFamily);

    /// <summary>Families asked for that are not installed.</summary>
    public IReadOnlyList<string> Missing { get; }

    public SKTypeface Regular => _faces[0];
    public string SansFamily => _families[0];
    public string MonoFamily => _families[2];

    public SKTypeface Face(FaceKind face) => _faces[(int)face];

    public string Family(FaceKind face) => _families[(int)face];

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
    /// The characters of <paramref name="text"/> that neither the face nor the body face can draw (an
    /// emoji, a rare symbol): they would come out as empty boxes, and be measured as such.
    /// </summary>
    public IEnumerable<string> MissingGlyphs(FaceKind face, string text)
    {
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var element = e.GetTextElement();
            var cp = char.ConvertToUtf32(element, 0);
            if (char.IsWhiteSpace(element[0]) || char.IsControl(element[0]) || cp is 0xFE0F or 0x200D) continue;
            if (!_faces[(int)face].ContainsGlyph(cp) && !_faces[(int)FaceKind.Regular].ContainsGlyph(cp)) yield return element;
        }
    }

    /// <summary>
    /// The text cut where the face lacks a glyph: those characters go to the body face (a monospaced or
    /// a Latin display face has no kana). The preview's font-family list falls back the same way.
    /// </summary>
    public IEnumerable<(FaceKind Face, string Text)> Segments(FaceKind face, string text)
    {
        var fallback = face == FaceKind.Head ? FaceKind.Bold : FaceKind.Regular;
        if (face is FaceKind.Regular or FaceKind.Bold || _faces[(int)face] == _faces[(int)fallback])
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
            var has = _faces[(int)face].ContainsGlyph(char.ConvertToUtf32(element, 0));
            var f = has ? face : fallback;
            if (current is { } c && c != f)
            {
                yield return (c, text[start..e.ElementIndex]);
                start = e.ElementIndex;
            }
            current = f;
        }
        if (current is { } last) yield return (last, text[start..]);
    }

    private static (SKTypeface Face, string Family) Match(string wanted, string[] fallbacks, SKFontStyle style, List<string> missing)
    {
        if (Find(wanted, style) is { } exact) return (exact, exact.FamilyName);
        missing.Add(wanted);
        foreach (var f in fallbacks)
            if (Find(f, style) is { } face) return (face, face.FamilyName);
        var any = SKTypeface.FromFamilyName(null, style);
        return (any, any.FamilyName);
    }

    /// <summary>A bundled face first (the same on every machine), then an installed one.</summary>
    private static SKTypeface? Find(string family, SKFontStyle style)
    {
        var bold = style.Weight >= (int)SKFontStyleWeight.SemiBold;
        var bundled = Bundled.Where(f => string.Equals(f.FamilyName, family, StringComparison.OrdinalIgnoreCase)).ToList();
        if (bundled.Count > 0)
            return bundled.OrderBy(f => Math.Abs(f.FontStyle.Weight - (bold ? 700 : 400))).First();
        var face = SKFontManager.Default.MatchFamily(family, style);
        return face is not null && string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase) ? face : null;
    }

    /// <summary>
    /// The folder of the faces shipped with Kakiwari: <c>KAKIWARI_FONTS</c> if set, else <c>fonts</c> beside
    /// the program. The VS Code preview loads the same files.
    /// </summary>
    public static string BundledDirectory =>
        Environment.GetEnvironmentVariable("KAKIWARI_FONTS") is { Length: > 0 } dir ? dir : Path.Combine(AppContext.BaseDirectory, "fonts");

    private static readonly Lazy<IReadOnlyList<SKTypeface>> s_bundled = new(() =>
        Directory.Exists(BundledDirectory)
            ? Directory.EnumerateFiles(BundledDirectory)
                .Where(f => f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase))
                .Select(f => SKTypeface.FromFile(f)) // not the method group: Select would pass the item's index as the face index
                .Where(f => f is not null)
                .ToList()
            : []);

    public static IReadOnlyList<SKTypeface> Bundled => s_bundled.Value;
}

/// <summary><see cref="Head"/> is the headline face, always bold.</summary>
public enum FaceKind { Regular = 0, Bold = 1, Mono = 2, Head = 3 }
