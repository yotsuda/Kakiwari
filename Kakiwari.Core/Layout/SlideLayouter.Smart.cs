using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari.Layout;

/// <summary>The diagrams PowerPoint calls SmartArt that the other kinds did not cover: chevrons, a Venn diagram, a radial.</summary>
public sealed partial class SlideLayouter
{
    /// <summary>Arrows pointing on, the label inside each, its text underneath; colors step from the accent toward the background.</summary>
    private void Chevron()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;
        const float notch = 52, gap = 10, bandH = 150;
        var n = items.Count;
        var w = (AreaWidth + (n - 1) * (notch - gap)) / n;
        var labelStyle = Body with { Bold = true, Leading = 1.3f };
        var labelRoom = w - 2 * notch - 8;

        var texts = items.Select(i => i.Body.Select(p => TextLayout.Typeset(p, Body, w - notch, Wrap.Pretty, fonts)).ToList()).ToList();
        var textH = texts.Select((t, k) => t.Count > 0 ? 28 + ParasHeight(items[k].Body, t) : 0).Max();
        var y0 = MathF.Max(top, top + (AreaBottom - top - bandH - textH) / 2);

        for (var k = 0; k < n; k++)
        {
            using var part = Part(items[k].Span);
            var x = AreaLeft + k * (w - notch + gap);
            // Shades of the accent along the way; with a key, the key arrow alone in the accent.
            // The palette's colors along the way (shades of the accent with `mono`); with a key, the key arrow alone in the accent.
            var fill = E(items[k]) == Emphasis.Muted || (AnyKey && E(items[k]) != Emphasis.Key) ? _p.Muted.Mix(_p.Bg, 0.6f)
                : AnyKey ? _p.Accent
                : AccentOf(items[k]) is var hue && (items[k].Color is not null || _p.Hues.Order.Count > 0) ? hue
                : _p.Accent.Mix(_p.Bg, n == 1 ? 0 : 0.55f * k / (n - 1));
            var left = k == 0
                ? new[] { (x, y0), (x, y0 + bandH) }
                : [(x, y0), (x + notch, y0 + bandH / 2), (x, y0 + bandH)];
            var points = new List<(float, float)> { left[0], (x + w - notch, y0), (x + w, y0 + bandH / 2), (x + w - notch, y0 + bandH) };
            points.AddRange(left.Skip(1).Reverse());
            _out.Elements.Add(new PolygonElement(points, fill));

            var label = TextLayout.Typeset(items[k].Head, labelStyle, labelRoom, Wrap.Balance, fonts);
            if (label.Lines.Count > 2 || label.Broken)
            {
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This label does not fit inside its arrow.", items[k].Head.Span,
                    "Shorten it to a word or two, and move the rest into the text under it."));
            }
            var ink = Rgb.Contrast(_p.OnAccent, fill) >= Rgb.Contrast(_p.Fg, fill) ? _p.OnAccent : _p.Fg;
            var cx = x + (k == 0 ? (w - notch) / 2 : w / 2);
            Draw(label, cx - labelRoom / 2, y0 + bandH / 2 - label.Height / 2, ink, items[k].Head.Span, centerIn: labelRoom);
            if (texts[k].Count > 0) DrawParas(items[k].Body, texts[k], x + (k == 0 ? 0 : notch / 2), y0 + bandH + 28, w - notch, _p.Muted);
            Region(items[k].Span, x, y0, w, bandH);
        }
    }

    /// <summary>
    /// Two or three translucent circles that overlap (the band under the frame too, when nothing is set in it). Each set's name and words sit in the part of its circle that
    /// is its own, as wide as that part is across; the <c>center</c> field, what they share, stands in the middle of
    /// where all of them meet. The circles are drawn as far apart as the shared words allow: those may reach past
    /// the overlap as far as the sets' words reach past their circles (and stay <see cref="SharedInset"/> inside
    /// when those do not), so all the words sit alike and the overlap is no larger than its words.
    /// </summary>
    private void Venn()
    {
        // Nothing in the band under the frame (no source, footer or logo; the page number stands at the far right):
        // the circles may take it too, down to the theme's first ornament there. A venn is round and centered, and the
        // band is most of what is left empty under it.
        var (frameBottom, limit) = (AreaBottom, _bottomLimit);
        AreaBottom = BandBottom();
        _bottomLimit = MathF.Max(limit, AreaBottom);
        try { VennInArea(); }
        finally { (AreaBottom, _bottomLimit) = (frameBottom, limit); }
    }

    /// <summary>How far down a centered diagram may reach: into the band under the frame when nothing is set in it.</summary>
    private float BandBottom()
    {
        var theme = deck.Theme;
        if (_inPanel || _slide.Field("source") is not null || theme.Footer is not null || theme.LogoPath is not null || theme.LogoInversePath is not null)
            return AreaBottom;
        var limit = H - 56f;
        foreach (var e in _out.Elements.Take(_out.Backdrop))
        {
            // A rule across the page (a notebook's lines) is no ornament to stop at: the circles are seen through.
            var b = e.Box;
            if (MathF.Min(b.W, b.H) <= 4 || b.Y + b.H <= AreaBottom || b.Y >= limit) continue;
            if (b.X < AreaLeft + AreaWidth && b.X + b.W > AreaLeft) limit = MathF.Max(AreaBottom, b.Y - 16);
        }
        return limit;
    }

    private void VennInArea()
    {
        var top = Headline();
        var items = _slide.Items.Take(3).ToList();
        if (items.Count < 2) return;
        var three = items.Count == 3;
        var available = AreaBottom - top;
        var cx = AreaCenter;
        if (!three)
        {
            Venn2(items, _slide.Field("center"), top, available);
            return;
        }

        // The circles for a spread s (the distance of each center from the middle, in radii). Three circles
        // reach (1 + 0.9 s) r above the middle and (1 + 0.68 s) r below it; across, (1 + s) r either way.
        (float R, (float X, float Y)[] Centers) Geometry(float s)
        {
            var r = MathF.Min(available / (three ? 2 + 1.58f * s : 2) * 0.985f, AreaWidth / (2 * (1 + s)) * 0.98f);
            if (!three) return (r, [(cx - s * r, top + available / 2), (cx + s * r, top + available / 2)]);
            var cy = top + (1 + 0.9f * s) * r + (available - (2 + 1.58f * s) * r) / 2;
            return (r, [(cx, cy - 0.9f * s * r), (cx - s * r, cy + 0.68f * s * r), (cx + s * r, cy + 0.68f * s * r)]);
        }

        var center = _slide.Field("center");
        // The shared words are the point of the diagram: their size comes first, then their lines (as few as fit),
        // then the circles, tried from barely overlapping inward; the first that holds the words is drawn. Only when
        // the closest circles cannot hold them is the size lowered; the smallest size is pointed out.
        const float usual = 0.62f;
        var spreads = Enumerable.Range(0, 30).Select(i => 0.94f - 0.02f * i).ToArray();
        var (radius, centers) = Geometry(usual);
        var sets = PlaceSets(items, radius, centers);
        (List<TextBlock> Blocks, float Y)? shared = null;
        var lastResort = false;
        if (center is not null)
        {
            var sizes = new[] { Sub with { Bold = true, Leading = 1.25f }, Body with { Bold = true, Leading = 1.25f }, Small with { Bold = true, Leading = 1.25f } };
            foreach (var style in sizes)
            {
                foreach (var across in new[] { 1.2f, 0.9f, 0.7f, 0.5f })
                {
                    foreach (var s in spreads)
                    {
                        (radius, centers) = Geometry(s);
                        sets = PlaceSets(items, radius, centers);
                        if (FitShared(center, centers, radius, style, radius * across, MathF.Max(sets.Over, -SharedInset)) is { } fit) { shared = fit; break; }
                    }
                    if (shared is not null) break;
                }
                if (shared is not null) { lastResort = style.Size == Small.Size; break; }
            }
            if (shared is null)
            {
                (radius, centers) = Geometry(usual);
                sets = PlaceSets(items, radius, centers);
            }
        }

        for (var k = 0; k < items.Count; k++)
        {
            using var part = Part(items[k].Span);
            _out.Elements.Add(new EllipseElement(centers[k].X, centers[k].Y, radius, VennTint(items[k], k)) { Alpha = 0.28f });
            Check(centers[k].Y + radius, items[k].Span);
        }

        for (var k = 0; k < sets.Placed.Count; k++)
        {
            var (item, label, body, lx, ly, room, shifts, spill) = sets.Placed[k];
            using var part = Part(item.Span);
            // Line by line, each at its own shift: a line the circle's curve would cut moves across on its own.
            var y = ly;
            var n = 0;
            foreach (var (block, gap, color, span) in body.Zip(item.Body).Select(bp => (bp.First, 8f, _p.Muted, bp.Second.Span)).Prepend((label, 0f, _p.Fg, item.Head.Span)))
            {
                y += gap;
                foreach (var line in block.Lines)
                    y = Draw(new TextBlock { Lines = [line], Style = block.Style, Room = block.Room }, lx + shifts[n++] - room / 2, y, color, span, centerIn: room);
            }
            if (label.Lines.Count > 2 || label.Broken)
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This label does not fit in its circle.", item.Head.Span, "Shorten it to a word or two."));
            else if (spill >= 1)
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", $"A line of these words is {spill:0} px wider than this set's own part of its circle: it runs into the overlap or out of the circle.", item.Span,
                    "Shorten the widest line (a shorter word, or a break where you want it), or use `relation/compare`."));
            Region(item.Span, centers[k].X - radius, centers[k].Y - radius, 2 * radius, 2 * radius);
        }

        if (center is not null)
        {
            if (shared is var (blocks, sy))
            {
                DrawCentered(blocks, cx, sy, center.Span);
                if (lastResort)
                    _out.Diagnostics.Add(Diagnostic.Info("KW307", "What the sets share fits the overlap only in small type.", center.Span,
                        "A word or two reads larger: shorten `center`."));
            }
            else
            {
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "What the sets share does not fit where the circles overlap.", center.Span,
                    "Shorten `center` to a word or two."));
                var fallback = center.Lines.Select(p => TextLayout.Typeset(p, Small with { Bold = true }, radius * 0.6f, Wrap.Balance, fonts)).ToList();
                DrawCentered(fallback, cx, centers.Average(c => c.Y) - fallback.Sum(b => b.Height) / 2, center.Span);
            }
        }
    }

    /// <summary>A set's circle: the key's accent and the others quiet beside a key, else the palette's colors in turn.</summary>
    private Rgb VennTint(Item item, int k) => AnyKey || E(item) == Emphasis.Muted
        ? (E(item) == Emphasis.Key ? _p.Accent : _p.Muted)
        : item.Color is not null || _p.Hues.Order.Count > 0 ? AccentOf(item)
        : k == 0 ? _p.Accent : _p.Accent.Mix(_p.Muted, 0.35f + 0.3f * k);

    /// <summary>
    /// Two circles laid out: how far apart and how large; the gaps on the left and the right (each side's two gaps
    /// alike); each set's words and width; the shared words and their width.
    /// </summary>
    private readonly record struct Venn2Layout(float S, float R, float LeftGap, float RightGap,
        List<(TextBlock Label, List<TextBlock> Body, float Width)> Sets, List<TextBlock> Shared, float SharedWidth)
    {
        public float Gap => MathF.Min(LeftGap, RightGap);
    }

    /// <summary>
    /// Two circles side by side, their words in a row across the middle: the left set's, the shared, the right
    /// set's. The shared words stand in the middle of the overlap; the sets' words in boxes of one width (the wider),
    /// one gap in from the outer edges. The four gaps across the row are equal, and each circle's edge runs down the
    /// middle of the inner gap it crosses: the shared words and the sets' words keep half a gap from it alike. Every
    /// line of a set's words keeps half a gap from the other circle's edge and 20 px from its own outer edge, above
    /// and below the row too.
    /// Two circles fill the height and leave their words room: the descriptions are set as body text (32 px, not the
    /// 24 of notes), and all the words larger, as the sparse kinds are (up to 1.5 times, under the headline), at the
    /// largest size that leaves every gap at least a line of words wide and every line clear, the descriptions set
    /// narrower if that lets them be larger. Failing that, the descriptions in small text the same way; failing that,
    /// the usual size, the shared words stepping down (40, 32, then 24 px) until every gap is at least 12 px.
    /// </summary>
    private void Venn2(List<Item> items, TextValue? center, float top, float available)
    {
        const float leastGap = 12, roomyGap = 56;
        var cx = AreaCenter;
        var cy = top + available / 2;
        float Radius(float s) => MathF.Min(available / 2 * 0.985f, AreaWidth / (2 * (1 + s)) * 0.98f);
        static float Widest(IEnumerable<TextBlock> blocks) => blocks.SelectMany(b => b.Lines).Select(l => l.Width).DefaultIfEmpty(0).Max();
        static float Height((TextBlock Label, List<TextBlock> Body, float Width) set) => set.Label.Height + set.Body.Sum(b => 8 + b.Height);

        Venn2Layout Lay(int sharedSize, float across, bool bodyText)
        {
            // The sets' descriptions: body text when there is room for it, else the small text of notes.
            var describe = bodyText ? Body : Small;
            TextStyle? sharedStyle = center is null ? null : (sharedSize switch { 0 => Sub, 1 => Body, _ => Small }) with { Bold = true, Leading = 1.25f };
            var s = 0.62f;
            Venn2Layout laid = default;
            for (var pass = 0; pass < 4; pass++)
            {
                var r = Radius(s);
                var least = r * 0.9f;
                var room = r * across;
                var labelStyle = new[] { Sub, Body }.Select(st => st with { Bold = true, Leading = 1.25f })
                    .FirstOrDefault(st => items.All(i => TextLayout.Typeset(i.Head, st, least, Wrap.Balance, fonts) is { Broken: false, Lines.Count: <= 2 }))
                    ?? Body with { Bold = true, Leading = 1.25f };
                var sets = items.Select(i =>
                {
                    var label = TextLayout.Typeset(i.Head, labelStyle, MathF.Max(room, least * 0.7f), Wrap.Balance, fonts);
                    var body = i.Body.Select(p => TextLayout.Typeset(p, describe, room, Wrap.Pretty, fonts)).ToList();
                    return (label, body, Widest(body.Prepend(label)));
                }).ToList();
                var shared = sharedStyle is null ? [] : center!.Lines.Select(p => TextLayout.Typeset(p, sharedStyle, r * 1.2f, Wrap.Balance, fonts)).ToList();
                var wc = Widest(shared);
                // Both sets' words in one width, the wider, so the shared words stand in the overlap's middle. The row
                // 2r(1 + s) holds four gaps g, the two sets and the shared words; the overlap 2r(1 − s) the shared words
                // and half a gap on either side, so each circle's edge runs down the middle of the gap it crosses.
                var w = sets.Max(st => st.Item3);
                sets = sets.Select(st => (st.Item1, st.Item2, w)).ToList();
                var g = (4 * r - 2 * w - 2 * wc) / 5;
                s = Math.Clamp(1 - (wc + g) / (2 * r), 0.2f, 0.94f);
                r = Radius(s);
                g = (2 * r * (1 + s) - 2 * w - wc) / 4;
                laid = new(s, r, g, g, sets, shared, wc);
            }
            return laid;
        }

        // Where a set's words stand: the left edge of their block, and the top of it.
        (float Left, float Top) Place(Venn2Layout l, int k)
        {
            var set = l.Sets[k];
            var left = k == 0 ? cx - l.S * l.R - l.R + l.LeftGap : cx + l.S * l.R + l.R - l.RightGap - set.Width;
            return (left, cy - Height(set) / 2);
        }

        // A set's words whole and clear: its name in two lines at most, no word broken; every line's letters inside
        // its circle and clear of the other's edge by Venn2Clear, at whatever height they stand.
        bool Fits(Venn2Layout l)
        {
            float[] xs = [cx - l.S * l.R, cx + l.S * l.R];
            for (var k = 0; k < 2; k++)
            {
                var set = l.Sets[k];
                if (set.Label is not { Broken: false, Lines.Count: <= 2 } || set.Body.Any(b => b.Broken)) return false;
                var (left, y) = Place(l, k);
                var (room, edge) = ((k == 0 ? l.LeftGap : l.RightGap) / 2 - 2, 20f);
                foreach (var (block, gap) in set.Body.Select(b => (b, 8f)).Prepend((set.Label, 0f)))
                {
                    y += gap;
                    var lead = (block.Style.LineHeight - block.Style.Size) / 2;
                    foreach (var line in block.Lines)
                    {
                        var (x0, x1) = (left + (set.Width - line.Width) / 2, left + (set.Width + line.Width) / 2);
                        // The letters' band: the edge nearest is at the band's end nearer the row's middle.
                        var (y0, y1) = (y + lead, y + block.Style.LineHeight - lead);
                        var dy = MathF.Max(0, MathF.Max(y0 - cy, cy - y1));
                        var far = MathF.Max(MathF.Abs(y0 - cy), MathF.Abs(y1 - cy));
                        if (far >= l.R - edge) return false;
                        var ownHalf = MathF.Sqrt(l.R * l.R - far * far);          // its own circle, narrowest across the band
                        var otherHalf = MathF.Sqrt(l.R * l.R - dy * dy);          // the other circle, widest across the band
                        var (own, other) = (xs[k], xs[1 - k]);
                        // Off the other circle's edge by half a gap, as the shared words are; off its own outer edge,
                        // which curves in above and below the row, by 20 px.
                        var clear = k == 0
                            ? x0 >= own - ownHalf + edge && x1 <= other - otherHalf - room
                            : x1 <= own + ownHalf - edge && x0 >= other + otherHalf + room;
                        if (!clear) return false;
                        y += block.Style.LineHeight;
                    }
                }
            }
            return true;
        }

        var usual = _grow;
        var lastSize = center is null ? 0 : 2;
        Venn2Layout? chosen = null;
        foreach (var bodyText in new[] { true, false })
            for (var f = 1.5f; f > 0.99f && chosen is null; f -= 0.05f)
            {
                _grow = f;
                foreach (var across in new[] { 0.9f, 0.85f, 0.8f, 0.7f })
                    if (Lay(0, across, bodyText) is var l && l.Gap >= roomyGap && Fits(l)) { chosen = l; break; }
            }
        _grow = usual;
        chosen ??= Enumerable.Range(0, lastSize + 1).Select(i => (Venn2Layout?)Lay(i, 0.9f, false)).FirstOrDefault(l => l!.Value.Gap >= leastGap);
        var fits = chosen is not null;
        var layout = chosen ?? Lay(lastSize, 0.9f, false);

        float[] centers = [cx - layout.S * layout.R, cx + layout.S * layout.R];
        var radius = layout.R;
        for (var k = 0; k < 2; k++)
        {
            using var part = Part(items[k].Span);
            _out.Elements.Add(new EllipseElement(centers[k], cy, radius, VennTint(items[k], k)) { Alpha = 0.28f });
            Check(cy + radius, items[k].Span);
        }
        for (var k = 0; k < 2; k++)
        {
            using var part = Part(items[k].Span);
            var (label, body, width) = layout.Sets[k];
            var (left, y) = Place(layout, k);
            y = Draw(label, left, y, _p.Fg, items[k].Head.Span, centerIn: width);
            foreach (var (block, para) in body.Zip(items[k].Body))
                y = Draw(block, left, y + 8, _p.Muted, para.Span, centerIn: width);
            if (label.Lines.Count > 2 || label.Broken)
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This label does not fit in its circle.", items[k].Head.Span, "Shorten it to a word or two."));
            Region(items[k].Span, centers[k] - radius, cy - radius, 2 * radius, 2 * radius);
        }
        if (center is null) return;
        DrawCentered(layout.Shared, cx, cy - layout.Shared.Sum(b => b.Height) / 2, center.Span);
        if (!fits)
            _out.Diagnostics.Add(Diagnostic.Warning("KW307", "What the sets share does not fit where the circles overlap.", center.Span,
                "Shorten `center` to a word or two."));
        else if (layout.Shared.Count > 0 && layout.Shared[0].Style.Size == Small.Size)
            _out.Diagnostics.Add(Diagnostic.Info("KW307", "What the sets share fits the overlap only in small type.", center.Span,
                "A word or two reads larger: shorten `center`."));
    }


    /// <summary>How far inside the overlap the shared words keep when the sets' words keep inside their circles.</summary>
    private const float SharedInset = 10;

    /// <summary>
    /// The sets' names and words for the given circles: where each stands, and how far the words reach past their
    /// own circle at most (negative: how far inside they all keep). Each stands in the middle of the part of its
    /// circle that belongs to it alone, along the line out from the middle of the diagram (between where it leaves
    /// the other circles and its own edge), as wide as that part is across there, never narrower than 0.9 r. The
    /// names share one size, the largest at which each fits whole: two lines at most, no word broken (バリア|ンス).
    /// </summary>
    private (List<(Item Item, TextBlock Label, List<TextBlock> Body, float X, float Y, float Room, List<float> Shifts, float Spill)> Placed, float Over) PlaceSets(
        List<Item> items, float radius, (float X, float Y)[] centers)
    {
        const float margin = 16;
        var gx = centers.Average(c => c.X);
        var gy = centers.Average(c => c.Y);
        bool In((float X, float Y) c, float x, float y) => (x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y) < radius * radius;
        bool Own(int k, float x, float y) => In(centers[k], x, y) && !centers.Where((_, j) => j != k).Any(c => In(c, x, y));
        var least = radius * 0.9f;
        var labelStyle = new[] { Sub, Body }.Select(s => s with { Bold = true, Leading = 1.25f })
            .FirstOrDefault(s => items.All(i => TextLayout.Typeset(i.Head, s, least, Wrap.Balance, fonts) is { Broken: false, Lines.Count: <= 2 }))
            ?? Body with { Bold = true, Leading = 1.25f };

        var placed = new List<(Item, TextBlock, List<TextBlock>, float, float, float, List<float>, float)>();
        var over = float.MinValue;
        for (var k = 0; k < items.Count; k++)
        {
            var (dx, dy) = (centers[k].X - gx, centers[k].Y - gy);
            var d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
            var (ux, uy) = (dx / d, dy / d);
            var own = 0f;
            for (var t = 0f; t <= radius; t += 2)
                if (Own(k, centers[k].X + ux * t, centers[k].Y + uy * t)) { own = t; break; }
            var at = (own + radius) / 2;
            var (lx, ly) = (centers[k].X + ux * at, centers[k].Y + uy * at);
            // As wide as the set's own part is across at its words: the top circle's part is wide, a side's narrow.
            var (left, right) = (lx, lx);
            while (left > lx - 2 * radius && Own(k, left - 2, ly)) left -= 2;
            while (right < lx + 2 * radius && Own(k, right + 2, ly)) right += 2;
            var room = MathF.Max(least, 2 * (MathF.Min(lx - left, right - lx) - margin));
            var label = TextLayout.Typeset(items[k].Head, labelStyle, room, Wrap.Balance, fonts);
            var body = items[k].Body.Select(p => TextLayout.Typeset(p, Small, room, Wrap.Pretty, fonts)).ToList();
            // A phrase a little wider than the room is not broken inside: the room widens a step at a time to hold it.
            while (body.Any(b => b.Broken) && room < 1.3f * radius)
            {
                room += 8;
                body = items[k].Body.Select(p => TextLayout.Typeset(p, Small, room, Wrap.Pretty, fonts)).ToList();
            }
            var h = label.Height + body.Sum(b => 8 + b.Height);
            var y = ly - h / 2;
            // Line by line, each line stands in the middle of the set's own part at its height: another circle reaching
            // in (the top circle over a lower one's name) or the circle's own curve (its last lines) moves it across.
            const float clear = 12;
            (float Left, float Right)? Chord(float x, float y0)
            {
                if (!Own(k, x, y0)) return null;
                var (a, b) = (x, x);
                while (a > x - 2 * radius && Own(k, a - 2, y0)) a -= 2;
                while (b < x + 2 * radius && Own(k, b + 2, y0)) b += 2;
                return (a, b);
            }
            var lines = new List<(float Width, float Y0, float Y1, float Lo, float Hi)>();
            {
                var top = y;
                foreach (var (block, gap) in body.Select(b => (b, 8f)).Prepend((label, 0f)))
                {
                    top += gap;
                    var lead = (block.Style.LineHeight - block.Style.Size) / 2;
                    foreach (var line in block.Lines)
                    {
                        var (y0, y1) = (top + lead, top + block.Style.LineHeight - lead);
                        var (lineLo, lineHi) = (float.MinValue, float.MaxValue);
                        if (Chord(lx, y0) is { } upper && Chord(lx, y1) is { } lower)
                            (lineLo, lineHi) = (MathF.Max(upper.Left, lower.Left) + clear + line.Width / 2, MathF.Min(upper.Right, lower.Right) - clear - line.Width / 2);
                        lines.Add((line.Width, y0, y1, lineLo, lineHi));
                        top += block.Style.LineHeight;
                    }
                }
            }
            var shifts = lines.Select(l => l.Lo > float.MinValue && l.Hi < float.MaxValue ? (l.Lo + l.Hi) / 2 - lx : 0).ToList();
            // How much wider the widest line is than the set's own part across at its height (its 12 px of clearance
            // aside): a word wider than the part is not shrunk or broken, it is pointed out.
            var spill = lines.Where(l => l.Lo > float.MinValue && l.Hi < float.MaxValue).Select(l => l.Lo - l.Hi - 2 * clear).DefaultIfEmpty(0).Max();
            placed.Add((items[k], label, body, lx, y, room, shifts, spill));
            // How far the words reach past the circle: the farthest corner of each line's letters.
            foreach (var (l, shift) in lines.Zip(shifts))
                over = MathF.Max(over, Reach(centers[k], radius, lx + shift - l.Width / 2, l.Y0, lx + shift + l.Width / 2, l.Y1));
        }
        return (placed, over);
    }

    /// <summary>How far a box reaches past a circle: its farthest corner's distance from the center, less the radius.</summary>
    private static float Reach((float X, float Y) c, float r, float x0, float y0, float x1, float y1)
    {
        var dx = MathF.Max(MathF.Abs(x0 - c.X), MathF.Abs(x1 - c.X));
        var dy = MathF.Max(MathF.Abs(y0 - c.Y), MathF.Abs(y1 - c.Y));
        return MathF.Sqrt(dx * dx + dy * dy) - r;
    }

    /// <summary>
    /// The shared words set <paramref name="width"/> wide, in the middle of where every circle overlaps (on the
    /// vertical through the circles' middle, at the overlap's centroid), or nothing if their letters reach past
    /// any circle farther than <paramref name="allowed"/> (negative: if they do not keep that far inside).
    /// </summary>
    private (List<TextBlock> Blocks, float Y)? FitShared(TextValue center, (float X, float Y)[] centers, float r, TextStyle style, float width, float allowed)
    {
        var gx = centers.Average(c => c.X);
        var top = centers.Max(c => c.Y - MathF.Sqrt(MathF.Max(0, r * r - (gx - c.X) * (gx - c.X))));
        var bottom = centers.Min(c => c.Y + MathF.Sqrt(MathF.Max(0, r * r - (gx - c.X) * (gx - c.X))));
        if (bottom <= top) return null;
        var blocks = center.Lines.Select(p => TextLayout.Typeset(p, style, width, Wrap.Balance, fonts)).ToList();
        if (blocks.Any(b => b.Broken)) return null;
        var lines = blocks.SelectMany(b => b.Lines).ToList();
        // Down to where the overlap's area balances: three circles meet in a curved triangle, narrow at its point and
        // wide at its base, and the words read as in its middle at its centroid, which stands below halfway down.
        var (moment, area) = (0f, 0f);
        for (var y = top; y <= bottom; y += 2)
        {
            var (left, right) = (float.MinValue, float.MaxValue);
            foreach (var (x, cy) in centers)
            {
                var half = MathF.Sqrt(MathF.Max(0, r * r - (y - cy) * (y - cy)));
                (left, right) = (MathF.Max(left, x - half), MathF.Min(right, x + half));
            }
            var across = MathF.Max(0, right - left);
            (moment, area) = (moment + y * across, area + across);
        }
        var middle = area > 0 ? moment / area : (top + bottom) / 2;
        var y0 = middle - blocks.Sum(b => b.Height) / 2;
        var lead = (style.LineHeight - style.Size) / 2;
        var reach = lines.Select((l, i) => centers.Max(c => Reach(c, r, gx - l.Width / 2, y0 + i * style.LineHeight + lead,
            gx + l.Width / 2, y0 + (i + 1) * style.LineHeight - lead))).Max();
        return reach <= allowed ? (blocks, y0) : null;
    }

    /// <summary>Blocks whose every line stands in the middle, on <paramref name="cx"/>.</summary>
    private void DrawCentered(List<TextBlock> blocks, float cx, float y, TextSpan span)
    {
        var box = MathF.Max(1, blocks.Max(b => b.Width));
        foreach (var b in blocks) y = Draw(b, cx - box / 2, y, _p.Fg, span, centerIn: box);
    }

    /// <summary>
    /// A hub with the items around it on an ellipse, each joined to the hub by a line. The hub is the
    /// <c>center</c> field, or the first item when there is none (so a list switched to radial still reads).
    /// </summary>
    private void Radial()
    {
        var top = Headline();
        var items = Shown(_slide.Items).ToList();
        var centerField = _slide.Field("center");
        Para hub;
        TextSpan hubSpan;
        if (centerField is not null) { hub = centerField.Lines[0]; hubSpan = centerField.Span; }
        else if (items.Count > 1) { hub = items[0].Head; hubSpan = items[0].Span; items.RemoveAt(0); }
        else return;
        if (items.Count == 0) return;

        const float pad = 18;
        var boxW = MathF.Min(300, AreaWidth * 0.2f);
        var inner = boxW - 2 * pad;
        var labelStyle = Body with { Bold = true, Leading = 1.3f };
        var laid = items.Select(i =>
        {
            var label = TextLayout.Typeset(i.Head, labelStyle, inner, Wrap.Balance, fonts);
            var text = i.Body.Select(p => TextLayout.Typeset(p, Small, inner, Wrap.Pretty, fonts)).ToList();
            return (i, label, text, h: 2 * pad + label.Height + (text.Count > 0 ? 6 + ParasHeight(i.Body, text) : 0));
        }).ToList();
        var boxH = laid.Max(l => l.h);

        var cx = AreaCenter;
        var cy = (top + AreaBottom) / 2;
        var ry = MathF.Max(0, (AreaBottom - top - boxH) / 2);
        var rx = MathF.Min((AreaWidth - boxW) / 2, MathF.Max(ry * 1.9f, boxW * 1.1f));
        var hubR = MathF.Min(ry * 0.55f, 150);

        var hubBlock = TextLayout.Typeset(hub, Sub with { Bold = true, Leading = 1.25f }, hubR * 1.5f, Wrap.Balance, fonts);
        var centers = laid.Select((_, k) =>
        {
            var a = -MathF.PI / 2 + k * 2 * MathF.PI / laid.Count;
            return (X: cx + rx * MathF.Cos(a), Y: cy + ry * MathF.Sin(a));
        }).ToList();

        foreach (var (x, y) in centers)
        {
            var (dx, dy) = (x - cx, y - cy);
            var d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
            var (ux, uy) = (dx / d, dy / d);
            var edge = MathF.Min(boxW / 2 / MathF.Max(1e-3f, MathF.Abs(ux)), boxH / 2 / MathF.Max(1e-3f, MathF.Abs(uy)));
            if (d > hubR + edge + 8)
                _out.Elements.Add(new LineElement(cx + ux * hubR, cy + uy * hubR, x - ux * edge, y - uy * edge, _p.Line, 4));
        }

        _out.Elements.Add(new EllipseElement(cx, cy, hubR, _p.Accent));
        Draw(hubBlock, cx - hubR * 0.75f, cy - hubBlock.Height / 2, _p.OnAccent, hubSpan, centerIn: hubR * 1.5f);
        if (hubBlock.Lines.Count > 3 || hubBlock.Broken)
            _out.Diagnostics.Add(Diagnostic.Warning("KW307", "The hub's words do not fit in the circle.", hubSpan, "Shorten the center to a few words."));

        for (var k = 0; k < laid.Count; k++)
        {
            var (item, label, text, h) = laid[k];
            using var part = Part(item.Span);
            var (x, y) = (centers[k].X - boxW / 2, centers[k].Y - boxH / 2);
            var key = E(item) == Emphasis.Key;
            _out.Elements.Add(new RectElement(x, y, boxW, boxH, key ? _p.Accent : _p.Surface, 10));
            // The boxes share the tallest one's height; a box with less to say holds it in its middle, top to bottom.
            var ly = Draw(label, x + pad, y + pad + (boxH - h) / 2, key ? _p.OnAccent : TextOf(item, _p.Fg), item.Head.Span, centerIn: inner);
            for (var t = 0; t < text.Count; t++)
                ly = Draw(text[t], x + pad, ly + (t == 0 ? 6 : 8), key ? _p.OnAccent : _p.Muted, item.Body[t].Span, centerIn: inner);
            Region(item.Span, x, y, boxW, boxH);
            Check(y + boxH, item.Span);
        }
    }
}
