using Kakiwari.Language;

namespace Kakiwari.Layout;

public sealed partial class SlideLayouter
{
    /// <summary>
    /// Boxes joined by arrows, placed in layers along the arrows (a simple Sugiyama layout):
    /// <list type="number">
    /// <item>a depth-first walk in the order the nodes are written finds the edges that close a cycle and
    /// sets them aside, so the rest is acyclic;</item>
    /// <item>each node's layer is the longest path to it;</item>
    /// <item>the order inside a layer starts as written and is swept down and up a few times, each node
    /// moving to the average position of its neighbours in the next layer, which removes most crossings;</item>
    /// <item>labels are measured inside their boxes, every layer is centered, and each arrow runs from the
    /// edge of one box to the edge of the other.</item>
    /// </list>
    /// </summary>
    private void Flow()
    {
        var top = Headline();
        var nodes = Shown(_slide.Items);
        if (nodes.Count == 0) return;
        var direction = _slide.Field("direction")?.Plain.Trim();

        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < nodes.Count; i++)
            if (!string.IsNullOrEmpty(nodes[i].Id)) index.TryAdd(nodes[i].Id!, i);
        // Without edges the items are a sequence: each leads to the next, as in steps.
        var edges = _slide.Edges.Count == 0
            ? Enumerable.Range(0, nodes.Count - 1)
                .Select(i => (From: i, To: i + 1, Edge: new Edge("", "", null, nodes[i].Span, nodes[i + 1].Span, nodes[i].Span)))
                .ToList()
            : _slide.Edges
                .Where(e => index.ContainsKey(e.From) && index.ContainsKey(e.To) && e.From != e.To)
                .Select(e => (From: index[e.From], To: index[e.To], Edge: e))
                .ToList();

        var layerOf = Layers(nodes.Count, edges.Select(e => (e.From, e.To)).ToList());
        var layers = Enumerable.Range(0, layerOf.Max() + 1).Select(l => Enumerable.Range(0, nodes.Count).Where(n => layerOf[n] == l).ToList()).ToList();
        Order(layers, layerOf, edges.Select(e => (e.From, e.To)).ToList());
        // A fan (one box to six) stacked in one column runs off the slide; spread across, it fits.
        var down = direction == "down" || (direction is null && layers.Max(l => l.Count) >= 4 && layers.Max(l => l.Count) > layers.Count);

        // Measure.
        const float pad = 20;
        var labelStyle = Body with { Bold = true, Leading = 1.35f };
        var textStyle = Small with { Leading = 1.45f };
        var labelW = _slide.Edges.Where(e => e.Label is not null)
            .Select(e => TextLayout.NaturalWidth(e.Label!, Small, fonts)).DefaultIfEmpty(0).Max();
        var hasLabels = labelW > 0;
        // The gaps between layers, one each. Running down, a label sits beside its arrow, so every gap is
        // one line taller. Running right, a label sits on the half of the gap after the fork, so that gap is
        // as wide as its labels need, and only that one; but the boxes keep room for words (about five
        // characters), and where the labels would take it they wrap instead.
        var gaps = Enumerable.Repeat(down ? (hasLabels ? Small.LineHeight + 72 : 72f) : 80f, layers.Count - 1).ToArray();
        if (!down && gaps.Length > 0)
        {
            var extra = new float[gaps.Length];
            foreach (var (from, to, edge) in edges)
                if (edge.Label is { } label && layerOf[to] > layerOf[from])
                    extra[layerOf[from]] = MathF.Max(extra[layerOf[from]], 2 * TextLayout.NaturalWidth(label, Small, fonts) + 48 - 80);
            // Five characters and 2 px: a machine that measures letters a hair wider still keeps a five-character word whole.
            var room = AreaWidth - layers.Count * MathF.Min(340, labelStyle.Size * 5 + 2 + 2 * pad) - gaps.Sum();
            var scale = extra.Sum() > MathF.Max(0, room) ? MathF.Max(0, room) / extra.Sum() : 1;
            for (var g = 0; g < gaps.Length; g++) gaps[g] += extra[g] * scale;
        }
        var gapAlong = down ? 32f : 28f;   // between boxes in one layer
        var widest = layers.Max(l => l.Count);
        var boxW = down
            ? MathF.Min(340, (AreaWidth - gapAlong * (widest - 1)) / widest)
            : MathF.Min(340, (AreaWidth - gaps.Sum()) / layers.Count);
        var inner = boxW - 2 * pad;
        if (inner < labelStyle.Size * 3)
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW307",
                $"{(down ? widest : layers.Count)} boxes side by side leave each {boxW:0} px: too narrow for words.", _slide.HeaderSpan,
                down ? "Use `direction right`, or fewer nodes per layer." : "Use `direction down`, or split the flow into two slides."));
        }

        var blocks = nodes.Select(n =>
        {
            var label = TextLayout.Typeset(n.Head, labelStyle, inner, Wrap.Balance, fonts);
            var text = n.Body.Select(p => TextLayout.Typeset(p, textStyle, inner, Wrap.Pretty, fonts)).ToList();
            return (label, text, h: 2 * pad + label.Height + (text.Count > 0 ? 6 + ParasHeight(n.Body, text) : 0));
        }).ToList();

        // Place: every layer centered across the body, boxes centered in the layer.
        var boxes = new (float X, float Y, float W, float H)[nodes.Count];
        var available = AreaBottom - top;
        if (down)
        {
            var rowH = layers.Select(l => l.Max(n => blocks[n].h)).ToList();
            var total = rowH.Sum() + gaps.Sum();
            var y = top + MathF.Max(0, (available - total) / 2);
            for (var l = 0; l < layers.Count; l++)
            {
                var rowW = layers[l].Count * boxW + (layers[l].Count - 1) * gapAlong;
                var x = AreaLeft + (AreaWidth - rowW) / 2;
                foreach (var n in layers[l])
                {
                    boxes[n] = (x, y + (rowH[l] - blocks[n].h) / 2, boxW, blocks[n].h);
                    x += boxW + gapAlong;
                }
                y += rowH[l] + (l < gaps.Length ? gaps[l] : 0);
            }
        }
        else
        {
            var totalW = layers.Count * boxW + gaps.Sum();
            var x = AreaLeft + (AreaWidth - totalW) / 2;
            for (var l = 0; l < layers.Count; l++)
            {
                var layer = layers[l];
                var columnH = layer.Sum(n => blocks[n].h) + gapAlong * (layer.Count - 1);
                var y = top + MathF.Max(0, (available - columnH) / 2);
                foreach (var n in layer)
                {
                    boxes[n] = (x, y, boxW, blocks[n].h);
                    y += blocks[n].h + gapAlong;
                }
                x += boxW + (l < gaps.Length ? gaps[l] : 0);
            }
        }

        // Arrows first, so the boxes sit on them; labels last, over the arrows. An edge that runs back
        // (or stays in its layer) goes round the outside: below the flow, or to its left when it runs down.
        var labels = new List<(TextBlock Block, float X, float Y, Edge Edge)>();
        var outside = 0;
        foreach (var (from, to, edge) in edges.Where(e => layerOf[e.To] <= layerOf[e.From]))
        {
            var (a, b) = (boxes[from], boxes[to]);
            outside++;
            (float X, float Y)[] path;
            if (down)
            {
                var xOut = boxes.Min(r => r.X) - 40 - 28 * (outside - 1);
                var (ay, by) = (a.Y + a.H / 2, b.Y + b.H / 2);
                path = [(a.X, ay), (xOut, ay), (xOut, by), (b.X - 4, by)];
            }
            else
            {
                // Below the flow, unless a box lies under either end and none over both: then above, so the
                // arrow never runs through a box of its own column.
                bool Top(int n) => layers[layerOf[n]][0] == n;
                bool Bottom(int n) => layers[layerOf[n]][^1] == n;
                var (ax, bx) = (a.X + a.W / 2, b.X + b.W / 2);
                if (!(Bottom(from) && Bottom(to)) && Top(from) && Top(to))
                {
                    var yOut = boxes.Min(r => r.Y) - 40 - 28 * (outside - 1);
                    path = [(ax, a.Y), (ax, yOut), (bx, yOut), (bx, b.Y - 4)];
                    if (yOut < top) _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This edge runs back over the flow, into the headline.", edge.Span,
                        "Fewer edges that run back, or `direction down`."));
                }
                else
                {
                    var yOut = boxes.Max(r => r.Y + r.H) + 40 + 28 * (outside - 1);
                    path = [(ax, a.Y + a.H), (ax, yOut), (bx, yOut), (bx, b.Y + b.H + 4)];
                }
            }
            for (var k = 0; k < path.Length - 1; k++)
                _out.Elements.Add(new LineElement(path[k].X, path[k].Y, path[k + 1].X, path[k + 1].Y, _p.Muted, 3) { Arrow = k == path.Length - 2 });
            Check(path.Max(p => p.Y), edge.Span);
            if (path.Min(p => p.X) < AreaLeft - 8)
                _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This edge runs back round the flow and leaves the slide's margin.", edge.Span,
                    "Use `direction right`, or fewer edges that run back."));
            if (edge.Label is { } back)
            {
                var block = TextLayout.Typeset(back, Small, 240, Wrap.Balance, fonts);
                var (mx, my) = ((path[1].X + path[2].X) / 2, (path[1].Y + path[2].Y) / 2);
                labels.Add((block, MathF.Max(AreaLeft, mx - block.Width / 2), my - block.Height / 2, edge));
            }
        }

        foreach (var (from, to, edge) in edges.Where(e => layerOf[e.To] > layerOf[e.From]))
        {
            // Elbow connectors: out of the box, half-way across the gap, along to the target's line, in.
            // Edges leaving one box share their first stretch, so a fork reads as a fork.
            var (a, b) = (boxes[from], boxes[to]);
            var gap = gaps[layerOf[from]];
            (float X, float Y)[] path;
            if (down)
            {
                var (x1, y1, x2, y2) = (a.X + a.W / 2, a.Y + a.H + 6, b.X + b.W / 2, b.Y - 6);
                var ym = a.Y + a.H + gap / 2;
                path = MathF.Abs(x1 - x2) < 1 ? [(x1, y1), (x2, y2)] : [(x1, y1), (x1, ym), (x2, ym), (x2, y2)];
            }
            else
            {
                var (x1, y1, x2, y2) = (a.X + a.W + 6, a.Y + a.H / 2, b.X - 6, b.Y + b.H / 2);
                var xm = a.X + a.W + gap / 2;
                path = MathF.Abs(y1 - y2) < 1 ? [(x1, y1), (x2, y2)] : [(x1, y1), (xm, y1), (xm, y2), (x2, y2)];
            }
            for (var k = 0; k < path.Length - 1; k++)
                _out.Elements.Add(new LineElement(path[k].X, path[k].Y, path[k + 1].X, path[k + 1].Y, _p.Muted, 3) { Arrow = k == path.Length - 2 });
            if (edge.Label is { } text)
            {
                // Beside the last stretch, the one that belongs to this edge alone: running right, within the
                // half of the gap after the fork, wrapped if the gap could not be made wide enough.
                var block = TextLayout.Typeset(text, Small, down ? MathF.Max(labelW + 1, 120) : MathF.Max(72, gap / 2 - 24), Wrap.Balance, fonts);
                var (p, q) = (path[^2], path[^1]);
                var (lx, ly) = down
                    ? (p.X + 10, (p.Y + q.Y) / 2 - block.Height / 2)
                    : ((p.X + q.X) / 2 - block.Width / 2, p.Y - block.Height - 2);
                labels.Add((block, lx, ly, edge));
            }
        }

        for (var n = 0; n < nodes.Count; n++)
        {
            using var part = Part(nodes[n].Span);
            var (x, y, w, h) = boxes[n];
            _out.Elements.Add(new RectElement(x, y, w, h, _p.Surface, 10));
            _out.Elements.Add(new RectElement(x, y, 6, h, AccentOf(nodes[n], hued: false)));
            var ly = Draw(blocks[n].label, x + pad, y + pad, E(nodes[n]) == Emphasis.Key ? _p.Accent : TextOf(nodes[n], _p.Fg), nodes[n].Head.Span, centerIn: inner);
            for (var t = 0; t < blocks[n].text.Count; t++)
                ly = Draw(blocks[n].text[t], x + pad, ly + (t == 0 ? 6 : textStyle.Size * 0.35f), _p.Muted, nodes[n].Body[t].Span, centerIn: inner);
            Region(nodes[n].Span, x, y, w, h);
            Check(y + h, nodes[n].Span);
        }

        foreach (var (block, x, y, edge) in labels)
        {
            _out.Elements.Add(new RectElement(x - 4, y, block.Width + 8, block.Height, _p.Bg, 4));
            Draw(block, x, y, _p.Muted, edge.Label!.Span);
        }
    }

    /// <summary>The layer of each node: the longest path to it, once the edges that close a cycle are set aside.</summary>
    internal static int[] Layers(int count, List<(int From, int To)> edges)
    {
        var outgoing = Enumerable.Range(0, count).Select(_ => new List<int>()).ToArray();
        foreach (var (f, t) in edges) outgoing[f].Add(t);

        // Depth-first in the written order: an edge to a node still on the stack closes a cycle.
        var state = new int[count]; // 0 new, 1 on the stack, 2 done
        var order = new List<int>();
        var forward = new List<(int, int)>();
        void Visit(int v)
        {
            state[v] = 1;
            foreach (var w in outgoing[v])
            {
                if (state[w] == 1) continue;           // back edge: set aside
                forward.Add((v, w));
                if (state[w] == 0) Visit(w);
            }
            state[v] = 2;
            order.Add(v);
        }
        for (var v = 0; v < count; v++) if (state[v] == 0) Visit(v);
        order.Reverse(); // a topological order of the forward edges

        var layer = new int[count];
        var incoming = forward.GroupBy(e => e.Item2).ToDictionary(g => g.Key, g => g.Select(e => e.Item1).ToList());
        foreach (var v in order)
            if (incoming.TryGetValue(v, out var from)) layer[v] = from.Max(u => layer[u]) + 1;
        return layer;
    }

    /// <summary>Barycenter sweeps: each node moves to the average position of its neighbours in the layer before (then after).</summary>
    private static void Order(List<List<int>> layers, int[] layerOf, List<(int From, int To)> edges)
    {
        var neighbours = new Dictionary<int, List<int>>();
        foreach (var (f, t) in edges)
        {
            (neighbours.TryGetValue(f, out var a) ? a : neighbours[f] = []).Add(t);
            (neighbours.TryGetValue(t, out var b) ? b : neighbours[t] = []).Add(f);
        }

        for (var sweep = 0; sweep < 4; sweep++)
        {
            var downward = sweep % 2 == 0;
            var range = downward ? Enumerable.Range(1, layers.Count - 1) : Enumerable.Range(0, layers.Count - 1).Reverse();
            foreach (var l in range)
            {
                var reference = layers[downward ? l - 1 : l + 1];
                var position = reference.Select((n, i) => (n, i)).ToDictionary(p => p.n, p => (float)p.i);
                var current = layers[l];
                var keys = current.Select((n, i) =>
                {
                    var linked = neighbours.TryGetValue(n, out var list) ? list.Where(position.ContainsKey).ToList() : [];
                    return (n, key: linked.Count > 0 ? linked.Average(m => position[m]) : i);
                }).ToList();
                layers[l] = keys.OrderBy(k => k.key).Select(k => k.n).ToList(); // OrderBy is stable: ties keep the written order
            }
        }
    }
}
