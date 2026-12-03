using System.Globalization;
using Kakiwari.Syntax;

namespace Kakiwari.Language;

/// <summary>Reads a syntax tree into a <see cref="Deck"/>, reporting what does not make sense (KW2xx, KW4xx).</summary>
public sealed class Binder
{
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly Deck _deck = new();
    private readonly string? _baseDirectory;

    // The theme is composed once the whole file is read: look, then template, then inline theme, then accent.
    private (string Name, TextSpan Span)? _look;
    private (string Path, TextSpan Span)? _template;
    private (Rgb Color, TextSpan Span)? _accent;
    private readonly List<SyntaxNode> _themes = [];

    private Binder(string? baseDirectory) => _baseDirectory = baseDirectory;

    /// <param name="baseDirectory">Where relative paths (a template, a logo, an image) start; the deck's folder.</param>
    public static (Deck Deck, IReadOnlyList<Diagnostic> Diagnostics) Bind(SyntaxTree tree, string? baseDirectory = null)
    {
        var binder = new Binder(baseDirectory);
        binder.BindDocument(tree.Root);
        return (binder._deck, binder._diagnostics);
    }

    private void BindDocument(SyntaxNode root)
    {
        Section? section = null;
        var sawDeck = false;

        foreach (var line in root.ChildNodes())
        {
            if (line.Kind != SyntaxKind.KeywordLine)
            {
                _diagnostics.Add(Diagnostic.Error("KW201", "This line needs to stand under a `slide`.", line.Span));
                continue;
            }

            var keyword = line.TokenOf(SyntaxKind.KeywordToken)!;
            var value = line.TokenOf(SyntaxKind.ValueToken);
            switch (keyword.Text)
            {
                case "deck":
                    if (sawDeck) _diagnostics.Add(Diagnostic.Error("KW207", "A second `deck`.", keyword.Span, "One file is one deck."));
                    sawDeck = true;
                    BindDeck(line, keyword, value);
                    break;

                case "section":
                    section = new Section
                    {
                        Title = value?.Text ?? "",
                        Ordinal = _deck.Sections.Count + 1,
                        Span = line.Span,
                    };
                    if (value is null) _diagnostics.Add(Diagnostic.Error("KW202", "A section needs a title.", keyword.Span));
                    _deck.Sections.Add(section);
                    foreach (var child in line.ChildNodes())
                    {
                        if (FieldName(child) is ("story", _)) section.Story = ReadValue(child);
                        else ReportUnknown(child, Spec.SectionFields.Select(f => f.Name), "under a section");
                    }
                    break;

                case "slide":
                    BindSlide(line, keyword, value, section);
                    break;

                case "theme":
                    _themes.Add(line);
                    break;

                default:
                    var suggestion = Spec.Suggest(keyword.Text, Spec.TopLevel.Keys);
                    _diagnostics.Add(Diagnostic.Error("KW201", $"`{keyword.Text}` is not a word that starts a block.", keyword.Span,
                        suggestion is null ? "At the left edge: `deck`, `section`, `slide` or `theme`." : $"Did you mean `{suggestion}`?"));
                    break;
            }
        }

        ComposeTheme();
        CheckDeck(root, sawDeck);
    }

    // ---- the theme ------------------------------------------------------------------------------

    private void ComposeTheme()
    {
        var theme = Theme.Get(_look?.Name ?? "paper");
        TextSpan? colorsSpan = null;

        if (_template is var (templatePath, templateSpan))
        {
            var full = Path.GetFullPath(Path.Combine(_baseDirectory ?? ".", templatePath));
            if (!File.Exists(full))
            {
                _diagnostics.Add(Diagnostic.Error("KW209", $"No theme file at `{templatePath}`.", templateSpan, "The path is relative to the deck file."));
            }
            else
            {
                var tree = SyntaxTree.Parse(File.ReadAllText(full));
                var name = Path.GetFileName(full);
                // A finding inside the template is reported on the deck's `template` line, naming where in the template it is.
                void Report(Diagnostic d)
                {
                    var line = tree.Text.GetLinePosition(d.Span.Start).Line + 1;
                    _diagnostics.Add(d with { Message = $"{name}:{line}: {d.Message}", Span = templateSpan });
                }
                foreach (var d in tree.Diagnostics) Report(d);
                var themes = tree.Root.ChildNodes().Where(n => n.TokenOf(SyntaxKind.KeywordToken)?.Text == "theme").ToList();
                if (themes.Count == 0)
                    _diagnostics.Add(Diagnostic.Error("KW209", $"`{templatePath}` has no `theme` block.", templateSpan));
                foreach (var node in themes)
                    theme = ApplyTheme(node, Path.GetDirectoryName(full), theme, Report, templateSpan, ref colorsSpan);
            }
        }

        foreach (var node in _themes)
            theme = ApplyTheme(node, _baseDirectory, theme, _diagnostics.Add, null, ref colorsSpan);

        if (_accent is var (accent, accentSpan))
        {
            // What reads on the accent: the theme's own, or its text color if that reads better.
            var on = Rgb.Contrast(theme.OnAccent, accent) >= Rgb.Contrast(theme.Fg, accent) ? theme.OnAccent : theme.Fg;
            theme = theme with { Accent = accent, OnAccent = on };
            colorsSpan = accentSpan;
        }

        if (colorsSpan is { } span)
        {
            foreach (var (what, text, on, need) in theme.ContrastPairs())
            {
                var ratio = Rgb.Contrast(text, on);
                if (ratio < need)
                {
                    _diagnostics.Add(Diagnostic.Warning("KW205", $"{what} reads poorly: {text} on {on} is {ratio:0.0}:1, {need:0.0}:1 is the floor.", span,
                        text.Luminance > on.Luminance ? "Lighten the text color or darken the background." : "Darken the text color or lighten the background."));
                }
            }
        }

        _deck.Theme = theme;
    }

    private Theme ApplyTheme(SyntaxNode node, string? directory, Theme theme, Action<Diagnostic> report, TextSpan? external, ref TextSpan? colorsSpan)
    {
        foreach (var child in node.ChildNodes())
        {
            if (FieldName(child) is not ({ } name, { } nameToken) || Spec.ThemeFields.All(f => f.Name != name))
            {
                var token = child.ChildTokens().First();
                var suggestion = child.Kind == SyntaxKind.KeywordLine ? Spec.Suggest(token.Text, Spec.ThemeFields.Select(f => f.Name)) : null;
                report(Diagnostic.Error("KW201", $"`{token.Text}` does not belong in a theme.", token.Span,
                    suggestion is not null ? $"Did you mean `{suggestion}`?" : "Here: " + string.Join(", ", Spec.ThemeFields.Select(f => $"`{f.Name}`")) + "."));
                continue;
            }

            var value = child.TokenOf(SyntaxKind.ValueToken);
            var plain = value?.Text.Trim() ?? "";
            var valueSpan = value?.Span ?? nameToken.Span;
            switch (name)
            {
                case "base":
                    if (Spec.Looks.Contains(plain)) theme = theme.WithColorsOf(Theme.Get(plain));
                    else report(Diagnostic.Error("KW206", $"There is no look `{plain}`.", valueSpan, "Looks: " + string.Join(", ", Spec.Looks) + "."));
                    break;

                case "colors":
                    foreach (var (key, rest, span) in SubLines(child))
                    {
                        if (!Theme.ColorNames.Contains(key))
                        {
                            var s = Spec.Suggest(key, Theme.ColorNames);
                            report(Diagnostic.Error("KW201", $"There is no color `{key}`.", span,
                                s is not null ? $"Did you mean `{s}`?" : "Colors: " + string.Join(", ", Theme.ColorNames) + "."));
                        }
                        else if (Rgb.TryParse(rest, out var rgb))
                        {
                            theme = theme.WithColor(key, rgb);
                            colorsSpan ??= external ?? child.Span;
                        }
                        else report(Diagnostic.Error("KW205", $"`{key}` needs a color written `#RRGGBB`.", span));
                    }
                    break;

                case "fonts":
                    foreach (var (key, rest, span) in SubLines(child))
                    {
                        if (rest.Length == 0) report(Diagnostic.Error("KW202", $"`{key}` needs a family name.", span));
                        else if (key == "head") theme = theme with { HeadFamily = rest };
                        else if (key == "body") theme = theme with { BodyFamily = rest };
                        else if (key == "mono") theme = theme with { MonoFamily = rest };
                        else report(Diagnostic.Error("KW201", $"There is no font role `{key}`.", span, "Roles: head, body, mono."));
                    }
                    _deck.FontsSpan = external ?? child.Span;
                    break;

                case "logo" or "logo-inverse":
                    var logo = Path.GetFullPath(Path.Combine(directory ?? ".", plain));
                    if (File.Exists(logo)) theme = name == "logo" ? theme with { LogoPath = logo } : theme with { LogoInversePath = logo };
                    else report(Diagnostic.Error("KW209", $"No image at `{plain}`.", valueSpan, "The path is relative to the file the theme is in."));
                    break;

                case "footer":
                    theme = theme with { Footer = plain.Length > 0 ? plain : null };
                    break;

                case "section-label":
                    if (plain is "on" or "off") theme = theme with { SectionLabel = plain == "on" };
                    else report(Diagnostic.Error("KW206", "`section-label` is `on` or `off`.", valueSpan));
                    break;
            }
        }
        return theme;
    }

    /// <summary>The lines under a <c>colors</c> or <c>fonts</c> line, each split into its first word and the rest.</summary>
    private static IEnumerable<(string Key, string Value, TextSpan Span)> SubLines(SyntaxNode line)
    {
        foreach (var child in line.ChildNodes())
        {
            var token = child.ChildTokens().FirstOrDefault();
            if (token is null) continue;
            var parts = token.Text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            yield return (parts[0], parts.Length > 1 ? parts[1].Trim() : "", token.Span);
        }
    }

    private void BindDeck(SyntaxNode line, SyntaxToken keyword, SyntaxToken? value)
    {
        _deck.Title = value?.Text ?? "";
        _deck.TitleSpan = value?.Span ?? keyword.Span;

        foreach (var child in line.ChildNodes())
        {
            if (FieldName(child) is not ({ } name, { } nameToken) || Spec.DeckFields.All(f => f.Name != name))
            {
                ReportUnknown(child, Spec.DeckFields.Select(f => f.Name), "in the brief");
                continue;
            }

            var text = ReadValue(child);
            _deck.Brief[name] = text;
            var plain = text.Plain.Trim();
            switch (name)
            {
                case "look":
                    if (Spec.Looks.Contains(plain)) _look = (plain, text.Span);
                    else _diagnostics.Add(Diagnostic.Error("KW206", $"There is no look `{plain}`.", text.Span,
                        "Looks: " + string.Join(", ", Spec.Looks) + "."));
                    break;
                case "accent":
                    if (Rgb.TryParse(plain, out var rgb)) _accent = (rgb, text.Span);
                    else _diagnostics.Add(Diagnostic.Error("KW205", "An accent is written `#RRGGBB`.", text.Span));
                    break;
                case "template":
                    _template = (plain, text.Span);
                    break;
                case "time":
                    var digits = plain.TrimEnd('m', 'M', ' ');
                    if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes > 0) _deck.Minutes = minutes;
                    else _diagnostics.Add(Diagnostic.Error("KW205", "Time is written in minutes, as `10m`.", text.Span));
                    break;
                case "lang":
                    _deck.Lang = plain;
                    break;
            }
        }
    }

    private void BindSlide(SyntaxNode line, SyntaxToken keyword, SyntaxToken? value, Section? section)
    {
        var words = (value?.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kindName = words.Length > 0 ? words[0] : "";
        var kind = Spec.Kind(kindName);
        if (kind is null)
        {
            var suggestion = Spec.Suggest(kindName, Spec.Kinds.Select(k => k.Name));
            _diagnostics.Add(Diagnostic.Error("KW201",
                kindName.Length == 0 ? "A slide needs a kind." : $"There is no slide kind `{kindName}`.",
                value?.Span ?? keyword.Span,
                suggestion is not null ? $"Did you mean `{suggestion}`?" : "Kinds: " + string.Join(", ", Spec.Kinds.Select(k => k.Name)) + "."));
            return;
        }

        string? id = words.Skip(1).FirstOrDefault(w => w.StartsWith('#'))?[1..];
        var slide = new Slide { Kind = kind, Node = line, Id = id, Index = _deck.Slides.Count, Section = section };
        _deck.Slides.Add(slide);

        if (kind.Name == "divider" && section is null)
        {
            _diagnostics.Add(Diagnostic.Error("KW202", "A divider shows its section, and there is none above it.", slide.HeaderSpan,
                "Put a `section` line before it."));
        }

        BindContent(slide, line, kind, panel: false);
    }

    /// <summary>A slide's fields, items, bullets, rows and code; and the same for a panel of a `split` slide.</summary>
    private void BindContent(Slide slide, SyntaxNode line, KindSpec kind, bool panel)
    {
        var fields = Spec.FieldsOf(kind).ToList();
        foreach (var child in line.ChildNodes())
        {
            switch (child.Kind)
            {
                case SyntaxKind.KeywordLine:
                    var (name, nameToken) = FieldName(child);
                    if (kind.Name == "split" && name == "panel")
                    {
                        BindPanel(slide, child, nameToken!);
                        break;
                    }
                    // On a diagram the item word of any diagram is an item (a `card` stays a card under
                    // `slide cycle`): changing the kind never needs the items rewritten.
                    if (name == kind.Item || (Spec.TakesOutline(kind) && Spec.OutlineItemWords.Contains(name!) && fields.All(f => f.Name != name)))
                    {
                        var head = child.TokenOf(SyntaxKind.ValueToken) is { } h ? ParsePara(h.Text, h.Span) : new Para([], nameToken!.Span);
                        slide.Items.Add(kind.Name switch
                        {
                            "tree" => ReadNode(child, head),
                            "flow" => FlowNode(child, nameToken!),
                            "chart" => ChartSeries(child, head, slide),
                            _ => new Item(name!, head, ReadBody(child), child.Span),
                        });
                    }
                    else if (kind.Edges && name == "edge")
                    {
                        if (ReadEdge(child) is { } edge) slide.Edges.Add(edge);
                    }
                    else if (fields.Any(f => f.Name == name))
                    {
                        if (slide.Fields.ContainsKey(name!))
                            _diagnostics.Add(Diagnostic.Warning("KW208", $"`{name}` is given twice; the last one counts.", nameToken!.Span));
                        slide.Fields[name!] = ReadValue(child);
                    }
                    else
                    {
                        var allowed = fields.Select(f => f.Name).Concat(kind.Item is null ? [] : [kind.Item]);
                        ReportUnknown(child, allowed, $"on a `{kind.Name}` slide");
                    }
                    break;

                case SyntaxKind.BulletLine:
                    if (kind.Bullets) slide.Bullets.Add(BulletPara(child));
                    else if (Spec.TakesOutline(kind))
                    {
                        // The outline form, the same for every diagram: a bullet is an item, the lines
                        // under it its text (in a tree, the bullets under it its children). So the kind
                        // can be changed by one word and the content stays as it is.
                        var head = BulletPara(child) with { Bullet = false };
                        slide.Items.Add(kind.Name == "tree" ? ReadNode(child, head) : new Item(kind.Item!, head, ReadBody(child), child.Span));
                    }
                    else _diagnostics.Add(Diagnostic.Error("KW203", $"A `{kind.Name}` slide takes no bullets of its own.", child.Span,
                        kind.Item is not null ? $"Put the bullets under a `{kind.Item}`." : "Use `slide list`, or better `cards`."));
                    break;

                case SyntaxKind.TableRow:
                    if (kind.Table) slide.Rows.Add(SplitRow(child.ChildTokens().First()));
                    else _diagnostics.Add(Diagnostic.Error("KW203", $"A `{kind.Name}` slide takes no table rows.", child.Span, "Use `slide table`."));
                    break;

                case SyntaxKind.CodeBlock:
                    if (!kind.Code)
                    {
                        _diagnostics.Add(Diagnostic.Error("KW203", $"A `{kind.Name}` slide takes no code block.", child.Span, "Use `slide code`."));
                        break;
                    }
                    slide.Code = ReadCode(child);
                    break;
            }
        }

        if (kind.Edges) CheckEdges(slide);

        // A panel's point is optional: the split slide's own point is the headline.
        foreach (var f in kind.Fields.Where(f => f.Required && !(panel && f.Name == "point") && !slide.Fields.ContainsKey(f.Name)))
        {
            _diagnostics.Add(Diagnostic.Error("KW202", $"A `{kind.Name}` slide needs `{f.Name}`.", slide.HeaderSpan,
                f.Name == "point" ? "Write the one sentence this slide says: `point …`." : $"Add `{f.Name} …`."));
        }

        var count = kind.Name == "split" ? slide.Panels.Count : kind.Item is not null ? slide.Items.Count : kind.Bullets ? slide.Bullets.Count : -1;
        var what = kind.Item ?? "bullet";
        if (count >= 0 && count < kind.MinItems)
        {
            _diagnostics.Add(Diagnostic.Error("KW204", $"A `{kind.Name}` slide needs at least {kind.MinItems} `{what}`; it has {count}.", slide.HeaderSpan));
        }
        else if (count > kind.MaxItems && kind.MaxItems > 0)
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", $"A `{kind.Name}` slide holds {kind.MaxItems} `{what}` at most; it has {count}.", slide.HeaderSpan,
                "Split it into two slides, or merge items that say the same thing."));
        }
        if (kind.Table && slide.Rows.Count < 2)
        {
            _diagnostics.Add(Diagnostic.Error("KW204", "A table needs a header row and at least one row under it.", slide.HeaderSpan));
        }
        if (kind.Code && slide.Code is null)
        {
            _diagnostics.Add(Diagnostic.Error("KW204", "A code slide needs a ``` block.", slide.HeaderSpan));
        }
        if (kind.Name == "split" && slide.Field("widths") is { } widths)
        {
            var parts = widths.Plain.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != slide.Panels.Count || parts.Any(p => !float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || w <= 0))
            {
                _diagnostics.Add(Diagnostic.Error("KW206", $"`widths` takes one positive number per panel ({slide.Panels.Count}), as `60 40`.", widths.Span));
            }
        }
        foreach (var (field, allowed) in new[] { ("tone", Spec.Tones), ("fit", Spec.Fits), ("focus", Spec.Focuses), ("side", (IReadOnlyList<string>)["left", "right"]), ("direction", ["right", "down"]), ("type", ["column", "bar", "line"]) })
        {
            if (slide.Fields.TryGetValue(field, out var v) && !allowed.Contains(v.Plain.Trim()))
            {
                _diagnostics.Add(Diagnostic.Error("KW206", $"`{field}` cannot be `{v.Plain.Trim()}`.", v.Span,
                    $"`{field}` is one of: " + string.Join(", ", allowed) + "."));
            }
        }
    }

    private void CheckDeck(SyntaxNode root, bool sawDeck)
    {
        var start = new TextSpan(0, 0);
        if (!sawDeck && _deck.Slides.Count > 0)
        {
            _diagnostics.Add(Diagnostic.Warning("KW401", "There is no `deck` line, so no brief.", start,
                "Start with `deck <title>`, and under it `audience`, `goal` and `time`: they are what every slide is judged against."));
        }
        else if (sawDeck)
        {
            foreach (var name in new[] { "audience", "goal" })
            {
                if (!_deck.Brief.ContainsKey(name))
                    _diagnostics.Add(Diagnostic.Info("KW401", $"The brief has no `{name}`.", _deck.TitleSpan,
                        name == "goal" ? "Say what the audience should do after it; each point should serve that." : "Say who will see it."));
            }
        }

        if (_deck.Minutes is { } m && _deck.Slides.Count > m * 2)
        {
            _diagnostics.Add(Diagnostic.Warning("KW402", $"{_deck.Slides.Count} slides for {m} minutes: more than two a minute.",
                _deck.Brief["time"].Span, "Cut slides, or merge the ones that make the same point."));
        }

        foreach (var s in _deck.Sections.Where(s => s.Story is null))
        {
            _diagnostics.Add(Diagnostic.Info("KW403", $"Section \"{s.Title}\" has no story sentence.", s.Span,
                "Add `story …`: what this part of the talk establishes, in one sentence."));
        }

        CheckRhythm();
    }

    /// <summary>
    /// The deck as a sequence: the same idiom three times running reads as a list of slides, and a very
    /// long section loses the audience. Neither is wrong on any one slide, which is why no slide checks it.
    /// </summary>
    private void CheckRhythm()
    {
        var slides = _deck.Slides;
        // A split slide is as varied as its panels: it repeats only another split with the same panels.
        static string Look(Slide s) => s.Kind.Name == "split" ? "split(" + string.Join(",", s.Panels.Select(p => p.Kind.Name)) + ")" : s.Kind.Name;
        for (var i = 2; i < slides.Count; i++)
        {
            var kind = slides[i].Kind.Name;
            var look = Look(slides[i]);
            if (kind is "divider" or "cover" || Look(slides[i - 1]) != look || Look(slides[i - 2]) != look) continue;
            if (i >= 3 && Look(slides[i - 3]) == look) continue; // reported once per run
            _diagnostics.Add(Diagnostic.Warning("KW405", $"Three `{kind}` slides in a row ({i - 1}–{i + 1}).", slides[i].HeaderSpan,
                "Vary the idiom: make one of them a statement, a chart, a diagram or a picture, or merge two."));
        }

        foreach (var section in _deck.Sections)
        {
            var count = slides.Count(s => s.Section == section && s.Kind.Name != "divider");
            if (count > 6)
            {
                _diagnostics.Add(Diagnostic.Info("KW406", $"Section \"{section.Title}\" has {count} slides.", section.Span,
                    "Split it in two sections, or cut the slides that make the same point again."));
            }
        }
    }

    // ---- reading values -------------------------------------------------------------------------

    private static (string? Name, SyntaxToken? Token) FieldName(SyntaxNode line)
    {
        if (line.Kind != SyntaxKind.KeywordLine) return (null, null);
        var k = line.TokenOf(SyntaxKind.KeywordToken);
        return (k?.Text, k);
    }

    private void ReportUnknown(SyntaxNode child, IEnumerable<string> allowed, string where)
    {
        var list = allowed.ToList();
        if (child.Kind != SyntaxKind.KeywordLine)
        {
            _diagnostics.Add(Diagnostic.Error("KW203", $"This line does not belong {where}.", child.Span));
            return;
        }
        var token = child.TokenOf(SyntaxKind.KeywordToken)!;
        var suggestion = Spec.Suggest(token.Text, list);
        _diagnostics.Add(Diagnostic.Error("KW201", $"`{token.Text}` does not belong {where}.", token.Span,
            suggestion is not null ? $"Did you mean `{suggestion}`?" : "Here: " + string.Join(", ", list.Select(n => $"`{n}`")) + "."));
    }

    /// <summary>The value after the keyword, then each indented line as one more line.</summary>
    private static TextValue ReadValue(SyntaxNode line)
    {
        var lines = new List<Para>();
        if (line.TokenOf(SyntaxKind.ValueToken) is { } v) lines.Add(ParsePara(v.Text, v.Span));
        lines.AddRange(ReadBody(line));
        var span = lines.Count > 0 ? TextSpan.FromBounds(lines[0].Span.Start, lines[^1].Span.End) : line.Span;
        return new TextValue(lines, span);
    }

    private static List<Para> ReadBody(SyntaxNode line)
    {
        var body = new List<Para>();
        foreach (var child in line.ChildNodes())
        {
            if (child.Kind == SyntaxKind.BulletLine) body.Add(BulletPara(child));
            else if (child.Kind == SyntaxKind.CodeBlock)
            {
                var code = ReadCode(child);
                body.Add(new Para([], child.Span) { Code = code });
                continue;
            }
            else if (child.ChildTokens().FirstOrDefault() is { } t)
            {
                var image = ImageLine.Match(t.Text);
                body.Add(image.Success
                    ? new Para([new Inline(image.Groups["alt"].Value, InlineStyle.None)], t.Span) { ImagePath = image.Groups["src"].Value.Trim() }
                    : ParsePara(t.Text, t.Span));
            }
            body.AddRange(ReadBody(child));
        }
        return body;
    }

    /// <summary>
    /// A tree node: the lines under it that start with <c>node</c> are its children (nested to any
    /// depth by indentation), the other lines its text.
    /// </summary>
    private static Item ReadNode(SyntaxNode line, Para head)
    {
        var body = new List<Para>();
        var children = new List<Item>();
        foreach (var child in line.ChildNodes())
        {
            var token = child.ChildTokens().FirstOrDefault();
            if (token is null) continue;
            if (child.Kind == SyntaxKind.TextLine && (token.Text == "node" || token.Text.StartsWith("node ", StringComparison.Ordinal)))
            {
                var label = token.Text.Length > 5 ? token.Text[5..].TrimStart() : "";
                var start = token.Span.End - label.Length;
                children.Add(ReadNode(child, ParsePara(label, new TextSpan(start, label.Length))));
            }
            else if (child.Kind == SyntaxKind.BulletLine) children.Add(ReadNode(child, BulletPara(child) with { Bullet = false }));
            else body.Add(ParsePara(token.Text, token.Span));
        }
        return new Item("node", head, body, line.Span) { Children = children };
    }

    /// <summary>
    /// <c>series name</c> with a line per point under it: <c>label value</c>, the value the last word
    /// (a number, commas and a trailing % allowed). The series is kept on the slide for the layout.
    /// </summary>
    private Item ChartSeries(SyntaxNode line, Para name, Slide slide)
    {
        var points = new List<DataPoint>();
        foreach (var child in line.ChildNodes())
        {
            var token = child.ChildTokens().FirstOrDefault();
            if (token is null) continue;
            var text = token.Text.Trim();
            var cut = text.LastIndexOf(' ');
            var label = cut < 0 ? "" : text[..cut].Trim();
            var raw = (cut < 0 ? text : text[(cut + 1)..]).Replace(",", "").TrimEnd('%');
            if (cut < 0 || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                _diagnostics.Add(Diagnostic.Error("KW202", "A data point is written `label value`, the value a number.", token.Span,
                    "One point per line under the series: `2026 12.4`."));
                continue;
            }
            points.Add(new DataPoint(label, value, token.Span));
        }
        slide.Series.Add(new Series(name, points, line.Span));
        return new Item("series", name, [], line.Span);
    }

    /// <summary><c>node id label</c>: the first word names the node for <c>edge</c> lines, the rest is what it shows.</summary>
    private static Item FlowNode(SyntaxNode line, SyntaxToken keyword)
    {
        var value = line.TokenOf(SyntaxKind.ValueToken);
        if (value is null) return new Item("node", new Para([], keyword.Span), ReadBody(line), line.Span) { Id = "" };
        var text = value.Text;
        var space = text.IndexOf(' ');
        var id = space < 0 ? text : text[..space];
        var labelStart = space < 0 ? 0 : space + 1;
        while (labelStart < text.Length && labelStart > 0 && text[labelStart] == ' ') labelStart++;
        var label = space < 0
            ? ParsePara(id, value.Span)
            : ParsePara(text[labelStart..], new TextSpan(value.Span.Start + labelStart, text.Length - labelStart));
        return new Item("node", label, ReadBody(line), line.Span) { Id = id };
    }

    /// <summary><c>edge a -> b label</c>.</summary>
    private Edge? ReadEdge(SyntaxNode line)
    {
        var value = line.TokenOf(SyntaxKind.ValueToken);
        var match = value is null ? null : EdgeLine.Match(value.Text);
        if (value is null || match is null || !match.Success)
        {
            _diagnostics.Add(Diagnostic.Error("KW202", "An edge is written `edge a -> b`, with an optional label after it.",
                value?.Span ?? line.Span, "Name the two nodes by the first word of their `node` lines."));
            return null;
        }
        TextSpan Span(System.Text.RegularExpressions.Group g) => new(value.Span.Start + g.Index, g.Length);
        var label = match.Groups["label"].Success && match.Groups["label"].Length > 0
            ? ParsePara(match.Groups["label"].Value, Span(match.Groups["label"]))
            : null;
        return new Edge(match.Groups["from"].Value, match.Groups["to"].Value, label,
            Span(match.Groups["from"]), Span(match.Groups["to"]), line.Span);
    }

    private static readonly System.Text.RegularExpressions.Regex EdgeLine = new(@"^(?<from>\S+)\s*->\s*(?<to>\S+)(\s+(?<label>.+))?$");

    private void CheckEdges(Slide slide)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in slide.Items)
        {
            if (string.IsNullOrEmpty(node.Id))
                _diagnostics.Add(Diagnostic.Error("KW202", "A node needs a name: `node <name> <label>`.", node.Span));
            else if (!ids.Add(node.Id))
                _diagnostics.Add(Diagnostic.Error("KW207", $"Two nodes are named `{node.Id}`.", node.Head.Span, "Give each node its own first word."));
        }
        foreach (var edge in slide.Edges)
        {
            foreach (var (id, span) in new[] { (edge.From, edge.FromSpan), (edge.To, edge.ToSpan) })
            {
                if (ids.Contains(id)) continue;
                var suggestion = Spec.Suggest(id, ids);
                _diagnostics.Add(Diagnostic.Error("KW201", $"There is no node `{id}`.", span,
                    suggestion is not null ? $"Did you mean `{suggestion}`?" : "Nodes: " + string.Join(", ", ids.Select(i => $"`{i}`")) + "."));
            }
        }
    }

    private static readonly System.Text.RegularExpressions.Regex ImageLine = new(@"^!\[(?<alt>[^\]]*)\]\((?<src>[^)]+)\)$");

    /// <summary>
    /// <c>panel &lt;kind&gt;</c>: a part of a split slide, read exactly as a slide of that kind is read (the
    /// parser gives its lines the depth of a slide's lines). Its point, if any, is the panel's heading.
    /// </summary>
    private void BindPanel(Slide split, SyntaxNode line, SyntaxToken keyword)
    {
        var value = line.TokenOf(SyntaxKind.ValueToken);
        var name = value?.Text.Split(' ', 2)[0] ?? "";
        var kind = Spec.Kind(name);
        if (kind is null || !Spec.PanelKinds.Contains(kind.Name))
        {
            var suggestion = Spec.Suggest(name, Spec.PanelKinds);
            _diagnostics.Add(Diagnostic.Error("KW201",
                name.Length == 0 ? "A panel needs a kind: `panel venn`, `panel text`…" :
                kind is null ? $"There is no kind `{name}`." : $"A `{name}` cannot be a panel: it needs the whole slide.",
                value?.Span ?? keyword.Span,
                suggestion is not null && suggestion != name ? $"Did you mean `{suggestion}`?" : "Panels: " + string.Join(", ", Spec.PanelKinds) + "."));
            return;
        }
        var panel = new Slide { Kind = kind, Node = line, Index = split.Index, Section = split.Section };
        split.Panels.Add(panel);
        BindContent(panel, line, kind, panel: true);
    }

    /// <summary>A ``` block: its language (after the fence) and its lines, as written.</summary>
    private static CodeListing ReadCode(SyntaxNode block)
    {
        var tokens = block.ChildTokens().ToList();
        var lines = tokens.Where(t => t.Kind == SyntaxKind.CodeLineToken).ToList();
        return new CodeListing(tokens[0].Text.TrimStart('`').Trim(), lines.Select(t => t.Text).ToList(), lines.Select(t => t.Span).ToList(), block.Span);
    }

    private static Para BulletPara(SyntaxNode bullet)
    {
        var v = bullet.TokenOf(SyntaxKind.ValueToken);
        return v is null ? new Para([], bullet.Span, Bullet: true) : ParsePara(v.Text, v.Span) with { Bullet = true };
    }

    private static List<Para> SplitRow(SyntaxToken row)
    {
        var text = row.Text;
        var cells = new List<Para>();
        var start = text.StartsWith('|') ? 1 : 0;
        while (start < text.Length)
        {
            var bar = text.IndexOf('|', start);
            var end = bar < 0 ? text.Length : bar;
            var raw = text[start..end];
            var lead = raw.Length - raw.TrimStart().Length;
            var cell = raw.Trim();
            if (bar >= 0 || cell.Length > 0)
                cells.Add(ParsePara(cell, new TextSpan(row.Span.Start + start + lead, cell.Length)));
            if (bar < 0) break;
            start = bar + 1;
        }
        // A row written `| a | b |` ends with an empty cell after the last bar.
        if (cells.Count > 0 && cells[^1].Inlines.Count == 0 && text.EndsWith('|')) cells.RemoveAt(cells.Count - 1);
        return cells;
    }

    /// <summary><c>**strong**</c> and <c>`code`</c>; a marker with no partner is plain text.</summary>
    public static Para ParsePara(string text, TextSpan span)
    {
        var inlines = new List<Inline>();
        var plain = new System.Text.StringBuilder();
        var i = 0;

        void Flush()
        {
            if (plain.Length > 0) inlines.Add(new Inline(plain.ToString(), InlineStyle.None));
            plain.Clear();
        }

        while (i < text.Length)
        {
            if (text[i] == '`')
            {
                var close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    Flush();
                    inlines.Add(new Inline(text[(i + 1)..close], InlineStyle.Code));
                    i = close + 1;
                    continue;
                }
            }
            else if (text[i] == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    Flush();
                    inlines.Add(new Inline(text[(i + 2)..close], InlineStyle.Strong));
                    i = close + 2;
                    continue;
                }
            }
            plain.Append(text[i]);
            i++;
        }
        Flush();
        return new Para(inlines, span);
    }
}
