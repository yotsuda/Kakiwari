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
        var items = _slide.Items;
        if (items.Count == 0) return;
        const float notch = 52, gap = 10, bandH = 150;
        var n = items.Count;
        var w = (ContentWidth + (n - 1) * (notch - gap)) / n;
        var labelStyle = Body with { Bold = true, Leading = 1.3f };
        var labelRoom = w - 2 * notch - 8;

        var texts = items.Select(i => i.Body.Select(p => TextLayout.Typeset(p, Body, w - notch, Wrap.Pretty, fonts)).ToList()).ToList();
        var textH = texts.Select((t, k) => t.Count > 0 ? 28 + ParasHeight(items[k].Body, t) : 0).Max();
        var y0 = MathF.Max(top, top + (SafeBottom - top - bandH - textH) / 2);

        for (var k = 0; k < n; k++)
        {
            var x = Margin + k * (w - notch + gap);
            var fill = _p.Accent.Mix(_p.Bg, n == 1 ? 0 : 0.55f * k / (n - 1));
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
    /// is its own; the <c>center</c> field, what they share, sits where all of them meet.
    /// </summary>
    private void Venn()
    {
        var top = Headline();
        var items = _slide.Items.Take(3).ToList();
        if (items.Count < 2) return;
        var three = items.Count == 3;
        var available = SafeBottom - top;
        // Three circles reach 1.56 r above the middle and 1.42 r below it (2.98 r in all), two reach r either way;
        // across, both reach 1.62 r from the middle.
        var r = MathF.Min(available / (three ? 3.02f : 2.04f), ContentWidth / 3.3f);
        var cx = W / 2;
        var cy = three ? top + 1.56f * r + (available - 2.98f * r) / 2 : top + available / 2;
        var centers = three
            ? new[] { (cx, cy - r * 0.56f), (cx - r * 0.62f, cy + r * 0.42f), (cx + r * 0.62f, cy + r * 0.42f) }
            : [(cx - r * 0.62f, cy), (cx + r * 0.62f, cy)];
        var (gx, gy) = (centers.Average(c => c.Item1), centers.Average(c => c.Item2));

        for (var k = 0; k < items.Count; k++)
        {
            _out.Elements.Add(new EllipseElement(centers[k].Item1, centers[k].Item2, r, k == 0 ? _p.Accent : _p.Accent.Mix(_p.Muted, 0.35f + 0.3f * k)) { Alpha = 0.28f });
            Check(centers[k].Item2 + r, items[k].Span);
        }

        var labelStyle = Sub with { Bold = true, Leading = 1.25f };
        var room = r * 0.9f;
        for (var k = 0; k < items.Count; k++)
        {
            // Away from the middle, into the part of the circle that belongs to this set alone.
            var (dx, dy) = (centers[k].Item1 - gx, centers[k].Item2 - gy);
            var d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
            var (lx, ly) = (centers[k].Item1 + dx / d * r * 0.42f, centers[k].Item2 + dy / d * r * 0.42f);
            var label = TextLayout.Typeset(items[k].Head, labelStyle, room, Wrap.Balance, fonts);
            var body = items[k].Body.Select(p => TextLayout.Typeset(p, Small, room, Wrap.Pretty, fonts)).ToList();
            var h = label.Height + (body.Count > 0 ? 8 + ParasHeight(items[k].Body, body) : 0);
            var y = ly - h / 2;
            y = Draw(label, lx - room / 2, y, _p.Fg, items[k].Head.Span, centerIn: room);
            foreach (var (block, para) in body.Zip(items[k].Body))
                y = Draw(block, lx - room / 2, y + 8, _p.Muted, para.Span, centerIn: room);
            if (label.Lines.Count > 2 || label.Broken)
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This label does not fit in its circle.", items[k].Head.Span, "Shorten it to a word or two."));
            Region(items[k].Span, centers[k].Item1 - r, centers[k].Item2 - r, 2 * r, 2 * r);
        }

        if (_slide.Field("center") is { } center)
        {
            var block = Typeset(center, Body with { Bold = true }, r * 0.7f, Wrap.Balance);
            var h = Sum(block);
            Draw(block, gx - r * 0.35f, gy - h / 2, _p.Fg, center.Span);
        }
        if (_slide.Items.Count > 3)
            _out.Diagnostics.Add(Diagnostic.Warning("KW204", "A Venn diagram shows three sets at most; the rest are left out.", _slide.Items[3].Span));
    }

    /// <summary>
    /// A hub with the items around it on an ellipse, each joined to the hub by a line. The hub is the
    /// <c>center</c> field, or the first item when there is none (so a list switched to radial still reads).
    /// </summary>
    private void Radial()
    {
        var top = Headline();
        var items = _slide.Items.ToList();
        var centerField = _slide.Field("center");
        Para hub;
        TextSpan hubSpan;
        if (centerField is not null) { hub = centerField.Lines[0]; hubSpan = centerField.Span; }
        else if (items.Count > 1) { hub = items[0].Head; hubSpan = items[0].Span; items.RemoveAt(0); }
        else return;
        if (items.Count == 0) return;

        const float pad = 18;
        var boxW = MathF.Min(300, ContentWidth * 0.2f);
        var inner = boxW - 2 * pad;
        var labelStyle = Body with { Bold = true, Leading = 1.3f };
        var laid = items.Select(i =>
        {
            var label = TextLayout.Typeset(i.Head, labelStyle, inner, Wrap.Balance, fonts);
            var text = i.Body.Select(p => TextLayout.Typeset(p, Small, inner, Wrap.Pretty, fonts)).ToList();
            return (i, label, text, h: 2 * pad + label.Height + (text.Count > 0 ? 6 + ParasHeight(i.Body, text) : 0));
        }).ToList();
        var boxH = laid.Max(l => l.h);

        var cx = W / 2;
        var cy = (top + SafeBottom) / 2;
        var ry = MathF.Max(0, (SafeBottom - top - boxH) / 2);
        var rx = MathF.Min((ContentWidth - boxW) / 2, MathF.Max(ry * 1.9f, boxW * 1.1f));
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
            var (x, y) = (centers[k].X - boxW / 2, centers[k].Y - boxH / 2);
            _out.Elements.Add(new RectElement(x, y, boxW, boxH, _p.Surface, 10));
            var ly = Draw(label, x + pad, y + pad, _p.Fg, item.Head.Span, centerIn: inner);
            for (var t = 0; t < text.Count; t++)
                ly = Draw(text[t], x + pad, ly + (t == 0 ? 6 : 8), _p.Muted, item.Body[t].Span, centerIn: inner);
            Region(item.Span, x, y, boxW, boxH);
            Check(y + boxH, item.Span);
        }
    }
}
