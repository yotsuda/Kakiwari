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
    /// Two or three translucent circles that overlap. Each set's label sits in the part of its circle that
    /// is its own; the <c>center</c> field, what they share, sits where all of them meet. The circles are
    /// drawn as far apart as the shared words allow, so the overlap is as small as its words: from barely
    /// overlapping, the circles move closer step by step until the words fit, down to a limit (0.36 r apart).
    /// </summary>
    private void Venn()
    {
        var top = Headline();
        var items = _slide.Items.Take(3).ToList();
        if (items.Count < 2) return;
        var three = items.Count == 3;
        var available = AreaBottom - top;
        var cx = AreaCenter;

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
        // The shared words are the point of the diagram: their size comes first. At each size the circles
        // move closer until the words fit; only when the closest circles cannot hold them is the size lowered.
        // The smallest size is the last resort, and is pointed out.
        // From circles barely meeting to circles well inside one another: the first spread whose overlap holds the
        // words is the one drawn, so the shared part is as small as its words, no larger. Without them, the usual spread.
        const float usual = 0.62f;
        var spreads = Enumerable.Range(0, 30).Select(i => 0.94f - 0.02f * i).ToArray();
        var (radius, centers) = Geometry(usual);
        (List<TextBlock> Blocks, float Y)? shared = null;
        var lastResort = false;
        if (center is not null)
        {
            var sizes = new[] { Sub with { Bold = true, Leading = 1.25f }, Body with { Bold = true, Leading = 1.25f }, Small with { Bold = true, Leading = 1.25f } };
            foreach (var style in sizes)
            {
                foreach (var s in spreads)
                {
                    (radius, centers) = Geometry(s);
                    if (FitShared(center, centers, radius, cx, style) is { } fit) { shared = fit; break; }
                }
                if (shared is not null) { lastResort = style.Size == Small.Size; break; }
            }
            if (shared is null) (radius, centers) = Geometry(usual);
        }
        var gx = centers.Average(c => c.X);
        var gy = centers.Average(c => c.Y);

        for (var k = 0; k < items.Count; k++)
        {
            using var part = Part(items[k].Span);
            var tint = AnyKey || E(items[k]) == Emphasis.Muted
                ? (E(items[k]) == Emphasis.Key ? _p.Accent : _p.Muted)
                : items[k].Color is not null || _p.Hues.Order.Count > 0 ? AccentOf(items[k])
                : k == 0 ? _p.Accent : _p.Accent.Mix(_p.Muted, 0.35f + 0.3f * k);
            _out.Elements.Add(new EllipseElement(centers[k].X, centers[k].Y, radius, tint) { Alpha = 0.28f });
            Check(centers[k].Y + radius, items[k].Span);
        }

        // The sets' names at one size, the largest at which each fits its circle whole: in two lines at most,
        // no word broken inside (バリア|ンス). The center's words step down the same way.
        var room = radius * 0.9f;
        var labelStyle = new[] { Sub, Body }.Select(s => s with { Bold = true, Leading = 1.25f })
            .FirstOrDefault(s => items.All(i => TextLayout.Typeset(i.Head, s, room, Wrap.Balance, fonts) is { Broken: false, Lines.Count: <= 2 }))
            ?? Body with { Bold = true, Leading = 1.25f };
        for (var k = 0; k < items.Count; k++)
        {
            using var part = Part(items[k].Span);
            // In the middle of the part of the circle that belongs to this set alone: along the line out from
            // the middle of the diagram, between where it leaves the other circles and this circle's edge.
            var (dx, dy) = (centers[k].X - gx, centers[k].Y - gy);
            var d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
            var (ux, uy) = (dx / d, dy / d);
            var own = 0f;
            for (var t = 0f; t <= radius; t += 2)
            {
                var (px, py) = (centers[k].X + ux * t, centers[k].Y + uy * t);
                var inOther = centers.Where((_, j) => j != k).Any(c => (px - c.X) * (px - c.X) + (py - c.Y) * (py - c.Y) < radius * radius);
                if (!inOther) { own = t; break; }
            }
            var at = (own + radius) / 2;
            var (lx, ly) = (centers[k].X + ux * at, centers[k].Y + uy * at);
            var label = TextLayout.Typeset(items[k].Head, labelStyle, room, Wrap.Balance, fonts);
            var body = items[k].Body.Select(p => TextLayout.Typeset(p, Small, room, Wrap.Pretty, fonts)).ToList();
            var h = label.Height + (body.Count > 0 ? 8 + ParasHeight(items[k].Body, body) : 0);
            var y = ly - h / 2;
            y = Draw(label, lx - room / 2, y, _p.Fg, items[k].Head.Span, centerIn: room);
            foreach (var (block, para) in body.Zip(items[k].Body))
                y = Draw(block, lx - room / 2, y + 8, _p.Muted, para.Span, centerIn: room);
            if (label.Lines.Count > 2 || label.Broken)
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This label does not fit in its circle.", items[k].Head.Span, "Shorten it to a word or two."));
            Region(items[k].Span, centers[k].X - radius, centers[k].Y - radius, 2 * radius, 2 * radius);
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
                DrawCentered(fallback, cx, gy - fallback.Sum(b => b.Height) / 2, center.Span);
            }
        }
    }

    /// <summary>
    /// The shared words laid out inside the region where every circle overlaps, or nothing if they do not
    /// fit. The region is measured: at each height the room across is what lies inside all the circles, and
    /// every line must fit the room at its own top and bottom. The words stand in the middle of the region's
    /// height (on the vertical through <paramref name="gx"/>), in the given size; they may take more lines.
    /// </summary>
    private (List<TextBlock> Blocks, float Y)? FitShared(TextValue center, (float X, float Y)[] centers, float r, float gx, TextStyle style)
    {
        const float inset = 10;
        (float Left, float Right) Across(float y)
        {
            var (left, right) = (float.MinValue, float.MaxValue);
            foreach (var (x, cy) in centers)
            {
                var dy = y - cy;
                if (MathF.Abs(dy) >= r) return (0, -1);
                var half = MathF.Sqrt(r * r - dy * dy);
                left = MathF.Max(left, x - half);
                right = MathF.Min(right, x + half);
            }
            return (left + inset, right - inset);
        }

        var top = centers.Max(c => c.Y - MathF.Sqrt(MathF.Max(0, r * r - (gx - c.X) * (gx - c.X))));
        var bottom = centers.Min(c => c.Y + MathF.Sqrt(MathF.Max(0, r * r - (gx - c.X) * (gx - c.X))));
        var middle = (top + bottom) / 2;

        // The words' own height, without the leading above and below them: the overlap is measured against the
        // letters, so it can be as small as they are.
        var lead = (style.LineHeight - style.Size) / 2;
        bool Fits(List<LaidLine> lines, float y0)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                var (a1, b1) = Across(y0 + i * style.LineHeight + lead);
                var (a2, b2) = Across(y0 + (i + 1) * style.LineHeight - lead);
                // The line stands centered on gx: it needs half its width on either side of gx.
                var half = lines[i].Width / 2;
                if (gx - half < MathF.Max(a1, a2) || gx + half > MathF.Min(b1, b2)) return false;
            }
            return true;
        }

        // Three circles meet in a curved triangle, widest away from its middle: the words may stand at any height
        // in it, as near its middle as they fit.
        var widest = 0f;
        for (var y = top; y <= bottom; y += 2) widest = MathF.Max(widest, Across(y).Right - Across(y).Left);
        var width = widest;
        for (var attempt = 0; attempt < 6 && width > style.Size; attempt++, width *= 0.8f)
        {
            var blocks = center.Lines.Select(p => TextLayout.Typeset(p, style, width, Wrap.Balance, fonts)).ToList();
            if (blocks.Any(b => b.Broken)) continue;
            var height = blocks.Sum(b => b.Height);
            if (height - 2 * lead > bottom - top) continue;
            var lines = blocks.SelectMany(b => b.Lines).ToList();
            var mid = middle - height / 2;
            for (var off = 0f; off <= (bottom - top) / 2; off += 2)
                foreach (var y0 in new[] { mid - off, mid + off })
                    if (y0 + lead >= top + inset && y0 + height - lead <= bottom - inset && Fits(lines, y0)) return (blocks, y0);
        }
        return null;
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
            var (item, label, text, _) = laid[k];
            using var part = Part(item.Span);
            var (x, y) = (centers[k].X - boxW / 2, centers[k].Y - boxH / 2);
            var key = E(item) == Emphasis.Key;
            _out.Elements.Add(new RectElement(x, y, boxW, boxH, key ? _p.Accent : _p.Surface, 10));
            var ly = Draw(label, x + pad, y + pad, key ? _p.OnAccent : TextOf(item, _p.Fg), item.Head.Span, centerIn: inner);
            for (var t = 0; t < text.Count; t++)
                ly = Draw(text[t], x + pad, ly + (t == 0 ? 6 : 8), key ? _p.OnAccent : _p.Muted, item.Body[t].Span, centerIn: inner);
            Region(item.Span, x, y, boxW, boxH);
            Check(y + boxH, item.Span);
        }
    }
}
