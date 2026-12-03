namespace Kakiwari.Render;

/// <summary>Writing a deck to a file to hand on: the one place the command line, the language server and the MCP tools share.</summary>
public static class Exporter
{
    public static readonly IReadOnlyList<string> Formats = ["pptx", "html", "pdf"];

    /// <summary>Beside the deck, with the format's extension.</summary>
    public static string DefaultPath(string deckPath, string format) => Path.ChangeExtension(deckPath, "." + format);

    /// <summary>Writes the file; on failure says why in words a person can act on.</summary>
    public static (bool Ok, string Message) Write(Compilation compilation, string format, string target)
    {
        format = format.Trim().ToLowerInvariant();
        if (!Formats.Contains(format)) return (false, $"There is no format `{format}`: {string.Join(", ", Formats)}.");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
            switch (format)
            {
                case "pptx":
                    using (var stream = File.Create(target)) PptxWriter.Write(compilation, stream);
                    break;
                case "pdf":
                    using (var stream = File.Create(target)) SkiaRenderer.Pdf(compilation.Presented, compilation.Fonts, stream);
                    break;
                case "html":
                    File.WriteAllText(target, HtmlWriter.Write(compilation));
                    break;
            }
        }
        catch (IOException e)
        {
            return (false, $"Cannot write {Path.GetFileName(target)}: {e.Message} If it is open in another program, close it and try again.");
        }
        catch (UnauthorizedAccessException e)
        {
            return (false, $"Cannot write {Path.GetFileName(target)}: {e.Message}");
        }

        var errors = compilation.Diagnostics.Count(d => d.Severity == Severity.Error);
        var skipped = compilation.Slides.Count - compilation.Presented.Count;
        var left = skipped == 0 ? "" : format == "pptx" ? $" ({skipped} skipped, kept as hidden slides)" : $" ({skipped} skipped, left out)";
        return (true, $"Wrote {target}: {compilation.Presented.Count} slides{left}." + (errors > 0 ? $" The deck still has {errors} error(s)." : ""));
    }
}
