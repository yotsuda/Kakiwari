using System.Globalization;
using Kakiwari.Layout;
using Kakiwari.Syntax;

namespace Kakiwari.Language;

/// <summary>Reads a syntax tree into a <see cref="Deck"/>, reporting what does not make sense (KW2xx, KW4xx).</summary>
public sealed class Binder
{
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly Deck _deck = new();
    private readonly string? _baseDirectory;

    /// <summary>
    /// The brief's `theme` (`theme horizon`, `theme acme.kwt`) with its lines: the deck's look, composed once the whole file
    /// is read: its base (a preset, or a theme file and that file's own base), then its lines over it.
    /// </summary>
    private SyntaxNode? _themeField;
    private bool _themeFile;

    private static Diagnostic NoMotion(string name, TextSpan span)
    {
        var suggestion = Spec.Suggest(name, Motion.All.Select(m => m.Name));
        return Diagnostic.Error("KW206", $"There is no motion `{name}`.", span,
            (suggestion is not null ? $"Did you mean `{suggestion}`? " : "") + "Motions: " + string.Join(", ", Motion.All.Select(m => $"`{m.Name}` ({m.Doc})")));
    }

    private Binder(string? baseDirectory) => _baseDirectory = baseDirectory;

    /// <param name="baseDirectory">Where relative paths (a theme file, a logo, an image) start; the deck's folder.</param>
    /// <param name="themeFile">A theme file (`.kwt`): its one `theme` at the left edge is its look, composed as a deck's is.</param>
    public static (Deck Deck, IReadOnlyList<Diagnostic> Diagnostics) Bind(SyntaxTree tree, string? baseDirectory = null, bool themeFile = false)
    {
        var binder = new Binder(baseDirectory) { _themeFile = themeFile };
        binder.BindDocument(tree.Root);
        // No `lang`: the deck's own words say which it is.
        if (!binder._deck.Brief.ContainsKey("lang"))
            binder._deck.Lang = tree.Text.Text.Any(c => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿') ? "ja" : "en";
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
                    // Sections are numbered by their order (the divider, the story); a number written in the title doubles it.
                    else if (System.Text.RegularExpressions.Regex.Match(value.Text, @"^\s*(第\s*[0-9０-９]+\s*[章部節]|[0-9０-９]+\s*[.．、:：)）](?![0-9]))\s*") is { Success: true } number)
                        _diagnostics.Add(Diagnostic.Info("KW214", "Kakiwari numbers the sections itself; a number in the title is shown twice.", new TextSpan(value.Span.Start, number.Length),
                            $"Write the title alone: `section {value.Text[number.Length..].Trim()}`."));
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

                case "theme" when _themeFile:
                    // A theme file's own look, one of it.
                    if (_themeField is null) _themeField = line;
                    else _diagnostics.Add(Diagnostic.Error("KW207", "A second `theme`.", keyword.Span, "A theme file is one `theme <base>`, its lines under it."));
                    break;

                case "theme":
                    // A theme block is a theme file's (.kwt); a deck's look is its brief's `theme`.
                    _diagnostics.Add(Diagnostic.Error("KW201", "A `theme` block stands in a theme file (`.kwt`), not in a deck.", keyword.Span,
                        "In a deck the look is the brief's `theme`: `theme horizon` (a preset) or `theme acme.kwt` (a theme file) under `deck`, its lines (`colors`, `fonts`, `frame` …) under it."));
                    break;

                default:
                    var suggestion = Spec.Suggest(keyword.Text, Spec.TopLevel.Keys);
                    _diagnostics.Add(Diagnostic.Error("KW201", $"`{keyword.Text}` is not a word that starts a block.", keyword.Span,
                        suggestion is null ? "At the left edge: `deck`, `section`, `slide` or `theme`." : $"Did you mean `{suggestion}`?"));
                    break;
            }
        }

        ComposeTheme();
        CheckPaletteColors();
        FindInlineColors(root);
        CheckDeck(root, sawDeck);
    }

    // ---- the palette's colors ---------------------------------------------------------------------

    /// <summary>
    /// The finding for a color name none of the deck's five is (`blue` in a deck of greens): it is drawn in the
    /// standard tone, so the deck steps outside its palette, which is reported. `#RRGGBB` says so on purpose and
    /// is not; a role (`color2`) is always one of the five.
    /// </summary>
    public static Diagnostic? NotInPalette(string name, Hues hues, TextSpan span)
    {
        var bare = Hues.SplitTint(name).Bare;
        if (!Hues.Reference.ContainsKey(bare) || hues.Nearest(bare) is not null) return null;
        var have = Hues.Reference.Keys.Where(n => hues.Nearest(n) is not null).Select(n => $"`{n}`").ToList();
        var tint = Hues.SplitTint(name).Tint;
        // The fixes: the palette's color nearest in hue (the palette kept), or the standard tone written out (outside it on purpose).
        var want = Hues.Reference[bare].ToHsl().H;
        static double Apart(double a, double b) => Math.Min(Math.Abs(a - b), 360 - Math.Abs(a - b));
        var fixes = new List<Fix>();
        var name0 = $@"(?<![\w-]){System.Text.RegularExpressions.Regex.Escape(name)}(?![\w-])";
        // (Only a color near it in hue: a palette of greens and blues has no stand-in for red.)
        if (hues.Areas.Where(kv => kv.Value.ToHsl().S >= 0.15 && Apart(kv.Value.ToHsl().H, want) < 60).OrderBy(kv => Apart(kv.Value.ToHsl().H, want)).FirstOrDefault() is { Key: { } role } nearest)
        {
            var written = tint is null ? role : $"{role}-{tint}";
            var shown = tint is null ? nearest.Value : Hues.Tinted(nearest.Value, tint);
            fixes.Add(new Fix($"Use {written} ({shown}), the palette's nearest to {bare}", name0, written));
        }
        var standard = tint is null ? Hues.Reference[bare] : Hues.Tinted(Hues.Reference[bare], tint);
        fixes.Add(new Fix($"Write the standard {name} as {standard} (outside the palette on purpose)", name0, standard.ToString()));
        return Diagnostic.Warning("KW206", $"The deck's colors have no `{bare}`; it is drawn in the standard {bare}, outside the palette.", span,
            (have.Count > 0 ? $"The palette's colors answer to {string.Join(", ", have)}. " : "")
            + "Name one of those or a role (`color2` … `color5`), give `colors` a color of that hue, or write `#RRGGBB` for a color that must stand apart from the palette.")
            with { Fixes = fixes };
    }

    /// <summary>Every `@color` that names a color none of the deck's five is.</summary>
    private void CheckPaletteColors()
    {
        var hues = _deck.Theme.Hues;
        IEnumerable<Item> Flatten(IEnumerable<Item> items) => items.SelectMany(i => Flatten(i.Children).Prepend(i));
        var marks = _deck.Slides.Concat(_deck.Slides.SelectMany(s => s.Panels))
            .SelectMany(s => Flatten(s.Items).SelectMany(i => i.Marks).Concat(s.RowMarks.SelectMany(r => r)))
            .Where(m => m.Name == "color" && m.Arg is not null);
        foreach (var m in marks)
            if (NotInPalette(m.Arg!.Trim(), hues, m.Span) is { } d) _diagnostics.Add(d);
    }

    /// <summary>Every `**words**{color}` of the text lines, with where its `{…}` stands (<see cref="Deck.InlineColors"/>).</summary>
    private void FindInlineColors(SyntaxNode root)
    {
        foreach (var token in root.DescendantTokens().Where(t => t.Kind is SyntaxKind.ValueToken or SyntaxKind.TextToken))
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(token.Text, @"\*\*.+?\*\*(\{\s*([^}]+?)\s*\})"))
                if (Hues.IsColor(m.Groups[2].Value))
                    _deck.InlineColors.Add((m.Groups[2].Value, new TextSpan(token.Span.Start + m.Groups[1].Index, m.Groups[1].Length)));
    }

    // ---- the theme ------------------------------------------------------------------------------

    private void ComposeTheme()
    {
        TextSpan? colorsSpan = null;
        var theme = FromLook(Looks.Get("plain")!);
        if (_themeField is { } field)
        {
            var value = field.TokenOf(SyntaxKind.ValueToken);
            var at = value?.Span ?? field.TokenOf(SyntaxKind.KeywordToken)!.Span;
            theme = Based(value?.Text.Trim() ?? "", _baseDirectory, at, _diagnostics.Add, [], ref colorsSpan);
            theme = ApplyTheme(field, _baseDirectory, theme, _diagnostics.Add, null, ref colorsSpan);
            _deck.ColorsWritten = field.ChildNodes().Any(n => FieldName(n) is ("colors", _));
        }

        if (colorsSpan is { } span)
        {
            foreach (var (what, text, on, need) in theme.ContrastPairs())
            {
                var ratio = Rgb.Contrast(text, on);
                if (ratio < need)
                {
                    // Both colors are written, and written colors are drawn as written: only the author (or the editor) can part them.
                    var roles = what.Split(" on ");
                    var (lighter, darker) = text.Luminance > on.Luminance ? (roles[0], roles[1]) : (roles[1], roles[0]);
                    _diagnostics.Add(Diagnostic.Warning("KW205", $"`{roles[0]}` on `{roles[1]}` reads poorly: {text} on {on} is {ratio:0.0}:1, {need:0.0}:1 is the floor.", span,
                        $"Written colors are drawn as written. Lighten `{lighter}` or darken `{darker}`, or leave one of them out: it is then made to read on the other. In the editor, changing a color rewrites the lines not marked `@fixed` to go with it."));
                }
            }
        }

        _deck.Theme = theme;
    }

    /// <summary>A preset theme as a deck takes it: its palette, backdrops, frames and headline.</summary>
    private static Theme FromLook(Look look) => Theme.Get(look.Palette) with
    {
        Look = look.Name,
        Backdrops = look.Backdrops.ToDictionary(kv => kv.Key, kv => Looks.Listing(kv.Value)),
        Frames = look.Frames,
        Headline = look.Headline,
    };

    /// <summary>
    /// The theme a `theme` is based on: a preset by its name, or a theme file (`.kwt`, relative to <paramref name="directory"/>):
    /// the file's own `theme`, its base first and its lines over it. What is wrong in a file is reported at
    /// <paramref name="at"/> (the deck's `theme` line), naming the file and its line. A file that is its own base is an error.
    /// </summary>
    private Theme Based(string name, string? directory, TextSpan at, Action<Diagnostic> report, HashSet<string> seen, ref TextSpan? colorsSpan)
    {
        var plain = FromLook(Looks.Get("plain")!);
        if (name.EndsWith(".kwt", StringComparison.OrdinalIgnoreCase))
        {
            var full = Path.GetFullPath(Path.Combine(directory ?? ".", name));
            if (!seen.Add(full))
            {
                report(Diagnostic.Error("KW209", $"`{name}` is based on itself.", at, "A theme file's `theme` names a preset or another theme file, never one it is the base of."));
                return plain;
            }
            if (!File.Exists(full))
            {
                report(Diagnostic.Error("KW209", $"No theme file at `{name}`.", at, "The path is relative to the file that names it."));
                return plain;
            }
            var tree = SyntaxTree.Parse(File.ReadAllText(full));
            var file = Path.GetFileName(full);
            // A finding inside the file is reported where the deck names its theme, saying where in the file it is.
            void Report(Diagnostic d)
            {
                var line = tree.Text.GetLinePosition(d.Span.Start).Line + 1;
                report(d.Span == at ? d : d with { Message = $"{file}:{line}: {d.Message}", Span = at });
            }
            foreach (var d in tree.Diagnostics) Report(d);
            var themes = tree.Root.ChildNodes().Where(n => n.TokenOf(SyntaxKind.KeywordToken)?.Text == "theme").ToList();
            if (themes.Count != 1)
            {
                report(Diagnostic.Error("KW209", themes.Count == 0 ? $"`{name}` has no `theme`." : $"`{name}` has {themes.Count} `theme`s.", at,
                    "A theme file is one `theme <base>` at the left edge, its lines (`colors`, `fonts`, `logo` …) under it."));
                if (themes.Count == 0) return plain;
            }
            var node = themes[0];
            var dir = Path.GetDirectoryName(full);
            var theme = Based(node.TokenOf(SyntaxKind.ValueToken)?.Text.Trim() ?? "plain", dir, at, Report, seen, ref colorsSpan);
            return ApplyTheme(node, dir, theme, Report, at, ref colorsSpan);
        }
        if (Looks.Get(name) is { } look) return FromLook(look);
        var s = Spec.Suggest(name, Looks.Names);
        report(Diagnostic.Error("KW206", name.Length == 0 ? "A `theme` names its base." : $"There is no theme `{name}`.", at,
            (s is not null ? $"Did you mean `{s}`? " : "") + "A preset (" + string.Join(", ", Looks.Names.Select(n => $"`{n}`")) + ") or a theme file (`acme.kwt`)."));
        return plain;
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
                case "colors":
                    theme = ApplyColors(child, theme, report, external, ref colorsSpan);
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

                case "frame":
                {
                    var parts = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var edges = parts.Skip(1).Select(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN).ToList();
                    if (parts.Length != 5 || !Looks.Roles.Contains(parts[0]) || edges.Any(float.IsNaN))
                        report(Diagnostic.Error("KW206", "`frame` is a role and four edges: `frame base 128 128 1792 920` (left, top, right, bottom in slide pixels).", valueSpan,
                            "Roles: " + string.Join(", ", Looks.Roles.Select(r => $"`{r}`")) + "."));
                    else if (!(edges[0] >= 0 && edges[0] < edges[2] && edges[2] <= 1920 && edges[1] >= 0 && edges[1] < edges[3] && edges[3] <= 960))
                        report(Diagnostic.Error("KW206", "The frame's edges are out of order or off the slide: left < right ≤ 1920, top < bottom ≤ 960.", valueSpan));
                    else
                    {
                        var frames = theme.Frames.ToDictionary(kv => kv.Key, kv => kv.Value);
                        frames[parts[0]] = new Frame(edges[0], edges[1], edges[2], edges[3]);
                        theme = theme with { Frames = frames };
                    }
                    break;
                }

                case "headline":
                {
                    var parts = plain.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts is ["top"]) theme = theme with { Headline = Headline.Top };
                    else if (parts is ["side", var w, ..] && float.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var width) && width is >= 240 and <= 960
                             && (parts.Length == 2 || parts is [_, _, "on", var role] && Theme.ColorNames.Contains(role)))
                        theme = theme with { Headline = new Headline("side", width, parts.Length == 4 ? parts[3] : null) };
                    else report(Diagnostic.Error("KW206", "`headline` is `top`, or `side <width>` (240 to 960 px) with `on <role>` when the backdrop fills the column.", valueSpan));
                    break;
                }

                case "backdrop":
                    if (!Looks.Roles.Contains(plain))
                        report(Diagnostic.Error("KW206", $"There is no backdrop for `{plain}`.", valueSpan, "Backdrops: " + string.Join(", ", Looks.Roles.Select(r => $"`{r}`")) + "."));
                    else if (child.ChildNodes().FirstOrDefault(n => n.Kind == SyntaxKind.CodeBlock) is { } fence)
                    {
                        var backdrops = theme.Backdrops.ToDictionary(kv => kv.Key, kv => kv.Value);
                        // Written in a template, its lines are in another file: what is said of it goes to the deck's `template` line.
                        var code = ReadCode(fence);
                        backdrops[plain] = external is { } at ? code with { Span = at, LineSpans = code.LineSpans.Select(_ => at).ToList() } : code;
                        theme = theme with { Backdrops = backdrops };
                    }
                    else if (child.ChildNodes().Any())
                        report(Diagnostic.Error("KW202", $"`backdrop {plain}` takes a ```svg fence under it.", valueSpan));
                    else
                    {
                        // `backdrop cover` with nothing under it: that slide has no backdrop.
                        var backdrops = theme.Backdrops.Where(kv => kv.Key != plain).ToDictionary(kv => kv.Key, kv => kv.Value);
                        theme = theme with { Backdrops = backdrops };
                    }
                    break;

                case "section-label":
                    if (plain is "on" or "off") theme = theme with { SectionLabel = plain == "on" };
                    else report(Diagnostic.Error("KW206", "`section-label` is `on` or `off`.", valueSpan));
                    break;

                case "motion":
                    if (Motion.Get(plain) is { } motion) theme = theme with { Motion = motion };
                    else report(NoMotion(plain, valueSpan));
                    break;

            }
        }
        return theme;
    }

    /// <summary>
    /// A <c>colors</c> block, in the brief or a theme: every line read first (`role #RRGGBB` or `role orange`,
    /// `@fixed` for the editor to keep), then what is written is set and the rest made to go
    /// with it. `@fixed` changes nothing here: it tells the editor which colors not to touch when it adjusts.
    /// </summary>
    private Theme ApplyColors(SyntaxNode child, Theme theme, Action<Diagnostic> report, TextSpan? external, ref TextSpan? colorsSpan)
    {
        var written = new List<(string Key, Rgb Color, string? Name)>();
        var spans = new Dictionary<string, TextSpan>();
        foreach (var (key, raw, span) in SubLines(child))
        {
            // `@fixed` is for the editor (it does not touch the line); the deck draws every written color as written.
            var rest = raw.EndsWith("@fixed", StringComparison.Ordinal) ? raw[..^6].TrimEnd() : raw;
            if (!Theme.ColorNames.Contains(key))
            {
                var s = Spec.Suggest(key, Theme.ColorNames);
                report(Diagnostic.Error("KW201", $"There is no color role `{key}`.", span,
                    s is not null ? $"Did you mean `{s}`?" : "Roles: " + string.Join(", ", Theme.ColorNames) + "."));
            }
            else if (rest.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var value] && ColorValue(value) is { } rgb)
            {
                written.Add((key, rgb, null));
                spans[key] = span;
            }
            else report(Diagnostic.Error("KW205", $"`{key}` takes one color: `#RRGGBB`, or a color name.", span,
                "Names: " + string.Join(", ", Hues.ColorNames) + " (each its standard tone)."));
        }
        // `emphasis orange`: a color by its name, in its standard tone; `#RRGGBB` as written.
        static Rgb? ColorValue(string value) =>
            Rgb.TryParse(value, out var rgb) ? rgb : Hues.Reference.TryGetValue(value, out var named) ? named : null;
        // What is written is drawn as written: the editor, not the deck, makes the other lines go with a change.
        var (authored, missing) = theme.WithAuthored(written, written.Select(w => w.Key).ToHashSet());
        foreach (var key in missing)
            report(Diagnostic.Error("KW206", $"These colors have no `{key}`: `mono` has one color, its `emphasis`.", spans[key]));
        if (written.Count > missing.Count) colorsSpan ??= external ?? child.Span;
        return authored;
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
                // A line of the look (`colors`, `motion` …) belongs under the brief's `theme`.
                if (FieldName(child) is ({ } look, { } lookToken) && Spec.ThemeFields.Any(f => f.Name == look))
                    _diagnostics.Add(Diagnostic.Error("KW201", $"`{look}` is part of the look: it goes under the brief's `theme`.", lookToken.Span,
                        $"Under `deck`: `theme horizon` (or `theme plain`), and `{look}` indented under it."));
                else ReportUnknown(child, Spec.DeckFields.Select(f => f.Name), "in the brief");
                continue;
            }

            // The theme's lines are its own (read when the theme is composed), not its value's.
            var text = name == "theme" ? new TextValue([ParsePara(child.TokenOf(SyntaxKind.ValueToken)?.Text ?? "", child.TokenOf(SyntaxKind.ValueToken)?.Span ?? nameToken.Span)], child.TokenOf(SyntaxKind.ValueToken)?.Span ?? nameToken.Span) : ReadValue(child);
            _deck.Brief[name] = text;
            var plain = text.Plain.Trim();
            switch (name)
            {
                case "theme":
                    _themeField = child;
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
        var (header, headerMarks) = value is null ? ("", []) : Spec.SplitMarks(value.Text, value.Span.Start);
        var words = header.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kindName = words.Length > 0 ? words[0] : "";
        var kind = Spec.Kind(kindName);
        if (kind is null)
        {
            var suggestion = Spec.SuggestKind(kindName);
            _diagnostics.Add(Diagnostic.Error("KW201",
                kindName.Length == 0 ? "A slide needs a kind: `slide <category>/<kind>`." : $"There is no slide kind `{kindName}`.",
                value?.Span ?? keyword.Span,
                suggestion is not null ? $"Did you mean `{suggestion}`?" : "Categories: " + string.Join(", ", Spec.Categories.Keys) + "."));
            return;
        }

        string? id = words.Skip(1).FirstOrDefault(w => w.StartsWith('#'))?[1..];
        var slide = new Slide { Kind = kind, Node = line, Id = id, Index = _deck.Slides.Count, Section = section };
        slide.Marks.AddRange(headerMarks);
        CheckMarks(headerMarks, MarkPlace.Slide, "a `slide` line");
        _deck.Slides.Add(slide);

        if (kind.Name == "divider" && section is null)
        {
            _diagnostics.Add(Diagnostic.Warning("KW202", "A divider shows its section, and there is none above it.", slide.HeaderSpan,
                "Put a `section` line before it."));
        }

        BindContent(slide, line, kind, panel: false);
        CheckTextLineMarks(line);
    }

    /// <summary>
    /// A mark on a line of text (under an item or a field) is not read as one, except <c>@todo</c>: it
    /// would be drawn as text. It is taken off the text (<see cref="TextPara"/>) and reported where it stands.
    /// </summary>
    private void CheckTextLineMarks(SyntaxNode slideLine)
    {
        foreach (var node in slideLine.DescendantNodes().Where(n => n.Kind == SyntaxKind.TextLine))
        {
            if (node.TokenOf(SyntaxKind.TextToken) is not { } t) continue;
            // In a `note`, `@step(n)` says at which step the line is said (the presenter's view follows it).
            var inNote = Ancestors(node).Any(a => a.Kind == SyntaxKind.KeywordLine && a.TokenOf(SyntaxKind.KeywordToken)?.Text == "note");
            foreach (var mark in Spec.SplitMarks(t.Text, t.Span.Start).Marks.Where(m => Spec.Mark(m.Name) is not null))
            {
                if (inNote && mark.Name == "step")
                {
                    if (StepOf([mark]) is null)
                        _diagnostics.Add(Diagnostic.Error("KW206", "`@step` takes the step's number: `@step(1)`, or `@step(0)` for from the start.", mark.Span));
                }
                else if (mark.Name == "todo") CheckMarks([mark], MarkPlace.Field, "a line of text");
                else
                    _diagnostics.Add(Diagnostic.Error("KW203", $"`@{mark.Name}` does not belong on a line of text; it marks a whole item, row or tag.", mark.Span,
                        $"Put it at the end of the item's own line: `- <label> @{mark.Name}`."));
            }
        }
    }

    private static IEnumerable<SyntaxNode> Ancestors(SyntaxNode node)
    {
        for (var a = node.Parent; a is not null; a = a.Parent) yield return a;
    }

    /// <summary>The step a note line is said at: its <c>@step(n)</c>, or none.</summary>
    private static int? StepOf(IEnumerable<Mark> marks) =>
        marks.FirstOrDefault(m => m.Name == "step") is { Arg: { } a } && int.TryParse(a.Trim(), out var n) && n >= 0 ? n : null;

    /// <summary>A line of text as a paragraph, without the marks it ends in (reported by <see cref="CheckTextLineMarks"/>).</summary>
    private static Para TextPara(SyntaxToken t)
    {
        var (text, marks) = Spec.SplitMarks(t.Text, t.Span.Start);
        if (marks.Count == 0 || marks.Any(m => Spec.Mark(m.Name) is null)) return ParsePara(t.Text, t.Span);
        return ParsePara(text, new TextSpan(t.Span.Start, text.Length)) with { Step = StepOf(marks) };
    }

    /// <summary>
    /// A slide's content, the same for every kind: fields, the <c>- item</c> outline, rows, code, edges.
    /// Nothing is refused because the kind does not draw it: it is kept, and reported as not shown
    /// (KW211), so changing the kind is one word and changing it back loses nothing. The same for a
    /// panel of a split slide.
    /// </summary>
    private void BindContent(Slide slide, SyntaxNode line, KindSpec kind, bool panel)
    {
        var where = $"on a `{kind.Id}` slide";
        foreach (var child in line.ChildNodes())
        {
            switch (child.Kind)
            {
                case SyntaxKind.KeywordLine:
                    var (name, nameToken) = FieldName(child);
                    if (kind.Name == "split" && name == "panel")
                    {
                        BindPanel(slide, child, nameToken!);
                    }
                    else if (name == "edge")
                    {
                        if (ReadEdge(child) is { } edge) slide.Edges.Add(edge);
                    }
                    else if (Spec.AllSlideFields.Any(f => f.Name == name))
                    {
                        if (slide.Fields.ContainsKey(name!))
                            _diagnostics.Add(Diagnostic.Warning("KW208", $"`{name}` is given twice; the last one counts.", nameToken!.Span));
                        // The marks in `tags` belong to its labels, each to the one it ends.
                        var value = ReadValue(child, marks: name != "tags");
                        // A note's first line may say its step too, like the lines under it.
                        if (name == "note" && StepOf(value.Marks) is { } noteStep && value.Lines.Count > 0)
                            value = value with { Lines = [value.Lines[0] with { Step = noteStep }, .. value.Lines.Skip(1)] };
                        slide.Fields[name!] = value;
                        CheckMarks(name == "note" ? value.Marks.Where(m => m.Name != "step").ToList() : value.Marks, MarkPlace.Field, $"a `{name}` line");
                        if (name == "tags" && child.TokenOf(SyntaxKind.ValueToken) is { } tagsToken)
                            foreach (var part in TagParts(tagsToken.Text, tagsToken.Span.Start))
                                CheckMarks(part.Marks, MarkPlace.Tag, "a tag");
                    }
                    else
                    {
                        var allowed = Spec.FieldsOf(kind).Select(f => f.Name);
                        ReportUnknown(child, allowed, where, "An item is written `- <label>`, its text indented under it. Fields here: ");
                    }
                    break;

                case SyntaxKind.BulletLine:
                    var item = ReadItem(child);
                    slide.Items.Add(item);
                    CheckItemMarks(item);
                    break;

                case SyntaxKind.TableRow:
                    var rowToken = child.ChildTokens().First();
                    var (rowText, rowMarks) = Spec.SplitMarks(rowToken.Text, rowToken.Span.Start);
                    slide.Rows.Add(SplitRow(rowText, rowToken.Span.Start));
                    slide.RowMarks.Add(rowMarks);
                    CheckMarks(rowMarks, MarkPlace.Row, "a table row");
                    // `| 単価 | 3.9 万円 @key |`: a mark inside a cell is the cell's text, shown as written. A row's
                    // marks go after its last bar; said, with the move as its fix.
                    foreach (var cell in slide.Rows[^1])
                    {
                        var at = cell.Span.Start - rowToken.Span.Start;
                        if (at < 0 || at + cell.Span.Length > rowToken.Text.Length) continue;
                        foreach (var mark in Spec.SplitMarks(rowToken.Text.Substring(at, cell.Span.Length), cell.Span.Start).Marks.Where(m => Spec.Mark(m.Name) is not null))
                        {
                            var written = rowToken.Text.Substring(mark.Span.Start - rowToken.Span.Start, mark.Span.Length);
                            _diagnostics.Add(Diagnostic.Warning("KW203", $"`{written}` inside a cell is shown as the cell's text, not read as a mark.", mark.Span,
                                $"A row's marks go after its last `|`: `| … | {written}`.")
                                with { Fixes = [new Fix("Move the mark after the row", $@"(?m)^([^\r\n]*?)[ \t]+{System.Text.RegularExpressions.Regex.Escape(written)}([ \t]*\|[^\r\n]*?)[ \t]*(?=\r?$)", $"$1$2 {written.Replace("$", "$$")}", Before: 400, After: 400)] });
                        }
                    }
                    break;

                case SyntaxKind.CodeBlock:
                    slide.Code = ReadCode(child);
                    break;
            }
        }

        if (slide.Edges.Count > 0) CheckEdges(slide);
        if (kind.Category == "chart" && kind.Name != "table" && slide.Items.Count == 0 && slide.Rows.Count >= 2) RowsAsItems(slide);
        ReadData(slide, report: kind.Category == "chart" && kind.Name != "table");
        ReportNotShown(slide, kind);

        // One accent means one thing: keys in two panels are painted alike, and read as the same thing.
        if (!panel && kind.Name == "split")
        {
            static IEnumerable<Mark> Keys(Slide s) => s.Items.SelectMany(Flatten).SelectMany(i => i.Marks).Concat(s.RowMarks.SelectMany(r => r)).Where(m => m.Name == "key");
            static IEnumerable<Item> Flatten(Item i) => i.Children.SelectMany(Flatten).Prepend(i);
            var keyed = slide.Panels.Select(p => Keys(p).FirstOrDefault()).Where(m => m is not null).ToList();
            if (keyed.Count > 1)
                _diagnostics.Add(Diagnostic.Info("KW216", "Two panels each mark a `@key`, both in the accent color: the audience reads them as the same thing.", keyed[1]!.Span,
                    "Keep the `@key` in the panel the point is about, and let the other panel's chart or list stay quiet."));
        }

        // A build steps through parts; a part's step means nothing without one, and a slide with no parts has nothing to build.
        if (!panel)
        {
            var build = slide.Marks.FirstOrDefault(m => m.Name == "build");
            var stepMarks = slide.Items.SelectMany(i => i.Marks).Concat(slide.RowMarks.SelectMany(r => r)).Concat(slide.Panels.SelectMany(p => p.Marks))
                .Where(m => m.Name == "step").ToList();
            if (build is null && stepMarks.Count > 0)
                _diagnostics.Add(Diagnostic.Info("KW213", "`@step` does nothing on a slide that is not built.", stepMarks[0].Span, "Add `@build` to the `slide` line, or remove the `@step`."));
            var parts = kind.Name == "drawing" ? (slide.Code?.Lines.Count(l => l.TrimStart().StartsWith("<g", StringComparison.Ordinal)) ?? 0) : kind.Name == "split" ? slide.Panels.Count : kind.Name == "table" && slide.Rows.Count > 0 ? slide.Rows.Count - 1 : kind.Draws(Shows.Items) ? slide.Items.Count : 0;
            if (build is not null && parts == 0)
                _diagnostics.Add(Diagnostic.Info("KW213", $"A `{kind.Id}` slide has no parts to show one by one.", build.Span, "A build steps through items, table rows or panels (in a drawing, its top-level <g> groups)."));
        }

        // A panel's point is optional: the split slide's own point is the headline.
        if (kind.NeedsPoint && !panel && !slide.Fields.ContainsKey("point"))
        {
            _diagnostics.Add(Diagnostic.Warning("KW202", $"A `{kind.Id}` slide has no `point`.", slide.HeaderSpan,
                "Write the one sentence this slide says: `point …`."));
        }

        // Counts are advice: a kind draws what it is given, up to what it holds.
        var count = kind.Name == "split" ? slide.Panels.Count : kind.Draws(Shows.Items) ? slide.Items.Count : -1;
        var what = kind.Name == "split" ? "panels" : "items";
        if (count >= 0 && count < kind.MinItems && !(kind.Name == "table" && slide.Rows.Count > 0))
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", $"A `{kind.Id}` slide draws {kind.MinItems} {what} or more; it has {count}.", slide.HeaderSpan,
                kind.Name == "split" ? "Add a `panel <kind>`." : "Add `- ` items, or choose a kind that holds fewer."));
        }
        else if (count > kind.MaxItems && kind.MaxItems > 0)
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", $"A `{kind.Id}` slide draws {kind.MaxItems} {what} at most; it has {count}, and the rest are left out.", slide.HeaderSpan,
                "Split it into two slides, merge items that say the same thing, or choose a kind that holds more."));
        }
        if (kind.Category == "picture" && kind.Name != "drawing" && !slide.Fields.ContainsKey("src"))
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", $"A `{kind.Id}` slide has no picture.", slide.HeaderSpan, "Add `src <file>`."));
        }
        if (kind.Name == "drawing" && slide.Code is null)
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", "A drawing slide has no ```svg block.", slide.HeaderSpan,
                "Indent a ```svg fence under the slide with one <svg viewBox=\"0 0 1000 440\"> … </svg> in it."));
        }
        if (kind.Name == "code" && slide.Code is null)
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", "A code slide has no ``` block.", slide.HeaderSpan));
        }
        if (kind.Name == "table" && slide.Rows.Count == 1)
        {
            _diagnostics.Add(Diagnostic.Warning("KW204", "A table has a header row and nothing under it.", slide.HeaderSpan));
        }
        if (kind.Name == "split" && slide.Field("widths") is { } widths)
        {
            var parts = widths.Plain.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != slide.Panels.Count || parts.Any(p => !float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var w) || w <= 0))
            {
                _diagnostics.Add(Diagnostic.Error("KW206", $"`widths` takes one positive number per panel ({slide.Panels.Count}), as `60 40`.", widths.Span));
            }
        }
        foreach (var (field, allowed) in new[] { ("tone", Spec.Tones), ("fit", Spec.Fits), ("focus", Spec.Focuses), ("side", (IReadOnlyList<string>)["left", "right"]), ("direction", ["right", "down"]) })
        {
            if (slide.Fields.TryGetValue(field, out var v) && !allowed.Contains(v.Plain.Trim()))
            {
                _diagnostics.Add(Diagnostic.Error("KW206", $"`{field}` cannot be `{v.Plain.Trim()}`.", v.Span,
                    $"`{field}` is one of: " + string.Join(", ", allowed) + "."));
            }
        }
    }

    /// <summary>
    /// Marks are checked where they stand: an unknown one (KW201), one that does not belong on that line
    /// (KW203), and `@todo`, reported until it is removed (KW212).
    /// </summary>
    private void CheckMarks(IReadOnlyList<Mark> marks, MarkPlace place, string where)
    {
        foreach (var mark in marks)
        {
            var spec = Spec.Mark(mark.Name);
            if (spec is null)
            {
                var suggestion = Spec.Suggest(mark.Name, Spec.Marks.Select(m => m.Name));
                _diagnostics.Add(Diagnostic.Error("KW201", $"There is no mark `@{mark.Name}`.", mark.Span,
                    suggestion is not null ? $"Did you mean `@{suggestion}`?" : "Marks: " + string.Join(", ", Spec.Marks.Select(m => "@" + m.Name)) + "."));
            }
            else if (!spec.Places.HasFlag(place))
            {
                _diagnostics.Add(Diagnostic.Error("KW203", $"`@{mark.Name}` does not belong on {where}.", mark.Span, spec.Doc));
            }
            else if (mark.Name == "todo")
            {
                _diagnostics.Add(Diagnostic.Warning("KW212", mark.Arg is { Length: > 0 } note ? $"To do: {note}" : "Something is left to do here.", mark.Span,
                    "Finish it and remove the `@todo`.") with { Fixes = [new Fix("Done: remove this @todo", @"\s?@todo(?:\([^)]*\))?", "", Before: 1)] });
            }
            if (spec is not null && spec.TakesArg is false && mark.Arg is not null)
                _diagnostics.Add(Diagnostic.Error("KW206", $"`@{mark.Name}` takes nothing in brackets.", mark.Span, $"Write `@{mark.Name}`."));
            if (mark.Name == "build" && mark.Arg is { } how && how.Trim() is not ("" or "focus"))
                _diagnostics.Add(Diagnostic.Error("KW206", $"`@build({how})`: a build is `@build` or `@build(focus)`.", mark.Span));
            if (mark.Name == "step" && (mark.Arg is null || !int.TryParse(mark.Arg.Trim(), out var n) || n < 0))
                _diagnostics.Add(Diagnostic.Error("KW206", "`@step` takes the step's number: `@step(1)`, or `@step(0)` for from the start.", mark.Span));
            if (mark.Name == "at" && mark.Arg?.Trim() is not ("tl" or "tr" or "bl" or "br"))
                _diagnostics.Add(Diagnostic.Error("KW206", "`@at` takes a quadrant: `@at(tl)`, `@at(tr)`, `@at(bl)` or `@at(br)`.", mark.Span,
                    "t / b: high or low on the y-axis; l / r: low or high on the x-axis."));
            if (mark.Name == "callout" && string.IsNullOrWhiteSpace(mark.Arg))
                _diagnostics.Add(Diagnostic.Error("KW206", "`@callout` takes the words to set beside the point: `@callout(新しい導入手順)`.", mark.Span));
            if (mark.Name == "color" && !Hues.IsColor(mark.Arg?.Trim()))
                _diagnostics.Add(Diagnostic.Error("KW206", $"`@color({mark.Arg})`: there is no such color.", mark.Span,
                    "A palette color (" + string.Join(", ", Hues.ColorNames) + "), a theme role (" + string.Join(", ", Hues.RoleNames) + ") or `#RRGGBB`."));
            if (mark.Name == "was" && string.IsNullOrWhiteSpace(mark.Arg))
                _diagnostics.Add(Diagnostic.Error("KW206", "`@was` takes the value before: `@was(107%)`.", mark.Span));
        }
    }

    private void CheckItemMarks(Item item)
    {
        CheckMarks(item.Marks, MarkPlace.Item, "an item");
        foreach (var child in item.Children) CheckItemMarks(child);
    }

    /// <summary>The labels of a `tags` line, split at `|`, each with the marks at its end.</summary>
    public static List<(string Text, List<Mark> Marks)> TagParts(string text, int start)
    {
        var parts = new List<(string, List<Mark>)>();
        var at = 0;
        foreach (var piece in text.Split('|', '｜'))
        {
            var (rest, marks) = Spec.SplitMarks(piece, start + at);
            if (rest.Trim().Length > 0) parts.Add((rest.Trim(), marks));
            at += piece.Length + 1;
        }
        return parts;
    }

    /// <summary>KW211: what the slide holds and its kind does not draw. Kept for the kind it was written for.</summary>
    private void ReportNotShown(Slide slide, KindSpec kind)
    {
        const string hint = "It shows again under a kind that draws it; delete it if it is not needed.";
        void Report(string what, TextSpan span) =>
            _diagnostics.Add(Diagnostic.Info("KW211", $"{what} not shown on a `{kind.Id}` slide.", span, hint));

        var own = Spec.FieldsOf(kind).Select(f => f.Name).ToHashSet();
        foreach (var (name, value) in slide.Fields.Where(f => !own.Contains(f.Key)))
            Report($"`{name}` is", value.Span);
        foreach (var name in new[] { "kicker", "tags" })
            // A statement draws a kicker over itself (`考えてみよう` over a question), not tags.
            if (!kind.HeadlineAtTop && !(name == "kicker" && kind.Name == "statement") && slide.Field(name) is { } around) Report($"`{name}` is", around.Span);
        foreach (var (part, what, span) in new (Shows, string, TextSpan?)[]
        {
            (Shows.Sub, "`sub` is", slide.Field("sub")?.Span),
            (Shows.Body, "`body` is", slide.Field("body")?.Span),
            (Shows.Items, slide.Items.Count == 1 ? "The item is" : $"The {slide.Items.Count} items are", slide.Items.Count > 0 ? slide.Items[0].Span : null),
            (Shows.Rows, "The table rows are", slide.Rows.Count > 0 ? slide.Rows[0][0].Span : null),
            (Shows.Code, "The code is", slide.Code?.Span),
            (Shows.Edges, "The edges are", slide.Edges.Count > 0 ? slide.Edges[0].Span : null),
        })
        {
            if (span is { } s && !kind.Draws(part)) Report(what, s);
        }
    }

    private void CheckDeck(SyntaxNode root, bool sawDeck)
    {
        // A mark glued to a word of letters (`word@todo`) reads as text, as an address does: said, with the space as its fix.
        foreach (var token in root.DescendantTokens().Where(t => t.Kind is SyntaxKind.ValueToken or SyntaxKind.TextToken))
        {
            var glued = System.Text.RegularExpressions.Regex.Match(token.Text, @"(?<=[A-Za-z0-9._%+\-])@(?<name>[A-Za-z][\w-]*)(?:\([^)]*\))?\s*$");
            if (glued.Success && Spec.Mark(glued.Groups["name"].Value) is not null)
                _diagnostics.Add(Diagnostic.Warning("KW217", $"`@{glued.Groups["name"].Value}` right after a letter is read as text (an address looks so), not as a mark.",
                    new TextSpan(token.Span.Start + glued.Index, glued.Length), $"Put a space before it: ` @{glued.Groups["name"].Value}`.")
                    with { Fixes = [new Fix("Put a space before the mark", "^@", " @")] });
        }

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

        var presented = _deck.Slides.Count(s => !s.Skipped);
        if (_deck.Minutes is { } m && presented > m * 2)
        {
            _diagnostics.Add(Diagnostic.Warning("KW402", $"{presented} slides for {m} minutes: more than two a minute.",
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
        static string Look(Slide s) => s.Kind.Name == "split" ? s.Kind.Id + "(" + string.Join(",", s.Panels.Select(p => p.Kind.Id)) + ")" : s.Kind.Id;
        for (var i = 2; i < slides.Count; i++)
        {
            var kind = slides[i].Kind.Id;
            var look = Look(slides[i]);
            // Drawings are each a picture of their own: a lesson told in drawings is not one idiom repeated.
            if (slides[i].Kind.Name is "divider" or "cover" or "drawing" || Look(slides[i - 1]) != look || Look(slides[i - 2]) != look) continue;
            if (i >= 3 && Look(slides[i - 3]) == look) continue; // reported once per run
            _diagnostics.Add(Diagnostic.Info("KW405", $"Three `{kind}` slides in a row ({i - 1}–{i + 1}).", slides[i].HeaderSpan,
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

    private void ReportUnknown(SyntaxNode child, IEnumerable<string> allowed, string where, string listPrefix = "Here: ")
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
            suggestion is not null ? $"Did you mean `{suggestion}`?" : listPrefix + string.Join(", ", list.Select(n => $"`{n}`")) + "."));
    }

    /// <summary>The value after the keyword, then each indented line as one more line.</summary>
    private static TextValue ReadValue(SyntaxNode line, bool marks = true)
    {
        var lines = new List<Para>();
        List<Mark> found = [];
        if (line.TokenOf(SyntaxKind.ValueToken) is { } v)
        {
            var (text, m) = marks ? Spec.SplitMarks(v.Text, v.Span.Start) : (v.Text, []);
            found = m;
            lines.Add(ParsePara(text, new TextSpan(v.Span.Start, text.Length)));
        }
        lines.AddRange(ReadBody(line));
        var span = lines.Count > 0 ? TextSpan.FromBounds(lines[0].Span.Start, lines[^1].Span.End) : line.Span;
        return new TextValue(lines, span) { Marks = found };
    }

    /// <summary>
    /// The lines under an item or a field. Lines of text written one under the other are one paragraph,
    /// broken where they were broken (<see cref="Para.Joined"/>); a blank line between them starts a new one.
    /// </summary>
    private static List<Para> ReadBody(SyntaxNode line)
    {
        var body = new List<Para>();
        SyntaxToken? lastText = null;
        foreach (var child in line.ChildNodes())
        {
            SyntaxToken? text = null;
            if (child.Kind == SyntaxKind.BulletLine) body.Add(BulletPara(child));
            else if (child.Kind == SyntaxKind.CodeBlock)
            {
                var code = ReadCode(child);
                body.Add(new Para([], child.Span) { Code = code });
                lastText = null;
                continue;
            }
            else if (child.ChildTokens().FirstOrDefault() is { } t)
            {
                var image = ImageLine.Match(t.Text);
                if (image.Success)
                    body.Add(new Para([new Inline(image.Groups["alt"].Value, InlineStyle.None)], t.Span) { ImagePath = image.Groups["src"].Value.Trim() });
                else
                {
                    body.Add(TextPara(t) with { Joined = lastText is not null && NextLine(lastText, t) });
                    text = t;
                }
            }
            var under = ReadBody(child);
            body.AddRange(under);
            lastText = under.Count == 0 ? text : null;
        }
        return body;
    }

    /// <summary>The second token is on the line right after the first's: no blank line between them.</summary>
    private static bool NextLine(SyntaxToken a, SyntaxToken b)
    {
        var source = a.Parent.Tree.Text;
        return source.GetLinePosition(b.Span.Start).Line == source.GetLinePosition(a.Span.End).Line + 1;
    }

    /// <summary>
    /// <c>- head</c> and what is under it. The head may end in <c>#name</c>, what <c>edge</c> lines refer
    /// to (a one-word head is its own name). The body is everything under it, flattened (what a card
    /// draws); the text is the lines directly under it, the children the bullets directly under it
    /// (what a tree draws, and a chart's data points).
    /// </summary>
    private static Item ReadItem(SyntaxNode bullet)
    {
        var head = BulletPara(bullet) with { Bullet = false };
        string? id = null;
        List<Mark> marks = [];
        if (bullet.TokenOf(SyntaxKind.ValueToken) is { } v)
        {
            var (label, found) = Spec.SplitMarks(v.Text, v.Span.Start);
            marks = found;
            if (ItemName.Match(label) is { Success: true } m)
            {
                id = m.Groups["name"].Value;
                label = label[..m.Index];
            }
            label = label.TrimEnd();
            head = ParsePara(label, new TextSpan(v.Span.Start, label.Length));
        }
        if (id is null && head.Plain.Length > 0 && !head.Plain.Contains(' ')) id = head.Plain;

        var text = new List<Para>();
        var children = new List<Item>();
        foreach (var child in bullet.ChildNodes())
        {
            if (child.Kind == SyntaxKind.BulletLine) children.Add(ReadItem(child));
            else if (child.Kind == SyntaxKind.CodeBlock) text.Add(new Para([], child.Span) { Code = ReadCode(child) });
            else if (child.ChildTokens().FirstOrDefault() is { } t)
            {
                text.Add(TextPara(t));
                text.AddRange(ReadBody(child));
            }
        }
        return new Item(head, ReadBody(bullet), bullet.Span) { Id = id, Text = text, Children = children, Marks = marks };
    }

    private static readonly System.Text.RegularExpressions.Regex ItemName = new(@"\s#(?<name>[\w-]+)$");

    /// <summary>
    /// A chart given a table instead of items reads the table as its data, as every kind reads the content it
    /// can: the first row names the columns, each row after it is a category (its first cell) and its values.
    /// Two columns are one series, <c>- label value</c> a row; more are a series per column after the first,
    /// named by the header, its points the rows. A row's marks go to its points. The rows become those items.
    /// </summary>
    private static void RowsAsItems(Slide slide)
    {
        var header = slide.Rows[0];
        var rows = slide.Rows.Skip(1).Select((cells, i) => (Cells: cells, Marks: slide.RowMarks[i + 1])).Where(r => r.Cells.Count >= 2).ToList();
        static TextSpan SpanOf(List<Para> cells) => TextSpan.FromBounds(cells[0].Span.Start, cells[^1].Span.End);
        Item Point(List<Para> cells, int column, IReadOnlyList<Mark> marks) =>
            new(ParsePara($"{cells[0].Plain} {(column < cells.Count ? cells[column].Plain : "")}".TrimEnd(), SpanOf(cells)), [], SpanOf(cells)) { Marks = marks };
        if (header.Count <= 2)
            slide.Items.AddRange(rows.Select(r => Point(r.Cells, 1, r.Marks)));
        else
            for (var column = 1; column < header.Count; column++)
                slide.Items.Add(new Item(header[column], [], header[column].Span) { Children = rows.Select(r => Point(r.Cells, column, r.Marks)).ToList() });
        slide.Rows.Clear();
        slide.RowMarks.Clear();
    }

    /// <summary>
    /// The items read as data: <c>- label value</c>, the value the last word (a number, commas and a
    /// trailing % allowed); or, when items have bullets under them, a series per item with its points
    /// under it. What does not read as data is left out, and reported when the kind is a chart.
    /// </summary>
    private void ReadData(Slide slide, bool report)
    {
        if (slide.Items.Count == 0) return;
        var nested = slide.Items.Any(i => i.Children.Count > 0);
        var groups = nested
            ? slide.Items.Select(i => (Name: i.Head, Points: i.Children, i.Span, i.Marks))
            : [(Name: new Para([], slide.Items[0].Span), Points: (IReadOnlyList<Item>)slide.Items, slide.Items[0].Span, Marks: (IReadOnlyList<Mark>)[])];
        foreach (var (name, points, span, marks) in groups)
        {
            var data = new List<DataPoint>();
            foreach (var item in points)
            {
                var text = item.Head.Plain.Trim();
                var cut = text.LastIndexOf(' ');
                var raw = (cut < 0 ? text : text[(cut + 1)..]).Replace(",", "").TrimEnd('%');
                if (cut < 0 || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    if (report)
                        _diagnostics.Add(Diagnostic.Warning("KW202", "This item is not a data point, so the chart leaves it out.", item.Head.Span,
                            nested ? "Under a series, one point per bullet: `- 2026 12.4`." : "A point is written `- <label> <value>`: `- 2026 12.4`."));
                    continue;
                }
                data.Add(new DataPoint(text[..cut].Trim(), value, item.Head.Span, item.Emphasis) { Decimals = raw.Contains('.') ? raw.Length - raw.IndexOf('.') - 1 : 0, Callout = item.Marks.FirstOrDefault(m => m.Name == "callout")?.Arg?.Trim(), Color = item.Color });
            }
            if (data.Count > 0) slide.Series.Add(new Series(name, data, span) { Marks = marks });
        }
    }
    /// <summary><c>edge a -> b label</c>.</summary>
    private Edge? ReadEdge(SyntaxNode line)
    {
        var value = line.TokenOf(SyntaxKind.ValueToken);
        var match = value is null ? null : EdgeLine.Match(value.Text);
        if (value is null || match is null || !match.Success)
        {
            _diagnostics.Add(Diagnostic.Error("KW202", "An edge is written `edge a -> b` (or `edge b <- a`), with an optional label after it.",
                value?.Span ?? line.Span, "Two item names and an arrow between them: `edge browser -> server GET /`."));
            return null;
        }
        TextSpan Span(System.Text.RegularExpressions.Group g) => new(value.Span.Start + g.Index, g.Length);
        var label = match.Groups["label"].Success && match.Groups["label"].Length > 0
            ? ParsePara(match.Groups["label"].Value, Span(match.Groups["label"]))
            : null;
        // `b <- a` is the arrow from a to b, written from where it lands (a reply, read right to left).
        var (from, to) = match.Groups["arrow"].Value == "<-" ? (match.Groups["b"], match.Groups["a"]) : (match.Groups["a"], match.Groups["b"]);
        return new Edge(from.Value, to.Value, label, Span(from), Span(to), line.Span);
    }

    private static readonly System.Text.RegularExpressions.Regex EdgeLine = new(@"^(?<a>\S+?)\s*(?<arrow>->|<-)\s*(?<b>\S+)(\s+(?<label>.+))?$");

    private void CheckEdges(Slide slide)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in slide.Items.Where(n => n.Id is not null))
        {
            if (!ids.Add(node.Id!))
                _diagnostics.Add(Diagnostic.Error("KW207", $"Two items are named `{node.Id}`.", node.Head.Span, "Give one of them its own name: `- <label> #name`."));
        }
        foreach (var edge in slide.Edges)
        {
            foreach (var (id, span) in new[] { (edge.From, edge.FromSpan), (edge.To, edge.ToSpan) }.Distinct())
            {
                if (ids.Contains(id)) continue;
                var suggestion = Spec.Suggest(id, ids);
                _diagnostics.Add(Diagnostic.Error("KW201", $"No item is named `{id}`.", span,
                    suggestion is not null ? $"Did you mean `{suggestion}`?" :
                    ids.Count > 0 ? "Names: " + string.Join(", ", ids.Select(i => $"`{i}`")) + "." : "Name an item: `- <label> #name`."));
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
        var (header, marks) = value is null ? ("", []) : Spec.SplitMarks(value.Text, value.Span.Start);
        var name = header.Split(' ', 2)[0];
        var kind = Spec.Kind(name);
        if (kind is null || !kind.Panel)
        {
            var suggestion = Spec.SuggestKind(name, Spec.PanelKinds);
            _diagnostics.Add(Diagnostic.Error("KW201",
                name.Length == 0 ? "A panel needs a kind: `panel relation/venn`, `panel text/plain`…" :
                kind is null ? $"There is no kind `{name}`." : $"A `{name}` cannot be a panel: it needs the whole slide.",
                value?.Span ?? keyword.Span,
                suggestion is not null && suggestion != name ? $"Did you mean `{suggestion}`?" : "Panels: " + string.Join(", ", Spec.PanelKinds) + "."));
            return;
        }
        var panel = new Slide { Kind = kind, Node = line, Index = split.Index, Section = split.Section };
        panel.Marks.AddRange(marks);
        CheckMarks(marks, MarkPlace.Panel, "a `panel` line");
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

    private static List<Para> SplitRow(string text, int rowStart)
    {
        text = text.TrimEnd();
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
                cells.Add(ParsePara(cell, new TextSpan(rowStart + start + lead, cell.Length)));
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
                    // `**青い光**{blue}`: the strong words in a color of their own.
                    string? color = null;
                    if (close + 2 < text.Length && text[close + 2] == '{' && text.IndexOf('}', close + 3) is var end and > 0
                        && Hues.IsColor(text[(close + 3)..end].Trim()))
                        color = text[(close + 3)..end].Trim();
                    inlines.Add(new Inline(text[(i + 2)..close], InlineStyle.Strong) { Color = color });
                    i = color is null ? close + 2 : text.IndexOf('}', close + 3) + 1;
                    continue;
                }
            }
            // `^4^` raised, `~2~` lowered: a short run with no spaces between the marks (else the marks are text).
            else if (text[i] is '^' or '~' && text.IndexOf(text[i], i + 1) is var end and > 0 && end - i - 1 is > 0 and <= 12
                && !text.AsSpan(i + 1, end - i - 1).Contains(' '))
            {
                Flush();
                inlines.Add(new Inline(text[(i + 1)..end], text[i] == '^' ? InlineStyle.Super : InlineStyle.Sub));
                i = end + 1;
                continue;
            }
            // A written ⁴ or ₂ (rarely in the faces) is set as a raised or lowered plain digit.
            else if (Scripts.IndexOf(text[i]) is var k and >= 0)
            {
                Flush();
                var raised = k < Scripts.Length / 2;
                var run = new System.Text.StringBuilder();
                while (i < text.Length && Scripts.IndexOf(text[i]) is var j and >= 0 && j < Scripts.Length / 2 == raised)
                {
                    run.Append(ScriptBase[j % ScriptBase.Length]);
                    i++;
                }
                inlines.Add(new Inline(run.ToString(), raised ? InlineStyle.Super : InlineStyle.Sub));
                continue;
            }
            plain.Append(text[i]);
            i++;
        }
        Flush();
        return new Para(inlines, span);
    }

    /// <summary>The superscript characters, then the subscript ones, in the order of <see cref="ScriptBase"/>.</summary>
    private const string Scripts = "⁰¹²³⁴⁵⁶⁷⁸⁹⁺⁻⁼⁽⁾" + "₀₁₂₃₄₅₆₇₈₉₊₋₌₍₎";
    private const string ScriptBase = "0123456789+-=()";
}
