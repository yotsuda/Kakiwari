using System.Text;
using System.Text.Json;
using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari;

/// <summary>Text the command line and the language server both hand out: findings, the story, the guide.</summary>
public static class Report
{
    public static string Format(Diagnostic d, SourceText text, string file)
    {
        var p = text.GetLinePosition(d.Span.Start);
        var severity = d.Severity.ToString().ToLowerInvariant();
        var line = $"{file}:{p.Line + 1}:{p.Character + 1}: {severity} {d.Code}: {d.Message}";
        return d.Hint is null ? line : $"{line}\n    → {d.Hint}";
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
        sb.AppendLine($"  {deck.Slides.Count} slides, look {deck.Theme.Name}");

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
                "cover" => slide.Field("title")?.Plain,
                "divider" => "(section opener)",
                _ => slide.Field("point")?.Plain,
            } ?? "(no point)";
            var errors = c.Slides[slide.Index].Diagnostics.Count(d => d.Severity == Severity.Error);
            var mark = errors > 0 ? $"  ✗{errors}" : "";
            sb.AppendLine($"  {slide.Index + 1,2} {slide.Kind.Name,-9} {text.Replace("\n", " / ")}{mark}");
        }
        return sb.ToString();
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
        sb.AppendLine("## Fields every slide takes");
        sb.AppendLine();
        foreach (var f in Spec.CommonFields) sb.AppendLine($"- `{f.Name}` — {f.Doc}");
        sb.AppendLine();
        sb.AppendLine("## Slide kinds (`slide <kind>`)");
        foreach (var k in Spec.Kinds)
        {
            sb.AppendLine();
            sb.AppendLine($"### `{k.Name}` — {k.Doc}");
            sb.AppendLine();
            foreach (var f in k.Fields) sb.AppendLine($"- `{f.Name}`{(f.Required ? " (required)" : "")} — {f.Doc}");
            if (k.Item is not null) sb.AppendLine($"- `{k.Item}` ×{k.MinItems}–{k.MaxItems} — {k.ItemDoc}");
            if (k.Edges) sb.AppendLine("- `edge <name> -> <name> [label]` — an arrow between two nodes.");
            if (k.Bullets) sb.AppendLine($"- `- text` ×{k.MinItems}–{k.MaxItems} — one bullet per line.");
            if (k.Table) sb.AppendLine("- `| a | b |` — one row per line; the first row is the header.");
            if (k.Code) sb.AppendLine("- a ``` fenced block.");
            if (k.Example.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("```kakiwari");
                sb.AppendLine(k.Example);
                sb.AppendLine("```");
            }
        }
        return sb.ToString();
    }
}
