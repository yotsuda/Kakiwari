using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Kakiwari.Language;
using Kakiwari.Render;
using Kakiwari.Syntax;
using StreamJsonRpc;

namespace Kakiwari.Lsp;

/// <summary>
/// The language server. Each change recompiles the document from the previous compilation, so only the
/// slides whose text changed are laid out again; the preview is sent only the SVG of slides that changed.
/// </summary>
public sealed class Server(JsonRpc rpc)
{
    private sealed class Document
    {
        public required string Uri { get; init; }
        public required string Path { get; init; }
        public int Version { get; set; }
        public Compilation? Compilation { get; set; }
        /// <summary>The SVG last sent for each slide, so an unchanged slide is not sent again.</summary>
        public List<string> Sent { get; } = [];
    }

    /// <summary>A server listening on a pair of streams (stdio in the real thing, a pipe in the tests).</summary>
    public static JsonRpc Listen(Stream output, Stream input)
    {
        var handler = new HeaderDelimitedMessageHandler(output, input, Formatter());
        var rpc = new JsonRpc(handler);
        rpc.AddLocalRpcTarget(new Server(rpc), new JsonRpcTargetOptions { UseSingleObjectParameterDeserialization = true });
        rpc.StartListening();
        return rpc;
    }

    public static SystemTextJsonFormatter Formatter()
    {
        var formatter = new SystemTextJsonFormatter();
        formatter.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        formatter.JsonSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
        return formatter;
    }

    private readonly ConcurrentDictionary<string, Document> _documents = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    // ---- lifecycle --------------------------------------------------------------------------------

    [JsonRpcMethod("initialize")]
    public object Initialize(JsonElement _) => new
    {
        capabilities = new
        {
            textDocumentSync = new { openClose = true, change = 1 /* full */, save = true },
            completionProvider = new { triggerCharacters = new[] { " " } },
            hoverProvider = true,
            documentSymbolProvider = true,
        },
        serverInfo = new { name = "kakiwari-lsp", version = "0.1" },
    };

    [JsonRpcMethod("initialized")]
    public void Initialized(JsonElement _) { }

    [JsonRpcMethod("shutdown")]
    public object? Shutdown() => null;

    [JsonRpcMethod("exit")]
    public void Exit() => Environment.Exit(0);

    // ---- documents --------------------------------------------------------------------------------

    [JsonRpcMethod("textDocument/didOpen")]
    public Task DidOpen(JsonElement p)
    {
        var item = p.GetProperty("textDocument");
        var uri = item.GetProperty("uri").GetString()!;
        var doc = new Document { Uri = uri, Path = PathOf(uri), Version = item.GetProperty("version").GetInt32() };
        _documents[uri] = doc;
        return Update(doc, item.GetProperty("text").GetString()!);
    }

    [JsonRpcMethod("textDocument/didChange")]
    public Task DidChange(JsonElement p)
    {
        var id = p.GetProperty("textDocument");
        if (!_documents.TryGetValue(id.GetProperty("uri").GetString()!, out var doc)) return Task.CompletedTask;
        doc.Version = id.GetProperty("version").GetInt32();
        var changes = p.GetProperty("contentChanges");
        var text = changes[changes.GetArrayLength() - 1].GetProperty("text").GetString()!;
        return Update(doc, text);
    }

    [JsonRpcMethod("textDocument/didSave")]
    public void DidSave(JsonElement _) { }

    [JsonRpcMethod("textDocument/didClose")]
    public Task DidClose(JsonElement p)
    {
        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString()!;
        _documents.TryRemove(uri, out _);
        return rpc.NotifyWithParameterObjectAsync("textDocument/publishDiagnostics", new { uri, diagnostics = Array.Empty<object>() });
    }

    /// <summary>The client asks for every slide again (a preview panel just opened).</summary>
    [JsonRpcMethod("kakiwari/refreshPreview")]
    public Task RefreshPreview(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is null) return Task.CompletedTask;
        doc.Sent.Clear();
        return SendPreview(doc, doc.Compilation, 0, 0);
    }

    /// <summary>
    /// The kind Ctrl+Shift+Up/Down steps to from the kind word on <c>line</c> (a `slide` or `panel` line):
    /// the next one in the language's order that the slide's content can be written as. A diagram steps
    /// through the diagrams, others through every kind, a panel through the panel kinds; a kind that would
    /// bring the slide more errors than it has now is passed over. Answers the kind, and the word it was computed from (the client checks it is still there).
    /// </summary>
    [JsonRpcMethod("kakiwari/nextKind")]
    public object NextKind(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c)
            return new { };
        var source = c.Tree.Text;
        var lineNumber = p.GetProperty("line").GetInt32();
        var step = p.GetProperty("step").GetInt32() < 0 ? -1 : 1;
        var lineText = LineText(source, lineNumber);
        var m = System.Text.RegularExpressions.Regex.Match(lineText, @"^(\s*)(slide|panel)( +)(\S+)");
        if (!m.Success) return new { };
        var start = source.LineStart(lineNumber) + m.Groups[4].Index;
        var current = m.Groups[4].Value;
        var slide = c.Deck.Slides.FirstOrDefault(s => s.Node.FullSpan.Contains(start));
        if (slide is null) return new { };

        var all = m.Groups[2].Value == "panel" ? Spec.PanelKinds : Spec.Kinds.Select(k => k.Name).ToList();
        var list = Spec.OutlineKinds.Contains(current) ? Spec.OutlineKinds.Where(all.Contains).ToList() : all.ToList();
        int Errors(Compilation x) => x.Diagnostics.Count(d => d.Severity == Severity.Error && d.Span.Start >= slide.Node.FullSpan.Start
            && d.Span.Start < slide.Node.FullSpan.Start + (x.Tree.Text.Length - source.Length) + slide.Node.FullSpan.Length);
        var now = Errors(c);
        var text = source.Text;
        var at = list.IndexOf(current);
        // From the current kind on, round the list; from a word that is no kind, from the start (or the end).
        var candidates = at < 0
            ? (step > 0 ? list : Enumerable.Reverse(list))
            : Enumerable.Range(1, list.Count - 1).Select(n => list[((at + step * n) % list.Count + list.Count) % list.Count]);
        foreach (var kind in candidates)
        {
            var changed = Compilation.Create(text[..start] + kind + text[(start + current.Length)..], doc.Path, c);
            if (Errors(changed) <= now)
                return new { kind, from = current };
        }
        return new { };
    }

    [JsonRpcMethod("kakiwari/story")]
    public string Story(JsonElement p) =>
        _documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) && doc.Compilation is { } c ? Report.Story(c) : "";

    /// <summary>
    /// The deck's text with its slides in a new order (their present numbers, from 1), as the preview asks
    /// when a slide is dragged. The client applies it as an ordinary edit, so it can be undone.
    /// </summary>
    [JsonRpcMethod("kakiwari/reorder")]
    public object Reorder(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c)
            return new { error = "The deck is not open." };
        var order = p.GetProperty("order").EnumerateArray().Select(e => e.GetInt32()).ToList();
        var (text, error) = DeckEditor.Reorder(c.Tree.Text.Text, order);
        return error is null ? new { text, version = doc.Version } : new { error };
    }

    /// <summary>
    /// The slide laid out as each diagram kind it could become, as the preview's layout gallery shows them:
    /// the deck is compiled with only that slide's kind changed (from the open compilation, so the other
    /// slides come from the cache), and the slide is drawn. What each would report comes with it.
    /// </summary>
    [JsonRpcMethod("kakiwari/alternatives")]
    public object Alternatives(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c)
            return Array.Empty<object>();
        var index = p.GetProperty("slide").GetInt32() - 1;
        if (index < 0 || index >= c.Deck.Slides.Count || !Spec.TakesOutline(c.Deck.Slides[index].Kind)) return Array.Empty<object>();

        var slide = c.Deck.Slides[index];
        var kindToken = slide.Node.TokenOf(SyntaxKind.ValueToken)!;
        var kindSpan = new TextSpan(kindToken.Span.Start, slide.Kind.Name.Length);
        var text = c.Tree.Text.Text;
        var result = new List<object>();
        foreach (var kind in Spec.OutlineKinds)
        {
            var changed = kind == slide.Kind.Name
                ? c
                : Compilation.Create(text[..kindSpan.Start] + kind + text[kindSpan.End..], doc.Path, c);
            var layout = changed.Slides[index];
            result.Add(new
            {
                kind,
                current = kind == slide.Kind.Name,
                svg = SvgRenderer.Render(layout, changed.Fonts),
                errors = changed.Diagnostics.Count(d => d.Severity == Severity.Error && slide.Node.FullSpan.Contains(d.Span.Start)),
                warnings = layout.Diagnostics.Count(d => d.Severity == Severity.Warning),
            });
        }
        return result;
    }

    /// <summary>Writes the deck as <c>format</c> (pptx, html, pdf) beside it, or at <c>path</c>; answers where, or why not.</summary>
    [JsonRpcMethod("kakiwari/export")]
    public object Export(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c)
            return new { error = "The deck is not open." };
        var format = p.TryGetProperty("format", out var f) ? f.GetString() ?? "pptx" : "pptx";
        var target = p.TryGetProperty("path", out var given) && given.GetString() is { Length: > 0 } explicitPath
            ? explicitPath
            : Exporter.DefaultPath(doc.Path, format);
        var (ok, message) = Exporter.Write(c, format, target);
        return ok
            ? new { path = target, slides = c.Slides.Count, errors = c.Diagnostics.Count(d => d.Severity == Severity.Error) }
            : (object)new { error = message };
    }

    private async Task Update(Document doc, string text)
    {
        await _gate.WaitAsync();
        try
        {
            var watch = Stopwatch.StartNew();
            var compilation = Compilation.Create(text, doc.Path, doc.Compilation);
            doc.Compilation = compilation;
            var ms = watch.Elapsed.TotalMilliseconds;

            var source = compilation.Tree.Text;
            var diagnostics = compilation.Diagnostics.Select(d => new
            {
                range = Range(source, d.Span),
                severity = d.Severity switch { Severity.Error => 1, Severity.Warning => 2, _ => 3 },
                code = d.Code,
                source = "kakiwari",
                message = d.Hint is null ? d.Message : $"{d.Message}\n→ {d.Hint}",
            }).ToArray();
            await rpc.NotifyWithParameterObjectAsync("textDocument/publishDiagnostics",
                new { uri = doc.Uri, version = doc.Version, diagnostics });
            await SendPreview(doc, compilation, compilation.LaidOut, ms);
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task SendPreview(Document doc, Compilation compilation, int laidOut, double ms)
    {
        var source = compilation.Tree.Text;
        var slides = new List<object>();
        for (var i = 0; i < compilation.Slides.Count; i++)
        {
            var layout = compilation.Slides[i];
            var slide = compilation.Deck.Slides[i];
            var svg = SvgRenderer.Render(layout, compilation.Fonts);
            var changed = i >= doc.Sent.Count || doc.Sent[i] != svg;
            if (i < doc.Sent.Count) doc.Sent[i] = svg; else doc.Sent.Add(svg);

            var span = slide.Node.Span;
            slides.Add(new
            {
                index = i,
                kind = slide.Kind.Name,
                switchable = Spec.TakesOutline(slide.Kind),
                svg = changed ? svg : null,
                startLine = source.GetLinePosition(span.Start).Line,
                endLine = source.GetLinePosition(span.End).Line,
                errors = layout.Diagnostics.Count(d => d.Severity == Severity.Error),
                warnings = layout.Diagnostics.Count(d => d.Severity == Severity.Warning),
            });
        }
        if (doc.Sent.Count > compilation.Slides.Count) doc.Sent.RemoveRange(compilation.Slides.Count, doc.Sent.Count - compilation.Slides.Count);

        return rpc.NotifyWithParameterObjectAsync("kakiwari/preview", new
        {
            uri = doc.Uri,
            version = doc.Version,
            slides,
            laidOut,
            ms = Math.Round(ms, 1),
            title = compilation.Deck.Title,
        });
    }

    // ---- language features ----------------------------------------------------------------------

    [JsonRpcMethod("textDocument/completion")]
    public object Completion(JsonElement p)
    {
        if (Locate(p) is not var (doc, position) || doc.Compilation is null) return Array.Empty<object>();
        var text = doc.Compilation.Tree.Text;
        var lp = text.GetLinePosition(position);
        var lineText = text.Text[text.LineStart(lp.Line)..position];
        var indent = lineText.Length - lineText.TrimStart().Length;
        var words = lineText.TrimStart().Split(' ');
        var typingFirstWord = words.Length == 1;

        IEnumerable<(string Label, string Doc)> items = [];
        var parentLine = ParentLine(text, lp.Line);
        if (indent > 0 && words[0] == "panel" && words.Length == 2 && Header(text, lp.Line) is ("slide", "split", 1))
        {
            items = Spec.PanelKinds.Select(n => (n, Spec.Kind(n)!.Doc));
        }
        else if (indent > 0 && typingFirstWord && parentLine is { } pl && pl.StartsWith("panel ", StringComparison.Ordinal)
                 && Spec.Kind(pl.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? "") is { } panelKind)
        {
            // Inside a panel: the words of the panel's kind, as on a slide of that kind.
            items = Spec.FieldsOf(panelKind).Select(f => (f.Name, f.Doc))
                .Concat(panelKind.Item is null ? [] : [(panelKind.Item, panelKind.ItemDoc ?? "")])
                .Concat(panelKind.Edges ? [("edge", "`edge <name> -> <name> [label]`: an arrow between two nodes.")] : []);
        }
        else if (indent == 0)
        {
            if (typingFirstWord) items = Spec.TopLevel.Select(k => (k.Key, k.Value));
            else if (words[0] == "slide" && words.Length == 2) items = Spec.Kinds.Select(k => (k.Name, k.Doc));
        }
        else if (Header(text, lp.Line) is ("theme", _, 2) && typingFirstWord)
        {
            items = ParentWord(text, lp.Line) switch
            {
                "colors" => Theme.ColorNames.Select(c => (c, "A color, `#RRGGBB`.")),
                "fonts" => Spec.FontRoles.Select(r => (r, "A typeface: an installed family name.")),
                _ => [],
            };
        }
        else if (Header(text, lp.Line) is var (headerWord, headerValue, headerIndentDepth) && headerIndentDepth == 1)
        {
            if (typingFirstWord)
            {
                items = headerWord switch
                {
                    "deck" => Spec.DeckFields.Select(f => (f.Name, f.Doc)),
                    "section" => Spec.SectionFields.Select(f => (f.Name, f.Doc)),
                    "theme" => Spec.ThemeFields.Select(f => (f.Name, f.Doc)),
                    "slide" when Spec.Kind(headerValue) is { } kind =>
                        Spec.FieldsOf(kind).Select(f => (f.Name, f.Doc))
                            .Concat(kind.Item is null ? [] : [(kind.Item, kind.ItemDoc ?? "")])
                            .Concat(kind.Edges ? [("edge", "`edge <name> -> <name> [label]`: an arrow between two nodes.")] : []),
                    _ => [],
                };
            }
            else if (words.Length == 2)
            {
                items = words[0] switch
                {
                    "look" or "base" => Spec.Looks.Select(l => (l, "A look.")),
                    "section-label" => new[] { ("on", "Show the section above each headline."), ("off", "Do not.") },
                    "fit" => Spec.Fits.Select(f => (f, f == "cover" ? "Fill the space; crop what overflows." : "Show all of the picture.")),
                    "focus" => Spec.Focuses.Select(f => (f, "What to keep when the picture is cropped.")),
                    "side" => new[] { ("left", "The picture on the left."), ("right", "The picture on the right.") },
                    "direction" => new[] { ("right", "Arrows run left to right."), ("down", "Arrows run top to bottom.") },
                    "type" => new[] { ("column", "Vertical bars."), ("bar", "Horizontal bars: long labels, rankings."), ("line", "A trend over time.") },
                    "tone" => Spec.Tones.Select(t => (t, "A tone.")),
                    _ => [],
                };
            }
        }

        return items.Select(i => new
        {
            label = i.Label,
            kind = 14, // keyword
            documentation = new { kind = "markdown", value = i.Doc },
        }).ToArray();
    }

    [JsonRpcMethod("textDocument/hover")]
    public object? Hover(JsonElement p)
    {
        if (Locate(p) is not var (doc, position) || doc.Compilation is null) return null;
        var tree = doc.Compilation.Tree;
        var token = tree.Root.DescendantTokens().FirstOrDefault(t => t.Span.Contains(position) || t.Span.End == position);
        if (token is null) return null;

        string? markdown = null;
        if (token.Kind == SyntaxKind.KeywordToken)
        {
            var depth = Depth(token.Parent);
            markdown = depth == 0
                ? Spec.TopLevel.GetValueOrDefault(token.Text)
                : AllFields().FirstOrDefault(f => f.Name == token.Text)?.Doc
                  ?? Spec.Kinds.FirstOrDefault(k => k.Item == token.Text)?.ItemDoc;
        }
        else if (token.Kind == SyntaxKind.ValueToken && token.Parent.TokenOf(SyntaxKind.KeywordToken)?.Text == "slide")
        {
            var kind = Spec.Kind(token.Text.Split(' ')[0]);
            if (kind is not null) markdown = $"**{kind.Name}** — {kind.Doc}\n\n```kakiwari\n{kind.Example}\n```";
        }

        return markdown is null ? null : new { contents = new { kind = "markdown", value = markdown }, range = Range(tree.Text, token.Span) };
    }

    /// <summary>The outline is the story: sections, and under each the slides with their points.</summary>
    [JsonRpcMethod("textDocument/documentSymbol")]
    public object DocumentSymbol(JsonElement p)
    {
        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString()!;
        if (!_documents.TryGetValue(uri, out var doc) || doc.Compilation is null) return Array.Empty<object>();
        var c = doc.Compilation;
        var text = c.Tree.Text;
        var top = new List<object>();
        List<object>? children = null;
        Section? section = null;

        object SlideSymbol(Slide s)
        {
            var label = s.Kind.Name switch
            {
                "cover" => s.Field("title")?.Plain,
                "divider" => s.Section?.Title,
                _ => s.Field("point")?.Plain,
            } ?? "";
            return new
            {
                name = $"{s.Index + 1}. {label.Replace('\n', ' ')}",
                detail = s.Kind.Name,
                kind = 19, // object
                range = Range(text, s.Node.Span),
                selectionRange = Range(text, s.HeaderSpan),
            };
        }

        foreach (var slide in c.Deck.Slides)
        {
            if (slide.Section != section && slide.Section is { } sec)
            {
                section = sec;
                children = [];
                var end = c.Deck.Slides.Last(s => s.Section == sec).Node.Span.End;
                top.Add(new
                {
                    name = $"{sec.Ordinal}. {sec.Title}",
                    detail = sec.Story?.Plain ?? "",
                    kind = 3, // namespace
                    range = Range(text, TextSpan.FromBounds(sec.Span.Start, Math.Max(end, sec.Span.End))),
                    selectionRange = Range(text, sec.Span),
                    children,
                });
            }
            if (children is not null && slide.Section is not null) children.Add(SlideSymbol(slide));
            else top.Add(SlideSymbol(slide));
        }
        return top;
    }

    // ---- helpers --------------------------------------------------------------------------------

    private static IEnumerable<FieldSpec> AllFields() =>
        Spec.DeckFields.Concat(Spec.SectionFields).Concat(Spec.CommonFields).Concat(Spec.Kinds.SelectMany(k => k.Fields));

    private static int Depth(SyntaxNode node)
    {
        var depth = 0;
        for (var n = node.Parent; n is not null && n.Kind != SyntaxKind.Document; n = n.Parent) depth++;
        return depth;
    }

    /// <summary>The block header (a line at the left edge) above <paramref name="line"/>, and how deep the line is under it.</summary>
    private static (string Word, string Value, int Depth)? Header(SourceText text, int line)
    {
        var current = LineText(text, line);
        var indent = current.Length - current.TrimStart().Length;
        var depth = 1;
        var nearest = indent;
        for (var l = line - 1; l >= 0; l--)
        {
            var t = LineText(text, l);
            if (t.Trim().Length == 0 || t.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            var i = t.Length - t.TrimStart().Length;
            if (i == 0)
            {
                var words = t.Trim().Split(' ', 2);
                return (words[0], words.Length > 1 ? words[1].Split(' ')[0] : "", depth);
            }
            if (i < nearest) { depth++; nearest = i; }
        }
        return null;
    }

    /// <summary>The nearest line above that is indented less, trimmed: the line this one belongs to.</summary>
    private static string? ParentLine(SourceText text, int line)
    {
        var current = LineText(text, line);
        var indent = current.Length - current.TrimStart().Length;
        for (var l = line - 1; l >= 0; l--)
        {
            var t = LineText(text, l);
            if (t.Trim().Length == 0) continue;
            if (t.Length - t.TrimStart().Length < indent) return t.Trim();
        }
        return null;
    }

    /// <summary>The first word of the nearest line above that is indented less: the line this one belongs to.</summary>
    private static string? ParentWord(SourceText text, int line)
    {
        var current = LineText(text, line);
        var indent = current.Length - current.TrimStart().Length;
        for (var l = line - 1; l >= 0; l--)
        {
            var t = LineText(text, l);
            if (t.Trim().Length == 0) continue;
            if (t.Length - t.TrimStart().Length < indent) return t.Trim().Split(' ')[0];
        }
        return null;
    }

    private static string LineText(SourceText text, int line)
    {
        var start = text.LineStart(line);
        var end = line + 1 < text.LineCount ? text.LineStart(line + 1) : text.Length;
        return text.Text[start..end].TrimEnd('\r', '\n');
    }

    private (Document Doc, int Position)? Locate(JsonElement p)
    {
        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString()!;
        if (!_documents.TryGetValue(uri, out var doc) || doc.Compilation is null) return null;
        var pos = p.GetProperty("position");
        var position = doc.Compilation.Tree.Text.GetPosition(new LinePosition(pos.GetProperty("line").GetInt32(), pos.GetProperty("character").GetInt32()));
        return (doc, position);
    }

    private static object Range(SourceText text, TextSpan span)
    {
        var start = text.GetLinePosition(span.Start);
        var end = text.GetLinePosition(span.End);
        return new
        {
            start = new { line = start.Line, character = start.Character },
            end = new { line = end.Line, character = end.Character },
        };
    }

    private static string PathOf(string uri)
    {
        try { return new Uri(uri).LocalPath; }
        catch (UriFormatException) { return uri; }
    }
}
