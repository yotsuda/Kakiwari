using System.Text;
using System.Text.Json;
using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari;

/// <summary>Text the command line and the language server both hand out: findings, the story, the guide.</summary>
public static class Report
{
    /// <summary>
    /// A finding as an author reads it: where (file, line), what, then where in the terms they think in
    /// (the slide and its point, and the line itself), then what to do.
    /// </summary>
    public static string Format(Diagnostic d, Compilation c, string file)
    {
        var text = c.Tree.Text;
        var p = text.GetLinePosition(d.Span.Start);
        var severity = d.Severity.ToString().ToLowerInvariant();
        var sb = new StringBuilder($"{file}:{p.Line + 1}:{p.Character + 1}: {severity} {d.Code}: {d.Message}");
        var slide = c.Deck.Slides.FirstOrDefault(s => s.Node.FullSpan.Contains(d.Span.Start));
        if (slide is not null) sb.Append($"\n    in slide {slide.Index + 1} ({slide.Kind.Id}): {slide.Field("point")?.Plain.Replace("\n", " / ") ?? ""}".TrimEnd());
        var end = p.Line + 1 < text.LineCount ? text.LineStart(p.Line + 1) : text.Length;
        var source = text.Text[text.LineStart(p.Line)..end].TrimEnd();
        if (source.Trim().Length > 0) sb.Append($"\n    | {source}");
        if (d.Hint is not null) sb.Append($"\n    → {d.Hint}");
        return sb.ToString();
    }

    public static string Json(Compilation c, string file)
    {
        var items = c.Diagnostics.Select(d =>
        {
            var p = c.Tree.Text.GetLinePosition(d.Span.Start);
            var slide = c.Deck.Slides.LastOrDefault(s => s.Node.FullSpan.Start <= d.Span.Start);
            return new
            {
                file,
                line = p.Line + 1,
                column = p.Character + 1,
                severity = d.Severity.ToString().ToLowerInvariant(),
                code = d.Code,
                slide = slide is null ? (int?)null : slide.Index + 1,
                message = d.Message,
                hint = d.Hint,
            };
        });
        return JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>
    /// The deck as its argument: the brief, each section's story, each slide's point. Read on its own it
    /// should make sense; if it does not, no layout will save the deck.
    /// </summary>
    public static string Story(Compilation c)
    {
        var deck = c.Deck;
        var sb = new StringBuilder();
        sb.AppendLine(deck.Title.Length > 0 ? deck.Title : "(untitled)");
        foreach (var key in new[] { "audience", "goal", "time" })
            if (deck.Brief.TryGetValue(key, out var v)) sb.AppendLine($"  {key}: {v.Plain}");
        var (handout, skipped) = (deck.Slides.Count(s => s.Handout), deck.Slides.Count(s => s.Skipped && !s.Handout));
        var counts = skipped + handout == 0 ? ""
            : $" ({deck.Slides.Count - skipped - handout} presented" + (skipped > 0 ? $", {skipped} skipped" : "") + (handout > 0 ? $", {handout} for the handout only" : "") + ")";
        sb.AppendLine($"  {deck.Slides.Count} slides{counts}, palette {deck.Theme.Name}");

        Section? section = null;
        foreach (var slide in deck.Slides)
        {
            if (slide.Section != section)
            {
                section = slide.Section;
                if (section is not null)
                {
                    sb.AppendLine();
                    sb.AppendLine($"{section.Ordinal}. {section.Title}" + (section.Story is { } s ? $" — {s.Plain}" : ""));
                }
            }
            var text = slide.Kind.Name switch
            {
                "cover" => slide.Field("point")?.Plain ?? c.Deck.Title,
                "divider" => "(section opener)",
                _ => slide.Field("point")?.Plain,
            } ?? "(no point)";
            var errors = c.Slides[slide.Index].Diagnostics.Count(d => d.Severity == Severity.Error);
            var mark = (slide.Handout ? "  (handout: not presented, in the PDF)" : slide.Skipped ? "  (skip: not presented)" : "") + (errors > 0 ? $"  ✗{errors}" : "");
            sb.AppendLine($"  {slide.Index + 1,2} {slide.Kind.Id,-18} {text.Replace("\n", " / ")}{mark}");
            if (Steps(c.Slides[slide.Index]) is { } steps) sb.AppendLine($"     {"",-18} {steps}");
        }
        return sb.ToString();
    }

    /// <summary>
    /// What each click of a built slide shows, as the speaker will step through it:
    /// <c>steps (reveal): 0 headline · 1 Q1 · 2 Q2 · 3 Q4 (key)</c>, each step by the number <c>@step(n)</c> gives it
    /// (on a part or on a note line), 0 for what is there from the start. Null for a slide that is not built.
    /// </summary>
    public static string? Steps(Kakiwari.Layout.SlideLayout layout)
    {
        if (layout.Build == Kakiwari.Layout.BuildMode.None) return null;
        string Name(Kakiwari.Layout.BuildPart p)
        {
            var label = p.Label.Replace("\n", " ").Trim();
            if (label.Length > 24) label = label[..23] + "…";
            return p.Key ? $"{label} (key)" : label;
        }
        var byStep = layout.Parts.GroupBy(p => p.Step).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(Name)));
        var focus = layout.Build == Kakiwari.Layout.BuildMode.Focus;
        // Each step is named by the number `@step(n)` gives it, so a note's `@step(3)` is read off this line
        // as it is: 0 is what is there from the start, the numbers after it are the parts' own.
        var written = layout.Parts.GroupBy(p => p.Step).ToDictionary(g => g.Key, g => g.First().Written);
        var clicks = Enumerable.Range(0, layout.Steps.Count).Select(k =>
        {
            var parts = byStep.GetValueOrDefault(k, "");
            if (k == 0) return $"0 {(focus ? "everything" : "headline")}{(parts.Length > 0 && !focus ? ", " + parts : "")}";
            return $"{written.GetValueOrDefault(k, k)} {(focus ? "focus on " : "")}{(parts.Length > 0 ? parts : "—")}";
        });
        return $"steps ({(focus ? "focus" : "reveal")}): {string.Join(" · ", clicks)}";
    }

    /// <summary>The reference half of the guide, generated from <see cref="Spec"/> so it cannot drift from the language.</summary>
    public static string Reference()
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Deck brief (indented under `deck <title>`)");
        sb.AppendLine();
        foreach (var f in Spec.DeckFields) sb.AppendLine($"- `{f.Name}` — {f.Doc}");
        sb.AppendLine();
        sb.AppendLine("## Section (`section <title>`)");
        sb.AppendLine();
        foreach (var f in Spec.SectionFields) sb.AppendLine($"- `{f.Name}` — {f.Doc}");
        sb.AppendLine();
        sb.AppendLine("## The content every slide holds");
        sb.AppendLine();
        foreach (var f in Spec.ContentFields.Concat(Spec.CommonFields)) sb.AppendLine($"- `{f.Name}` — {f.Doc}");
        sb.AppendLine("- `- <label>` — an item; lines indented under it are its text, bullets under it its children.");
        sb.AppendLine("- `| a | b |` — a table row; ``` — a code block; `edge a -> b [label]` — an arrow between two named items.");
        sb.AppendLine();
        sb.AppendLine("Every kind reads this same content and draws what it can; what it does not draw is kept and reported as not shown (KW211).");
        foreach (var (category, doc) in Spec.Categories)
        {
            sb.AppendLine();
            sb.AppendLine($"## `{category}/` — {doc}");
            foreach (var k in Spec.InCategory(category))
            {
                sb.AppendLine();
                sb.AppendLine($"### `{k.Id}` — {k.Doc}");
                sb.AppendLine();
                var draws = new[] { (Shows.Sub, "`sub`"), (Shows.Body, "`body`"), (Shows.Items, "items"), (Shows.Rows, "rows"), (Shows.Code, "code"), (Shows.Edges, "edges") }
                    .Where(p => k.Draws(p.Item1)).Select(p => p.Item2).ToList();
                sb.AppendLine($"- Draws: the point{string.Concat(draws.Select(d => ", " + d))}.");
                foreach (var f in k.Fields) sb.AppendLine($"- `{f.Name}` — {f.Doc}");
                if (k.ItemDoc is not null) sb.AppendLine($"- {(k.Name == "split" ? "Panels" : "Items")}{(k.MaxItems > 0 ? $" ×{k.MinItems}–{k.MaxItems}" : "")} — {k.ItemDoc}");
                if (k.Example.Length > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("```kakiwari");
                    sb.AppendLine(k.Example);
                    sb.AppendLine("```");
                }
            }
        }
        return sb.ToString();
    }
}
