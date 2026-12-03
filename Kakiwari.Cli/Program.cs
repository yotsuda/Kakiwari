using System.Text;
using Kakiwari;
using Kakiwari.Render;

Console.OutputEncoding = Encoding.UTF8;

const string Usage = """
    kakiwari — slides an AI can typeset

      kakiwari guide                    How to write a deck (read this first)
      kakiwari story <deck.kwr>         The argument: brief, sections, one point per slide
      kakiwari check <deck.kwr> [--json]
                                        Every finding, measured; exit code 1 on an error
      kakiwari build <deck.kwr> [--out <dir>]
                                        SVG and PNG per slide, deck.pdf, deck.pptx (editable), deck.html (one file) and sheet.png
    """;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    Console.WriteLine(Usage);
    return 0;
}

switch (args[0])
{
    case "guide":
    {
        using var stream = typeof(Report).Assembly.GetManifestResourceStream("GUIDE_FOR_LLM.md")
                           ?? System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("GUIDE_FOR_LLM.md");
        if (stream is not null) Console.WriteLine(new StreamReader(stream).ReadToEnd());
        Console.WriteLine();
        Console.WriteLine("# Reference");
        Console.WriteLine();
        Console.WriteLine(Report.Reference());
        return 0;
    }

    case "story" or "check" or "build" when args.Length >= 2:
    {
        var file = args[1];
        if (!File.Exists(file))
        {
            Console.Error.WriteLine($"No file: {file}");
            return 2;
        }

        var compilation = Compilation.Create(File.ReadAllText(file), file);
        var name = Path.GetFileName(file);

        if (args[0] == "story")
        {
            Console.Write(Report.Story(compilation));
            return 0;
        }

        if (args[0] == "check" && args.Contains("--json"))
        {
            Console.WriteLine(Report.Json(compilation, name));
        }
        else
        {
            foreach (var d in compilation.Diagnostics) Console.WriteLine(Report.Format(d, compilation.Tree.Text, name));
            var errors = compilation.Diagnostics.Count(d => d.Severity == Severity.Error);
            var warnings = compilation.Diagnostics.Count(d => d.Severity == Severity.Warning);
            Console.WriteLine($"{compilation.Slides.Count} slides: {errors} error(s), {warnings} warning(s).");
        }

        if (args[0] == "build")
        {
            var outIndex = Array.IndexOf(args, "--out");
            var dir = outIndex >= 0 && outIndex + 1 < args.Length
                ? args[outIndex + 1]
                : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, "out", Path.GetFileNameWithoutExtension(file));
            Directory.CreateDirectory(dir);
            foreach (var slide in compilation.Slides)
            {
                var n = (slide.Index + 1).ToString("00");
                File.WriteAllText(Path.Combine(dir, $"slide-{n}.svg"), SvgRenderer.Render(slide, compilation.Fonts));
                File.WriteAllBytes(Path.Combine(dir, $"slide-{n}.png"), SkiaRenderer.Png(slide, compilation.Fonts));
                // A built slide: a picture per step as well, to look at how it unfolds.
                for (var k = 0; k < slide.Steps.Count; k++)
                    File.WriteAllBytes(Path.Combine(dir, $"slide-{n}-step-{k + 1}.png"), SkiaRenderer.Png(slide, compilation.Fonts, 0.5f, k));
            }
            using (var pdf = File.Create(Path.Combine(dir, "deck.pdf"))) SkiaRenderer.Pdf(compilation.Presented, compilation.Fonts, pdf);
            File.WriteAllBytes(Path.Combine(dir, "sheet.png"), SkiaRenderer.ContactSheet(compilation.Slides, compilation.Fonts));
            using (var pptx = File.Create(Path.Combine(dir, "deck.pptx"))) PptxWriter.Write(compilation, pptx);
            File.WriteAllText(Path.Combine(dir, "deck.html"), HtmlWriter.Write(compilation));
            Console.WriteLine($"Wrote {compilation.Slides.Count} slides, deck.pdf, deck.pptx, deck.html and sheet.png to {Path.GetFullPath(dir)}");
        }

        return compilation.Diagnostics.Any(d => d.Severity == Severity.Error) ? 1 : 0;
    }

    default:
        Console.Error.WriteLine(Usage);
        return 2;
}
