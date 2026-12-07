using System.Globalization;
using System.Text.Json;

namespace Kakiwari.Layout;

/// <summary>
/// Where Japanese text divides into phrases (文節), as BudouX's Japanese model reads it: a sum of weights
/// for the characters, pairs and triples around each gap. A C# port of BudouX's parser
/// (https://github.com/google/budoux, Copyright 2021 Google LLC, Apache License 2.0); the model,
/// <c>budoux-ja.json</c>, is its <c>ja</c> model unchanged. TextLayout weighs it against its own rules
/// (DESIGN 4).
/// </summary>
internal static class Phrases
{
    private static readonly Model Ja = new("Kakiwari.Layout.budoux-ja.json");

    /// <summary>
    /// For each UTF-16 index of <paramref name="text"/>, whether a phrase starts there. A gap after the
    /// first character of a Japanese run is never one: the model, with nothing on its left, reads
    /// はみ出し as は|み出し.
    /// </summary>
    public static bool[] Starts(string text)
    {
        var starts = new bool[text.Length + 1];
        var at = new List<int>(text.Length);
        for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1) at.Add(i);
        var n = at.Count;
        ReadOnlySpan<char> S(int from, int to) => text.AsSpan(at[from], (to < n ? at[to] : text.Length) - at[from]);

        var m = Ja;
        for (var i = 1; i < n; i++)
        {
            if (i == 1 || !IsJapanese(text, at[i - 2])) continue;
            if (Continues(text, at[i])) continue;
            var score = -m.Total;
            if (i > 2) score += 2 * (m.Uw1.Get(S(i - 3, i - 2)) + m.Tw1.Get(S(i - 3, i)));
            score += 2 * (m.Uw2.Get(S(i - 2, i - 1)) + m.Bw1.Get(S(i - 2, i)) + m.Tw2.Get(S(i - 2, i + 1)));
            score += 2 * (m.Uw3.Get(S(i - 1, i)) + m.Uw4.Get(S(i, i + 1)) + m.Bw2.Get(S(i - 1, i + 1)));
            if (i + 1 < n) score += 2 * (m.Uw5.Get(S(i + 1, i + 2)) + m.Bw3.Get(S(i, i + 2)) + m.Tw3.Get(S(i - 1, i + 2)));
            if (i + 2 < n) score += 2 * (m.Uw6.Get(S(i + 2, i + 3)) + m.Tw4.Get(S(i, i + 3)));
            starts[at[i]] = score > 0;
        }
        return starts;
    }

    /// <summary>A combining mark, a variation selector or a joiner continues the character before it.</summary>
    private static bool Continues(string text, int i) =>
        text[i] == '‍' || text[i - 1] == '‍'
        || CharUnicodeInfo.GetUnicodeCategory(text, i) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    private static bool IsJapanese(string text, int i) =>
        text[i] is >= '぀' and <= 'ヿ' or >= '㐀' and <= '鿿' or >= '豈' and <= '﫿' || char.IsSurrogate(text[i]);

    private sealed class Table(Dictionary<string, int>? map)
    {
        private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> lookup =
            (map ?? []).GetAlternateLookup<ReadOnlySpan<char>>();
        public int Get(ReadOnlySpan<char> key) => lookup.TryGetValue(key, out var v) ? v : 0;
    }

    private sealed class Model
    {
        public readonly Table Uw1, Uw2, Uw3, Uw4, Uw5, Uw6, Bw1, Bw2, Bw3, Tw1, Tw2, Tw3, Tw4;
        public readonly int Total;

        public Model(string resource)
        {
            using var s = typeof(Phrases).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"{resource} is not built in");
            var d = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, int>>>(s)!;
            Table T(string name) => new(d.GetValueOrDefault(name));
            (Uw1, Uw2, Uw3, Uw4, Uw5, Uw6) = (T("UW1"), T("UW2"), T("UW3"), T("UW4"), T("UW5"), T("UW6"));
            (Bw1, Bw2, Bw3) = (T("BW1"), T("BW2"), T("BW3"));
            (Tw1, Tw2, Tw3, Tw4) = (T("TW1"), T("TW2"), T("TW3"), T("TW4"));
            Total = d.Values.Sum(t => t.Values.Sum());
        }
    }
}
