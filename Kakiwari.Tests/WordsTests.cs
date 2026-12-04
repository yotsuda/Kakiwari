using System.Text.RegularExpressions;
using Kakiwari.Language;
using Kakiwari.Lsp;

namespace Kakiwari.Tests;

/// <summary>The editor's words in the display language: found by the whole tag, then the language, else English.</summary>
public class WordsTests
{
    [Fact]
    public void A_language_is_found_by_its_tag_then_by_itself_else_the_words_are_English()
    {
        const string english = "handout only · not presented";
        Assert.Equal("配布資料のみ · 発表しない", Words.For("ja")[english]);
        Assert.Equal("配布資料のみ · 発表しない", Words.For("ja-JP")[english]);
        Assert.Equal(english, Words.For("fr")[english]);
        Assert.Equal(english, Words.For("en-US")[english]);
        Assert.Equal(english, Words.For(null)[english]);
        Assert.Equal("色: ocean · Ctrl+Shift+↑/↓ で切り替え · 一覧から選ぶ…", Words.For("ja").Format("Colors: {0} · Ctrl+Shift+↑/↓ to change · choose…", "ocean"));
        Assert.Contains("ja", Words.Languages);
    }

    [Fact]
    public void Every_language_has_the_words_the_server_says_and_no_others()
    {
        // The English the server says: its _words["…"] and _words.Format("…", …), and the themes' descriptions.
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Kakiwari.Lsp", "Server.cs"));
        var said = Regex.Matches(source, @"_words(?:\[|\.Format\()""((?:[^""\\]|\\.)*)""").Select(m => Regex.Unescape(m.Groups[1].Value))
            .Concat(Looks.Names.Select(n => Looks.Get(n)!.Description))
            .Concat(Hues.Names.Select(Hues.Describe))
            .ToHashSet();
        foreach (var language in Words.Languages)
        {
            var keys = Words.For(language).Keys.ToHashSet();
            Assert.True(said.SetEquals(keys),
                $"{language}.json: missing {string.Join(" | ", said.Except(keys))}; not said {string.Join(" | ", keys.Except(said))}");
        }
    }
}
