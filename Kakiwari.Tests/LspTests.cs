using System.Collections.Concurrent;
using System.Text.Json;
using Kakiwari.Lsp;
using Nerdbank.Streams;
using StreamJsonRpc;

namespace Kakiwari.Tests;

/// <summary>The server driven over a pipe exactly as VS Code drives it over stdio.</summary>
public class LspTests
{
    private sealed class Client
    {
        public BlockingCollection<JsonElement> Previews { get; } = [];
        public BlockingCollection<JsonElement> Diagnostics { get; } = [];

        [JsonRpcMethod("kakiwari/preview")]
        public void Preview(JsonElement p) => Previews.Add(p.Clone());

        [JsonRpcMethod("textDocument/publishDiagnostics")]
        public void Publish(JsonElement p) => Diagnostics.Add(p.Clone());
    }

    private static (JsonRpc Rpc, Client Client) Start()
    {
        var (a, b) = FullDuplexStream.CreatePair();
        Server.Listen(a, a);
        var client = new Client();
        var rpc = new JsonRpc(new HeaderDelimitedMessageHandler(b, b, Server.Formatter()));
        rpc.AddLocalRpcTarget(client, new JsonRpcTargetOptions { UseSingleObjectParameterDeserialization = true });
        rpc.StartListening();
        return (rpc, client);
    }

    private static JsonElement Take(BlockingCollection<JsonElement> queue) =>
        queue.TryTake(out var item, TimeSpan.FromSeconds(20)) ? item : throw new TimeoutException();

    private const string Uri = "file:///c:/decks/test.kwr";
    private const string SplitUri = "file:///c:/decks/split.kwr";
    private const string ThemeUri = "file:///c:/decks/theme.kwr";

    private const string Text = "deck T\n  goal g\n  audience a\n\nslide text/statement\n  point one\n\nslide text/statement\n  point two\n";

    [Fact]
    public void A_color_outside_the_palette_is_settled_by_its_quick_fixes()
    {
        // A palette with an orange and no red: `red` on strong words and in a mark; each fix takes the report away.
        var deck = "deck d\n  theme plain\n    colors\n      background #FFFFFF\n      text #222222\n      emphasis #1F5FBF\n      color2 #E07B20\n      color3 #2E9E57\n      color4 #7A4FC4\n      color5 #2AA7B8\n\n"
            + "slide list/cards\n  point 昼は**青く**{blue}、夕方は**赤い**{red}\n  - 赤い光 @color(red-light)\n  - 青い光\n";
        var c = Compilation.Create(deck);
        Assert.Equal(2, c.Diagnostics.Count(d => d.Code == "KW206"));
        var actions = System.Text.Json.JsonSerializer.SerializeToElement(Server.Actions(c, 0, deck.Length, "file:///d.kwr").ToList())
            .EnumerateArray().Where(a => a.GetProperty("diagnostics")[0].GetProperty("code").GetString() == "KW206").ToList();
        Assert.Equal(4, actions.Count);   // the nearest (color2, the orange) and the standard tone, for each
        foreach (var action in actions)
        {
            var edit = action.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0];
            var range = edit.GetProperty("range");
            int At(System.Text.Json.JsonElement e) => c.Tree.Text.GetPosition(new Kakiwari.Syntax.LinePosition(e.GetProperty("line").GetInt32(), e.GetProperty("character").GetInt32()));
            var after = deck[..At(range.GetProperty("start"))] + edit.GetProperty("newText").GetString() + deck[At(range.GetProperty("end"))..];
            Assert.Equal(1, Compilation.Create(after).Diagnostics.Count(d => d.Code == "KW206"));
        }
        Assert.Contains(actions, a => a.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0].GetProperty("newText").GetString() == "color2-light");
    }


    [Fact]
    public void A_todo_is_done_by_its_quick_fix_and_its_note_knows_where_it_is()
    {
        foreach (var (line, done) in new[] { ("  - one more example @todo(a second one)\n", "  - one more example\n"), ("  - 例を足す@todo\n", "  - 例を足す\n") })
        {
            var deck = "slide list/cards\n  point Light\n" + line;
            var c = Compilation.Create(deck);
            var action = System.Text.Json.JsonSerializer.SerializeToElement(Server.Actions(c, 0, deck.Length, "file:///d.kwr").ToList())
                .EnumerateArray().Single(a => a.GetProperty("diagnostics")[0].GetProperty("code").GetString() == "KW212");
            var edit = action.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0];
            var range = edit.GetProperty("range");
            int At(System.Text.Json.JsonElement e) => c.Tree.Text.GetPosition(new Kakiwari.Syntax.LinePosition(e.GetProperty("line").GetInt32(), e.GetProperty("character").GetInt32()));
            var after = deck[..At(range.GetProperty("start"))] + edit.GetProperty("newText").GetString() + deck[At(range.GetProperty("end"))..];
            Assert.Equal("slide list/cards\n  point Light\n" + done, after);
            Assert.DoesNotContain(Compilation.Create(after).Diagnostics, d => d.Code == "KW212");
            // The preview's note says where its @todo is, for a click on it to go there.
            var todo = System.Text.Json.JsonSerializer.SerializeToElement(Server.Todos(c, c.Deck.Slides[0], c.Slides[0]))[0];
            Assert.Equal(2, todo.GetProperty("line").GetInt32());
            Assert.Equal('@', line[todo.GetProperty("character").GetInt32()]);
        }
    }

    [Fact]
    public void A_label_written_with_its_figure_is_moved_under_it_and_the_marks_stay_on_the_figure()
    {
        var deck = "slide list/stats\n  point p\n  - 売上高 1,284 億円 @key @was(1,108 億円)\n    計画 1,235 億円\n  - 2\n    Two\n";
        var c = Compilation.Create(deck);
        var found = Assert.Single(c.Diagnostics, d => d.Code == "KW303");
        Assert.Equal(Severity.Error, found.Severity);
        Assert.Contains("`- 1,284 億円`, then `売上高`", found.Hint);
        var action = System.Text.Json.JsonSerializer.SerializeToElement(Server.Actions(c, 0, deck.Length, "file:///d.kwr").ToList())
            .EnumerateArray().Single(a => a.GetProperty("diagnostics")[0].GetProperty("code").GetString() == "KW303");
        var edit = action.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0];
        var range = edit.GetProperty("range");
        int At(System.Text.Json.JsonElement e) => c.Tree.Text.GetPosition(new Kakiwari.Syntax.LinePosition(e.GetProperty("line").GetInt32(), e.GetProperty("character").GetInt32()));
        var after = deck[..At(range.GetProperty("start"))] + edit.GetProperty("newText").GetString() + deck[At(range.GetProperty("end"))..];
        Assert.Equal("slide list/stats\n  point p\n  - 1,284 億円 @key @was(1,108 億円)\n    売上高\n    計画 1,235 億円\n  - 2\n    Two\n", after);
        var fixedDeck = Compilation.Create(after);
        Assert.DoesNotContain(fixedDeck.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(Kakiwari.Language.Emphasis.Key, fixedDeck.Deck.Slides[0].Items[0].Emphasis);
    }

    [Fact]
    public void A_mark_written_inside_a_cell_is_said_and_moved_after_the_row()
    {
        var deck = "slide chart/table\n  point p\n  | a | b | c |\n  | y | 2 @key | note |\n  | z | 3 | – |\n";
        var c = Compilation.Create(deck);
        var found = Assert.Single(c.Diagnostics, d => d.Code == "KW203");
        Assert.Equal("@key", deck.Substring(found.Span.Start, found.Span.Length));
        var action = System.Text.Json.JsonSerializer.SerializeToElement(Server.Actions(c, 0, deck.Length, "file:///d.kwr").ToList())
            .EnumerateArray().Single(a => a.GetProperty("diagnostics")[0].GetProperty("code").GetString() == "KW203");
        var edit = action.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0];
        var range = edit.GetProperty("range");
        int At(System.Text.Json.JsonElement e) => c.Tree.Text.GetPosition(new Kakiwari.Syntax.LinePosition(e.GetProperty("line").GetInt32(), e.GetProperty("character").GetInt32()));
        var after = deck[..At(range.GetProperty("start"))] + edit.GetProperty("newText").GetString() + deck[At(range.GetProperty("end"))..];
        Assert.Equal("slide chart/table\n  point p\n  | a | b | c |\n  | y | 2 | note | @key\n  | z | 3 | – |\n", after);
        var fixedDeck = Compilation.Create(after);
        Assert.DoesNotContain(fixedDeck.Diagnostics, d => d.Code == "KW203");
        Assert.Equal(Kakiwari.Language.Emphasis.Key, Kakiwari.Language.MarkList.EmphasisOf(fixedDeck.Deck.Slides[0].RowMarks[1]));
    }


    [Fact]
    public void A_mark_follows_a_space_or_Japanese_and_one_glued_to_a_word_is_reported()
    {
        // Straight after Japanese: a mark (no address has a kana before its @).
        var japanese = Compilation.Create("slide list/cards\n  point 光の色\n  - 例を足す@todo(もう 1 つ)\n");
        Assert.Contains(japanese.Diagnostics, d => d.Code == "KW212");
        Assert.DoesNotContain(japanese.Diagnostics, d => d.Code == "KW217");
        // After a letter: text, as an address is, and reported with the space as its fix.
        var deck = "slide list/cards\n  point Light\n  - write to a@b.com\n  - one more example@todo\n";
        var glued = Compilation.Create(deck);
        Assert.DoesNotContain(glued.Diagnostics, d => d.Code == "KW212");
        var report = Assert.Single(glued.Diagnostics, d => d.Code == "KW217");
        Assert.Equal("@todo", deck.Substring(report.Span.Start, report.Span.Length));
        var action = System.Text.Json.JsonSerializer.SerializeToElement(Server.Actions(glued, 0, deck.Length, "file:///d.kwr").ToList())[0];
        Assert.Equal(" @", action.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0].GetProperty("newText").GetString());
        var fixedDeck = deck.Replace("example@todo", "example @todo");
        Assert.Contains(Compilation.Create(fixedDeck).Diagnostics, d => d.Code == "KW212");
    }


    [Fact]
    public void A_quick_fix_settles_what_it_is_offered_for()
    {
        // A pale label and pale strong words on a light page; a label whose color comes from its group.
        var deck = "slide picture/drawing\n  point Light is **scattered**{#FFF3B0} by the air\n  ```svg\n  <svg viewBox=\"0 0 400 200\">\n"
            + "    <text x=\"100\" y=\"60\" font-size=\"24\" fill=\"#FFF3B0\">pale label</text>\n"
            + "    <g fill=\"#FFE8F0\"><text x=\"100\" y=\"140\" font-size=\"24\">pale in a group</text></g>\n  </svg>\n  ```\n";
        var c = Compilation.Create(deck);
        Assert.Equal(2, c.Diagnostics.Count(d => d.Code == "KW323"));
        Assert.Contains(c.Diagnostics, d => d.Code == "KW215");
        var actions = System.Text.Json.JsonSerializer.SerializeToElement(Server.Actions(c, 0, deck.Length, "file:///d.kwr").ToList());
        Assert.Equal(6, actions.GetArrayLength());   // two for each label, two for the strong words
        foreach (var action in actions.EnumerateArray())
        {
            var edit = action.GetProperty("edit").GetProperty("changes").GetProperty("file:///d.kwr")[0];
            var range = edit.GetProperty("range");
            var source = c.Tree.Text;
            int At(System.Text.Json.JsonElement e) => source.GetPosition(new Kakiwari.Syntax.LinePosition(e.GetProperty("line").GetInt32(), e.GetProperty("character").GetInt32()));
            var (start, end) = (At(range.GetProperty("start")), At(range.GetProperty("end")));
            var fixedDeck = deck[..start] + edit.GetProperty("newText").GetString() + deck[end..];
            var code = action.GetProperty("diagnostics")[0].GetProperty("code").GetString();
            var before = c.Diagnostics.Count(d => d.Code == code);
            var after = Compilation.Create(fixedDeck).Diagnostics.Count(d => d.Code == code);
            Assert.True(after == before - 1, $"\"{action.GetProperty("title").GetString()}\" left {code}: {fixedDeck}");
        }
    }


    [Fact]
    public void Typing_waits_as_long_as_the_last_keystrokes_took()
    {
        Assert.Equal(100, Server.Pause([5.0, 6.0]).TotalMilliseconds);              // not yet three measured
        Assert.Equal(20, Server.Pause([5.0, 6.0, 4.0, 7.0, 5.5]).TotalMilliseconds);   // fast: the floor
        Assert.Equal(42, Server.Pause([40.0, 300.0, 42.0, 41.0, 60.0]).TotalMilliseconds);  // the median, not one slow keystroke
        Assert.Equal(100, Server.Pause([150.0, 180.0, 160.0]).TotalMilliseconds);    // slow: the ceiling
    }


    [Fact]
    public void Changes_by_range_are_applied_in_the_order_of_their_versions()
    {
        static System.Text.Json.JsonElement Edits(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;
        var text = "deck d\n\nslide text/statement\n  point one\n";
        // A range replaced, then the whole text: as the editor sends them.
        var once = Server.Apply(text, Edits("""[{"range":{"start":{"line":3,"character":8},"end":{"line":3,"character":11}},"text":"two"}]"""));
        Assert.Equal("deck d\n\nslide text/statement\n  point two\n", once);
        Assert.Equal("x", Server.Apply(once, Edits("""[{"text":"x"}]""")));
        // Two changes in one version, the second seeing the first.
        var both = Server.Apply(text, Edits("""[{"range":{"start":{"line":0,"character":5},"end":{"line":0,"character":6}},"text":"Deck"},{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":0}},"text":"// a note\n"}]"""));
        Assert.Equal("// a note\ndeck Deck\n\nslide text/statement\n  point one\n", both);
        // Japanese: columns are UTF-16 units.
        Assert.Equal("deck 空の色\n", Server.Apply("deck 空\n", Edits("""[{"range":{"start":{"line":0,"character":6},"end":{"line":0,"character":6}},"text":"の色"}]""")));
    }


    [Fact]
    public async Task The_preview_gets_the_clicks_of_a_build_the_todos_and_what_is_skipped()
    {
        var (rpc, client) = Start();
        await rpc.InvokeWithParameterObjectAsync<JsonElement>("initialize", new { capabilities = new { } });
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new
            {
                uri = "file:///c:/decks/overlays.kwr", languageId = "kakiwari", version = 1,
                text = "slide list/cards @build\n  point p\n  - A\n  - B @todo(an example)\n\nslide text/statement @skip\n  point q\n",
            },
        });
        Take(client.Diagnostics);
        var slides = Take(client.Previews).GetProperty("slides").EnumerateArray().ToList();
        Assert.Equal([1, 2], slides[0].GetProperty("parts").EnumerateArray().Select(p => p.GetProperty("step").GetInt32()));
        var todo = Assert.Single(slides[0].GetProperty("todos").EnumerateArray());
        Assert.Equal("an example", todo.GetProperty("text").GetString());
        var part = slides[0].GetProperty("parts")[1];
        Assert.InRange(todo.GetProperty("x").GetDouble(), part.GetProperty("x").GetDouble() - 0.01, part.GetProperty("x").GetDouble() + part.GetProperty("w").GetDouble());   // pinned on B's card
        Assert.False(slides[0].GetProperty("skipped").GetBoolean());
        Assert.True(slides[1].GetProperty("skipped").GetBoolean());
        Assert.Empty(slides[1].GetProperty("parts").EnumerateArray());
    }

    [Theory]
    [InlineData("pptx", 2)]   // the skipped slide is kept, hidden
    [InlineData("html", 1)]
    [InlineData("pdf", 1)]
    public async Task The_preview_export_writes_each_format_beside_the_deck(string format, int slides)
    {
        var dir = Directory.CreateTempSubdirectory("kakiwari-export-");
        try
        {
            var (rpc, client) = Start();
            await rpc.InvokeWithParameterObjectAsync<JsonElement>("initialize", new { capabilities = new { } });
            // As VS Code sends it: the drive in lower case and its colon escaped (file:///c%3A/...).
            var full = Path.Combine(dir.FullName, "deck.kwr");
            var uri = OperatingSystem.IsWindows()
                ? "file:///" + char.ToLowerInvariant(full[0]) + "%3A" + new System.Uri(full).AbsolutePath[2..]
                : new System.Uri(full).AbsoluteUri;
            await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
            {
                textDocument = new { uri, languageId = "kakiwari", version = 1, text = "slide text/statement\n  point a\n\nslide text/statement @skip\n  point b\n" },
            });
            Take(client.Diagnostics);
            var result = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/export", new { uri, format });
            Assert.True(File.Exists(result.GetProperty("path").GetString()));
            Assert.Equal(Path.ChangeExtension(full, format), result.GetProperty("path").GetString(), ignoreCase: true);
            Assert.Equal(slides, result.GetProperty("slides").GetInt32());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Present_gets_the_deck_as_the_player_page_and_the_slides_of_the_talk()
    {
        var (rpc, client) = Start();
        await rpc.InvokeWithParameterObjectAsync<JsonElement>("initialize", new { capabilities = new { } });
        const string uri = "file:///c:/decks/present.kwr";
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri, languageId = "kakiwari", version = 1, text = "slide text/statement\n  point a\n  note say this\n\nslide text/statement @skip\n  point b\n\nslide text/statement\n  point c\n" },
        });
        Take(client.Diagnostics);
        var answer = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/html", new { uri });
        var html = answer.GetProperty("html").GetString()!;
        Assert.Contains("id=\"presenter\"", html);                 // the presenter's view is in the page
        Assert.Contains("\"notes\":[{\"text\":\"say this\",\"step\":null}]", html);   // with the notes, line by line
        Assert.Contains("getScreenDetails", html);                 // and the player that places the windows
        Assert.Equal([0, 2], answer.GetProperty("pages").EnumerateArray().Select(p => p.GetInt32()));   // the skipped slide is not a page
    }

    [Theory]
    [InlineData("en-US", "skipped · not presented")]
    [InlineData("ja", "skip · 発表しない")]
    public async Task Each_slide_line_shows_its_page_in_the_client_language(string locale, string skipped)
    {
        var (rpc, client) = Start();
        await rpc.InvokeWithParameterObjectAsync<JsonElement>("initialize", new { capabilities = new { }, locale });
        const string uri = "file:///c:/decks/pages.kwr";
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri, languageId = "kakiwari", version = 1, text = "slide text/statement\n  point a\n\nslide text/statement @skip\n  point b\n\nslide text/statement\n  point c\n" },
        });
        Take(client.Diagnostics);
        var lenses = (await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/codeLens", new { textDocument = new { uri } })).EnumerateArray().ToList();
        Assert.Equal(["p. 1 / 2", skipped, "p. 2 / 2"], lenses.Select(l => l.GetProperty("command").GetProperty("title").GetString()));
        Assert.Equal([0, 3, 6], lenses.Select(l => l.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32()));
    }

    [Theory]
    [InlineData("en-US", "Section 1 · pp. 1–2 · 2 slides · about 7 min", "Section 2 · p. 3 · 1 slide · about 3 min")]
    [InlineData("ja", "セクション 1 · pp. 1–2 · 2 枚 · 約 7 分", "セクション 2 · p. 3 · 1 枚 · 約 3 分")]
    public async Task Each_section_line_shows_its_pages_slides_and_time(string locale, string first, string second)
    {
        var (rpc, client) = Start();
        await rpc.InvokeWithParameterObjectAsync<JsonElement>("initialize", new { capabilities = new { }, locale });
        const string uri = "file:///c:/decks/sections.kwr";
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new
            {
                uri, languageId = "kakiwari", version = 1,
                text = "deck d\n  time 10m\n\nsection A\n\nslide text/statement\n  point a\n\nslide text/statement\n  point b\n\nslide text/statement @skip\n  point s\n\n"
                    + "section B\n\nslide text/statement\n  point c\n\nsection C\n",
            },
        });
        Take(client.Diagnostics);
        var lenses = (await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/codeLens", new { textDocument = new { uri } })).EnumerateArray()
            .Select(l => (Line: l.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32(), Title: l.GetProperty("command").GetProperty("title").GetString()))
            .ToDictionary(l => l.Line, l => l.Title);
        Assert.Equal(first, lenses[3]);
        Assert.Equal(second, lenses[14]);
        Assert.Equal(locale == "ja" ? "セクション 3 · 発表するスライドなし" : "Section 3 · no slides presented", lenses[19]);
    }

    [Fact]
    public async Task Open_edit_and_complete()
    {
        var (rpc, client) = Start();
        await rpc.InvokeWithParameterObjectAsync<JsonElement>("initialize", new { capabilities = new { } });

        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen",
            new { textDocument = new { uri = Uri, languageId = "kakiwari", version = 1, text = Text } });
        Assert.Equal(0, Take(client.Diagnostics).GetProperty("diagnostics").GetArrayLength());
        var first = Take(client.Previews);
        Assert.Equal(2, first.GetProperty("slides").GetArrayLength());
        Assert.Equal(2, first.GetProperty("laidOut").GetInt32());
        Assert.All(first.GetProperty("slides").EnumerateArray(), s => Assert.StartsWith("<svg", s.GetProperty("svg").GetString()));

        // One slide edited: one laid out, one SVG sent; the other slide comes without its SVG.
        await rpc.NotifyWithParameterObjectAsync("textDocument/didChange", new
        {
            textDocument = new { uri = Uri, version = 2 },
            contentChanges = new[] { new { text = Text.Replace("two", "two, edited") } },
        });
        Take(client.Diagnostics);
        var second = Take(client.Previews);
        Assert.Equal(1, second.GetProperty("laidOut").GetInt32());
        var slides = second.GetProperty("slides").EnumerateArray().ToList();
        Assert.False(slides[0].TryGetProperty("svg", out _));
        Assert.True(slides[1].TryGetProperty("svg", out _));

        var completion = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = Uri }, position = new { line = 4, character = 6 } });
        var labels = completion.EnumerateArray().Select(i => i.GetProperty("label").GetString()).ToList();
        Assert.Contains("list/cards", labels);
        Assert.Contains("text/statement", labels);

        var fields = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = Uri }, position = new { line = 5, character = 3 } });
        Assert.Contains("point", fields.EnumerateArray().Select(i => i.GetProperty("label").GetString()));

        // The brief's `theme`: put in with its space and the values offered at once; after it, the themes.
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri = ThemeUri, languageId = "kakiwari", version = 1, text = "deck d\n  th\n  theme \n\nslide text/statement\n  point p\n" },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        var briefWords = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = ThemeUri }, position = new { line = 1, character = 4 } });
        var themeWord = briefWords.EnumerateArray().Single(i => i.GetProperty("label").GetString() == "theme");
        Assert.Equal("theme ", themeWord.GetProperty("insertText").GetString());
        Assert.Equal("editor.action.triggerSuggest", themeWord.GetProperty("command").GetProperty("command").GetString());
        var themes = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = ThemeUri }, position = new { line = 2, character = 8 } });
        Assert.Equal(Kakiwari.Language.Looks.Names, themes.EnumerateArray().Select(i => i.GetProperty("label").GetString()!).ToList());
        // At the end of a line of `colors`: `@fixed`, after the color and a space, or over an `@` typed.
        const string ColorsUri = "file:///c:/decks/colors.kwr";
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri = ColorsUri, languageId = "kakiwari", version = 1, text = "deck d\n  theme plain\n    colors\n      text #1976F1 \n      emphasis #E0402A @\n\nslide text/statement\n  point p\n" },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        foreach (var (line, character) in new[] { (3, 19), (4, 24) })
        {
            var fixedMark = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
                new { textDocument = new { uri = ColorsUri }, position = new { line, character } });
            Assert.Equal(["@fixed"], fixedMark.EnumerateArray().Select(i => i.GetProperty("label").GetString()!).ToList());
        }

        // Under the brief's `theme`: the theme's fields; under its `colors`, the roles.
        const string LookUri = "file:///c:/decks/look.kwr";
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri = LookUri, languageId = "kakiwari", version = 1, text = "deck d\n  theme plain\n    \n    colors\n      \n\nslide text/statement\n  point p\n" },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        var lookFields = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion", new { textDocument = new { uri = LookUri }, position = new { line = 2, character = 4 } });
        Assert.Contains("fonts", lookFields.EnumerateArray().Select(i => i.GetProperty("label").GetString()));
        Assert.DoesNotContain("audience", lookFields.EnumerateArray().Select(i => i.GetProperty("label").GetString()));
        var roles = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion", new { textDocument = new { uri = LookUri }, position = new { line = 4, character = 6 } });
        Assert.Contains("emphasis", roles.EnumerateArray().Select(i => i.GetProperty("label").GetString()));




        // Completion inside a split: the kinds a panel can be, and inside a panel the words of its kind.
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri = SplitUri, languageId = "kakiwari", version = 1, text = "slide layout/split\n  point p\n  panel v\n  panel relation/venn\n    c\n" },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        var panelKinds = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = SplitUri }, position = new { line = 2, character = 9 } });
        var kindLabels = panelKinds.EnumerateArray().Select(i => i.GetProperty("label").GetString()).ToList();
        Assert.Contains("relation/venn", kindLabels);
        Assert.DoesNotContain("deck/cover", kindLabels);
        // The kind is replaced whole, `category/name`, not cut at the slash.
        Assert.Equal(8, panelKinds[0].GetProperty("textEdit").GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
        var vennWords = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = SplitUri }, position = new { line = 4, character = 5 } });
        Assert.Contains("center", vennWords.EnumerateArray().Select(i => i.GetProperty("label").GetString()));

        // Ctrl+Shift+Up/Down step along all kinds and stop at the ends; Ctrl+Shift+PgUp/PgDn go to the head of a category.
        const string cyclingUri = "file:///c:/decks/cycle.kwr";
        var version = 1;
        async Task<JsonElement> StepFrom(string kind, int step, string by)
        {
            var text = $"slide {kind}\n  point p\n  - A\n  - B\n  - C\n";
            if (version == 1)
                await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen",
                    new { textDocument = new { uri = cyclingUri, languageId = "kakiwari", version, text } });
            else
                await rpc.NotifyWithParameterObjectAsync("textDocument/didChange",
                    new { textDocument = new { uri = cyclingUri, version }, contentChanges = new[] { new { text } } });
            version++;
            Take(client.Diagnostics);
            Take(client.Previews);
            var answer = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/nextKind", new { uri = cyclingUri, line = 0, step, by });
            Assert.Equal(kind, answer.GetProperty("from").GetString());
            return answer;
        }
        static string? KindOf(JsonElement a) => a.TryGetProperty("kind", out var k) ? k.GetString() : null;
        static string? EndOf(JsonElement a) => a.TryGetProperty("end", out var e) ? e.GetString() : null;
        Assert.Equal("process/chevron", KindOf(await StepFrom("process/steps", 1, "kind")));
        Assert.Equal("relation/venn", KindOf(await StepFrom("process/funnel", 1, "kind")));      // across the category
        Assert.Equal("first", EndOf(await StepFrom("deck/cover", -1, "kind")));
        Assert.Equal("last", EndOf(await StepFrom("layout/split", 1, "kind")));
        Assert.Equal("relation/venn", KindOf(await StepFrom("process/cycle", 1, "category")));
        Assert.Equal("process/steps", KindOf(await StepFrom("process/cycle", -1, "category"))); // the head of this one
        Assert.Equal("list/cards", KindOf(await StepFrom("process/steps", -1, "category")));    // already there: the one before
        Assert.Equal("deck/cover", KindOf(await StepFrom("deck/closing", -1, "category")));
        Assert.Equal("first", EndOf(await StepFrom("deck/cover", -1, "category")));
        Assert.Equal("last", EndOf(await StepFrom("layout/split", 1, "category")));

        // A `colors` block: the presets offered, a preset written in, a color changed by hand and the rest made again, color squares.
        async Task Open(string text)
        {
            await rpc.NotifyWithParameterObjectAsync("textDocument/didChange",
                new { textDocument = new { uri = cyclingUri, version }, contentChanges = new[] { new { text } } });
            version++;
            Take(client.Diagnostics);
            Take(client.Previews);
        }
        var presets = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/presets", new { });
        var listed = presets.EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToList();
        Assert.Equal(listed.Order(StringComparer.Ordinal), listed);                       // in alphabetical order
        Assert.All(presets.EnumerateArray(), p => Assert.NotEqual("", p.GetProperty("description").GetString()));
        await Open("deck d\n  theme plain\n    colors\n      emphasis #1B3A6B @fixed\n\nslide text/statement\n  point p\n");
        var preset = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/preset", new { uri = cyclingUri, line = 2, name = "ink" });
        Assert.Equal(3, preset.GetProperty("start").GetInt32());
        Assert.Contains("background #15181D", preset.GetProperty("text").GetString());
        Assert.Contains("emphasis #1B3A6B @fixed", preset.GetProperty("text").GetString());   // the fixed line kept
        await Open("deck d\n  theme plain\n    colors\n      background #FAFAF8\n      text #1C1C1C\n      emphasis #1B3A6B\n      color2 #F58C2B\n\nslide text/statement\n  point p\n");
        var adjusted = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/adjustColors", new { uri = cyclingUri, line = 5 });
        Assert.DoesNotContain("#F58C2B", adjusted.GetProperty("text").GetString());   // color2 made again around the navy
        var squares = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/documentColor", new { textDocument = new { uri = cyclingUri } });
        Assert.Equal(4, squares.GetArrayLength());

        var symbols = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/documentSymbol",
            new { textDocument = new { uri = Uri } });
        Assert.Equal("2. two, edited", symbols[1].GetProperty("name").GetString());

        // A slide dragged in the preview: the deck comes back in the new order; a bad order changes nothing.
        var reordered = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/reorder", new { uri = Uri, order = new[] { 2, 1 } });
        var text = reordered.GetProperty("text").GetString()!;
        Assert.True(text.IndexOf("two, edited", StringComparison.Ordinal) < text.IndexOf("point one", StringComparison.Ordinal));
        Assert.StartsWith("deck T", text);
        var refused = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/reorder", new { uri = Uri, order = new[] { 1 } });
        Assert.Contains("missing 2", refused.GetProperty("error").GetString());

        // The layout gallery: a slide comes back drawn as every kind that draws the outline, itself first if it does not.
        await rpc.NotifyWithParameterObjectAsync("textDocument/didChange", new
        {
            textDocument = new { uri = Uri, version = 3 },
            contentChanges = new[] { new { text = Text + "\nslide list/cards\n  point three\n  - A\n  - B\n  - C\n" } },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        var alternatives = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/alternatives", new { uri = Uri, slide = 3 });
        var kinds = alternatives.EnumerateArray().Select(a => a.GetProperty("kind").GetString()!).ToList();
        Assert.Equal(Kakiwari.Language.Spec.GalleryKinds, kinds);
        Assert.Single(alternatives.EnumerateArray(), a => a.GetProperty("current").GetBoolean() && a.GetProperty("kind").GetString() == "list/cards");
        Assert.All(alternatives.EnumerateArray(), a => Assert.StartsWith("<svg", a.GetProperty("svg").GetString()));
        // Every kind reads the same content: none of them is an error.
        Assert.All(alternatives.EnumerateArray(), a => Assert.Equal(0, a.GetProperty("errors").GetInt32()));
        var statement = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/alternatives", new { uri = Uri, slide = 1 });
        Assert.Equal("text/statement", statement[0].GetProperty("kind").GetString());

        var target = Path.Combine(Path.GetTempPath(), $"kakiwari-{Guid.NewGuid():N}.pptx");
        try
        {
            var export = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/export", new { uri = Uri, format = "pptx", path = target });
            Assert.Equal(3, export.GetProperty("slides").GetInt32());
            Assert.True(new FileInfo(target).Length > 0);
        }
        finally
        {
            File.Delete(target);
        }
    }
}
