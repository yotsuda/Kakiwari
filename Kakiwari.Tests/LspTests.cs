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

    private const string Text = "deck T\n  goal g\n  audience a\n\nslide statement\n  point one\n\nslide statement\n  point two\n";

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
        Assert.Contains("cards", labels);
        Assert.Contains("statement", labels);

        var fields = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = Uri }, position = new { line = 5, character = 3 } });
        Assert.Contains("point", fields.EnumerateArray().Select(i => i.GetProperty("label").GetString()));

        // Completion inside a split: the kinds a panel can be, and inside a panel the words of its kind.
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen", new
        {
            textDocument = new { uri = SplitUri, languageId = "kakiwari", version = 1, text = "slide split\n  point p\n  panel v\n  panel venn\n    c\n" },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        var panelKinds = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = SplitUri }, position = new { line = 2, character = 9 } });
        var kindLabels = panelKinds.EnumerateArray().Select(i => i.GetProperty("label").GetString()).ToList();
        Assert.Contains("venn", kindLabels);
        Assert.DoesNotContain("cover", kindLabels);
        var vennWords = await rpc.InvokeWithParameterObjectAsync<JsonElement>("textDocument/completion",
            new { textDocument = new { uri = SplitUri }, position = new { line = 4, character = 5 } });
        Assert.Contains("center", vennWords.EnumerateArray().Select(i => i.GetProperty("label").GetString()));

        // Ctrl+Shift+Up/Down: every step is a kind the content can be written as without errors, round to the start.
        const string cyclingUri = "file:///c:/decks/cycle.kwr";
        var deckText = "slide cards\n  point p\n  - A\n  - B\n";
        await rpc.NotifyWithParameterObjectAsync("textDocument/didOpen",
            new { textDocument = new { uri = cyclingUri, languageId = "kakiwari", version = 1, text = deckText } });
        Take(client.Diagnostics);
        Take(client.Previews);
        var seen = new List<string> { "cards" };
        for (var version = 2; version < 40; version++)
        {
            var next = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/nextKind", new { uri = cyclingUri, line = 0, step = 1 });
            Assert.Equal(seen[^1], next.GetProperty("from").GetString());
            var kind = next.GetProperty("kind").GetString()!;
            if (kind == "cards") break;
            Assert.DoesNotContain(kind, seen);
            Assert.Contains(kind, Kakiwari.Language.Spec.OutlineKinds);
            seen.Add(kind);
            deckText = $"slide {kind}" + deckText[deckText.IndexOf('\n')..];
            Assert.Equal(0, Kakiwari.Compilation.Create(deckText).Diagnostics.Count(d => d.Severity == Kakiwari.Severity.Error));
            await rpc.NotifyWithParameterObjectAsync("textDocument/didChange",
                new { textDocument = new { uri = cyclingUri, version }, contentChanges = new[] { new { text = deckText } } });
            Take(client.Diagnostics);
            Take(client.Previews);
        }
        Assert.True(seen.Count > 3, string.Join(",", seen));
        var back = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/nextKind", new { uri = cyclingUri, line = 0, step = -1 });
        Assert.Equal(seen[^2], back.GetProperty("kind").GetString());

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

        // The layout gallery: a diagram slide comes back drawn as every diagram kind; other slides offer none.
        await rpc.NotifyWithParameterObjectAsync("textDocument/didChange", new
        {
            textDocument = new { uri = Uri, version = 3 },
            contentChanges = new[] { new { text = Text + "\nslide cards\n  point three\n  - A\n  - B\n  - C\n" } },
        });
        Take(client.Diagnostics);
        Take(client.Previews);
        var alternatives = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/alternatives", new { uri = Uri, slide = 3 });
        var kinds = alternatives.EnumerateArray().Select(a => a.GetProperty("kind").GetString()!).ToList();
        Assert.Equal(Kakiwari.Language.Spec.OutlineKinds, kinds);
        Assert.Single(alternatives.EnumerateArray(), a => a.GetProperty("current").GetBoolean() && a.GetProperty("kind").GetString() == "cards");
        Assert.All(alternatives.EnumerateArray(), a => Assert.StartsWith("<svg", a.GetProperty("svg").GetString()));
        var statement = await rpc.InvokeWithParameterObjectAsync<JsonElement>("kakiwari/alternatives", new { uri = Uri, slide = 1 });
        Assert.Equal(0, statement.GetArrayLength());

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
