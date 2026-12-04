using System.Globalization;
using System.Text.Json;

namespace Kakiwari.Lsp;

/// <summary>
/// The words the editor shows people (CodeLens titles, completion notes, the descriptions of the presets and
/// themes), in the editor's display language. The English is written in the code and is the key; each language
/// is a file <c>l10n/&lt;language&gt;.json</c> of English → translation, built into the server. A language is
/// found by the whole tag (<c>zh-cn</c>), then by its language alone (<c>zh</c>); a word with no translation,
/// or a language with no file, is shown in English. Adding a language is adding its file.
/// </summary>
/// <remarks>
/// The findings (KW…) are not here: they stay in English, since an AI reads them as often as a person does,
/// and their hints tell it what to do.
/// </remarks>
public sealed class Words
{
    private readonly IReadOnlyDictionary<string, string> _table;

    private Words(IReadOnlyDictionary<string, string> table) => _table = table;

    public static Words English { get; } = new(new Dictionary<string, string>());

    /// <summary>The words for an LSP <c>locale</c> such as <c>ja</c>, <c>en-US</c> or <c>zh-cn</c>.</summary>
    public static Words For(string? locale)
    {
        if (string.IsNullOrWhiteSpace(locale)) return English;
        var tag = locale.Trim().ToLowerInvariant().Replace('_', '-');
        return Load(tag) ?? (tag.Contains('-') ? Load(tag[..tag.IndexOf('-')]) : null) ?? English;
    }

    /// <summary>The languages there are files for.</summary>
    public static IEnumerable<string> Languages => typeof(Words).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith("l10n/", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
        .Select(n => n["l10n/".Length..^".json".Length]);

    private static Words? Load(string tag)
    {
        using var stream = typeof(Words).Assembly.GetManifestResourceStream($"l10n/{tag}.json");
        return stream is null ? null : new Words(JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? []);
    }

    /// <summary>The English words in this language, or as they are.</summary>
    public string this[string english] => _table.TryGetValue(english, out var said) ? said : english;

    /// <summary>The English words in this language, with <c>{0}</c>, <c>{1}</c> … filled in.</summary>
    public string Format(string english, params object[] args) => string.Format(CultureInfo.InvariantCulture, this[english], args);

    /// <summary>The English keys this language has.</summary>
    public IEnumerable<string> Keys => _table.Keys;
}
