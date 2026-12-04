using System.Runtime.CompilerServices;
using Kakiwari.Language;
using Kakiwari.Layout;
using Kakiwari.Syntax;

namespace Kakiwari;

/// <summary>
/// One deck, compiled: parsed, bound, laid out and checked. Give it the previous compilation and every
/// slide whose green node came over unchanged (and whose section and look are the same) keeps its layout:
/// typing in one slide lays out that slide only.
/// </summary>
public sealed class Compilation
{
    /// <summary>A slide's layout with what it depended on: the theme (one string for every slide) and the slide's own context.</summary>
    private sealed record Cached(string Look, string Context, SlideLayout Layout);

    private readonly ConditionalWeakTable<GreenNode, Cached> _cache;

    private Compilation(SyntaxTree tree, Deck deck, IReadOnlyList<SlideLayout> slides,
        IReadOnlyList<Diagnostic> diagnostics, int laidOut, ConditionalWeakTable<GreenNode, Cached> cache, FontSet fonts)
    {
        Tree = tree;
        Deck = deck;
        Slides = slides;
        Diagnostics = diagnostics;
        LaidOut = laidOut;
        _cache = cache;
        Fonts = fonts;
    }

    public SyntaxTree Tree { get; }

    public Deck Deck { get; }

    /// <summary>One layout per slide, in deck order, page numbers drawn.</summary>
    public IReadOnlyList<SlideLayout> Slides { get; }

    /// <summary>The slides of the talk: all but those marked <c>@skip</c> or <c>@handout</c>. What the HTML player shows.</summary>
    public IReadOnlyList<SlideLayout> Presented => field ??= Slides.Where(s => !s.Skipped).ToList();

    /// <summary>The slides of the handout: the talk and those marked <c>@handout</c>, in deck order. What the PDF shows.</summary>
    public IReadOnlyList<SlideLayout> Printed => field ??= Slides.Where(s => !s.Skipped || s.Handout).ToList();

    /// <summary>Everything found, in source order: syntax, meaning, measurement.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>How many slides were laid out afresh rather than taken from the previous compilation.</summary>
    public int LaidOut { get; }

    public FontSet Fonts { get; }

    public static Compilation Create(string text, string? path = null, Compilation? previous = null, FontSet? fonts = null)
    {
        var directory = path is null ? null : Path.GetDirectoryName(Path.GetFullPath(path));
        var tree = SyntaxTree.Parse(text, previous?.Tree);
        var (deck, bindDiagnostics) = Binder.Bind(tree, directory, themeFile: path?.EndsWith(".kwt", StringComparison.OrdinalIgnoreCase) == true);
        fonts ??= FontSet.For(deck.Theme);
        var layouter = new SlideLayouter(deck, fonts, directory);
        var cache = previous?._cache ?? new ConditionalWeakTable<GreenNode, Cached>();

        var slides = new List<SlideLayout>();
        var diagnostics = new List<Diagnostic>(tree.Diagnostics);
        diagnostics.AddRange(bindDiagnostics);
        var laidOut = 0;
        var pageNumber = 0;

        var look = LookOf(deck);
        foreach (var slide in deck.Slides)
        {
            var context = ContextOf(deck, slide) + "|" + layouter.ImageStamp(slide);
            SlideLayout body;
            var fresh = false;
            if (cache.TryGetValue(slide.Green, out var hit) && hit.Context == context && hit.Look == look)
            {
                body = Rebase(hit.Layout, slide);
            }
            else
            {
                body = layouter.Layout(slide);
                cache.AddOrUpdate(slide.Green, new Cached(look, context, Rebase(body, slide, toZero: true)));
                laidOut++;
                fresh = true;
            }

            // A skipped slide is not a page: it has no number, and the pages after it go on without it. A
            // handout slide is a page of the PDF, and numbered as one.
            var numbered = !slide.Skipped || slide.Handout;
            if (numbered) pageNumber++;
            var page = new SlideLayout
            {
                Index = slide.Index, Background = body.Background, Skipped = slide.Skipped, Handout = slide.Handout, Build = body.Build, Backdrop = body.Backdrop,
                Fresh = fresh, PageNumber = numbered ? pageNumber : 0,
            };
            IReadOnlyList<Element> number = numbered ? layouter.PageNumber(slide, pageNumber) : [];
            page.Elements.AddRange(body.Elements);
            page.Elements.AddRange(number);
            page.Steps.AddRange(body.Steps.Select(s => (IReadOnlyList<Element>)s.Concat(number).ToList()));
            page.Diagnostics.AddRange(body.Diagnostics);
            page.Regions.AddRange(body.Regions);
            page.Hits.AddRange(body.Hits);
            page.Parts.AddRange(body.Parts);
            slides.Add(page);
            diagnostics.AddRange(body.Diagnostics);
        }

        foreach (var family in fonts.Missing)
        {
            diagnostics.Add(Diagnostic.Warning("KW210",
                $"The font \"{family}\" is not installed here; measured with \"{fonts.SansFamily}\" instead.",
                deck.FontsSpan ?? new TextSpan(0, 0),
                "Install the family, or name one that is installed. Lines break where the installed font puts them."));
        }

        // The same finding from every slide (a backdrop's mistake, drawn under each) is one finding.
        diagnostics = diagnostics.Distinct().ToList();
        diagnostics.Sort((a, b) => a.Span.Start.CompareTo(b.Span.Start));
        return new Compilation(tree, deck, slides, diagnostics, laidOut, cache, fonts);
    }

    /// <summary>
    /// What every slide's layout depends on, made once a compilation: the theme (its colors and names print; its
    /// backdrops are drawings, so their text goes in as well, and its frames).
    /// </summary>
    private static string LookOf(Deck deck)
    {
        var backdrops = string.Join("|", deck.Theme.Backdrops.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + string.Join("\n", kv.Value.Lines)));
        var frames = string.Join("|", deck.Theme.Frames.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value));
        return $"{deck.Theme}|{backdrops}|{frames}";
    }

    /// <summary>What a slide's layout depends on besides its own text and the theme: its section, where it shows it.</summary>
    private static string ContextOf(Deck deck, Slide slide)
    {
        var s = slide.Section;
        var showsSection = slide.Kind.Name == "divider" || (deck.Theme.SectionLabel && slide.Kind.Name != "cover");
        var section = showsSection && s is not null ? $"{s.Ordinal}|{s.Title}|{s.Story?.Plain}" : "";
        return section;
    }

    /// <summary>
    /// A cached layout's diagnostics and regions point into the text the slide had when it was laid
    /// out. The cache keeps them relative to the slide's start, and each use moves them to where the
    /// slide stands now.
    /// </summary>
    private static SlideLayout Rebase(SlideLayout layout, Slide slide, bool toZero = false)
    {
        var delta = toZero ? -slide.Node.Position : slide.Node.Position;
        var moved = new SlideLayout { Index = slide.Index, Background = layout.Background, Build = layout.Build, Backdrop = layout.Backdrop };
        moved.Elements.AddRange(layout.Elements);
        moved.Steps.AddRange(layout.Steps);
        moved.Parts.AddRange(layout.Parts);
        moved.Diagnostics.AddRange(layout.Diagnostics.Select(d => d with { Span = new TextSpan(d.Span.Start + delta, d.Span.Length) }));
        moved.Regions.AddRange(layout.Regions.Select(r => r with { Span = new TextSpan(r.Span.Start + delta, r.Span.Length) }));
        moved.Hits.AddRange(layout.Hits.Select(h => h with { Span = new TextSpan(h.Span.Start + delta, h.Span.Length) }));
        return moved;
    }
}
