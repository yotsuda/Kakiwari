using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Kakiwari.Language;
using Kakiwari.Layout;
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
        /// <summary>The text as the editor has it, every change applied in the order of its version.</summary>
        public string Text { get; set; } = "";
        /// <summary>Changes that came before the one they follow: kept by version until it has come.</summary>
        public SortedDictionary<int, JsonElement> Waiting { get; } = [];
        /// <summary>How long the last few keystrokes took to compile and send (ms), for the pause before the next.</summary>
        public Queue<double> Recent { get; } = new();

        private readonly object _compiling = new();
        private string? _compiledText;
        private Compilation? _compilation;
        /// <summary>How long the last compilation took, for the preview's line of figures.</summary>
        public double CompileMs { get; private set; }

        /// <summary>
        /// The compilation of the text as it is now: compiled here, from the last one, when the text has changed
        /// since. So a request (a completion typed right after a letter) always sees the newest text, while the
        /// findings and the preview wait for a pause in the typing.
        /// </summary>
        public Compilation Compilation
        {
            get
            {
                lock (_compiling)
                {
                    var text = Text;
                    if (_compilation is null || !ReferenceEquals(text, _compiledText))
                    {
                        var watch = Stopwatch.StartNew();
                        _compilation = Compilation.Create(text, Path, _compilation);
                        _compiledText = text;
                        CompileMs = watch.Elapsed.TotalMilliseconds;
                    }
                    return _compilation;
                }
            }
        }
        /// <summary>The SVG last sent for each slide, so an unchanged slide is not sent again.</summary>
        public List<string> Sent { get; } = [];
        /// <summary>
        /// The SVG of each slide by its green node and page number: a slide not laid out again (its text, its context
        /// and its number as before) draws the same picture, so it is not rendered again.
        /// </summary>
        public Dictionary<(Kakiwari.Syntax.GreenNode Green, int Page), string> Painted { get; set; } = [];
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

    /// <summary>
    /// The words the server shows people (code lenses, completion notes, the presets' and themes' descriptions), in
    /// the client's display language (LSP's <c>locale</c>). Diagnostics stay English: they are read by AI authors too.
    /// </summary>
    private Words _words = Words.English;

    [JsonRpcMethod("initialize")]
    public object Initialize(JsonElement p)
    {
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("locale", out var locale) && locale.GetString() is { Length: > 0 } l) _words = Words.For(l);
        return Capabilities();
    }

    private static object Capabilities() => new
    {
        capabilities = new
        {
            textDocumentSync = new { openClose = true, change = 2 /* incremental: what changed */, save = true },
                codeActionProvider = new { codeActionKinds = new[] { "quickfix" } },
            completionProvider = new { triggerCharacters = new[] { " ", "@" } },
            hoverProvider = true,
            documentSymbolProvider = true,
            codeLensProvider = new { resolveProvider = false },
            colorProvider = true,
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
        var doc = new Document { Uri = uri, Path = PathOf(uri), Version = item.GetProperty("version").GetInt32(), Text = item.GetProperty("text").GetString()! };
        _documents[uri] = doc;
        return Update(doc);
    }

    [JsonRpcMethod("textDocument/didChange")]
    public Task DidChange(JsonElement p)
    {
        var id = p.GetProperty("textDocument");
        if (!_documents.TryGetValue(id.GetProperty("uri").GetString()!, out var doc)) return Task.CompletedTask;
        // The editor sends what changed (a range and its new text), version after version: each is applied to the
        // text in turn, one that comes early waiting for the ones before it.
        int version;
        lock (doc)
        {
            doc.Waiting[id.GetProperty("version").GetInt32()] = p.GetProperty("contentChanges").Clone();
            // Ten waiting for one that never came: the editor skipped a number; go on in order.
            if (doc.Waiting.Count > 10 && !doc.Waiting.ContainsKey(doc.Version + 1)) doc.Version = doc.Waiting.Keys.First() - 1;
            while (doc.Waiting.Remove(doc.Version + 1, out var changes))
            {
                doc.Text = Apply(doc.Text, changes);
                doc.Version++;
            }
            doc.Waiting.Keys.Where(v => v <= doc.Version).ToList().ForEach(v => doc.Waiting.Remove(v));
            version = doc.Version;
        }
        return Update(doc, version);
    }

    /// <summary>The changes of one version applied to the text: each a range (lines and UTF-16 columns) and its new text, or the whole text.</summary>
    public static string Apply(string text, JsonElement changes)
    {
        foreach (var change in changes.EnumerateArray())
        {
            var replacement = change.GetProperty("text").GetString()!;
            if (!change.TryGetProperty("range", out var range)) { text = replacement; continue; }
            var source = new SourceText(text);
            int At(JsonElement p) => source.GetPosition(new LinePosition(p.GetProperty("line").GetInt32(), p.GetProperty("character").GetInt32()));
            var (start, end) = (At(range.GetProperty("start")), At(range.GetProperty("end")));
            text = string.Concat(text.AsSpan(0, start), replacement, text.AsSpan(Math.Max(start, end)));
        }
        return text;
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
    /// The kind a key steps to from the kind word on <c>line</c> (a `slide` or `panel` line), along the
    /// kinds in the language's order (a panel's: those a panel can be). <c>by</c> is <c>kind</c>
    /// (Ctrl+Shift+Up/Down: the next or previous kind, across categories) or <c>category</c>
    /// (Ctrl+Shift+PgUp/PgDn: the head of the next category; back, the head of this one, or of the one
    /// before when already there). The list has ends: past them there is no kind, and the answer says
    /// which end. Every kind reads the same content, so a step changes only how it is drawn. Answers
    /// also the word it was computed from (the client checks it is still there).
    /// </summary>
    [JsonRpcMethod("kakiwari/nextKind")]
    public object NextKind(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c)
            return new { };
        var lineText = LineText(c.Tree.Text, p.GetProperty("line").GetInt32());
        var m = System.Text.RegularExpressions.Regex.Match(lineText, @"^\s*(slide|panel) +(\S+)");
        if (!m.Success || Spec.Kind(m.Groups[2].Value) is not { } current) return new { };
        var list = Spec.Kinds.Where(k => m.Groups[1].Value == "slide" || k.Panel).ToList();
        var at = list.IndexOf(current);
        if (at < 0) return new { };
        var forward = p.GetProperty("step").GetInt32() > 0;
        var byCategory = p.TryGetProperty("by", out var by) && by.GetString() == "category";

        int target;
        if (!byCategory) target = at + (forward ? 1 : -1);
        else if (forward) target = list.FindIndex(at, k => k.Category != current.Category);
        else
        {
            var head = list.FindIndex(k => k.Category == current.Category);
            target = head < at ? head : head == 0 ? -1 : list.FindIndex(k => k.Category == list[head - 1].Category);
        }
        return target >= 0 && target < list.Count
            ? new { kind = list[target].Id, from = current.Id }
            : new { end = forward ? "last" : "first", from = current.Id };
    }

    /// <summary>The presets the editor offers over a `colors` line, with what each looks like.</summary>
    [JsonRpcMethod("kakiwari/presets")]
    public object Presets(JsonElement _) => Hues.Names.Select(n => new { name = n, description = _words[Hues.Describe(n)] }).ToArray();

    /// <summary>A preset's `colors` block as a new deck takes it (under the brief's `theme`): its lines, `colors` first.</summary>
    [JsonRpcMethod("kakiwari/presetLines")]
    public object PresetLines(JsonElement p)
    {
        var name = p.TryGetProperty("name", out var n) ? n.GetString() ?? "paper" : "paper";
        return ColorsEditor.Preset("deck d\n  theme plain\n    colors\n", 2, name) is var (_, _, text) ? new { text = "    colors\n" + text } : new { text = "" };
    }

    /// <summary>A preset written into the `colors` block on <c>line</c>: the lines to replace and the new text.</summary>
    [JsonRpcMethod("kakiwari/preset")]
    public async Task<object> Preset(JsonElement p)
    {
        await _gate.WaitAsync();   // after the last edit is in
        try
        {
            if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c) return new { };
            return ColorsEditor.Preset(c.Tree.Text.Text, p.GetProperty("line").GetInt32(), p.GetProperty("name").GetString() ?? "") is var (start, end, text)
                ? new { start, end, text, version = doc.Version } : new { };
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Ctrl+Shift+Down/Up on a `colors` line: the next or previous preset written into the block (the fixed lines
    /// kept), with ends; a block changed by hand goes to its nearest preset first.
    /// </summary>
    /// <summary>The preset themes, in the order Ctrl+Shift+Up/Down steps through them, each with what it is for.</summary>
    [JsonRpcMethod("kakiwari/themes")]
    public object Themes(JsonElement _) =>
        Looks.Names.Select(n => Looks.Get(n)!).Select(l => new { name = l.Name, description = _words[l.Description], palette = l.Palette }).ToList();

    [JsonRpcMethod("kakiwari/stepPreset")]
    public async Task<object> StepPreset(JsonElement p)
    {
        await _gate.WaitAsync();   // after the last edit is in
        try
        {
            if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c) return new { };
            var (name, edit, end) = ColorsEditor.StepPreset(c.Tree.Text.Text, p.GetProperty("line").GetInt32(), p.GetProperty("step").GetInt32(), Unwritten(c));
            return end is not null ? new { end, name = ColorsEditor.PresetOf(c.Tree.Text.Text, p.GetProperty("line").GetInt32(), Unwritten(c)).Name }
                : edit is var (start, stop, text) ? new { name, start, end = stop, text, version = doc.Version, place = Hues.Names.ToList().IndexOf(name!) + 1, of = Hues.Names.Count }
                : new { };
        }
        finally { _gate.Release(); }
    }

    /// <summary>After a color in a `colors` block was changed by hand: the block with the others (not `@fixed`) made to go with it.</summary>
    [JsonRpcMethod("kakiwari/adjustColors")]
    public async Task<object> AdjustColors(JsonElement p)
    {
        await _gate.WaitAsync();   // after the edit that changed the color is in
        try
        {
            if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c) return new { };
            return ColorsEditor.Adjust(c.Tree.Text.Text, p.GetProperty("line").GetInt32()) is var (start, end, text)
                ? new { start, end, text, version = doc.Version } : new { };
        }
        finally { _gate.Release(); }
    }

    /// <summary>Every `#RRGGBB` in the deck, for the editor's color squares and picker.</summary>
    [JsonRpcMethod("textDocument/documentColor")]
    public object DocumentColor(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("textDocument").GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c) return Array.Empty<object>();
        var text = c.Tree.Text;
        return System.Text.RegularExpressions.Regex.Matches(text.Text, @"#[0-9A-Fa-f]{6}\b")
            .Select(m => (m, ok: Rgb.TryParse(m.Value, out var rgb), rgb)).Where(t => t.ok)
            .Select(t => new { range = Range(text, new TextSpan(t.m.Index, t.m.Length)), color = new { red = t.rgb.R / 255.0, green = t.rgb.G / 255.0, blue = t.rgb.B / 255.0, alpha = 1.0 } })
            .ToArray();
    }

    /// <summary>A color picked in the editor, written as Kakiwari writes colors.</summary>
    [JsonRpcMethod("textDocument/colorPresentation")]
    public object ColorPresentation(JsonElement p)
    {
        var color = p.GetProperty("color");
        byte B(string k) => (byte)Math.Round(Math.Clamp(color.GetProperty(k).GetDouble(), 0, 1) * 255);
        return new[] { new { label = new Rgb(B("red"), B("green"), B("blue")).Hex } };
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
        if (index < 0 || index >= c.Deck.Slides.Count || !c.Deck.Slides[index].Kind.Panel) return Array.Empty<object>();

        var slide = c.Deck.Slides[index];
        var kindToken = slide.Node.TokenOf(SyntaxKind.ValueToken)!;
        var kindSpan = new TextSpan(kindToken.Span.Start, slide.Kind.Id.Length);
        var text = c.Tree.Text.Text;
        var result = new List<object>();
        var kinds = Spec.GalleryKinds.Contains(slide.Kind.Id) ? Spec.GalleryKinds : Spec.GalleryKinds.Prepend(slide.Kind.Id);
        foreach (var kind in kinds)
        {
            var changed = kind == slide.Kind.Id
                ? c
                : Compilation.Create(text[..kindSpan.Start] + kind + text[kindSpan.End..], doc.Path, c);
            var layout = changed.Slides[index];
            result.Add(new
            {
                kind,
                category = Spec.Kind(kind)!.Category,
                current = kind == slide.Kind.Id,
                svg = SvgRenderer.Render(layout, changed.Fonts),
                errors = changed.Diagnostics.Count(d => d.Severity == Severity.Error && slide.Node.FullSpan.Contains(d.Span.Start)),
                warnings = layout.Diagnostics.Count(d => d.Severity == Severity.Warning),
            });
        }
        return result;
    }

    /// <summary>Writes the deck as <c>format</c> (pptx, html, pdf) beside it, or at <c>path</c>; answers where, or why not.</summary>
    /// <summary>The deck as the one HTML file the player is (what "Present" serves to the browser), after the edit being compiled.</summary>
    [JsonRpcMethod("kakiwari/html")]
    public async Task<object> Html(JsonElement p)
    {
        await _gate.WaitAsync();
        try
        {
            if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c)
                return new { error = "The deck is not open." };
            return new { html = HtmlWriter.Write(c), pages = c.Presented.Select(s => s.Index).ToArray() };
        }
        finally
        {
            _gate.Release();
        }
    }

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
            ? new { path = target, slides = format switch { "pptx" => c.Slides.Count, "pdf" => c.Printed.Count, _ => c.Presented.Count }, errors = c.Diagnostics.Count(d => d.Severity == Severity.Error) }
            : (object)new { error = message };
    }

    /// <param name="version">The version this text is; when a later one has come in while this one waited, it is skipped.</param>
    /// <summary>
    /// How long typing must pause before the findings and the preview follow it: as long as the last few
    /// keystrokes took to compile and send (their median of five), at least 20 ms and at most 100 ms. Waiting
    /// less than the work takes would start work that the next keystroke makes old; waiting longer only
    /// keeps the preview behind. Until three keystrokes have been measured, 100 ms.
    /// </summary>
    public static TimeSpan Pause(IReadOnlyCollection<double> recent)
    {
        if (recent.Count < 3) return TimeSpan.FromMilliseconds(100);
        var sorted = recent.Order().ToArray();
        return TimeSpan.FromMilliseconds(Math.Clamp(sorted[sorted.Length / 2], 20, 100));
    }

    private static TimeSpan Pause(Document doc)
    {
        lock (doc.Recent) return Pause([.. doc.Recent]);
    }

    private async Task Update(Document doc, int? version = null)
    {
        // A keystroke: wait for a pause; typed on in the meantime, the newer keystroke will do it.
        if (version is not null)
        {
            await Task.Delay(Pause(doc));
            if (version != doc.Version) return;
        }
        await _gate.WaitAsync();
        try
        {
            if (version is { } v && v != doc.Version) return;
            var work = Stopwatch.StartNew();
            var compilation = doc.Compilation;
            var ms = doc.CompileMs;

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
            if (version is not null)
                lock (doc.Recent)
                {
                    doc.Recent.Enqueue(work.Elapsed.TotalMilliseconds);
                    while (doc.Recent.Count > 5) doc.Recent.Dequeue();
                }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// The slide's <c>@todo</c> notes, each pinned to the block written just before it (the block whose
    /// source starts last before the mark), or to the top right corner when no block is drawn for it.
    /// </summary>
    public static List<object> Todos(Compilation compilation, Kakiwari.Language.Slide slide, SlideLayout layout)
    {
        var todos = new List<object>();
        foreach (var d in compilation.Diagnostics.Where(d => d.Code == "KW212" && slide.Node.Span.Contains(d.Span.Start)))
        {
            var text = d.Message.StartsWith("To do: ", StringComparison.Ordinal) ? d.Message["To do: ".Length..] : "@todo";
            var near = layout.Regions.Where(r => r.Span.Start <= d.Span.Start).OrderBy(r => r.Span.Start).LastOrDefault();
            var (x, y) = near.W > 0 ? (near.X / SlideLayout.Width, near.Y / SlideLayout.Height) : (0.75, 0.02);
            var at = compilation.Tree.Text.GetLinePosition(d.Span.Start);
            todos.Add(new { text, x, y, line = at.Line, character = at.Character });
        }
        return todos;
    }

    /// <summary>
    /// A click in the preview, in fractions of slide <c>slide</c> (0-based): the line and column of what it lands on
    /// (a block of text, a shape by its outline, an item), or nothing, for the slide's own first line.
    /// </summary>
    [JsonRpcMethod("kakiwari/hit")]
    public object Hit(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("uri").GetString()!, out var doc) || doc.Compilation is not { } c) return new { };
        var index = p.GetProperty("slide").GetInt32();
        if (index < 0 || index >= c.Slides.Count) return new { };
        var span = c.Slides[index].SourceAt((float)(p.GetProperty("x").GetDouble() * SlideLayout.Width), (float)(p.GetProperty("y").GetDouble() * SlideLayout.Height));
        if (span is not { } at) return new { };
        var position = c.Tree.Text.GetLinePosition(at.Start);
        return new { line = position.Line, character = position.Character };
    }

    /// <summary>The quick fixes of the findings in the range: each a change in the finding's span, found by its pattern.</summary>
    [JsonRpcMethod("textDocument/codeAction")]
    public object[] CodeAction(JsonElement p)
    {
        if (!_documents.TryGetValue(p.GetProperty("textDocument").GetProperty("uri").GetString()!, out var doc)) return [];
        var c = doc.Compilation;
        var source = c.Tree.Text;
        var range = p.GetProperty("range");
        int At(JsonElement e) => source.GetPosition(new LinePosition(e.GetProperty("line").GetInt32(), e.GetProperty("character").GetInt32()));
        var (from, to) = (At(range.GetProperty("start")), At(range.GetProperty("end")));
        return [.. Actions(c, from, to, doc.Uri)];
    }

    public static IEnumerable<object> Actions(Compilation c, int from, int to, string uri)
    {
        var source = c.Tree.Text;
        foreach (var d in c.Diagnostics.Where(d => d.Fixes.Count > 0 && d.Span.Start <= to && d.Span.End >= from))
        {
            var preferred = true;
            foreach (var fix in d.Fixes)
            {
                var from0 = Math.Max(0, d.Span.Start - fix.Before);
                var text = source.Text[from0..Math.Min(source.Text.Length, d.Span.End + fix.After)];
                var match = System.Text.RegularExpressions.Regex.Match(text, fix.Pattern);
                if (!match.Success) continue;
                var span = new TextSpan(from0 + match.Index, match.Length);
                yield return new
                {
                    title = fix.Title,
                    kind = "quickfix",
                    isPreferred = preferred,
                    diagnostics = new[] { new { range = Range(source, d.Span), code = d.Code, source = "kakiwari", message = d.Message } },
                    edit = new { changes = new Dictionary<string, object[]> { [uri] = [new { range = Range(source, span), newText = match.Result(fix.Replacement) }] } },
                };
                preferred = false;
            }
        }
    }

    private Task SendPreview(Document doc, Compilation compilation, int laidOut, double ms)
    {
        var source = compilation.Tree.Text;
        var slides = new List<object>();
        var painting = new Dictionary<(Kakiwari.Syntax.GreenNode, int), string>();
        for (var i = 0; i < compilation.Slides.Count; i++)
        {
            var layout = compilation.Slides[i];
            var slide = compilation.Deck.Slides[i];
            var key = (slide.Green, layout.PageNumber);
            var svg = !layout.Fresh && doc.Painted.TryGetValue(key, out var painted) ? painted : SvgRenderer.Render(layout, compilation.Fonts);
            painting[key] = svg;
            var changed = i >= doc.Sent.Count || doc.Sent[i] != svg;
            if (i < doc.Sent.Count) doc.Sent[i] = svg; else doc.Sent.Add(svg);

            var span = slide.Node.Span;
            // The slide's errors and warnings, where they are: a click on a count goes to them in the editor.
            var problems = compilation.Diagnostics
                .Where(d => d.Severity != Severity.Info && d.Span.Start >= span.Start && d.Span.Start < span.End)
                .OrderBy(d => d.Span.Start)
                .Select(d => (d.Severity, At: source.GetLinePosition(d.Span.Start)))
                .Select(d => new { severity = d.Severity == Severity.Error ? "error" : "warning", line = d.At.Line, character = d.At.Character })
                .ToList();
            slides.Add(new
            {
                index = i,
                kind = slide.Kind.Id,
                switchable = slide.Kind.Panel,
                skipped = layout.Skipped,
                handout = layout.Handout,
                svg = changed ? svg : null,
                startLine = source.GetLinePosition(span.Start).Line,
                endLine = source.GetLinePosition(span.End).Line,
                errors = problems.Count(d => d.severity == "error"),
                warnings = problems.Count(d => d.severity == "warning"),
                problems,
                // Overlays, in fractions of the slide: the click each part of a built slide comes at, and the @todo notes.
                parts = layout.Parts.Select(p => new { step = p.Step, x = p.X / SlideLayout.Width, y = p.Y / SlideLayout.Height, w = p.W / SlideLayout.Width, h = p.H / SlideLayout.Height }),
                todos = Todos(compilation, slide, layout),
            });
        }
        if (doc.Sent.Count > compilation.Slides.Count) doc.Sent.RemoveRange(compilation.Slides.Count, doc.Sent.Count - compilation.Slides.Count);
        doc.Painted = painting;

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
        // A kind is `category/name`: the item replaces the whole word typed so far, which VS Code would cut at the slash.
        TextSpan? kindWord = null;
        var parentLine = ParentLine(text, lp.Line);
        if (indent > 0 && words.Length >= 3 && (words[^1] == "" || words[^1].StartsWith('@')) && ParentWord(text, lp.Line) == "colors")
        {
            // At the end of a line of `colors`: the one mark it takes.
            items = [("@fixed", _words["**@fixed** — keep this color as written: a preset chosen, or another color changed, remakes the others but not this one."])];
            kindWord = new TextSpan(position - words[^1].Length, words[^1].Length);
        }
        else if (words.Length > 1 && words[^1].StartsWith('@'))
        {
            // A mark at the end of a line: the item replaces the whole `@word` typed so far.
            items = Spec.Marks.Select(m => ("@" + m.Name + (m.TakesArg ? "()" : ""), $"**@{m.Name}** — {m.Doc}\n\n`{m.Example}`"));
            kindWord = new TextSpan(position - words[^1].Length, words[^1].Length);
        }
        else if (indent > 0 && words[0] == "panel" && words.Length == 2 && Header(text, lp.Line) is ("slide", "layout/split", 1))
        {
            items = Spec.PanelKinds.Select(n => (n, KindDoc(Spec.Kind(n)!)));
            kindWord = new TextSpan(position - words[1].Length, words[1].Length);
        }
        else if (indent > 0 && typingFirstWord && parentLine is { } pl && pl.StartsWith("panel ", StringComparison.Ordinal)
                 && Spec.Kind(pl.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? "") is { } panelKind)
        {
            // Inside a panel: the words of the panel's kind, as on a slide of that kind.
            items = SlideWords(panelKind);
        }
        else if (indent == 0)
        {
            if (typingFirstWord) items = Spec.TopLevel.Select(k => (k.Key, k.Value));
            else if (words[0] == "slide" && words.Length == 2)
            {
                items = Spec.Kinds.Select(k => (k.Id, KindDoc(k)));
                kindWord = new TextSpan(position - words[1].Length, words[1].Length);
            }
        }
        else if (indent > 0 && Ancestors(text, lp.Line) is [var parent, ..var above] && (parent == "theme" || above.Contains("theme")))
        {
            // A theme's lines, the same under the brief's `theme` and a theme file's: its fields, their values, and under
            // `colors` and `fonts` their roles.
            if (parent == "theme" && typingFirstWord) items = Spec.ThemeFields.Select(f => (f.Name, f.Doc));
            else if (parent == "theme" && words.Length == 2)
                items = words[0] switch
                {
                    "motion" => Motion.All.Select(m => (m.Name, m.Doc)),
                    "section-label" => new[] { ("on", "Show the section above each headline."), ("off", "Do not.") },
                    "headline" => new[] { ("top", "Over the content (the default)."), ("side", "In a column at the frame's left: `headline side 520`.") },
                    _ => [],
                };
            else if (typingFirstWord && above.FirstOrDefault() == "theme")
                items = parent switch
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
                    "slide" when Spec.Kind(headerValue) is { } kind => SlideWords(kind),
                    _ => [],
                };
            }
            else if (words.Length == 2)
            {
                items = words[0] switch
                {
                    "motion" => Motion.All.Select(m => (m.Name, m.Doc)),
                    "section-label" => new[] { ("on", "Show the section above each headline."), ("off", "Do not.") },
                    "fit" => Spec.Fits.Select(f => (f, f == "cover" ? "Fill the space; crop what overflows." : "Show all of the picture.")),
                    "focus" => Spec.Focuses.Select(f => (f, "What to keep when the picture is cropped.")),
                    "side" => new[] { ("left", "The picture on the left."), ("right", "The picture on the right.") },
                    "direction" => new[] { ("right", "Arrows run left to right."), ("down", "Arrows run top to bottom.") },
                    "tone" => Spec.Tones.Select(t => (t, "A tone.")),
                    "theme" when headerWord == "deck" => Looks.Names.Select(n => Looks.Get(n)!)
                        .Select(l => (l.Name, _words[l.Description] + _words.Format(" Palette: `{0}`.", l.Palette))),
                    _ => [],
                };
            }
        }

        // A word that takes one of a few values (`theme`, `motion`, `tone` …) is put in with its space, and the
        // values are offered at once.
        var chained = typingFirstWord && indent > 0;
        return items.Select((i, n) => new
        {
            label = i.Label,
            kind = 14, // keyword
            documentation = new { kind = "markdown", value = i.Doc },
            sortText = n.ToString("D3"),
            insertText = chained && TakesAValue.Contains(i.Label) ? i.Label + " " : null,
            command = chained && TakesAValue.Contains(i.Label) ? new { title = "", command = "editor.action.triggerSuggest" } : null,
            textEdit = kindWord is { } w ? new { range = Range(text, w), newText = i.Label } : null,
        }).ToArray();
    }

    /// <summary>The words whose value is one of a few the completion offers.</summary>
    private static readonly HashSet<string> TakesAValue = ["theme", "motion", "section-label", "fit", "focus", "side", "direction", "tone"];

    /// <summary>The words a slide of this kind takes: its fields, and `edge` where it draws arrows.</summary>
    private static IEnumerable<(string, string)> SlideWords(KindSpec kind) =>
        Spec.FieldsOf(kind).Select(f => (f.Name, f.Doc))
            .Concat(kind.Draws(Shows.Edges) ? [("edge", "`edge <name> -> <name> [label]`: an arrow between two named items.")] : []);

    private static string KindDoc(KindSpec kind) =>
        $"**{kind.Id}** — {kind.Doc}" + (kind.ItemDoc is null ? "" : $"\n\nItems: {kind.ItemDoc}") + $"\n\n```kakiwari\n{kind.Example}\n```";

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
                : AllFields().FirstOrDefault(f => f.Name == token.Text)?.Doc;
        }
        else if (token.Kind == SyntaxKind.ValueToken && token.Parent.TokenOf(SyntaxKind.KeywordToken)?.Text is "slide" or "panel")
        {
            var kind = Spec.Kind(token.Text.Split(' ')[0]);
            if (kind is not null) markdown = KindDoc(kind);
        }

        return markdown is null ? null : new { contents = new { kind = "markdown", value = markdown }, range = Range(tree.Text, token.Span) };
    }

    /// <summary>The outline is the story: sections, and under each the slides with their points.</summary>
    /// <summary>
    /// Above each <c>slide</c> line, its page in the talk: the number printed on it, out of the pages
    /// presented. A slide marked <c>@skip</c> has no page and says so. Above each <c>section</c> line, the
    /// section's number, pages, slides and share of the deck's time.
    /// </summary>
    [JsonRpcMethod("textDocument/codeLens")]
    public async Task<object> CodeLens(JsonElement p)
    {
        var uri = p.GetProperty("textDocument").GetProperty("uri").GetString()!;
        await _gate.WaitAsync();   // after the edit being compiled, so the numbers are the new ones
        try
        {
            if (!_documents.TryGetValue(uri, out var doc) || doc.Compilation is not { } c) return Array.Empty<object>();
            var text = c.Tree.Text;
            // Pages as numbered: the talk and the handout slides (which are pages of the PDF).
            var pages = c.Printed.Count;
            var page = 0;
            var lenses = new List<object>();
            var pageOf = new Dictionary<Slide, int>();
            foreach (var slide in c.Deck.Slides)
            {
                if (slide.Handout || !slide.Skipped) pageOf[slide] = ++page;
                var title = slide.Handout ? $"p. {page} / {pages} · " + _words["handout only · not presented"]
                    : slide.Skipped ? _words["skipped · not presented"]
                    : $"p. {page} / {pages}";
                lenses.Add(new { range = Range(text, slide.HeaderSpan), command = new { title, command = "" } });
            }
            // Over each `section` line: its number, the pages it runs over, the slides it presents and, with the
            // deck's `time`, its share of the minutes (the player's pace: the same time for every slide).
            var presentedAll = c.Deck.Slides.Count(s => !s.Skipped);
            foreach (var section in c.Deck.Sections)
            {
                var own = c.Deck.Slides.Where(s => s.Section == section).ToList();
                var numbered = own.Where(pageOf.ContainsKey).Select(s => pageOf[s]).ToList();
                var presented = own.Count(s => !s.Skipped);
                var parts = new List<string> { _words.Format("Section {0}", section.Ordinal) };
                if (numbered.Count > 0) parts.Add(numbered.Count == 1 ? $"p. {numbered[0]}" : $"pp. {numbered.Min()}–{numbered.Max()}");
                parts.Add(presented == 0 ? _words["no slides presented"] : presented == 1 ? _words.Format("{0} slide", 1) : _words.Format("{0} slides", presented));
                if (c.Deck.Minutes is { } minutes && presented > 0)
                {
                    var share = (double)minutes * presented / presentedAll;
                    parts.Add(share < 1 ? _words["under a minute"] : _words.Format("about {0} min", (int)Math.Round(share, MidpointRounding.AwayFromZero)));
                }
                lenses.Add(new { range = Range(text, new TextSpan(section.Span.Start, 0)), command = new { title = string.Join(" · ", parts), command = "" } });
            }
            // Over the brief's `theme` line: the theme, what it is for, and how to change it.
            if (c.Deck.Brief.TryGetValue("theme", out var themeValue) && Looks.Get(themeValue.Plain.Trim()) is { } look)
            {
                var line = text.GetLinePosition(themeValue.Span.Start).Line;
                var colorsWin = c.Deck.ColorsWritten ? _words[" (its colors: the deck's `colors`)"] : "";
                lenses.Add(new
                {
                    range = Range(text, new TextSpan(text.LineStart(line), 0)),
                    command = new
                    {
                        title = _words.Format("Theme: {0}{1} · Ctrl+Shift+↑/↓ to change · choose…", look.Name, colorsWin),
                        command = "kakiwari.chooseTheme",
                        arguments = new object[] { uri, line },
                    },
                });
            }
            // Over each `colors` line: choose a preset, which writes every role (the `@fixed` lines kept).
            foreach (var line in ColorsEditor.Blocks(text.Text))
            {
                var at = text.LineStart(line);
                lenses.Add(new
                {
                    range = Range(text, new TextSpan(at, 0)),
                    command = new { title = PresetTitle(text.Text, line, Unwritten(c)), command = "kakiwari.choosePreset", arguments = new object[] { uri, line } },
                });
            }
            return lenses;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>What the CodeLens over a `colors` line says: the preset it is (or is nearest) and how to change it.</summary>
    /// <summary>The palette a deck has where its `colors` say nothing: its theme's (`paper` for `plain`).</summary>
    private static string Unwritten(Compilation c) => Looks.Get(c.Deck.Theme.Look)?.Palette ?? "paper";

    private string PresetTitle(string text, int line, string unwritten)
    {
        var (name, exact) = ColorsEditor.PresetOf(text, line, unwritten);
        return exact
            ? _words.Format("Colors: {0} · Ctrl+Shift+↑/↓ to change · choose…", name)
            : _words.Format("Colors: adjusted, nearest {0} · Ctrl+Shift+↑/↓ to a preset · choose…", name);
    }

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
                "cover" => s.Field("point")?.Plain ?? c.Deck.Title,
                "divider" => s.Section?.Title,
                _ => s.Field("point")?.Plain,
            } ?? "";
            return new
            {
                name = $"{s.Index + 1}. {label.Replace('\n', ' ')}",
                detail = s.Kind.Id,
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
        Spec.DeckFields.Concat(Spec.SectionFields).Concat(Spec.AllSlideFields);

    private static int Depth(SyntaxNode node)
    {
        var depth = 0;
        for (var n = node.Parent; n is not null && n.Kind != SyntaxKind.Document; n = n.Parent) depth++;
        return depth;
    }

    /// <summary>The first words of the lines a line stands under, the nearest first (`colors`, `theme`, `deck`).</summary>
    private static List<string> Ancestors(SourceText text, int line)
    {
        var found = new List<string>();
        var current = LineText(text, line);
        var nearest = current.Length - current.TrimStart().Length;
        for (var l = line - 1; l >= 0 && nearest > 0; l--)
        {
            var t = LineText(text, l);
            if (t.Trim().Length == 0 || t.TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
            var i = t.Length - t.TrimStart().Length;
            if (i < nearest) { found.Add(t.Trim().Split(' ')[0]); nearest = i; }
        }
        return found;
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

    /// <summary>
    /// The file a URI names. VS Code escapes the drive's colon (<c>file:///c%3A/decks/a.kwr</c>), which .NET
    /// reads as the path <c>/c:/decks/a.kwr</c>; the colon is unescaped first so the drive is a drive.
    /// </summary>
    internal static string PathOf(string uri)
    {
        var drive = System.Text.RegularExpressions.Regex.Replace(uri, "^(file:///[A-Za-z])%3[Aa]", "$1:");
        try { return new Uri(drive).LocalPath; }
        catch (UriFormatException) { return uri; }
    }
}
