using Kakiwari.Language;

namespace Kakiwari.Layout;

public sealed partial class SlideLayouter
{
    /// <summary>
    /// Who says what to whom, in order: each item a participant, a box over its lifeline, left to right in
    /// the order written; each <c>edge a -> b label</c> a message, an arrow from one lifeline to the other,
    /// top to bottom in the order written, its label over it. An edge from a participant to itself is a
    /// loop on its own lifeline (it works something out). Under <c>@build</c> the messages come one by one.
    /// </summary>
    private void Sequence()
    {
        var top = Headline();
        var actors = Shown(_slide.Items);
        if (actors.Count == 0) return;
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < actors.Count; i++)
            if (actors[i].Id is { } id) index.TryAdd(id, i);
        var colW = AreaWidth / actors.Count;
        float Cx(int i) => AreaLeft + colW * (i + 0.5f);

        // The participants in the body's bold and the messages in its small size, as a flow has its boxes and the
        // labels on its arrows: an exchange of seven or eight messages, a TLS handshake, fits under a headline.
        var headStyle = Body with { Bold = true, Leading = 1.3f };
        const float padX = 28, padY = 18, loopW = 56, loopH = 28;
        var heads = actors.Select(a => TextLayout.Typeset(a.Head, headStyle, colW - 40 - 2 * padX, Wrap.Balance, fonts)).ToList();
        var boxH = heads.Max(h => h.Height) + 2 * padY;

        // A loop's label stands right of its lifeline, within the body; where that leaves too little room
        // (the last participant), left of it, back to the lifeline before.
        var right = AreaLeft + AreaWidth;
        bool LoopLeft(int i) => right - (Cx(i) + loopW + 16) < MathF.Min(colW * 0.8f - loopW, 240) && i > 0;
        float LoopWidth(int i) => LoopLeft(i) ? colW - 40 : MathF.Min(colW * 0.8f - loopW, right - (Cx(i) + loopW + 16));

        var labelStyle = Small with { Leading = 1.35f };
        var messages = _slide.Edges.Where(e => index.ContainsKey(e.From) && index.ContainsKey(e.To)).Select(e =>
        {
            var (a, b) = (index[e.From], index[e.To]);
            var width = a == b ? LoopWidth(a) : MathF.Abs(Cx(b) - Cx(a)) - 48;
            var block = e.Label is null ? null : TextLayout.Typeset(e.Label, labelStyle, width, Wrap.Balance, fonts);
            // A message: its label, then the arrow under it; a loop beside its label.
            var need = a == b ? MathF.Max(block?.Height ?? 0, loopH + 4) : (block is null ? 0 : block.Height + 6) + 10;
            return (Edge: e, From: a, To: b, Block: block, Need: need);
        }).ToList();

        var bodyTop = top + boxH + 32;
        var room = AreaBottom - bodyTop - 16;
        var gap = messages.Count == 0 ? 0 : Math.Clamp((room - messages.Sum(m => m.Need)) / messages.Count, 10, 110);
        var total = messages.Sum(m => m.Need) + gap * messages.Count;
        if (total > room) Overflow(total - room, messages.Count > 0 ? messages[^1].Edge.Span : _slide.HeaderSpan);
        // What it would take with the least gaps: a few messages leave the slide empty, and are set larger.
        _naturalHeight = boxH + 32 + messages.Sum(m => m.Need) + 24 * messages.Count;

        // The participants and their lifelines are there from the start; the messages are the parts.
        var end = bodyTop + total;
        for (var i = 0; i < actors.Count; i++)
        {
            var key = E(actors[i]) == Emphasis.Key;
            var boxW = MathF.Min(colW - 40, heads[i].Width + 2 * padX);
            _out.Elements.Add(new LineElement(Cx(i), top + boxH, Cx(i), end, _p.Line, 3));
            _out.Elements.Add(new RectElement(Cx(i) - boxW / 2, top, boxW, boxH, key ? _p.Accent : _p.Surface, 6));
            Draw(heads[i], Cx(i) - heads[i].Width / 2, top + padY, key ? _p.OnAccent : TextOf(actors[i], _p.Fg), actors[i].Head.Span, centerIn: heads[i].Width);
            Region(actors[i].Span, Cx(i) - boxW / 2, top, boxW, boxH);
        }

        var y = bodyTop;
        foreach (var m in messages)
        {
            using var part = Part(m.Edge.Span);
            var rowTop = y;
            y += gap / 2;
            var (x1, x2) = (Cx(m.From), Cx(m.To));
            if (m.From == m.To)
            {
                // A loop on its own lifeline, its label beside it.
                _out.Elements.Add(new LineElement(x1, y + 4, x1 + loopW, y + 4, _p.Fg, 3));
                _out.Elements.Add(new LineElement(x1 + loopW, y + 4, x1 + loopW, y + loopH, _p.Fg, 3));
                _out.Elements.Add(new LineElement(x1 + loopW, y + loopH, x1, y + loopH, _p.Fg, 3) { Arrow = true });
                if (m.Block is { } note)
                {
                    var left = LoopLeft(m.From);
                    Draw(note, left ? x1 - 16 - note.Width : x1 + loopW + 16, y + (loopH + 4 - note.Height) / 2, _p.Fg, m.Edge.Label!.Span, centerIn: left ? note.Width : null);
                }
                y += m.Need;
                Region(m.Edge.Span, LoopLeft(m.From) ? x1 - colW + 24 : x1, rowTop, colW * 0.8f, y - rowTop);
            }
            else
            {
                if (m.Block is { } label)
                {
                    // Over a lifeline it crosses, the label stands on the background, so the line does not run through it.
                    if (Math.Abs(m.To - m.From) > 1)
                        _out.Elements.Add(new RectElement((x1 + x2) / 2 - label.Width / 2 - 12, y - 4, label.Width + 24, label.Height + 8, _p.Bg));
                    Draw(label, (x1 + x2) / 2 - label.Width / 2, y, _p.Fg, m.Edge.Label!.Span, centerIn: label.Width);
                    y += label.Height + 6;
                }
                _out.Elements.Add(new LineElement(x1, y + 5, x2, y + 5, _p.Fg, 3) { Arrow = true });
                y += 10;
                Region(m.Edge.Span, MathF.Min(x1, x2), rowTop, MathF.Abs(x2 - x1), y - rowTop);
            }
            y += gap / 2;
        }
    }
}
