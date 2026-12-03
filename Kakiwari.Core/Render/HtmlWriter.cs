using System.Net;
using System.Text;

namespace Kakiwari.Render;

/// <summary>
/// The deck as one HTML file that needs nothing else: every slide as SVG with its text outlined (so it
/// shows as laid out on a machine without the faces), and the player (Render/Player): arrows, space or a
/// click to go on, O for the overview, F for full screen, a swipe on a phone, #5 in the address to open
/// slide 5, and P to present with the presenter's view on another monitor.
/// </summary>
public static class HtmlWriter
{
    /// <summary>An arriving element's group attributes: how it comes in, over which box, when and for how long.</summary>
    private static string Arrival(Layout.Transition.Arrival a, Layout.Motion motion)
    {
        static string F(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        var p = a.Part;
        var fx = p.Entrance switch
        {
            Layout.Entrance.Rise => "rise",
            Layout.Entrance.WipeUp => "wipe-up",
            Layout.Entrance.WipeRight => "wipe-right",
            Layout.Entrance.WipeDown => "wipe-down",
            Layout.Entrance.Sweep when a.Element is Layout.PolygonElement => "sweep",   // the slice; its label fades
            _ => "fade",
        };
        return $"class=\"in\" data-fx=\"{fx}\" data-box=\"{F(p.X)} {F(p.Y)} {F(p.W)} {F(p.H)}\" data-c=\"{F(p.Cx)} {F(p.Cy)}\" data-a=\"{F(p.From)} {F(p.Degrees)}\" "
            + $"data-delay=\"{a.Delay}\" data-dur=\"{a.Duration}\" data-rise=\"{F(motion.Rise)}\" data-over=\"{(motion.Overshoot ? 1 : 0)}\"";
    }

    /// <summary>The player's own files (Render/Player), built into the assembly.</summary>
    private static string Player(string name)
    {
        using var stream = typeof(HtmlWriter).Assembly.GetManifestResourceStream("Kakiwari.Player." + name)
            ?? throw new InvalidOperationException("The player's " + name + " is not built in.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static string Write(Compilation compilation)
    {
        var title = WebUtility.HtmlEncode(compilation.Deck.Title.Length > 0 ? compilation.Deck.Title : "Kakiwari");
        var slides = new StringBuilder();
        foreach (var slide in compilation.Presented)
        {
            // A built slide holds a picture per step; the player shows one at a time, the overview the last.
            slides.Append("<section class=\"slide\">");
            if (slide.Steps.Count == 0) slides.Append(SvgRenderer.Render(slide, compilation.Fonts, outlineText: true));
            else for (var k = 0; k < slide.Steps.Count; k++)
            {
                // What comes in on this click, marked for the script to move it as the deck's motion theme says.
                var motion = compilation.Deck.Theme.Motion;
                var wrap = new Dictionary<Layout.Element, string>(ReferenceEqualityComparer.Instance);
                foreach (var a in Layout.Transition.Entering(slide, k, motion)) wrap.TryAdd(a.Element, Arrival(a, motion));
                var svg = SvgRenderer.Render(slide, compilation.Fonts, outlineText: true, step: k, wrap: wrap);
                if (slide.Build == Layout.BuildMode.Focus && k > 0 && motion.Crossfade > 0)
                    svg = svg.Insert(4, $" data-fade=\"{motion.Crossfade}\"");   // after "<svg"
                slides.Append(svg);
            }
            slides.Append("</section>\n");
        }

        // What the presenter's view says about each slide: its point (or title) and its notes.
        var info = compilation.Presented.Select(layout =>
        {
            var s = compilation.Deck.Slides[layout.Index];
            var label = s.Kind.Name switch
            {
                "cover" => s.Field("point")?.Plain ?? compilation.Deck.Title,
                "divider" => s.Section?.Title,
                _ => s.Field("point")?.Plain,
            } ?? s.Kind.Id;
            // Each line of the note, with the click it is said at when it is marked `@step(n)` (null: always).
            var clickOf = layout.Parts.GroupBy(p => p.Written).ToDictionary(g => g.Key, g => g.First().Step);
            var notes = s.Field("note")?.Lines.Select(l => new
            {
                text = l.Plain,
                step = l.Step is { } n ? (int?)(n == 0 ? 0 : clickOf.GetValueOrDefault(n, n)) : null,
            }).ToList();
            return new { label = label.Replace('\n', ' '), notes };
        });
        var data = System.Text.Json.JsonSerializer.Serialize(new { title = compilation.Deck.Title, minutes = compilation.Deck.Minutes, slides = info })
            .Replace("</", "<\\/");   // never closes the script element it sits in

        return $$"""
            <!DOCTYPE html>
            <html lang="{{WebUtility.HtmlEncode(compilation.Deck.Lang)}}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="generator" content="Kakiwari">
            <title>{{title}}</title>
            <style>
            {{Player("player.css")}}
            </style>
            </head>
            <body>
            <main id="deck">
            {{slides}}</main>
            <div id="count"></div>
            <div id="cover"></div>
            <div id="hint"></div>
            <div id="presenter">
              <div class="now"><div class="frame"><div class="dark"></div></div><div class="point"></div></div>
              <div class="side"><div class="next-label"></div><div class="frame next"></div><div class="notes"></div></div>
              <div class="bar">
                <span class="position"></span><span class="elapsed"></span><span class="pace"></span><span class="clock"></span>
                <span class="status"></span><button class="swap"></button><button class="move" hidden></button>
              </div>
            </div>
            <script type="application/json" id="kw-data">{{data}}</script>
            <script>
            {{Player("player.js")}}
            </script>
            </body>
            </html>
            """;
    }
}
