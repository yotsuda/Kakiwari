using System.Globalization;
using Kakiwari.Syntax;

namespace Kakiwari.Language;

/// <summary>Reads a syntax tree into a <see cref="Deck"/>, reporting what does not make sense (KW2xx, KW4xx).</summary>
public sealed class Binder
{
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly Deck _deck = new();

    public static (Deck Deck, IReadOnlyList<Diagnostic> Diagnostics) Bind(SyntaxTree tree)
    {
        var binder = new Binder();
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

                default:
                    var suggestion = Spec.Suggest(keyword.Text, Spec.TopLevel.Keys);
                    _diagnostics.Add(Diagnostic.Error("KW201", $"`{keyword.Text}` is not a word that starts a block.", keyword.Span,
                        suggestion is null ? "At the left edge: `deck`, `section` or `slide`." : $"Did you mean `{suggestion}`?"));
                    break;
            }
        }

        CheckDeck(root, sawDeck);
    }

    private void BindDeck(SyntaxNode line, SyntaxToken keyword, SyntaxToken? value)
    {
        _deck.Title = value?.Text ?? "";
        _deck.TitleSpan = value?.Span ?? keyword.Span;
        Rgb? accent = null;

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
                    if (Spec.Looks.Contains(plain)) _deck.Theme = Theme.Get(plain) with { };
                    else _diagnostics.Add(Diagnostic.Error("KW206", $"There is no look `{plain}`.", text.Span,
                        "Looks: " + string.Join(", ", Spec.Looks) + "."));
                    break;
                case "accent":
                    if (Rgb.TryParse(plain, out var rgb)) accent = rgb;
                    else _diagnostics.Add(Diagnostic.Error("KW205", "An accent is written `#RRGGBB`.", text.Span));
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

        if (accent is { } a)
        {
            _deck.Theme = _deck.Theme with { Accent = a };
            var t = _deck.Theme;
            var span = _deck.Brief["accent"].Span;
            var onBg = Rgb.Contrast(a, t.Bg);
            if (onBg < 3.0)
            {
                _diagnostics.Add(Diagnostic.Warning("KW205",
                    $"The accent {a} is hard to read on the background {t.Bg} ({onBg:0.0}:1; large text needs 3:1).", span,
                    a.Luminance > t.Bg.Luminance ? "Choose a darker accent." : "Choose a lighter accent."));
            }
            // What reads on the accent: the look's own, or its opposite if that reads better.
            var on = Rgb.Contrast(t.OnAccent, a) >= Rgb.Contrast(t.Fg, a) ? t.OnAccent : t.Fg;
            _deck.Theme = t with { OnAccent = on };
            if (Rgb.Contrast(on, a) < 4.5)
            {
                _diagnostics.Add(Diagnostic.Warning("KW205",
                    $"Text on the accent {a} reads poorly ({Rgb.Contrast(on, a):0.0}:1; 4.5:1 is the floor).", span,
                    "Move the accent further from mid-grey: darker or lighter."));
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

        var fields = Spec.FieldsOf(kind).ToList();
        foreach (var child in line.ChildNodes())
        {
            switch (child.Kind)
            {
                case SyntaxKind.KeywordLine:
                    var (name, nameToken) = FieldName(child);
                    if (name == kind.Item)
                    {
                        var head = child.TokenOf(SyntaxKind.ValueToken) is { } h ? ParsePara(h.Text, h.Span) : new Para([], nameToken!.Span);
                        slide.Items.Add(new Item(name!, head, ReadBody(child), child.Span));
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
                    var tokens = child.ChildTokens().ToList();
                    var code = tokens.Where(t => t.Kind == SyntaxKind.CodeLineToken).ToList();
                    slide.Code = new CodeListing(tokens[0].Text.TrimStart('`').Trim(),
                        code.Select(t => t.Text).ToList(), code.Select(t => t.Span).ToList(), child.Span);
                    break;
            }
        }

        foreach (var f in kind.Fields.Where(f => f.Required && !slide.Fields.ContainsKey(f.Name)))
        {
            _diagnostics.Add(Diagnostic.Error("KW202", $"A `{kind.Name}` slide needs `{f.Name}`.", slide.HeaderSpan,
                f.Name == "point" ? "Write the one sentence this slide says: `point …`." : $"Add `{f.Name} …`."));
        }

        var count = kind.Item is not null ? slide.Items.Count : kind.Bullets ? slide.Bullets.Count : -1;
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
        if (slide.Fields.TryGetValue("tone", out var tone) && !Spec.Tones.Contains(tone.Plain.Trim()))
        {
            _diagnostics.Add(Diagnostic.Error("KW206", $"There is no tone `{tone.Plain.Trim()}`.", tone.Span, "Tones: base, alt, accent."));
        }
    }

    private void CheckDeck(SyntaxNode root, bool sawDeck)
    {
        var start = new TextSpan(0, 0);
        if (!sawDeck)
        {
            _diagnostics.Add(Diagnostic.Warning("KW401", "There is no `deck` line, so no brief.", start,
                "Start with `deck <title>`, and under it `audience`, `goal` and `time`: they are what every slide is judged against."));
        }
        else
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
            else if (child.ChildTokens().FirstOrDefault() is { } t) body.Add(ParsePara(t.Text, t.Span));
            body.AddRange(ReadBody(child));
        }
        return body;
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
