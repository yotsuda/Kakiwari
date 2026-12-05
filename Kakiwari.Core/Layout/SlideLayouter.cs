using Kakiwari.Language;
using Kakiwari.Syntax;
using SkiaSharp;

namespace Kakiwari.Layout;

/// <summary>
/// Lays out one slide on the 1920×1080 canvas and reports what it measured (KW3xx). The rules a
/// presentation designer keeps in their head are fixed here instead: 128 px margins, one type scale,
/// the headline always at the top margin, nothing below y 920 but the footer, and when the content does
/// not fit it is reported, never shrunk.
/// </summary>
public sealed partial class SlideLayouter(Deck deck, FontSet fonts, string? baseDirectory = null)
{
    public const float W = SlideLayout.Width, H = SlideLayout.Height, Margin = 128;
    public const float Right = W - Margin, ContentWidth = W - 2 * Margin;
    /// <summary>Content slides keep the band below for the page number and the source.</summary>
    public const float SafeBottom = H - 160;

    public static readonly TextStyle BaseDisplay = new(112, Bold: true, Leading: 1.18f, Head: true);
    public static readonly TextStyle Head = new(56, Bold: true, Leading: 1.28f, Head: true);
    public static readonly TextStyle BaseSub = new(40, Leading: 1.4f);
    public static readonly TextStyle BaseBody = new(32, Leading: 1.6f);
    public static readonly TextStyle BaseSmall = new(24, Leading: 1.4f);

    /// <summary>
    /// How much larger than usual this slide's text is set: 1, or more when the kind's content would use
    /// little of the space under the headline (see <see cref="Layout"/>). The headline never grows, so
    /// headlines stay alike from slide to slide.
    /// </summary>
    private float _grow = 1;
    // Grown, the levels keep their order: a card heading stays under the headline (56), body text under the
    // headings; the big figures of `list/stats` grow the whole factor.
    private TextStyle Display => Grown(BaseDisplay, float.MaxValue);
    private TextStyle Sub => Grown(BaseSub, 48);
    private TextStyle Body => Grown(BaseBody, 40);
    private TextStyle Small => Grown(BaseSmall, 30);
    private TextStyle Grown(TextStyle s, float cap) => _grow == 1 ? s : s with { Size = MathF.Min(cap, MathF.Round(s.Size * _grow)) };
    public static readonly TextStyle Mono = new(28, Leading: 1.5f);

    // The rectangle a kind lays out in: the slide's content area, or one panel of a split slide.
    private float AreaLeft = Margin, AreaWidth = ContentWidth, AreaTop = Margin, AreaBottom = SafeBottom;
    private float AreaRight => AreaLeft + AreaWidth;
    private float AreaCenter => AreaLeft + AreaWidth / 2;
    private bool _inPanel;

    private SlideLayout _out = null!;
    /// <summary>What strong words are drawn in where the emphasis would not show (a headline on a band of it).</summary>
    private Rgb? _strongInk;
    /// <summary>This slide's frame, from the theme: where its content goes.</summary>
    private Frame _frame = Frame.Default;

    /// <summary>
    /// The kind of slide a theme draws and frames apart: the cover, a divider, the closing slide, or the rest (none for a
    /// photo); the rest laid out wide (<see cref="_wide"/>) is the theme's `wide`.
    /// </summary>
    private string? RoleOf(Slide slide) => slide.Kind.Name switch
    {
        "photo" => null,
        "cover" or "divider" or "closing" => slide.Kind.Name,
        _ => _wide ? "wide" : "base",
    };

    /// <summary>
    /// A slide of a theme with a headline column, laid out again with the headline at the top and the content across
    /// the frame, because beside the column it overflowed: its frame and backdrop are the theme's `wide`.
    /// </summary>
    private bool _wide;

    /// <summary>
    /// Whether a slide may be laid out wide: a body slide under a headline column, where the theme draws a `wide`
    /// backdrop (or puts the column on no ground, so its `base` serves).
    /// </summary>
    private bool CanWiden(Slide slide) => slide.Kind.Name is not ("photo" or "cover" or "divider" or "closing")
        && deck.Theme.Headline is { Side: true } column && (column.Ground is null || deck.Theme.Backdrops.ContainsKey("wide"));

    /// <summary>What a slide too full beside a headline column reports: an overflow, a line too wide, a headline too long.</summary>
    private static int Crowded(SlideLayout layout) => layout.Diagnostics.Count(d => d.Code is "KW301" or "KW302" or "KW311");
    private Palette _p = null!;
    private Slide _slide = null!;
    private float _bottomLimit;
    private (float Over, TextSpan Span)? _overflow;
    private float _maxRight;
    private readonly HashSet<int> _brokenReported = [];
    /// <summary>The color names outside the palette already reported on this slide (`**word**{teal}`).</summary>
    private readonly HashSet<string> _paletteReported = [];

    private Palette PaletteOf(Slide slide)
    {
        if (slide.Kind.Name == "photo")
        {
            // Light text over a dark scrim, whatever the look: Bg is the scrim's color.
            var t = deck.Theme;
            var (light, dark) = t.Bg.Luminance > t.Fg.Luminance ? (t.Bg, t.Fg) : (t.Fg, t.Bg);
            return new Palette(dark, dark, light, light, light, dark, light);
        }
        return deck.Theme.For(slide.Field("tone")?.Plain.Trim() ?? slide.Kind.Name switch
        {
            "divider" => "surface",
            "closing" => "emphasis",
            _ => "base",
        });
    }

    /// <summary>
    /// The slide without its page number, so that it depends on nothing but its own text, its section
    /// and the look: what the compilation caches under the slide's green node.
    /// </summary>
    /// <summary>The kinds set larger when they would use little of the space: text and parallel items, not drawn diagrams.</summary>
    private static readonly HashSet<string> Growable = ["steps", "cards", "stats", "compare", "timeline", "chevron", "plain", "cycle", "sequence"];

    /// <summary>How much of the body the last pass used, and how much there was.</summary>
    private (float Used, float Room)? _use;

    /// <summary>What a kind that stretches its boxes (cards) would take unstretched: what <see cref="_use"/> measures.</summary>
    private float? _naturalHeight;

    public SlideLayout Layout(Slide slide)
    {
        _grow = 1;
        _wide = false;
        var layout = Pass(slide, null);
        // Too full beside a headline column: laid out again with the headline at the top, kept if it reports less.
        if (CanWiden(slide) && Crowded(layout) > 0)
        {
            _wide = true;
            var wide = Pass(slide, null);
            if (Crowded(wide) < Crowded(layout)) layout = wide;
            else
            {
                _wide = false;
                layout = Pass(slide, null);   // the parts of a build are read from the last pass
            }
        }
        // A few short items under a headline leave most of the slide empty, and small text in it is what the back
        // of the room cannot read. Such a slide is set again larger (up to 1.5 times), so that its content fills
        // about three quarters of the room; the larger setting is kept only if it reports nothing new (no
        // overflow, no word split, no line broken again).
        if (Growable.Contains(slide.Kind.Name) && _use is var (used, room) && used > 0)
        {
            var factor = MathF.Min(1.5f, 0.75f * room / used);
            if (factor >= 1.15f)
            {
                var before = layout.Diagnostics.GroupBy(d => d.Code).ToDictionary(g => g.Key, g => g.Count());
                var accepted = false;
                // Line breaks change with the size, so the sizes are tried in small steps down from the largest:
                // the first that reports nothing new is kept.
                for (var f = MathF.Floor(factor * 20) / 20; f >= 1.1f - 1e-3f; f -= 0.05f)
                {
                    _grow = f;
                    var grown = Pass(slide, null);
                    if (grown.Diagnostics.GroupBy(d => d.Code).All(g => g.Count() <= before.GetValueOrDefault(g.Key)))
                    {
                        layout = grown;
                        accepted = true;
                        break;
                    }
                }
                if (!accepted)
                {
                    _grow = 1;
                    layout = Pass(slide, null);   // the parts of a build are read from the last pass
                }
            }
        }
        if (slide.Marks.FirstOrDefault(m => m.Name == "build") is { } build)
        {
            var focus = build.Arg?.Trim() == "focus";
            layout.Parts.AddRange(PartBoxes(slide, layout));  // before a focus pass lays the slide out again
            layout.Steps.AddRange(focus ? FocusSteps(slide, layout) : RevealSteps(slide, layout));
            if (layout.Steps.Count > 0) layout.Build = focus ? BuildMode.Focus : BuildMode.Reveal;
        }
        return layout;
    }

    /// <summary>
    /// How a part of this kind comes in: what it means decides the movement. Columns grow from their axis,
    /// bars and rows and steps appear in reading order, slices open round the pie, a funnel fills downwards,
    /// a pyramid builds up; anything else rises into place.
    /// </summary>
    private static Entrance EntranceOf(string kind) => kind switch
    {
        "column" or "stacked" or "waterfall" or "pyramid" => Entrance.WipeUp,
        "bar" or "line" or "table" or "steps" or "chevron" or "timeline" or "gantt" or "flow" => Entrance.WipeRight,
        "funnel" => Entrance.WipeDown,
        "pie" => Entrance.Sweep,
        "venn" or "radial" or "matrix" or "cycle" or "tree" or "sequence" or "drawing" => Entrance.Fade,
        _ => Entrance.Rise,
    };

    /// <summary>
    /// Each part with the click it comes at (1 for the first click; 0 for a part there from the start),
    /// the box around what it drew, how it comes in, and its elements.
    /// </summary>
    private List<BuildPart> PartBoxes(Slide slide, SlideLayout layout)
    {
        var units = Units(slide);
        var clicks = units.Select(u => u.Step).Append(0).Distinct().Order().ToList();
        var entrance = EntranceOf(slide.Kind.Name);
        var parts = new List<BuildPart>();
        foreach (var unit in units)
        {
            var indexes = _parts.Where(p => unit.Span.Contains(p.Span.Start) || unit.Span == p.Span)
                .SelectMany(p => Enumerable.Range(p.Start, p.End - p.Start)).Distinct().Order().ToList();
            var drawn = indexes.Select(i => layout.Elements[i].Box).Where(b => b.W > 0 || b.H > 0).ToList();
            if (drawn.Count == 0) continue;
            var (x, y) = (drawn.Min(b => b.X), drawn.Min(b => b.Y));
            // A slice opens round the pie's center (its polygon's first corner), over its own angle: from its
            // first point on the rim to its last, clockwise from twelve o'clock.
            var slice = indexes.Select(i => layout.Elements[i]).OfType<PolygonElement>().FirstOrDefault();
            var center = slice?.Points[0] ?? (x, y);
            float Angle((float X, float Y) p) => (MathF.Atan2(p.X - center.X, center.Y - p.Y) * 180 / MathF.PI + 360) % 360;
            var (from, degrees) = (0f, 360f);
            if (slice is { Points.Count: >= 3 })
            {
                from = Angle(slice.Points[1]);
                degrees = (Angle(slice.Points[^1]) - from + 360) % 360;
                if (degrees < 0.5f) degrees = 360;   // the only slice: the whole circle
            }
            parts.Add(new BuildPart(clicks.IndexOf(unit.Step), x, y, drawn.Max(b => b.X + b.W) - x, drawn.Max(b => b.Y + b.H) - y,
                entrance, unit.Key, indexes) { Label = unit.Label, Written = unit.Step, Cx = center.X, Cy = center.Y, From = from, Degrees = degrees });
        }
        return parts;
    }

    // ---- steps (@build) -------------------------------------------------------------------------

    /// <summary>The elements each part drew, as ranges of the element list, by the part's source span.</summary>
    private readonly List<(int Start, int End, TextSpan Span)> _parts = [];

    /// <summary>The parts in focus for this pass (their spans), or none: what <c>@build(focus)</c> lays out once per step.</summary>
    private HashSet<TextSpan>? _focus;

    /// <summary>Marks the elements drawn until it is disposed as one part's: <c>using var _ = Part(item.Span);</c>.</summary>
    private PartScope Part(TextSpan span) => new(this, span, _out.Elements.Count);

    private readonly struct PartScope(SlideLayouter owner, TextSpan span, int start) : IDisposable
    {
        public void Dispose() => owner._parts.Add((start, owner._out.Elements.Count, span));
    }

    /// <summary>
    /// The parts a build steps through, each with its step: a split's panels, a table's written rows, or
    /// the items drawn. A part's step is its <c>@step(n)</c>, or its place in the order written.
    /// </summary>
    private List<(TextSpan Span, int Step, bool Key, string Label)> Units(Slide slide)
    {
        static int? StepOf(IEnumerable<Mark> marks) =>
            marks.FirstOrDefault(m => m.Name == "step") is { Arg: { } a } && int.TryParse(a.Trim(), out var n) && n >= 0 ? n : null;
        // A sequence steps through its messages, in the order written.
        if (slide.Kind.Name == "sequence")
            return slide.Edges.Select((e, i) => (e.Span, i + 1, false, e.Label?.Plain ?? $"{e.From} → {e.To}")).ToList();
        if (slide.Kind.Name == "drawing")
            return DrawingUnits(slide);
        if (slide.Kind.Name == "split")
            return slide.Panels.Select((p, i) => (p.Node.Span, StepOf(p.Marks) ?? i + 1, false, p.Field("point")?.Plain ?? p.Kind.Id)).ToList();
        if (slide.Kind.Name == "table" && slide.Rows.Count > 0)
            return slide.Rows.Select((r, i) => (Row: r, Marks: slide.RowMarks[i], i)).Skip(1).Where(r => r.Row.Count > 0)
                .Select(r => (TextSpan.FromBounds(r.Row[0].Span.Start, r.Row[^1].Span.End), StepOf(r.Marks) ?? r.i,
                    MarkList.EmphasisOf(r.Marks) == Emphasis.Key, r.Row[0].Plain)).ToList();
        var items = slide.Kind.MaxItems > 0 ? slide.Items.Take(slide.Kind.MaxItems) : slide.Items;
        return items.Select((it, i) => (it.Span, StepOf(it.Marks) ?? i + 1, it.Emphasis == Emphasis.Key, it.Head.Plain)).ToList();
    }

    /// <summary>
    /// <c>@build</c>: step by step, the parts come in. A step is the last picture with the parts of later
    /// steps left out; what belongs to no part (the headline, the frame, the axes) is there from the start.
    /// </summary>
    private List<IReadOnlyList<Element>> RevealSteps(Slide slide, SlideLayout layout)
    {
        var units = Units(slide);
        if (units.Count == 0) return [];
        var stepOf = new int[layout.Elements.Count];
        foreach (var (start, end, span) in _parts)
        {
            var unit = units.FindIndex(u => u.Span.Contains(span.Start) || u.Span == span);
            if (unit < 0) continue;
            for (var i = start; i < end; i++) stepOf[i] = Math.Max(stepOf[i], units[unit].Step);
        }
        return units.Select(u => u.Step).Append(0).Distinct().Order()
            .Select(s => (IReadOnlyList<Element>)layout.Elements.Where((_, i) => stepOf[i] <= s).ToList()).ToList();
    }

    /// <summary>
    /// <c>@build(focus)</c>: everything from the start, then the accent moves from part to part: each step
    /// is the slide laid out again as if its parts were marked <c>@key</c>. The places do not change,
    /// only the colors.
    /// </summary>
    private List<IReadOnlyList<Element>> FocusSteps(Slide slide, SlideLayout layout)
    {
        var units = Units(slide);
        if (units.Count == 0) return [];
        var steps = new List<IReadOnlyList<Element>> { layout.Elements };
        foreach (var s in units.Select(u => u.Step).Where(s => s > 0).Distinct().Order())
            steps.Add(Pass(slide, units.Where(u => u.Step == s).Select(u => u.Span).ToHashSet()).Elements);
        return steps;
    }

    /// <summary>What an item's marks say in this pass: in a focus step, the parts in focus are the key and the rest are not.</summary>
    private Emphasis E(Item item) => _focus is null ? item.Emphasis
        : _focus.Contains(item.Span) ? Emphasis.Key
        : item.Emphasis == Emphasis.Muted ? Emphasis.Muted : Emphasis.None;

    private Emphasis E(DataPoint point) => _focus is null ? point.Emphasis
        : _focus.Any(s => s.Contains(point.Span.Start)) ? Emphasis.Key
        : point.Emphasis == Emphasis.Muted ? Emphasis.Muted : Emphasis.None;

    private Emphasis SE(Series series) => _focus is null ? series.Emphasis
        : _focus.Contains(series.Span) ? Emphasis.Key
        : series.Emphasis == Emphasis.Muted ? Emphasis.Muted : Emphasis.None;

    /// <summary>A color as <c>@color</c> names it (checked by the binder), or <paramref name="fallback"/>.</summary>
    private Rgb ColorOf(string? name, Rgb fallback) => name is null ? fallback : _p.Named(name) ?? fallback;

    /// <summary>
    /// The color of the <paramref name="i"/>th of parallel items in a diagram: its own <c>@color</c>; else, when
    /// some item is the key (or the slide is in a focus step), <paramref name="quiet"/> so the key stands out;
    /// else the palette's colors in order.
    /// </summary>
    private Rgb ItemHue(Item item, int i, IReadOnlyList<Item> all, Rgb quiet) =>
        item.Color is { } own ? ColorOf(own, _p.Accent)
        : E(item) == Emphasis.Key ? _p.Accent
        : E(item) == Emphasis.Muted || _focus is not null || all.Any(x => E(x) == Emphasis.Key) ? quiet
        : _p.Hue(i);

    /// <summary>One layout of the slide, with the parts in <paramref name="focus"/> drawn as the key.</summary>
    private SlideLayout Pass(Slide slide, HashSet<TextSpan>? focus)
    {
        _focus = focus;
        _parts.Clear();
        _slide = slide;
        _p = PaletteOf(slide);
        _out = new SlideLayout { Index = slide.Index, Background = _p.Bg };
        // The theme's frame for this kind of slide: where its content goes, clear of the backdrop.
        _frame = deck.Theme.FrameOf(RoleOf(slide));
        // A cover has no footer or page number: with no `by` or `date` under it, its words may go down to 48 px over the
        // slide's edge (a line's box ends below its letters, which keep some 60 px clear); with them, they keep clear of them.
        _bottomLimit = slide.Kind.Name != "cover" ? _frame.Bottom
            : slide.Field("by") is null && slide.Field("date") is null ? H - 48 : _frame.Bottom + 32;
        _overflow = null;
        _maxRight = 0;
        _brokenReported.Clear();
        _brokenAgain.Clear();
        _paletteReported.Clear();
        _glyphsReported.Clear();
        (AreaLeft, AreaWidth, AreaTop, AreaBottom, _inPanel) = (_frame.Left, _frame.Width, _frame.Top, _frame.Bottom, false);
        // A slide with no headline at the top (a statement, a quote) beside a theme's band of color: it keeps off the band.
        if (RoleOf(slide) == "base" && !slide.Kind.HeadlineAtTop && deck.Theme.Headline is { Side: true, Ground: not null } band)
            (AreaLeft, AreaWidth) = (AreaLeft + band.Width, AreaWidth - band.Width);
        Backdrop();

        _bodyStart = -1;
        _use = null;
        _naturalHeight = null;
        LayoutKind(slide.Kind.Name);
        if (_bodyStart >= 0 && !_inPanel && BodyBoxes() is { Count: > 0 } drawn)
            _use = (_naturalHeight ?? drawn.Max(b => b.Y + b.H) - drawn.Min(b => b.Y), AreaBottom - _bodyTop);
        if (Centered.Contains(slide.Kind.Name)) CenterBody();

        Furniture();
        // On a photo the caption is the credit, set where a source goes.
        var source = slide.Field("source") ?? (slide.Kind.Name == "photo" ? slide.Field("caption") : null);
        if (slide.Kind.Name != "cover" && source is not null) Source(source);
        ReportOverflow();
        CheckDensity();
        _focus = null;
        return _out;
    }

    /// <summary>The kind's own layout, in the current area: the slide's content area, or a panel.</summary>
    private void LayoutKind(string kind)
    {
        switch (kind)
        {
            case "cover": Cover(); break;
            case "divider": Divider(); break;
            case "statement": Statement(_inPanel ? Head : Display); break;
            case "split": Split(); break;
            case "plain": Text(); break;
            case "closing": Statement(Display); break;
            case "quote": Quote(); break;
            case "stats": Number(); break;
            case "cards": Cards(); break;
            case "steps": Steps(); break;
            case "compare": Compare(); break;
            case "table": Table(); break;
            case "code": Code(); break;
            case "image": Image(); break;
            case "figure": Figure(); break;
            case "drawing": Drawing(); break;
            case "timeline": Timeline(); break;
            case "gantt": Gantt(); break;
            case "tree": Tree(); break;
            case "cycle": Cycle(); break;
            case "chevron": Chevron(); break;
            case "venn": Venn(); break;
            case "radial": Radial(); break;
            case "flow": Flow(); break;
            case "sequence": Sequence(); break;
            case "column" or "bar" or "line": Chart(kind); break;
            case "pie": Pie(); break;
            case "stacked": Stacked(); break;
            case "waterfall": Waterfall(); break;
            case "matrix": Matrix(); break;
            case "pyramid": Stack(narrowTop: true); break;
            case "funnel": Stack(narrowTop: false); break;
            case "photo": Photo(); break;
        }
    }

    /// <summary>
    /// Panels side by side under the headline, the width shared by <c>widths</c>. Without it they share it
    /// equally, except that a code panel first takes what its widest line needs (the others keep at least
    /// <see cref="PanelLeast"/> each). Each panel is laid out by its own kind in its own column, with its own
    /// overflow at the column's foot.
    /// </summary>
    private void Split()
    {
        var top = Headline();
        var panels = _slide.Panels;
        if (panels.Count == 0) return;
        const float gap = 64;
        var weights = _slide.Field("widths")?.Plain.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => float.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w) && w > 0 ? w : 1)
            .ToList() ?? [];
        var room = AreaWidth - gap * (panels.Count - 1);
        if (weights.Count != panels.Count) weights = CodeFirst(panels, room);
        var total = weights.Sum();
        _panelRoom = room * 100 / total;

        var split = _slide;
        var saved = (AreaLeft, AreaWidth, AreaTop, AreaBottom);
        var x = AreaLeft;
        for (var i = 0; i < panels.Count; i++)
        {
            var w = room * weights[i] / total;
            (AreaLeft, AreaWidth, AreaTop, AreaBottom, _inPanel) = (x, w, top, saved.AreaBottom, true);
            _slide = panels[i];
            using (Part(panels[i].Node.Span)) LayoutKind(panels[i].Kind.Name);
            x += w + gap;
        }
        _slide = split;
        (AreaLeft, AreaWidth, AreaTop, AreaBottom) = saved;
        (_inPanel, _panelRoom) = (false, 0);
    }

    /// <summary>Paragraphs and bullets. In a panel without a heading they stand in the middle of its height, beside the diagram they explain.</summary>
    private void Text()
    {
        var top = Headline();
        var paras = TextParas();
        if (paras.Count == 0) return;
        var blocks = paras.Select(p => TextLayout.Typeset(p, Body, AreaWidth - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
        var height = ParasHeight(paras, blocks);
        // Centered beside a diagram, unless the panel has a heading: then the words follow it.
        var y = _inPanel && _slide.Field("point") is null ? top + MathF.Max(0, (AreaBottom - top - height) / 2) : top;
        DrawParas(paras, blocks, AreaLeft, y, AreaWidth, _p.Fg);
    }

    /// <summary>The least share of a split's width a panel keeps beside a code panel that asks for more.</summary>
    private const float PanelLeast = 0.3f;

    /// <summary>A split's width for 100 of its <c>widths</c>, while its panels are laid out: what a code panel's KW302 counts in.</summary>
    private float _panelRoom;

    /// <summary>Equal shares, a code panel first given the width its widest line needs at its full size.</summary>
    private List<float> CodeFirst(IReadOnlyList<Slide> panels, float room)
    {
        var equal = room / panels.Count;
        var needs = panels.Select(p => p.Kind.Name == "code" && p.Code is { Lines.Count: > 0 } code
            ? code.Lines.Max(l => fonts.Measure(FaceKind.Mono, Mono.Size, l)) + 2 * CodePad : 0).ToList();
        var asking = needs.Count(n => n > equal);
        if (asking == 0 || asking == panels.Count) return panels.Select(_ => 1f).ToList();
        var others = panels.Count - asking;
        var most = MathF.Max(equal, (room - others * room * PanelLeast) / asking);
        var given = needs.Select(n => n > equal ? MathF.Min(n, most) : 0).ToList();
        var rest = (room - given.Sum()) / others;
        return given.Select(g => g > 0 ? g : rest).ToList();
    }

    /// <summary>The body and the items as written: a body after the bullets closes them, one before leads them.</summary>
    private List<Para> TextParas()
    {
        var body = _slide.Field("body");
        var items = ItemParas().ToList();
        if (body is null) return items;
        var before = items.TakeWhile(p => p.Span.Start < body.Span.Start).ToList();
        return [.. before, .. body.Lines, .. items.Skip(before.Count)];
    }

    /// <summary>The items as bullets, each followed by what is under it: how text draws the outline. A key item is set strong.</summary>
    private IEnumerable<Para> ItemParas() =>
        Shown(_slide.Items).SelectMany(i => i.Body.Prepend(E(i) == Emphasis.Key
            ? i.Head with { Bullet = true, Inlines = i.Head.Inlines.Select(x => x with { Style = x.Style | InlineStyle.Strong }).ToList() }
            : i.Head with { Bullet = true }));

    /// <summary>Whether any item drawn is marked `@key`: then the accent is for it alone.</summary>
    private bool AnyKey => Shown(_slide.Items).Any(i => E(i) == Emphasis.Key);

    /// <summary>The quiet tone of what is not the point: what `@muted` draws, and the others beside a key.</summary>
    private Rgb Quiet => _p.Muted.Mix(_p.Bg, 0.45f * Fade);

    /// <summary>
    /// How far what is quieted beside the key fades: on a slide for the handout, half as far, since a printed page
    /// loses the faint tints a screen shows.
    /// </summary>
    private float Fade => _slide.Handout ? 0.5f : 1f;

    /// <summary>The accent of an item's mark (its dot, its bar, its number): the accent, unless another item is key or it is muted.</summary>
    /// <remarks>
    /// Parallel items with no key take the palette's colors in order (<paramref name="hued"/>), so cards and
    /// steps tell apart at a glance; figures and dates, read as one series, keep the accent. An item's own
    /// <c>@color</c> wins over all of it, and a `mono` palette keeps the accent throughout.
    /// </remarks>
    private Rgb AccentOf(Item item, bool hued = true) => item.Color is { } own
        ? (E(item) == Emphasis.Muted || (AnyKey && E(item) != Emphasis.Key) ? Faded(ColorOf(own, _p.Accent)) : ColorOf(own, _p.Accent))
        : E(item) switch
        {
            Emphasis.Key => _p.Accent,
            Emphasis.Muted => Quiet,
            _ => AnyKey ? Quiet : hued && _p.Hues.Order.Count > 0 ? _p.Hue(Math.Max(0, Shown(_slide.Items).ToList().IndexOf(item))) : _p.Accent,
        };

    /// <summary>A color that means something, quieted beside the key: still itself, but faded toward the ground.</summary>
    private Rgb Faded(Rgb c) => c.Mix(_p.Bg, 0.6f * Fade);

    /// <summary>What reads best on <paramref name="fill"/>: the light or the dark of the slide.</summary>
    private Rgb InkOn(Rgb fill) => new[] { _p.OnAccent, _p.Fg, _p.Bg }.MaxBy(c => Rgb.Contrast(c, fill));

    /// <summary>The ink of an item's words: muted when it is marked `@muted`, or when another part has the focus of a build.</summary>
    private Rgb TextOf(Item item, Rgb normal) =>
        E(item) == Emphasis.Muted || (_focus is not null && E(item) != Emphasis.Key) ? _p.Muted : normal;

    /// <summary>The items a kind draws: as many as it holds (the binder reports the rest).</summary>
    private IReadOnlyList<Item> Shown(IReadOnlyList<Item> items) =>
        _slide.Kind.MaxItems > 0 && items.Count > _slide.Kind.MaxItems ? items.Take(_slide.Kind.MaxItems).ToList() : items;

    /// <summary>The page number, bottom right: drawn apart from the cached layout because inserting a slide moves every number after it.</summary>
    public IReadOnlyList<Element> PageNumber(Slide slide, int pageNumber)
    {
        if (slide.Kind.Name == "cover") return [];
        var palette = PaletteOf(slide);
        var block = TextLayout.Typeset(Plain(pageNumber.ToString(), slide.HeaderSpan), Small, 200, Wrap.None, fonts);
        var line = block.Lines[0];
        return line.Runs.Select(r => (Element)new TextElement(Right - block.Width + r.X, Baseline(FooterTop, Small), r.Text,
            Small.Size, FaceKind.Regular, palette.Muted)).ToList();
    }

    private const float FooterTop = H - 64 - 24 * 1.4f;

    // ---- kinds ----------------------------------------------------------------------------------

    private void Cover()
    {
        // The point is the title; without one, the deck's own.
        var titleValue = _slide.Field("point") ?? new TextValue([Plain(deck.Title, _slide.HeaderSpan)], _slide.HeaderSpan);
        // A drawing under the cover takes the right half, from margin to margin; the title keeps the left.
        var textW = AreaWidth;
        if (_slide.Code is { } art)
        {
            // The title takes the left of the slide, the drawing the right, over the theme's design there if it has
            // one: a cover framed narrow for its design gives the drawing that side, not a sliver of its frame.
            textW = MathF.Min(AreaWidth, MathF.Round(Frame.Default.Width * 0.48f));
            var artLeft = AreaLeft + textW + 64;
            DrawingIn(art, artLeft, AreaTop - 32, W - 64 - artLeft, AreaBottom + 64 - (AreaTop - 32));
        }
        var title = Typeset(titleValue, Display, textW, Wrap.Balance);
        var sub = Typeset(_slide.Field("sub"), Sub, textW, Wrap.Balance);
        var gap = sub.Count > 0 ? 36 : 0;
        var height = Sum(title) + gap + Sum(sub);
        // In the middle of the frame (of the slide, with the default frame), a little above it.
        var middle = (AreaTop + AreaBottom) / 2 + 16;
        var top = MathF.Max(AreaTop + 60, middle - height / 2 - 40);

        _out.Elements.Add(new RectElement(AreaLeft, top - 56, 96, 10, _p.Accent));
        var y = Draw(title, AreaLeft, top, _p.Fg, titleValue.Span);
        y = Draw(sub, AreaLeft, y + gap, _p.Muted, _slide.Field("sub")?.Span);

        var by = string.Join("　", new[] { _slide.Field("by")?.Plain, _slide.Field("date")?.Plain }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (by.Length > 0)
        {
            var span = (_slide.Field("by") ?? _slide.Field("date"))!.Span;
            var block = TextLayout.Typeset(new Para([new Inline(by, InlineStyle.None)], span), Body, AreaWidth, Wrap.Pretty, fonts);
            var byTop = AreaBottom + 32 - block.Height;
            if (y > byTop - 32) Overflow(y - (byTop - 32), titleValue.Span);
            Draw(block, AreaLeft, byTop, _p.Muted, span);
        }
    }

    private void Divider()
    {
        var section = _slide.Section;
        if (section is null) return;
        var number = TextLayout.Typeset(Plain(section.Ordinal.ToString("00"), section.Span), Sub with { Bold = true }, AreaWidth, Wrap.None, fonts);
        var title = TextLayout.Typeset(Plain(section.Title, section.Span), Display, AreaWidth, Wrap.Balance, fonts);
        var story = section.Story is { } s ? Typeset(s, Sub, AreaWidth * 0.8f, Wrap.Balance) : [];

        var height = number.Height + 16 + title.Height + (story.Count > 0 ? 40 + Sum(story) : 0);
        var top = MathF.Max(AreaTop, (AreaTop + AreaBottom) / 2 + 16 - height / 2 - 20);
        var y = Draw(number, AreaLeft, top, _p.Accent, section.Span);
        y = Draw(title, AreaLeft, y + 16, _p.Fg, section.Span);
        if (story.Count > 0) Draw(story, AreaLeft, y + 40, _p.Muted, section.Story!.Span);
    }

    private void Statement(TextStyle style)
    {
        var point = _slide.Field("point");
        var main = Typeset(point, style, AreaWidth, Wrap.Balance);
        var sub = Typeset(_slide.Field("sub"), Sub, AreaWidth * 0.85f, Wrap.Balance);
        var lines = main.Sum(b => b.Lines.Count);
        if (lines > 3 && point is not null)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW312", $"The statement runs to {lines} lines at {style.Size:0} px.", point.Span,
                "A statement is read at a glance: cut it to two or three lines, or make it a `cards` or `list` slide."));
        }
        var gap = sub.Count > 0 ? 40 : 0;
        // Its kicker sits over it, as over a headline, and goes up and down with it.
        var kicker = !_inPanel && _slide.Field("kicker") is not null ? (Small with { Bold = true }).LineHeight + 16 : 0;
        var height = kicker + Sum(main) + gap + Sum(sub);
        var start = AreaTop;
        var top = MathF.Max(start, start + (AreaBottom - start - height) / 2);
        if (kicker > 0) top = Kicker(top);
        var y = Draw(main, AreaLeft, top, _p.Fg, point?.Span);
        Draw(sub, AreaLeft, y + gap, _p.Muted, _slide.Field("sub")?.Span);
    }

    private void Quote()
    {
        var point = _slide.Field("point");
        var style = Head with { Bold = false, Head = false, Leading = 1.45f };
        var text = Typeset(point, style, AreaWidth - 160, Wrap.Balance);
        var by = _slide.Field("by") is { } b ? Typeset(new TextValue([Plain("— " + b.Plain, b.Span)], b.Span), Body, AreaWidth - 160, Wrap.Pretty) : [];
        var height = Sum(text) + (by.Count > 0 ? 40 + Sum(by) : 0);
        var start = AreaTop;
        var top = MathF.Max(start + 40, start + (AreaBottom - start - height) / 2);

        _out.Elements.Add(new TextElement(AreaLeft - 8, top + 96, "“", 200, FaceKind.Bold, _p.Accent));
        var y = Draw(text, AreaLeft + 160, top, _p.Fg, point?.Span);
        if (by.Count > 0) Draw(by, AreaLeft + 160, y + 40, _p.Muted, _slide.Field("by")!.Span);
    }

    /// <summary>A label then a figure on one line (`売上高 1,284 億円`, `Revenue $1.2M`): words with no digit, then a number.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^([^\d\s][^\d]*?)\s+([+\-−±]?[$¥€£]?\d.*)$")]
    private static partial System.Text.RegularExpressions.Regex LabelAndFigure();

    private void Number()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 64;
        var colW = (AreaWidth - gap * (items.Count - 1)) / items.Count;
        var valueStyle = Display;

        var columns = items.Select(item =>
        {
            var value = TextLayout.Typeset(item.Head, valueStyle, float.MaxValue, Wrap.None, fonts);
            if (value.Width > colW)
            {
                // `- 売上高 1,284 億円`: a label and its figure on one line, the label taken for part of the figure.
                // The figure goes on the item's line (its marks with it) and the label on the line under it.
                var split = LabelAndFigure().Match(item.Head.Plain);
                _out.Diagnostics.Add(split.Success
                    ? Diagnostic.Error("KW303", $"\"{item.Head.Plain}\" is drawn as one figure, {value.Width - colW:0} px wider than its column.", item.Head.Span,
                        $"The item's line is the figure, and its label goes under it: `- {split.Groups[2].Value}`, then `{split.Groups[1].Value}` on the next line.")
                        with { Fixes = [new Fix($"Put \"{split.Groups[1].Value}\" under the figure",
                            $@"(?m)^( *)- {System.Text.RegularExpressions.Regex.Escape(split.Groups[1].Value)}\s+({System.Text.RegularExpressions.Regex.Escape(split.Groups[2].Value)})([^\r\n]*)",
                            $"$1- $2$3\n$1  {split.Groups[1].Value.Replace("$", "$$")}", Before: 400, After: 400)] }
                    : Diagnostic.Error("KW303", $"The figure is {value.Width - colW:0} px wider than its column.", item.Head.Span,
                        "Shorten the figure (move the unit into the label), or use fewer stats."));
            }
            var label = item.Body.Select(p => TextLayout.Typeset(p, Body, colW, Wrap.Pretty, fonts)).ToList();
            // `@was(107%)`: where the figure came from, small above it, so the change is read.
            var was = item.Marks.FirstOrDefault(m => m.Name == "was") is { Arg: { Length: > 0 } before } mark
                ? (Block: TextLayout.Typeset(Plain(before.Trim() + " →", mark.Span), Sub, colW, Wrap.None, fonts), mark.Span)
                : ((TextBlock Block, TextSpan Span)?)null;
            return (item, value, label, was, height: value.Height + 12 + Sum(label));
        }).ToList();

        // The figures stand on one line: if any has a value before, every column leaves room for one.
        var wasH = columns.Any(c => c.was is not null) ? Sub.LineHeight + 4 : 0;
        var height = columns.Max(c => c.height) + wasH;
        var y0 = MathF.Max(top, top + (AreaBottom - top - height) / 2);
        for (var i = 0; i < columns.Count; i++)
        {
            var (item, value, label, was, _) = columns[i];
            using var part = Part(item.Span);
            var x = AreaLeft + i * (colW + gap);
            if (was is { } w) Draw(w.Block, x, y0, _p.Muted, w.Span);
            var y = Draw(value, x, y0 + wasH, AccentOf(item, hued: false), item.Head.Span);
            y = DrawParas(item.Body, label, x, y + 12, colW, _p.Muted);
            Region(item.Span, x, y0, colW, y - y0);
        }
    }

    private void Cards()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 40, pad = 44, bar = 8;
        var colW = (AreaWidth - gap * (items.Count - 1)) / items.Count;
        var inner = colW - 2 * pad;
        var heading = Sub with { Bold = true, Leading = 1.3f };

        var laid = items.Select(item =>
        {
            var head = TextLayout.Typeset(item.Head, heading, inner, Wrap.Balance, fonts);
            if (head.Lines.Count > 2)
            {
                _out.Diagnostics.Add(Diagnostic.Warning("KW314", $"The card heading runs to {head.Lines.Count} lines.", item.Head.Span,
                    "A card heading is a word or two; move the rest into the card's text."));
            }
            var body = item.Body.Select(p => TextLayout.Typeset(p, Body, inner - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
            return (item, head, body, height: head.Height + (body.Count > 0 ? 20 + ParasHeight(item.Body, body) : 0));
        }).ToList();

        // Cards stand as tall as the room allows (four fifths of it, at most twice and a bit their content), the
        // words in the middle, so a row of short cards does not sit as a thin strip over an empty slide.
        var natural = laid.Max(c => c.height) + 2 * pad + bar;
        var cardH = _inPanel ? natural : MathF.Max(natural, MathF.Min((AreaBottom - top) * 0.8f, natural * 2.2f));
        _naturalHeight = natural;
        var inset = MathF.Round((cardH - natural) / 2);
        for (var i = 0; i < laid.Count; i++)
        {
            var (item, head, body, _) = laid[i];
            using var part = Part(item.Span);
            var x = AreaLeft + i * (colW + gap);
            // The key card is filled with the accent; the others keep their accent bar only when none is key.
            var key = E(item) == Emphasis.Key;
            // A card in a color of its own (the palette's, or `@color`) is tinted with it, so the row reads as
            // different things at a glance; quiet and plain cards keep the surface.
            var hue = AccentOf(item);
            var tinted = !key && (item.Color is not null || (_p.Hues.Order.Count > 0 && !AnyKey && E(item) != Emphasis.Muted));
            _out.Elements.Add(new RectElement(x, top, colW, cardH, key ? _p.Accent : tinted ? hue.Mix(_p.Bg, 0.86f) : _p.Surface, 6));
            if (!key) _out.Elements.Add(new RectElement(x, top, colW, bar, hue));
            var ink = key ? _p.OnAccent : TextOf(item, _p.Fg);
            var y = Draw(head, x + pad, top + bar + pad + inset, ink, item.Head.Span);
            DrawParas(item.Body, body, x + pad, y + 20, inner, ink, key ? _p.OnAccent : hue);
            Region(item.Span, x, top, colW, cardH);
        }
        Check(top + cardH, laid.First(c => c.height == laid.Max(d => d.height)).item.Span);
    }

    private void Steps()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 48, r = 36;
        var colW = (AreaWidth - gap * (items.Count - 1)) / items.Count;
        var heading = Sub with { Bold = true, Leading = 1.3f };
        var numberStyle = Body with { Bold = true };

        for (var i = 0; i < items.Count; i++)
        {
            using var part = Part(items[i].Span);
            var x = AreaLeft + i * (colW + gap);
            var cy = top + r;
            if (i < items.Count - 1)
                _out.Elements.Add(new LineElement(x + 2 * r + 16, cy, x + colW + gap - 16, cy, _p.Line, 4));
            _out.Elements.Add(new EllipseElement(x + r, cy, r, AccentOf(items[i])));
            var n = TextLayout.Typeset(Plain((i + 1).ToString(), items[i].Span), numberStyle, 2 * r, Wrap.None, fonts);
            Draw(n, x + r - n.Width / 2, cy - n.Height / 2, InkOn(AccentOf(items[i])), null);

            var head = TextLayout.Typeset(items[i].Head, heading, colW, Wrap.Balance, fonts);
            var y = Draw(head, x, top + 2 * r + 32, TextOf(items[i], _p.Fg), items[i].Head.Span);
            var body = items[i].Body.Select(p => TextLayout.Typeset(p, Body, colW - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
            y = DrawParas(items[i].Body, body, x, y + 16, colW, _p.Muted, AccentOf(items[i]));
            Region(items[i].Span, x, top, colW, y - top);
            Check(y, items[i].Span);
        }
    }

    private void Compare()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 80;
        var colW = (AreaWidth - gap * (items.Count - 1)) / items.Count;
        var label = Sub with { Bold = true, Leading = 1.3f };

        for (var i = 0; i < items.Count; i++)
        {
            using var part = Part(items[i].Span);
            // The side to favor: the one marked `@key`, else the second.
            var favored = AnyKey ? E(items[i]) == Emphasis.Key : i == items.Count - 1 && items.Count > 1;
            var x = AreaLeft + i * (colW + gap);
            var head = TextLayout.Typeset(items[i].Head, label, colW, Wrap.Balance, fonts);
            // A side with its own color (`@color(red)`: the red light) keeps it, faded only beside a key it is not.
            var own = items[i].Color is not null ? AccentOf(items[i]) : (Rgb?)null;
            var y = Draw(head, x, top, own ?? (favored ? _p.Accent : _p.Muted), items[i].Head.Span);
            _out.Elements.Add(new RectElement(x, y + 12, colW, 6, own ?? (favored ? _p.Accent : _p.Line)));
            var body = items[i].Body.Select(p => TextLayout.Typeset(p, Body, colW - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
            y = DrawParas(items[i].Body, body, x, y + 44, colW, _p.Fg, own ?? (favored ? _p.Accent : _p.Fg));
            Region(items[i].Span, x, top, colW, y - top);
            Check(y, items[i].Span);
        }
    }

    private void Table()
    {
        var top = Headline();
        var (rows, hasHeader, marks) = TableRows();
        if (rows.Count == 0) return;
        var columns = rows.Max(r => r.Count);
        const float padX = 24, padY = 16;
        var cell = Body with { Leading = 1.45f };
        var header = cell with { Bold = true };
        // An empty top-left cell (`| | DNS | TCP |`) makes the first column the rows' headings, set like the header.
        var rowHeads = hasHeader && columns > 1 && rows[0].Count > 0 && rows[0][0].Plain.Trim().Length == 0;

        var natural = new float[columns];
        var floor = new float[columns];
        for (var r = 0; r < rows.Count; r++)
        for (var c = 0; c < rows[r].Count; c++)
        {
            var style = r == 0 && hasHeader || c == 0 && rowHeads ? header : cell;
            natural[c] = MathF.Max(natural[c], TextLayout.NaturalWidth(rows[r][c], style, fonts) + 2 * padX);
            floor[c] = MathF.Max(floor[c], TextLayout.WidestPiece(rows[r][c], style, fonts) + 2 * padX);
        }
        // A column is never narrower than its widest word, nor than a fair share of what it would take.
        for (var c = 0; c < columns; c++)
            floor[c] = MathF.Min(MathF.Max(floor[c], MathF.Min(natural[c], AreaWidth / columns * 0.6f)), AreaWidth * 0.45f);

        // Full width, shared out by natural width; a column that would fall below its floor gets the floor,
        // and the others share what is left.
        var widths = new float[columns];
        var pinned = new bool[columns];
        for (var round = 0; round <= columns; round++)
        {
            var left = AreaWidth - Enumerable.Range(0, columns).Where(c => pinned[c]).Sum(c => floor[c]);
            var share = Enumerable.Range(0, columns).Where(c => !pinned[c]).Sum(c => natural[c]);
            var changed = false;
            for (var c = 0; c < columns; c++)
            {
                widths[c] = pinned[c] ? floor[c] : share > 0 ? natural[c] / share * left : 0;
                if (!pinned[c] && widths[c] < floor[c]) { pinned[c] = true; changed = true; }
            }
            if (!changed) break;
        }
        // `widths 20 40 40`: the author shares the width out.
        var weights = _slide.Field("widths")?.Plain.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => float.TryParse(w, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0).ToList();
        if (weights is not null)
        {
            if (weights.Count == columns && weights.All(w => w > 0))
                for (var c = 0; c < columns; c++) widths[c] = weights[c] / weights.Sum() * AreaWidth;
            else
                _out.Diagnostics.Add(Diagnostic.Error("KW206", $"`widths` takes one number above zero per column: {columns} here.", _slide.Field("widths")!.Span,
                    $"As `{string.Join(' ', Enumerable.Repeat(100 / columns, columns))}`."));
        }

        var y = top;
        for (var r = 0; r < rows.Count; r++)
        {
            var blocks = new List<TextBlock>();
            for (var c = 0; c < rows[r].Count; c++)
                blocks.Add(TextLayout.Typeset(rows[r][c], r == 0 && hasHeader || c == 0 && rowHeads ? header : cell, widths[c] - 2 * padX, Wrap.Pretty, fonts));
            var rowH = (blocks.Count == 0 ? cell.LineHeight : blocks.Max(b => b.Height)) + 2 * padY;
            var isHeader = r == 0 && hasHeader;
            // A row is a part of a build; the header is there from the start.
            using var part = Part(isHeader || rows[r].Count == 0 ? default : rows[r][^1].Span);
            if (isHeader) _out.Elements.Add(new RectElement(AreaLeft, y, AreaWidth, rowH, _p.Surface));
            // The row marked `@key` in the accent color, as a chart's bar; a muted row quiet.
            var ink = marks[r] switch { Emphasis.Key => _p.Accent, Emphasis.Muted => _p.Muted, _ => _p.Fg };
            if (_slide.Rows.Count > 0 && r < _slide.RowMarks.Count && MarkList.ColorOf(_slide.RowMarks[r]) is { } own) ink = ColorOf(own, ink);

            var x = AreaLeft;
            for (var c = 0; c < blocks.Count; c++)
            {
                Draw(blocks[c], x + padX, y + padY, ink, rows[r][c].Span);
                x += widths[c];
            }
            y += rowH;
            _out.Elements.Add(new LineElement(AreaLeft, y, AreaRight, y, isHeader ? _p.Fg : _p.Line, isHeader ? 3 : 1));
            if (rows[r].Count > 0) Check(y, TextSpan.FromBounds(rows[r][0].Span.Start, rows[r][^1].Span.End));
        }
    }

    /// <summary>
    /// What a table shows: its rows as written; without rows, the data (a column per series, the first
    /// row naming them); without data, the items (the label, and its text).
    /// </summary>
    private (IReadOnlyList<List<Para>> Rows, bool Header, IReadOnlyList<Emphasis> Marks) TableRows()
    {
        if (_slide.Rows.Count > 0)
            return (_slide.Rows, true, _slide.Rows.Select((row, r) => _focus is null ? MarkList.EmphasisOf(_slide.RowMarks[r])
                : row.Count > 0 && _focus.Contains(TextSpan.FromBounds(row[0].Span.Start, row[^1].Span.End)) ? Emphasis.Key : Emphasis.None).ToList());
        var items = Shown(_slide.Items);
        if (items.Count == 0) return ([], false, []);
        var series = _slide.Series;
        var written = items.Any(i => i.Children.Count > 0) ? items.Sum(i => i.Children.Count) : items.Count;
        if (series.Count > 0 && series.Sum(s => s.Points.Count) == written)
        {
            var span = _slide.HeaderSpan;
            var categories = series.SelectMany(s => s.Points).Select(p => p.Label).Distinct().ToList();
            var unit = _slide.Field("unit")?.Plain.Trim() ?? "";
            // The unit heads the column of values, or, with named series, the corner over the labels.
            var named = series.Any(s => s.Name.Inlines.Count > 0);
            var head = new List<Para> { Plain(named ? unit : "", span) };
            head.AddRange(series.Select(s => s.Name.Inlines.Count > 0 ? s.Name : Plain(unit, span)));
            var rows = new List<List<Para>> { head };
            var marks = new List<Emphasis> { Emphasis.None };
            foreach (var category in categories)
            {
                var points = series.SelectMany(s => s.Points).Where(p => p.Label == category).ToList();
                marks.Add(points.Any(p => E(p) == Emphasis.Key) ? Emphasis.Key
                    : points.All(p => E(p) == Emphasis.Muted) ? Emphasis.Muted : Emphasis.None);
                var row = new List<Para> { Plain(category, span) };
                foreach (var s in series)
                {
                    var point = s.Points.FirstOrDefault(p => p.Label == category);
                    row.Add(point is null ? Plain("", span) : Plain(point.Value.ToString("#,0.###", System.Globalization.CultureInfo.InvariantCulture), point.Span));
                }
                rows.Add(row);
            }
            return (rows, true, marks);
        }
        return (items.Select(i => new List<Para> { i.Head, Plain(string.Join(" ", i.Body.Select(p => p.Plain)), i.Span) }).ToList(), false,
            items.Select(i => E(i)).ToList());
    }

    private void Code()
    {
        var top = Headline();
        if (_slide.Code is { } code) DrawCode(code, AreaLeft, top, AreaWidth, Mono, CodePad);
    }

    /// <summary>The margin inside a code slide's (or code panel's) surface.</summary>
    private const float CodePad = 40;

    /// <summary>Code inside an item (a card, a side of a compare): smaller, on the same surface.</summary>
    private static readonly TextStyle ItemCode = new(24, Leading: 1.5f);

    private const float ItemCodePad = 20;

    private static float CodeHeight(CodeListing code, TextStyle style, float pad) => code.Lines.Count * style.LineHeight + 2 * pad;

    /// <summary>How small code may be set to fit its widest line: still read from the back of a room.</summary>
    private const float CodeLeast = 20;

    /// <summary>
    /// The size a listing is set at in its width: its own, or smaller until its widest line fits, down to
    /// <see cref="CodeLeast"/>. A whole listing shrinks together, so its columns stay aligned.
    /// </summary>
    private TextStyle FitCode(CodeListing code, TextStyle style, float width, float pad)
    {
        var room = width - 2 * pad;
        var widest = code.Lines.Count == 0 ? 0 : code.Lines.Max(l => fonts.Measure(FaceKind.Mono, style.Size, l));
        if (widest <= room) return style;
        return style with { Size = MathF.Max(MathF.Min(style.Size, CodeLeast), MathF.Floor(style.Size * room / widest * 2) / 2) };
    }

    /// <summary>
    /// A code block on its surface, colored by the language its fence names. Lines never wrap: the block is
    /// set smaller to fit its widest line, and a line still too wide is reported. The whole block is one text
    /// box in the PPTX, its colors kept per run.
    /// </summary>
    private float DrawCode(CodeListing code, float x, float top, float width, TextStyle style, float pad)
    {
        style = FitCode(code, style, width, pad);
        var height = CodeHeight(code, style, pad);
        _out.Elements.Add(new RectElement(x, top, width, height, _p.Surface, 6));
        var lines = CodeHighlighter.Highlight(code.Lines, code.Language);
        var boxLines = new List<IReadOnlyList<TextRun>>();
        var y = top + pad;
        var widest = 0f;
        for (var i = 0; i < lines.Count; i++)
        {
            var runs = new List<TextRun>();
            var rx = x + pad;
            // A diff's added and removed lines are tinted across the block, as a code review shows them.
            if (lines[i].FirstOrDefault().Kind is CodeToken.Added or CodeToken.Removed)
                _out.Elements.Add(new RectElement(x, y, width, style.LineHeight, _p.Surface.Mix(lines[i][0].Kind == CodeToken.Added ? DiffGreen : DiffRed, 0.16)));
            foreach (var (text, kind) in lines[i])
            {
                var fill = CodeColor(kind);
                if (!string.IsNullOrWhiteSpace(text))
                    _out.Elements.Add(new TextElement(rx, Baseline(y, style), text, style.Size, FaceKind.Mono, fill) { Boxed = true });
                runs.Add(new TextRun(text, FaceKind.Mono, fill));
                rx += fonts.Measure(FaceKind.Mono, style.Size, text);
            }
            boxLines.Add(runs);
            var lineWidth = rx - (x + pad);
            widest = MathF.Max(widest, lineWidth);
            if (lineWidth > width - 2 * pad)
            {
                var over = lineWidth - (width - 2 * pad);
                var chars = (int)MathF.Ceiling(over / (style.Size * 0.6f));
                _out.Diagnostics.Add(Diagnostic.Error("KW302", $"This code line is {over:0} px too wide even at {style.Size:0.#} px, the smallest code is set (about {chars} characters).",
                    code.LineSpans[i], "Code does not wrap: move a comment at the line's end onto its own line above, break the line, or shorten names."
                    + (_inPanel && _panelRoom > 0 && width >= AreaWidth
                        ? $" Or give its panel about {MathF.Ceiling((width + over) / _panelRoom * 100):0} of 100 in `widths`." : "")));
            }
            Check(y + style.LineHeight + pad, code.LineSpans[i]);
            y += style.LineHeight;
        }
        _out.Elements.Add(new TextBox(x + pad, top + pad, MathF.Max(widest, 1), style.LineHeight, style.Size, false, boxLines));
        Region(code.Span, x, top, width, height);
        return top + height;
    }

    /// <summary>Code colors from the look: keywords in the accent, comments muted, strings a tint between text and accent.</summary>
    private Rgb CodeColor(CodeToken kind) => kind switch
    {
        CodeToken.Keyword => _p.Accent,
        CodeToken.Number => _p.Accent,
        CodeToken.Comment => _p.Muted,
        CodeToken.String => _p.Fg.Mix(_p.Accent, 0.45f),
        CodeToken.Added => _p.Fg.Mix(DiffGreen, 0.45f),
        CodeToken.Removed => _p.Fg.Mix(DiffRed, 0.45f),
        _ => _p.Fg,
    };

    // Green and red whatever the look: what a diff means is read from them.
    private static readonly Rgb DiffGreen = new(0x2E, 0x7D, 0x32), DiffRed = new(0xC6, 0x28, 0x28);

    private void Image()
    {
        var top = Headline();
        var src = _slide.Field("src");
        if (src is null) return;
        var caption = Typeset(_slide.Field("caption"), Small, AreaWidth, Wrap.Balance);
        var captionH = caption.Count > 0 ? 20 + Sum(caption) : 0;
        var placed = PlaceImage(src, AreaLeft, top, AreaWidth, AreaBottom - top - captionH, center: true);
        if (placed is var (_, y, _, h) && caption.Count > 0) Draw(caption, AreaLeft, y + h + 20, _p.Muted, _slide.Field("caption")!.Span);
    }

    private void Figure()
    {
        var top = Headline();
        const float gap = 64;
        var imageW = MathF.Round(AreaWidth * 0.55f);
        var textW = AreaWidth - imageW - gap;
        var right = _slide.Field("side")?.Plain.Trim() == "right";
        var imageX = right ? AreaRight - imageW : AreaLeft;
        var textX = right ? AreaLeft : AreaLeft + imageW + gap;

        var caption = Typeset(_slide.Field("caption"), Small, imageW, Wrap.Balance);
        var captionH = caption.Count > 0 ? 20 + Sum(caption) : 0;
        if (_slide.Field("src") is { } src && PlaceImage(src, imageX, top, imageW, AreaBottom - top - captionH, center: false) is var (_, y, _, h)
            && caption.Count > 0)
        {
            Draw(caption, imageX, y + h + 20, _p.Muted, _slide.Field("caption")!.Span);
        }

        var paras = TextParas();
        var blocks = paras.Select(p => TextLayout.Typeset(p, Body, textW - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
        DrawParas(paras, blocks, textX, top, textW, _p.Fg);
    }

    /// <summary>
    /// A photograph over the whole slide with the point on it. The scrim is as dark as it must be, and
    /// no darker: the brightest tenth of the photo under the text is measured, and the scrim's opacity is
    /// the least that gives the text 4.5:1 against it.
    /// </summary>
    private void Photo()
    {
        var src = _slide.Field("src");
        if (src is null || LoadImage(src) is not { } image) return;
        var (fx, fy) = FocusOf(_slide.Field("focus"));
        var crop = Images.Cover(image, W, H, fx, fy);
        _out.Elements.Add(new ImageElement(0, 0, W, H, image) { Crop = crop });
        Region(src.Span, 0, 0, W, H);
        CheckResolution(image, W / crop.W, src.Span);

        var point = _slide.Field("point");
        var main = Typeset(point, Display, AreaWidth * 0.85f, Wrap.Balance);
        var sub = Typeset(_slide.Field("sub"), Sub, AreaWidth * 0.75f, Wrap.Balance);
        var gap = sub.Count > 0 ? 32 : 0;
        var height = Sum(main) + gap + Sum(sub);
        var top = AreaBottom - height;
        var width = MathF.Max(main.Select(b => b.Width).DefaultIfEmpty(0).Max(), sub.Select(b => b.Width).DefaultIfEmpty(0).Max());

        // The text's box, in the photo's own pixels.
        var region = (crop.X + AreaLeft / W * crop.W, crop.Y + top / H * crop.H, width / W * crop.W, height / H * crop.H);
        var bright = Images.Brightest(image, region);
        float alpha = 0.3f;
        while (alpha < 0.9f && Rgb.Contrast(_p.Fg, bright.Mix(_p.Bg, alpha)) < 4.5) alpha += 0.05f;
        if (Rgb.Contrast(_p.Fg, bright.Mix(_p.Bg, alpha)) < 4.5 && point is not null)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW305", "The text cannot be made to read on this photo, even over the darkest scrim.", point.Span,
                "Use `focus` to put a darker part of the photo under the text, or choose a calmer photo."));
        }
        const float fade = 320;
        _out.Elements.Add(new GradientElement(0, top - fade - 40, W, fade, _p.Bg, 0, alpha));
        _out.Elements.Add(new GradientElement(0, top - 40, W, H - top + 40, _p.Bg, alpha, alpha));

        var y = Draw(main, AreaLeft, top, _p.Fg, point?.Span);
        Draw(sub, AreaLeft, y + gap, _p.Fg, _slide.Field("sub")?.Span);
    }

    // ---- diagrams -------------------------------------------------------------------------------

    /// <summary>
    /// Events in even columns along a horizontal line: the date above it, a dot on it, what happened
    /// below. The block is centered in the body; nothing is placed by hand.
    /// </summary>
    private void Timeline()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 32, dot = 12;
        var colW = (AreaWidth - gap * (items.Count - 1)) / items.Count;
        var dateStyle = Sub with { Bold = true, Leading = 1.25f };
        var titleStyle = Body with { Bold = true, Leading = 1.4f };
        var textStyle = Small with { Leading = 1.5f };

        var laid = items.Select(item =>
        {
            var date = TextLayout.Typeset(item.Head, dateStyle, colW, Wrap.Balance, fonts);
            var title = item.Body.Count > 0 ? TextLayout.Typeset(item.Body[0], titleStyle, colW, Wrap.Pretty, fonts) : null;
            // The first line under the date is the event's title, the lines after it its text: a part of its own,
            // not the title broken (KW317 is for a line the author broke, not for the text wrapping in its column).
            var rest = item.Body.Skip(1).Select((p, j) => j == 0 ? p with { Joined = false } : p).ToList();
            var text = rest.Select(p => TextLayout.Typeset(p, textStyle, colW - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
            var below = (title?.Height ?? 0) + (text.Count > 0 ? 8 + ParasHeight(rest, text) : 0);
            return (item, date, title, rest, text, below);
        }).ToList();

        var dateH = laid.Max(l => l.date.Height);
        var belowH = laid.Max(l => l.below);
        var height = dateH + 24 + 2 * dot + 28 + belowH;
        var y0 = MathF.Max(top, top + (AreaBottom - top - height) / 2);
        var axisY = y0 + dateH + 24 + dot;

        _out.Elements.Add(new LineElement(AreaLeft, axisY, AreaRight, axisY, _p.Line, 4));
        for (var i = 0; i < laid.Count; i++)
        {
            var (item, date, title, rest, text, _) = laid[i];
            using var part = Part(item.Span);
            var x = AreaLeft + i * (colW + gap);
            Draw(date, x, axisY - dot - 24 - date.Height, AccentOf(item, hued: false), item.Head.Span);
            _out.Elements.Add(new EllipseElement(x + dot, axisY, dot, AccentOf(item, hued: false)));
            var y = axisY + dot + 28;
            if (title is not null) y = Draw(title, x, y, TextOf(item, _p.Fg), item.Body[0].Span);
            if (text.Count > 0) y = DrawParas(rest, text, x, y + 8, colW, _p.Muted);
            Region(item.Span, x, y0, colW, y - y0);
            Check(y, item.Span);
        }
    }

    /// <summary>
    /// A top-down tree. Each leaf gets an equal slot across the slide, a parent stands centered over its
    /// children, and every level is as tall as its tallest box; parents and children are joined by elbow
    /// lines. Labels wrap inside their boxes, measured; boxes too narrow to hold words are reported.
    /// </summary>
    private void Tree()
    {
        var top = Headline();
        var roots = Shown(_slide.Items);
        if (roots.Count == 0) return;

        static int Leaves(Item n) => n.Children.Count == 0 ? 1 : n.Children.Sum(Leaves);
        static int Depth(Item n) => 1 + (n.Children.Count == 0 ? 0 : n.Children.Max(Depth));
        var leaves = roots.Sum(Leaves);
        var depth = roots.Max(Depth);

        const float gapX = 24, gapY = 72, pad = 20;
        var slot = MathF.Min(400, (AreaWidth - gapX * (leaves - 1)) / leaves);
        var inner = slot - 2 * pad;
        var labelStyle = Body with { Bold = true, Leading = 1.35f };
        var textStyle = Small with { Leading = 1.45f };

        if (inner < labelStyle.Size * 3)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW307", $"{leaves} nodes side by side leave each box {slot:0} px: too narrow for words.", _slide.HeaderSpan,
                "Show fewer levels or fewer leaves, or split the tree into one slide per branch."));
        }
        if (depth > 4)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW307", $"The tree is {depth} levels deep.", _slide.HeaderSpan,
                "Three or four levels read at a glance; show the deeper part on its own slide."));
        }

        // Measure every node, then give each level the height of its tallest box.
        var boxes = new Dictionary<Item, (TextBlock Label, List<TextBlock> Text, float H, int Level)>(ReferenceEqualityComparer.Instance);
        void Measure(Item n, int level)
        {
            var label = TextLayout.Typeset(n.Head, labelStyle, inner, Wrap.Balance, fonts);
            var text = n.Text.Select(p => TextLayout.Typeset(p, textStyle, inner, Wrap.Pretty, fonts)).ToList();
            var h = 2 * pad + label.Height + (text.Count > 0 ? 6 + ParasHeight(n.Text, text) : 0);
            boxes[n] = (label, text, h, level);
            foreach (var c in n.Children) Measure(c, level + 1);
        }
        foreach (var r in roots) Measure(r, 0);
        var levelH = Enumerable.Range(0, depth).Select(l => boxes.Values.Where(b => b.Level == l).Max(b => b.H)).ToArray();
        var levelY = new float[depth];
        levelY[0] = top;
        for (var l = 1; l < depth; l++) levelY[l] = levelY[l - 1] + levelH[l - 1] + gapY;
        var totalW = leaves * slot + (leaves - 1) * gapX;
        var left = AreaLeft + (AreaWidth - totalW) / 2;

        // Place: leaves left to right, each parent centered over its children. Returns the node's center x.
        var next = 0;
        var centers = new Dictionary<Item, float>(ReferenceEqualityComparer.Instance);
        float Place(Item n)
        {
            float cx;
            if (n.Children.Count == 0) cx = left + next++ * (slot + gapX) + slot / 2;
            else
            {
                var xs = n.Children.Select(Place).ToList();
                cx = (xs[0] + xs[^1]) / 2;
            }
            centers[n] = cx;
            return cx;
        }
        foreach (var r in roots) Place(r);

        // Lines first, so the boxes sit on them.
        foreach (var (n, (_, _, _, level)) in boxes)
        {
            if (n.Children.Count == 0) continue;
            var bottom = levelY[level] + levelH[level];
            var mid = bottom + gapY / 2;
            _out.Elements.Add(new LineElement(centers[n], bottom, centers[n], mid, _p.Line, 3));
            var xs = n.Children.Select(c => centers[c]).ToList();
            if (xs.Count > 1) _out.Elements.Add(new LineElement(xs[0], mid, xs[^1], mid, _p.Line, 3));
            foreach (var x in xs) _out.Elements.Add(new LineElement(x, mid, x, levelY[level + 1], _p.Line, 3));
        }

        // The filled box: the node marked `@key`, or, when none is, the root.
        static IEnumerable<Item> All(Item n) => n.Children.SelectMany(All).Prepend(n);
        var treeKey = roots.SelectMany(All).Any(n => E(n) == Emphasis.Key);
        foreach (var (n, (label, text, h, level)) in boxes)
        {
            using var part = Part(n.Span);
            var x = centers[n] - slot / 2;
            var y = levelY[level];
            var root = treeKey ? E(n) == Emphasis.Key : level == 0;
            _out.Elements.Add(new RectElement(x, y, slot, levelH[level], root ? _p.Accent : _p.Surface, 8));
            // A level's boxes share its tallest one's height; a box with less to say holds it in its middle.
            var ly = Draw(label, x + pad, y + pad + (levelH[level] - h) / 2, root ? _p.OnAccent : TextOf(n, _p.Fg), n.Head.Span, centerIn: inner);
            var ty = ly + 6;
            for (var i = 0; i < text.Count; i++)
            {
                if (i > 0) ty += textStyle.Size * 0.35f;
                ty = Draw(text[i], x + pad, ty, root ? _p.OnAccent : _p.Muted, n.Text[i].Span, centerIn: inner);
            }
            Region(n.Span, x, y, slot, levelH[level]);
            Check(y + levelH[level], n.Span);
        }
    }

    /// <summary>
    /// Stages on an ellipse, clockwise from the top, each box joined to the next by an arrow that runs
    /// from edge to edge. The ellipse is as large as the body allows; boxes that would collide are reported.
    /// </summary>
    private void Cycle()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float pad = 24;
        var boxW = MathF.Min(380, AreaWidth * 0.26f);
        var inner = boxW - 2 * pad;
        var labelStyle = Body with { Bold = true, Leading = 1.35f };
        var textStyle = Small with { Leading = 1.45f };

        var laid = items.Select(item =>
        {
            var label = TextLayout.Typeset(item.Head, labelStyle, inner, Wrap.Balance, fonts);
            var text = item.Body.Select(p => TextLayout.Typeset(p, textStyle, inner, Wrap.Pretty, fonts)).ToList();
            return (item, label, text, h: 2 * pad + label.Height + (text.Count > 0 ? 6 + ParasHeight(item.Body, text) : 0));
        }).ToList();
        var boxH = laid.Max(l => l.h);

        var cx = AreaCenter;
        var cy = (top + AreaBottom) / 2;
        var ry = MathF.Max(0, (AreaBottom - top - boxH) / 2);
        var rx = MathF.Min((AreaWidth - boxW) / 2, MathF.Max(ry * 1.8f, boxW * 0.9f));
        var centers = laid.Select((_, i) =>
        {
            var a = -MathF.PI / 2 + i * 2 * MathF.PI / laid.Count;
            return (X: cx + rx * MathF.Cos(a), Y: cy + ry * MathF.Sin(a));
        }).ToList();

        for (var i = 0; i < centers.Count; i++)
        {
            var (a, b) = (centers[i], centers[(i + 1) % centers.Count]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var d = MathF.Sqrt(dx * dx + dy * dy);
            if (d < 1) continue;
            var (ux, uy) = (dx / d, dy / d);
            // From the edge of one box to the edge of the next, with a little air at both ends.
            var edge = MathF.Min(boxW / 2 / MathF.Max(1e-3f, MathF.Abs(ux)), boxH / 2 / MathF.Max(1e-3f, MathF.Abs(uy))) + 14;
            if (d <= 2 * edge + 24)
            {
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", $"{laid.Count} stages do not fit around the cycle: boxes touch.", _slide.HeaderSpan,
                    "Use fewer stages or shorter text; a cycle reads best with three to five."));
                break;
            }
            _out.Elements.Add(new LineElement(a.X + ux * edge, a.Y + uy * edge, b.X - ux * edge, b.Y - uy * edge, _p.Muted, 4) { Arrow = true });
        }

        for (var i = 0; i < laid.Count; i++)
        {
            var (item, label, text, h) = laid[i];
            using var part = Part(item.Span);
            var (x, y) = (centers[i].X - boxW / 2, centers[i].Y - boxH / 2);
            _out.Elements.Add(new RectElement(x, y, boxW, boxH, _p.Surface, 12));
            _out.Elements.Add(new RectElement(x, y, 8, boxH, AccentOf(item)));
            // The boxes share the tallest one's height; a box with less to say holds it in its middle, top to bottom.
            var ly = Draw(label, x + pad, y + pad + (boxH - h) / 2, TextOf(item, _p.Fg), item.Head.Span, centerIn: inner);
            for (var t = 0; t < text.Count; t++)
                ly = Draw(text[t], x + pad, ly + (t == 0 ? 6 : textStyle.Size * 0.35f), _p.Muted, item.Body[t].Span, centerIn: inner);
            Region(item.Span, x, y, boxW, boxH);
            Check(y + boxH, item.Span);
        }
    }

    /// <summary>Two by two, in reading order, with the axes named above (vertical) and below (horizontal).</summary>
    private void Matrix()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 16, pad = 36;
        // The axes say how to read the four quadrants: as large as body text, not a footnote.
        var axisStyle = Body with { Bold = true, Leading = 1.3f };
        var y = top;
        if (_slide.Field("y-axis") is { } yAxis)
        {
            var label = TextLayout.Typeset(Plain("↑ " + yAxis.Plain, yAxis.Span), axisStyle, AreaWidth, Wrap.None, fonts);
            y = Draw(label, AreaLeft, y, _p.Muted, yAxis.Span) + 12;
        }
        var bottom = AreaBottom;
        TextBlock? xLabel = null;
        if (_slide.Field("x-axis") is { } xAxis)
        {
            xLabel = TextLayout.Typeset(Plain(xAxis.Plain + " →", xAxis.Span), axisStyle, AreaWidth, Wrap.None, fonts);
            bottom -= xLabel.Height + 12;
        }

        var cellW = (AreaWidth - gap) / 2;
        var cellH = (bottom - y - gap) / 2;
        var heading = Sub with { Bold = true, Leading = 1.3f };
        // An item marked `@at(tr)` takes its quadrant; the others fill the rest in reading order.
        var slots = new Item?[4];
        var quadrants = new[] { "tl", "tr", "bl", "br" };
        foreach (var it in items.Take(4))
            if (it.Marks.FirstOrDefault(m => m.Name == "at")?.Arg?.Trim() is { } at && Array.IndexOf(quadrants, at) is >= 0 and var q && slots[q] is null)
                slots[q] = it;
        foreach (var it in items.Take(4).Where(it => !slots.Contains(it)))
            slots[Array.IndexOf(slots, null)] = it;
        var laid = slots.Select(item => item is null ? default : (
            Head: TextLayout.Typeset(item.Head, heading, cellW - 2 * pad, Wrap.Balance, fonts),
            Body: item.Body.Select(p => TextLayout.Typeset(p, Body, cellW - 2 * pad - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList())).ToList();
        float Tall(int i) => slots[i] is { } it ? laid[i].Head.Height + (laid[i].Body.Count > 0 ? 12 + ParasHeight(it.Body, laid[i].Body) : 0) : 0;
        // The quadrants of a row hold their words as low as centers the fullest of them: the space is shared above and
        // below, and the headings of a row stay on one line.
        float[] drop = [MathF.Max(0, (cellH - 2 * pad - MathF.Max(Tall(0), Tall(1))) / 2), MathF.Max(0, (cellH - 2 * pad - MathF.Max(Tall(2), Tall(3))) / 2)];
        for (var i = 0; i < 4; i++)
        {
            if (slots[i] is not { } item) continue;
            using var part = Part(item.Span);
            var x = AreaLeft + (i % 2) * (cellW + gap);
            var cy = y + (i / 2) * (cellH + gap);
            var key = E(item) == Emphasis.Key;
            _out.Elements.Add(new RectElement(x, cy, cellW, cellH, key ? _p.Accent : _p.Surface, 8));
            var (head, body) = laid[i];
            var saved = _bottomLimit;
            _bottomLimit = cy + cellH - pad;   // a quadrant overflows at its own edge
            var ty = Draw(head, x + pad, cy + pad + drop[i / 2], key ? _p.OnAccent : TextOf(item, _p.Fg), item.Head.Span);
            if (body.Count > 0) DrawParas(item.Body, body, x + pad, ty + 12, cellW - 2 * pad, key ? _p.OnAccent : _p.Muted);
            _bottomLimit = saved;
            Region(item.Span, x, cy, cellW, cellH);
        }
        if (xLabel is not null) Draw(xLabel, AreaRight - xLabel.Width, bottom + 12, _p.Muted, _slide.Field("x-axis")!.Span);
    }

    /// <summary>
    /// A pyramid (narrow on top) or a funnel (wide on top): one band per level, the label inside it, the
    /// level's text beside it. Band colors step from the accent toward the background; each label takes
    /// whichever text color reads on its band.
    /// </summary>
    private void Stack(bool narrowTop)
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float gap = 10;
        var shapeW = MathF.Round(AreaWidth * 0.5f);
        var textX = AreaLeft + shapeW + 64;
        var textW = AreaRight - textX;
        var total = MathF.Min(AreaBottom - top, items.Count * 150 + (items.Count - 1) * gap);
        var bandH = (total - gap * (items.Count - 1)) / items.Count;
        var y0 = top + (AreaBottom - top - total) / 2;
        var center = AreaLeft + shapeW / 2;
        var (wTop, wBottom) = narrowTop ? (shapeW * 0.2f, shapeW) : (shapeW, shapeW * 0.28f);
        float WidthAt(float y) => wTop + (wBottom - wTop) * ((y - y0) / total);
        var labelStyle = Body with { Bold = true, Leading = 1.3f };

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            using var part = Part(item.Span);
            var (a, b) = (y0 + i * (bandH + gap), y0 + i * (bandH + gap) + bandH);
            var (wa, wb) = (WidthAt(a), WidthAt(b));
            // Shades of the accent from the top; with a key, the key level alone in the accent.
            var fill = E(item) == Emphasis.Muted || (AnyKey && E(item) != Emphasis.Key) ? _p.Muted.Mix(_p.Bg, 0.6f)
                : item.Color is { } own ? ColorOf(own, _p.Accent)
                : AnyKey ? _p.Accent
                : _p.Accent.Mix(_p.Bg, items.Count == 1 ? 0 : 0.6f * i / (items.Count - 1));
            _out.Elements.Add(new PolygonElement([(center - wa / 2, a), (center + wa / 2, a), (center + wb / 2, b), (center - wb / 2, b)], fill));

            var room = MathF.Min(wa, wb) - 32;
            var label = TextLayout.Typeset(item.Head, labelStyle, MathF.Max(room, labelStyle.Size * 2), Wrap.Balance, fonts);
            if (label.Width > room || label.Height > bandH - 8)
            {
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This label does not fit inside its band.", item.Head.Span,
                    "Shorten it to a word or two, and move the rest into the level's text."));
            }
            var ink = Rgb.Contrast(_p.OnAccent, fill) >= Rgb.Contrast(_p.Fg, fill) ? _p.OnAccent : _p.Fg;
            Draw(label, center - label.Width / 2, (a + b) / 2 - label.Height / 2, ink, item.Head.Span, centerIn: label.Width);

            if (item.Body.Count > 0)
            {
                var body = item.Body.Select(p => TextLayout.Typeset(p, Body, textW - (p.Bullet ? BulletIndent : 0), Wrap.Pretty, fonts)).ToList();
                var h = ParasHeight(item.Body, body);
                DrawParas(item.Body, body, textX, (a + b) / 2 - h / 2, textW, _p.Fg);
            }
            Region(item.Span, AreaLeft, a, AreaWidth, bandH);
            Check(b, item.Span);
        }
    }

    // ---- pictures -------------------------------------------------------------------------------

    private const float ItemImageHeight = 200;

    private ImageData? LoadImage(TextValue src) => LoadImage(src.Plain.Trim(), src.Span);

    private ImageData? LoadImage(string relative, TextSpan span)
    {
        var path = Path.Combine(baseDirectory ?? ".", relative);
        if (!File.Exists(path))
        {
            _out.Diagnostics.Add(Diagnostic.Error("KW209", $"No image at `{relative}`.", span, "The path is relative to the deck file."));
            return null;
        }
        var image = Images.Load(path);
        if (image is null)
            _out.Diagnostics.Add(Diagnostic.Error("KW209", $"`{relative}` cannot be read as a picture.", span, "Use PNG, JPEG or WebP."));
        return image;
    }

    private static (float X, float Y) FocusOf(TextValue? focus) => focus?.Plain.Trim() switch
    {
        "top" => (0.5f, 0f),
        "bottom" => (0.5f, 1f),
        "left" => (0f, 0.5f),
        "right" => (1f, 0.5f),
        _ => (0.5f, 0.5f),
    };

    /// <summary>A slide's picture in a box: whole (<c>fit contain</c>) or filling it (<c>fit cover</c>). Returns where it went.</summary>
    private (float X, float Y, float W, float H)? PlaceImage(TextValue src, float x, float y, float w, float h, bool center)
    {
        if (LoadImage(src) is not { } image) return null;
        var cover = _slide.Field("fit")?.Plain.Trim() == "cover";
        return PlaceImage(image, src.Span, x, y, w, h, cover, FocusOf(_slide.Field("focus")), center);
    }

    private (float X, float Y, float W, float H) PlaceImage(ImageData image, TextSpan span, float x, float y, float w, float h,
        bool cover, (float X, float Y) focus, bool center)
    {
        if (cover)
        {
            var crop = Images.Cover(image, w, h, focus.X, focus.Y);
            _out.Elements.Add(new ImageElement(x, y, w, h, image) { Crop = crop });
            CheckResolution(image, w / crop.W, span);
            Region(span, x, y, w, h);
            return (x, y, w, h);
        }
        var scale = MathF.Min(w / image.Width, h / image.Height);
        var (dw, dh) = (image.Width * scale, image.Height * scale);
        var (dx, dy) = (x + (center ? (w - dw) / 2 : 0), y);
        _out.Elements.Add(new ImageElement(dx, dy, dw, dh, image));
        CheckResolution(image, scale, span);
        Region(span, dx, dy, dw, dh);
        return (dx, dy, dw, dh);
    }

    /// <summary>The canvas is a 1080p screen: a picture enlarged more than 1.5× past its own pixels shows as blur.</summary>
    private void CheckResolution(ImageData image, float scale, TextSpan span)
    {
        if (scale <= 1.5f) return;
        var needW = (int)MathF.Ceiling(image.Width * scale);
        var needH = (int)MathF.Ceiling(image.Height * scale);
        _out.Diagnostics.Add(Diagnostic.Warning("KW306",
            $"The picture is {image.Width}×{image.Height} px and is shown {scale:0.0}× enlarged; it will look blurry.", span,
            $"Use a picture of at least {needW}×{needH} px, or show it smaller."));
    }

    /// <summary>The versions of every file a slide draws: when a picture changes, the slide is laid out again.</summary>
    public string ImageStamp(Slide slide)
    {
        var paths = new List<string>();
        foreach (var s in slide.Panels.Prepend(slide))
        {
            if (s.Field("src") is { } src) paths.Add(src.Plain.Trim());
            paths.AddRange(s.Items.SelectMany(i => i.Body).Where(p => p.ImagePath is not null).Select(p => p.ImagePath!));
        }
        var stamps = paths.Select(p => Images.Stamp(Path.Combine(baseDirectory ?? ".", p)));
        var theme = new[] { deck.Theme.LogoPath, deck.Theme.LogoInversePath }.Where(p => p is not null).Select(p => Images.Stamp(p!));
        return string.Join(",", stamps.Concat(theme));
    }

    // ---- shared parts ---------------------------------------------------------------------------

    /// <summary>
    /// The kinds drawn with thin lines (gridlines, rules, connectors, axes, a drawing's strokes): on a page the
    /// backdrop rules, they stand on a clear ground (<see cref="ClearGround"/>).
    /// </summary>
    private static readonly HashSet<string> Lined =
        ["column", "bar", "line", "stacked", "waterfall", "table", "gantt", "steps", "timeline", "tree", "cycle", "flow", "sequence", "radial", "drawing"];

    /// <summary>The headline, then, for a kind drawn with thin lines, the clear ground under the room it leaves.</summary>
    private float Headline()
    {
        var top = PlaceHeadline();
        if (Lined.Contains(_slide.Kind.Name)) ClearGround(top);
        return top;
    }

    /// <summary>The point, as the headline at the top margin. Returns where the body starts.</summary>
    private float PlaceHeadline()
    {
        var point = _slide.Field("point");
        if (_inPanel)
        {
            // In a panel the point is the panel's heading, smaller, over its own column.
            if (point is null) return AreaTop;
            var heading = Typeset(point, Sub with { Bold = true, Leading = 1.3f }, AreaWidth, Wrap.Balance);
            return Draw(heading, AreaLeft, AreaTop, _p.Fg, point.Span) + 28;
        }
        if (!_wide && deck.Theme.Headline is { Side: true } column) return SideHeadline(point, column);
        var top = Kicker(AreaTop);
        if (point is null) return BodyStarts(Tags(top, top));
        var blocks = Typeset(point, Head, AreaWidth, Wrap.Balance);
        var lines = blocks.Sum(b => b.Lines.Count);
        if (lines > 2)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW311", $"The headline runs to {lines} lines.", point.Span,
                "A point is one sentence that fits two lines: cut words, or move the detail into the slide."));
        }
        var bottom = Draw(blocks, AreaLeft, top, _p.Fg, point.Span);
        // `sub`: one line of lead under the headline, quieter, before the tags and the body.
        if (_slide.Field("sub") is { } sub)
        {
            var lead = Typeset(sub, BaseSub with { Size = 32, Leading = 1.4f }, AreaWidth, Wrap.Balance);
            bottom = Draw(lead, AreaLeft, bottom + 8, _p.Muted, sub.Span);
        }
        return BodyStarts(Tags(bottom + 24, bottom + 56));
    }

    /// <summary>
    /// A theme's `side` headline: the kicker, headline, lead and tags stacked in a column at the frame's left,
    /// in the ink of the ground under them (a band of the emphasis takes the words that read on it), and the
    /// content to the right of the column, from the frame's top. A headline may run to four lines there.
    /// </summary>
    private float SideHeadline(TextValue? point, Headline column)
    {
        // The gap to the content; on a band of color, as much again inside the band's edge.
        const float gap = 64;
        var (x, room) = (AreaLeft, column.Width - (column.Ground is null ? gap : 2 * gap));
        var ground = column.Ground is { } role ? _p.Named(role) ?? _p.Bg : _p.Bg;
        var onColor = ground != _p.Bg && ground != _p.Surface;
        var ink = onColor ? InkOn(ground) : _p.Fg;
        var quiet = onColor ? ink.Mix(ground, 0.2f) : _p.Muted;
        var accent = Rgb.Contrast(_p.Accent, ground) >= 3 ? _p.Accent : ink;
        var y = Kicker(AreaTop, x, room, accent, quiet.Mix(ground, 0.4f));
        if (point is not null)
        {
            // A column is narrow: its headline is set a size smaller than one across the slide.
            var blocks = Typeset(point, Head with { Size = 48 }, room, Wrap.Balance);
            var lines = blocks.Sum(b => b.Lines.Count);
            if (lines > 4)
                _out.Diagnostics.Add(Diagnostic.Warning("KW311", $"The headline runs to {lines} lines in its column.", point.Span,
                    "A point is one sentence: in a headline column it fits four lines; cut words, or move the detail into the slide."));
            // Strong words on a band of the emphasis would vanish in it: there they take the column's ink.
            _strongInk = onColor && Rgb.Contrast(_p.Accent, ground) < 3 ? ink : null;
            try
            {
                y = Draw(blocks, x, y, ink, point.Span);
                if (_slide.Field("sub") is { } sub)
                    y = Draw(Typeset(sub, BaseSub with { Size = 32, Leading = 1.4f }, room, Wrap.Balance), x, y + 16, quiet, sub.Span);
            }
            finally { _strongInk = null; }
        }
        Tags(y + 24, y, x, room);
        // The content takes the rest of the frame, beside the column, from its top.
        (AreaLeft, AreaWidth) = (AreaLeft + column.Width, AreaWidth - column.Width);
        return BodyStarts(AreaTop);
    }

    /// <summary>Where the body starts, under the headline: what <see cref="CenterBody"/> may move.</summary>
    private float BodyStarts(float top)
    {
        (_bodyStart, _bodyRegions, _bodyHits, _bodyTop) = (_out.Elements.Count, _out.Regions.Count, _out.Hits.Count, top);
        return top;
    }

    private int _bodyStart = -1, _bodyRegions, _bodyHits;
    private float _bodyTop;

    /// <summary>The kinds whose diagram stands in the middle of the body when it does not fill it (text keeps to the top).</summary>
    private static readonly HashSet<string> Centered =
        ["cards", "stats", "steps", "compare", "table", "chevron", "flow", "sequence", "timeline", "cycle", "venn", "radial", "matrix", "tree", "pyramid", "funnel", "gantt"];

    /// <summary>What the body drew, as boxes: its extent, the clear ground under it left out.</summary>
    private List<(float X, float Y, float W, float H)> BodyBoxes() =>
        _out.Elements.Skip(_bodyStart).Where(e => e is not RectElement { Ground: true }).Select(e => e.Box).Where(b => b.W > 0 || b.H > 0).ToList();

    /// <summary>
    /// A diagram much shorter than the body stands a little above the middle of the space under the
    /// headline, instead of hanging under it over an empty lower half.
    /// </summary>
    private void CenterBody()
    {
        if (_bodyStart < 0 || _overflow is not null) return;
        var boxes = BodyBoxes();
        if (boxes.Count == 0) return;
        // Its top where it would stand a little above the middle of the space; never higher than it was
        // (a kind that already centers itself stays put).
        var (top, bottom) = (boxes.Min(b => b.Y), boxes.Max(b => b.Y + b.H));
        var dy = MathF.Round(_bodyTop + (AreaBottom - _bodyTop - (bottom - top)) * 0.45f - top);
        if (dy < 24) return;
        for (var i = _bodyStart; i < _out.Elements.Count; i++)
            if (_out.Elements[i] is not RectElement { Ground: true }) _out.Elements[i] = _out.Elements[i].Lowered(dy);
        for (var i = _bodyRegions; i < _out.Regions.Count; i++) _out.Regions[i] = _out.Regions[i] with { Y = _out.Regions[i].Y + dy };
        // What a click lands on moves with what is drawn.
        for (var i = _bodyHits; i < _out.Hits.Count; i++)
        {
            var hit = _out.Hits[i];
            _out.Hits[i] = hit with { Y = hit.Y + dy, Points = hit.Points?.Select(p => (p.X, p.Y + dy)).ToList() };
        }
    }

    /// <summary>The parts of a <c>kicker</c> or <c>tags</c> line: split at <c>|</c>, each keeping its inline styles.</summary>
    private static List<Para> Parts(TextValue value)
    {
        var parts = new List<Para>();
        var current = new List<Inline>();
        void Close()
        {
            // Trim the spaces around a bar off the part's ends.
            var inlines = current.Where(i => i.Text.Length > 0).ToList();
            if (inlines.Count > 0) inlines[0] = inlines[0] with { Text = inlines[0].Text.TrimStart() };
            if (inlines.Count > 0) inlines[^1] = inlines[^1] with { Text = inlines[^1].Text.TrimEnd() };
            inlines.RemoveAll(i => i.Text.Length == 0);
            if (inlines.Count > 0) parts.Add(new Para(inlines, value.Span));
            current = [];
        }
        foreach (var inline in value.Lines.SelectMany(l => l.Inlines))
        {
            var pieces = inline.Text.Split('|', '｜');
            for (var i = 0; i < pieces.Length; i++)
            {
                if (i > 0) Close();
                current.Add(inline with { Text = pieces[i] });
            }
        }
        Close();
        return parts;
    }

    /// <summary>
    /// <c>kicker</c>: a small line over the headline, its parts set apart by thin rules (an item's place in a
    /// series, its dates, its size...). Returns where the headline starts.
    /// </summary>
    private float Kicker(float y) => Kicker(y, AreaLeft, AreaWidth, _p.Accent, _p.Muted.Mix(_p.Bg, 0.4f));

    private float Kicker(float y, float x, float room, Rgb ink, Rgb rule)
    {
        if (_slide.Field("kicker") is not { } kicker) return y;
        var style = Small with { Bold = true };
        var parts = Parts(kicker).Select(p => TextLayout.Typeset(p, style, float.MaxValue, Wrap.None, fonts)).ToList();
        const float gap = 22;
        var width = parts.Sum(p => p.Width) + Math.Max(0, parts.Count - 1) * 2 * gap;
        if (width > room)
            _out.Diagnostics.Add(Diagnostic.Warning("KW302", $"The kicker is {width - room:0} px wider than its room.", kicker.Span,
                "A kicker is one short line: drop a part, or move it into the slide or `note`."));
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                _out.Elements.Add(new LineElement(x + gap, y + style.LineHeight * 0.2f, x + gap, y + style.LineHeight * 0.8f, rule, 2));
                x += 2 * gap;
            }
            Draw(parts[i], x, y, ink, kicker.Span);
            x += parts[i].Width;
        }
        return y + style.LineHeight + 16;
    }

    /// <summary>
    /// <c>tags</c>: labels under the headline, each in a rounded box; one marked <c>@key</c> is filled with
    /// the accent (the one that matters), the rest are quiet. They wrap to a second row if they must.
    /// Returns where the body starts (<paramref name="without"/> when there are no tags).
    /// </summary>
    private float Tags(float y, float without) => Tags(y, without, AreaLeft, AreaWidth);

    private float Tags(float y, float without, float left, float room)
    {
        if (_slide.Field("tags") is not { } tags) return without;
        var style = Small with { Bold = true, Leading = 1.3f };
        const float padX = 18, padY = 6, gap = 12;
        var h = style.LineHeight + 2 * padY;
        var x = left;
        var raw = string.Join(" ", tags.Lines.Select(l => l.Plain));
        foreach (var (text, marks) in Binder.TagParts(raw, tags.Span.Start))
        {
            var emphasis = MarkList.EmphasisOf(marks);
            var strong = emphasis == Emphasis.Key;
            var block = TextLayout.Typeset(Binder.ParsePara(text, tags.Span), style, room - 2 * padX, Wrap.None, fonts);
            var w = block.Width + 2 * padX;
            if (x > left && x + w > left + room) { x = left; y += h + gap; }
            _out.Elements.Add(new RectElement(x, y, w, h, strong ? _p.Accent : _p.Surface, h / 2));
            Draw(block, x + padX, y + padY, strong ? _p.OnAccent : emphasis == Emphasis.Muted ? _p.Muted : _p.Fg, tags.Span);
            x += w + gap;
        }
        return y + h + 40;
    }

    // Where the footer band leaves room for the source line, once the logo and the footer text are placed.
    private float _sourceLeft, _sourceRight;

    /// <summary>
    /// The theme's frame: the logo (bottom left; top left on the cover), the footer line (bottom right,
    /// before the page number) and the section's name above the headline.
    /// </summary>
    /// <summary>What every page carries around its content: the logo, the footer, the section label.</summary>
    private void Furniture()
    {
        var theme = deck.Theme;
        var cover = _slide.Kind.Name == "cover";
        // The frame's left, or, beside a headline column on a band of color, the left of the content.
        var left = theme.Headline is { Side: true, Ground: not null } column && RoleOf(_slide) == "base" ? _frame.Left + column.Width : _frame.Left;
        _sourceLeft = left;
        _sourceRight = Right - PageNumberRoom;

        // On the accent color and on a photo the usual logo would vanish: the inverse one, or none.
        var onDark = _p.Bg == theme.Accent || _slide.Kind.Name == "photo";
        var logoPath = onDark ? theme.LogoInversePath : theme.LogoPath;
        if (logoPath is { } path && Images.Load(path) is { } logo)
        {
            var h = cover ? 72f : 36f;
            var w = MathF.Min(logo.Width * h / logo.Height, cover ? 360 : 220);
            h = MathF.Min(h, logo.Height * w / logo.Width);
            if (cover) _out.Elements.Add(new ImageElement(_frame.Left, _frame.Top, w, h, logo));
            else
            {
                _out.Elements.Add(new ImageElement(left, H - 64 - h, w, h, logo));
                _sourceLeft = left + w + 32;
            }
        }

        if (cover) return;

        if (theme.Footer is { } footer)
        {
            var block = TextLayout.Typeset(Plain(footer, default), Small, ContentWidth / 2, Wrap.None, fonts);
            var x = _sourceRight - block.Width;
            Draw(block, x, FooterTop, _p.Muted, null);
            _sourceRight = x - 32;
        }

        if (theme.SectionLabel && _slide.Section is { } section && _slide.Kind.Name != "divider")
        {
            var label = TextLayout.Typeset(Plain($"{section.Ordinal:00}　{section.Title}", section.Span),
                Small with { Bold = true }, _frame.Width, Wrap.None, fonts);
            Draw(label, _frame.Left, 60, _p.Accent, null);
        }
    }

    /// <summary>Room kept at the bottom right for the page number, which is drawn apart from the cached layout.</summary>
    private const float PageNumberRoom = 72;

    private void Source(TextValue source)
    {
        var room = _sourceRight - _sourceLeft;
        var blocks = Typeset(source, Small, room, Wrap.None);
        if (blocks.Count == 0) return;
        if (blocks[0].Width > room)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW302", $"The source line is {blocks[0].Width - room:0} px too long.", source.Span,
                "Shorten it: a source is a name and a year, not a citation."));
        }
        var saved = _bottomLimit;
        _bottomLimit = H;
        Draw(blocks[0], _sourceLeft, FooterTop, _p.Muted, source.Span);
        _bottomLimit = saved;
    }

    private const float BulletIndent = 32;

    /// <summary>An item's text: lines, bullets, and pictures (<c>![alt](path)</c>, filling the width, cropped to a fixed height).</summary>
    /// <param name="ink">The item's own color, what <c>currentColor</c> in its drawing is (else the text's).</param>
    private float DrawParas(IReadOnlyList<Para> paras, List<TextBlock> blocks, float x, float y, float width, Rgb color, Rgb? ink = null)
    {
        _itemColor = ink;
        try { return DrawItemParas(paras, blocks, x, y, width, color); }
        finally { _itemColor = null; }
    }

    /// <summary>The item being drawn's own color, for <c>currentColor</c> in its drawing.</summary>
    private Rgb? _itemColor;

    private float DrawItemParas(IReadOnlyList<Para> paras, List<TextBlock> blocks, float x, float y, float width, Rgb color)
    {
        // A drawing comes first, under the heading, whatever its place among the lines: so items side by side
        // show theirs at one height, in frames of one size, and their words under them.
        var order = Enumerable.Range(0, paras.Count).OrderBy(i => IsDrawing(paras[i]) ? 0 : 1).ToList();
        for (var k = 0; k < order.Count; k++)
        {
            var i = order[k];
            if (IsDrawing(paras[i]))
            {
                using var drawn = Part(paras[i].Span);
                if (k > 0) y += 24;
                DrawingIn(paras[i].Code!, x, y, width, ItemDrawingHeight);
                y += ItemDrawingHeight;
                Check(y, paras[i].Span);
                continue;
            }
            // Each paragraph is part of the item it comes from (a bullet of plain text, a line of a card).
            using var part = Part(paras[i].Span);
            if (k > 0 && IsDrawing(paras[order[k - 1]])) y += 24;
            else if (k > 0 && !paras[i].Joined) y += blocks[i].Style.Size * 0.35f;
            if (paras[i].Code is null && paras[i].ImagePath is null && (paras[i].Joined || i + 1 < paras.Count && paras[i + 1].Joined))
                ReportBrokenAgain(paras[i], blocks[i], width - (paras[i].Bullet ? BulletIndent : 0));
            if (paras[i].Code is { } code)
            {
                y = DrawCode(code, x, y, width, ItemCode, ItemCodePad);
            }
            else if (paras[i].ImagePath is { } path)
            {
                if (LoadImage(path, paras[i].Span) is { } image)
                    PlaceImage(image, paras[i].Span, x, y, width, ItemImageHeight, cover: true, (0.5f, 0.5f), center: false);
                y += ItemImageHeight;
                Check(y, paras[i].Span);
            }
            else if (paras[i].Bullet)
            {
                var s = blocks[i].Style;
                // On an accent fill (a key card) the dot takes the ink of the words.
                _out.Elements.Add(new EllipseElement(x + 7, y + s.LineHeight / 2, 5, color == _p.OnAccent ? _p.OnAccent : _p.Accent));
                y = Draw(blocks[i], x + BulletIndent, y, color, paras[i].Span);
            }
            else
            {
                y = Draw(blocks[i], x, y, color, paras[i].Span);
            }
        }
        return y;
    }

    /// <summary>An item's ```svg fence: a small drawing, not code.</summary>
    private static bool IsDrawing(Para p) => p.Code is { Language: "svg" };

    /// <summary>
    /// The frame an item's drawing is fitted into: one height for all, the item's width; a slide set larger to
    /// fill its room (a compare of two drawings) sets its drawings larger with its words.
    /// </summary>
    private float ItemDrawingHeight => 200 * _grow;

    private float ParasHeight(IReadOnlyList<Para> paras, List<TextBlock> blocks) =>
        paras.Zip(blocks).Sum(pb => IsDrawing(pb.First) ? ItemDrawingHeight + 24 : pb.First.Code is { } code ? CodeHeight(code, FitCode(code, ItemCode, pb.Second.Room, ItemCodePad), ItemCodePad)
            : pb.First.ImagePath is null ? pb.Second.Height : ItemImageHeight)
        + paras.Take(blocks.Count).Skip(1).Count(p => !p.Joined) * (blocks.Count > 0 ? blocks[0].Style.Size * 0.35f : 0);

    private List<TextBlock> Typeset(TextValue? value, TextStyle style, float width, Wrap wrap)
    {
        if (value is null) return [];
        var blocks = value.Lines.Select(p => TextLayout.Typeset(p, style, width, wrap, fonts)).ToList();
        foreach (var (block, para) in blocks.Zip(value.Lines))
        {
            if (block.Orphan && wrap != Wrap.None)
            {
                _out.Diagnostics.Add(Diagnostic.Info("KW313", "The last line holds only a word or two.", para.Span,
                    "Add or cut a few words, or break the line yourself where the sense breaks."));
            }
            if (value.Lines.Count > 1 && wrap != Wrap.None) ReportBrokenAgain(para, block, width);
        }
        return blocks;
    }

    /// <summary>
    /// KW317: a line the author broke (one of several lines written one under the other) is broken again
    /// at the width of its box, so the text reads in pieces the author did not choose. Says how many
    /// characters fit, so the line can be cut to size before it is written again.
    /// </summary>
    private void ReportBrokenAgain(Para para, TextBlock block, float width)
    {
        if (block.Lines.Count < 2 || !_brokenAgain.Add(para.Span.Start)) return;
        var cjk = para.Plain.Count(c => c >= '　') >= para.Plain.Length / 2;
        var fit = (int)(width / (block.Style.Size * (cjk ? 1 : 0.5f)));
        _out.Diagnostics.Add(Diagnostic.Info("KW317", $"A line you broke yourself is broken again at the width of its box: {block.Set}.", para.Span,
            $"About {fit} {(cjk ? "full-width characters" : "characters")} fit on a line here: shorten the line, or break it where it reads well."));
    }

    private readonly HashSet<int> _brokenAgain = [], _glyphsReported = [];

    private static float Sum(List<TextBlock> blocks) => blocks.Sum(b => b.Height);

    private float Draw(List<TextBlock> blocks, float x, float y, Rgb color, TextSpan? span)
    {
        foreach (var b in blocks) y = Draw(b, x, y, color, span);
        return y;
    }

    /// <summary>Paints a block with its top at <paramref name="y"/>; returns its bottom.</summary>
    private float Draw(TextBlock block, float x, float y, Rgb color, TextSpan? span, float? centerIn = null)
    {
        var top = y;
        var lines = new List<IReadOnlyList<TextRun>>();
        foreach (var line in block.Lines)
        {
            var baseline = Baseline(y, block.Style);
            var offset = centerIn is { } w ? (w - line.Width) / 2 : 0;
            // A full-width opening bracket carries half an em of space before its ink: at the start of a
            // flush-left line it hangs into the margin by that much, so its ink lines up with the lines around it.
            if (centerIn is null && line.Runs.FirstOrDefault()?.Text is { Length: > 0 } first && "「『（【〔〈《“‘".Contains(first[0]))
                offset -= block.Style.Size * 0.5f;
            var runs = new List<TextRun>();
            foreach (var run in line.Runs)
            {
                var strong = run.Style.HasFlag(InlineStyle.Strong);
                var face = TextLayout.FaceOf(run.Style, block.Style);
                var fill = run.Color is { } own ? ColorOf(own, _p.Accent) : strong ? _strongInk ?? _p.Accent : color;
                if (run.Color is { } named && span is { } at && _paletteReported.Add(named) && Binder.NotInPalette(named, deck.Theme.Hues, ColorAt(named, at)) is { } outside)
                    _out.Diagnostics.Add(outside);
                // Words in a color of their own on a ground it does not stand out from (the palette's deep blue
                // on an inverse page, whose roles turn round while a named color stays as defined).
                if (run.Color is { } dim && span is { } block0)
                {
                    var where = ColorAt(dim, block0);
                    var ground = Rgb.Contrast(color, _p.Bg) >= Rgb.Contrast(color, _p.Accent) ? _p.Bg : _p.Accent;
                    var ratio = Rgb.Contrast(fill, ground);
                    if (ratio < 3 && _paletteReported.Add("dim " + dim))
                    {
                        var readable = Theme.ReadableOn(fill, ground);
                        var mark = $@"\{{\s*{System.Text.RegularExpressions.Regex.Escape(dim)}\s*\}}";
                        // Already strong: without its color it is in the page's emphasis, which reads on any page.
                        Fix[] fixes = strong
                            ? [new Fix("Leave out the color: strong words in the page's emphasis", mark, ""), new Fix($"Use {readable} (same hue, readable here)", mark, $"{{{readable}}}")]
                            : [new Fix($"Use {readable} (same hue, readable here)", mark, $"{{{readable}}}")];
                        _out.Diagnostics.Add(Diagnostic.Warning("KW215", $"Words in `{dim}` do not stand out on this slide: {fill} on {ground} is {ratio:0.0}:1, 3:1 is the floor.", where,
                            $"A named color is the palette's on every slide, an inverse page too: there use `**strong**` (the page's emphasis), or a color that reads on it: {readable} is the same hue.") with { Fixes = fixes });
                    }
                }
                // `^4^` and `~2~`: smaller, raised or lowered on the line.
                var shift = run.Style.HasFlag(InlineStyle.Super) ? 1 : run.Style.HasFlag(InlineStyle.Sub) ? -1 : 0;
                var size = shift == 0 ? block.Style.Size : block.Style.Size * TextLayout.ScriptScale;
                var rise = shift > 0 ? -block.Style.Size * 0.36f : shift < 0 ? block.Style.Size * 0.14f : 0;
                _out.Elements.Add(new TextElement(x + offset + run.X, baseline + rise, run.Text, size, face, fill) { Boxed = true });
                runs.Add(new TextRun(run.Text, face, fill, shift));
            }
            lines.Add(runs);
            _maxRight = MathF.Max(_maxRight, x + line.Width);
            y += block.Style.LineHeight;
        }
        _out.Elements.Add(new TextBox(x, top, centerIn ?? block.Width, block.Style.LineHeight, block.Style.Size, centerIn is not null, lines));
        if (span is { } s)
        {
            Region(s, x, top, block.Width, y - top);
            Check(y, s);
            var missing = block.Lines.SelectMany(l => l.Runs).SelectMany(r => fonts.MissingGlyphs(TextLayout.FaceOf(r.Style, block.Style), r.Text)).Distinct().ToList();
            if (missing.Count > 0 && _glyphsReported.Add(s.Start))
                _out.Diagnostics.Add(Diagnostic.Warning("KW318", $"No font here can draw {string.Join(" ", missing.Select(m => $"\"{m}\""))}: it comes out as an empty box.", s,
                    "Say it in words, or leave it out (emoji and rare symbols are not in the slide fonts)."));
            if (block.Torn is { } torn && _brokenReported.Add(s.Start))
            {
                // Japanese has no spaces to break at: the fix is nearly always a break of one's own, at a seam.
                var japanese = torn.Any(c => c >= '　');
                _out.Diagnostics.Add(Diagnostic.Warning("KW315", $"\"{torn}\" does not fit on one line of its box and was broken inside a word: {block.Set}", s,
                    japanese
                        ? "Break the line yourself between phrases (a line you break is kept), shorten the text, or give the box more room (fewer items side by side)."
                        : "Use a shorter word, give the box more room (fewer items side by side), or break the line yourself."));
            }
        }
        // What a click on the preview lands on: this block, from the source it was set from.
        if (span is { } source && block.Lines.Count > 0) _out.Hits.Add(new Hit(source, x, top, centerIn ?? block.Width, y - top));
        return y;
    }

    /// <summary>The em box centered in the line; the baseline sits 0.88 em down it.</summary>
    private static float Baseline(float lineTop, TextStyle style) =>
        lineTop + (style.LineHeight - style.Size) / 2 + style.Size * 0.88f;

    private void Region(TextSpan span, float x, float y, float w, float h) => _out.Regions.Add((span, x, y, w, h));

    /// <summary>Where a color written on strong words stands (its `{…}`), within the text it is in; else the text.</summary>
    private TextSpan ColorAt(string name, TextSpan within)
    {
        foreach (var (n, at) in deck.InlineColors)
            if (n == name && at.Start >= within.Start && at.Start < within.End) return at;
        return within;
    }

    private void Check(float bottom, TextSpan span)
    {
        if (bottom > _bottomLimit + 0.5f) Overflow(bottom - _bottomLimit, span);
    }

    private void Overflow(float over, TextSpan span)
    {
        if (_overflow is null) _overflow = (over, span);
        else if (over > _overflow.Value.Over) _overflow = (over, _overflow.Value.Span);
    }

    private void ReportOverflow()
    {
        if (_overflow is { } o)
        {
            var lines = MathF.Ceiling(o.Over / Body.LineHeight);
            _out.Diagnostics.Add(Diagnostic.Error("KW301",
                $"The slide runs {MathF.Ceiling(o.Over):0} px past the bottom (about {lines:0} line{(lines == 1 ? "" : "s")} of body text); it starts here.", o.Span,
                "Nothing shrinks to fit: cut text, use fewer items, or split the slide in two."));
        }
    }

    private void CheckDensity()
    {
        // The text drawn: a gantt's periods are drawn as bars, not read.
        var chars = _slide.Items.Sum(i => i.Head.Plain.Length + i.Body.Sum(b => b.Plain.Length)
                                          - (_slide.Kind.Name == "gantt" && i.Text.Count > 0 ? i.Text[0].Plain.Length : 0))
                    + _slide.Rows.Sum(r => r.Sum(c => c.Plain.Length));
        // A Japanese character carries what several English letters do: 260 of them say about as much as 400 in English.
        var most = deck.Lang == "ja" ? 260 : 400;
        if (chars > most)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW404", $"{chars} characters of text on one slide (about {most} at most).", _slide.HeaderSpan,
                "A slide is looked at, not read: keep the words that carry the point and move the rest into `note`."));
        }
    }

    private static Para Plain(string text, TextSpan span) => new([new Inline(text, InlineStyle.None)], span);
}
