using Kakiwari.Language;
using Turn = (int Edge, int Gap, float From, float To);

namespace Kakiwari.Layout;

public sealed partial class SlideLayouter
{
    /// <summary>
    /// Boxes joined by arrows, placed in layers along the arrows (a simple Sugiyama layout):
    /// <list type="number">
    /// <item>a depth-first walk in the order the nodes are written finds the edges that close a cycle and
    /// sets them aside, so the rest is acyclic;</item>
    /// <item>each node's layer is the longest path to it;</item>
    /// <item>an edge that skips layers gets a lane in each layer between: a node without a box;</item>
    /// <item>the order inside a layer starts as written and is swept down and up a few times, each node
    /// (lanes too) moving to the average position of its neighbours in the next layer, which removes most crossings;</item>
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

        var real = nodes.Count;
        var layerOf = Layers(real, edges.Select(e => (e.From, e.To)).ToList()).ToList();
        // An edge that skips layers gets a lane in each layer it passes: a node with no box, ordered with
        // the rest, so the arrow runs between the boxes of those layers instead of under them.
        var chains = new List<int>[edges.Count];
        var linked = new List<(int From, int To)>();
        for (var i = 0; i < edges.Count; i++)
        {
            var (from, to, _) = edges[i];
            chains[i] = [from];
            for (var l = layerOf[from] + 1; l < layerOf[to]; l++)
            {
                chains[i].Add(layerOf.Count);
                layerOf.Add(l);
            }
            chains[i].Add(to);
            for (var k = 0; k < chains[i].Count - 1; k++) linked.Add((chains[i][k], chains[i][k + 1]));
        }
        bool IsBox(int n) => n < real;
        var layers = Enumerable.Range(0, layerOf.Max() + 1).Select(l => Enumerable.Range(0, layerOf.Count).Where(n => layerOf[n] == l).ToList()).ToList();
        Order(layers, linked);
        var boxesIn = layers.Select(l => l.Count(IsBox)).ToList();
        // A fan (one box to six) stacked in one column runs off the slide; spread across, it fits.
        var down = direction == "down" || (direction is null && boxesIn.Max() >= 4 && boxesIn.Max() > layers.Count);

        // Measure.
        const float pad = 20;
        var labelStyle = Body with { Bold = true, Leading = 1.35f };
        var textStyle = Small with { Leading = 1.45f };
        var labelW = _slide.Edges.Where(e => e.Label is not null)
            .Select(e => TextLayout.NaturalWidth(e.Label!, Small, fonts)).DefaultIfEmpty(0).Max();
        var hasLabels = labelW > 0;
        // The gaps between layers, one each. Running down, a label sits beside its arrow, so every gap is
        // one line taller. Running right, a label sits on the half of the gap before its target, after the
        // last turn, so that gap is as wide as its labels need, and only that one; but the boxes keep room
        // for words (about five characters), and where the labels would take it they wrap instead.
        var gaps = Enumerable.Repeat(down ? (hasLabels ? Small.LineHeight + 72 : 72f) : 80f, layers.Count - 1).ToArray();
        if (!down && gaps.Length > 0)
        {
            var extra = new float[gaps.Length];
            foreach (var (from, to, edge) in edges)
                if (edge.Label is { } label && layerOf[to] > layerOf[from])
                    extra[layerOf[to] - 1] = MathF.Max(extra[layerOf[to] - 1], 2 * TextLayout.NaturalWidth(label, Small, fonts) + 48 - 80);
            // Five characters and 2 px: a machine that measures letters a hair wider still keeps a five-character word whole.
            var room = AreaWidth - layers.Count * MathF.Min(340, labelStyle.Size * 5 + 2 + 2 * pad) - gaps.Sum();
            var scale = extra.Sum() > MathF.Max(0, room) ? MathF.Max(0, room) / extra.Sum() : 1;
            for (var g = 0; g < gaps.Length; g++) gaps[g] += extra[g] * scale;
        }
        var gapAlong = down ? 32f : 28f;   // between boxes in one layer
        var widest = boxesIn.Max();
        // Running down, a lane takes no width of its own, only the gaps beside it.
        var boxW = down
            ? MathF.Min(340, layers.Select((l, i) => (AreaWidth - gapAlong * (l.Count - 1)) / boxesIn[i]).Min())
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

        // Place: every layer centered across the body, boxes centered in the layer. A lane is a line across
        // its layer (`lane` holds its x running down, its y running right) with a gap on either side.
        var boxes = new (float X, float Y, float W, float H)[real];
        var lane = new float[layerOf.Count];
        var start = new float[layers.Count];   // where each layer begins: its top running down, its left running right
        var depth = new float[layers.Count];   // and how deep it is along the flow
        var available = AreaBottom - top;
        // Where a layer's first thing goes so that its boxes, not its lanes, are centered: lanes before the
        // first box or after the last stand outside, and the boxes of a straight run stay on one line.
        // Still kept within [from, to].
        float Centered(List<int> layer, Func<int, float> size, float from, float to)
        {
            var (first, last) = (layer.FindIndex(IsBox), layer.FindLastIndex(IsBox));
            var before = first * gapAlong;
            var all = layer.Sum(size) + gapAlong * (layer.Count - 1);
            var boxed = all - before - (layer.Count - 1 - last) * gapAlong;
            var at = from + (to - from - boxed) / 2 - before;
            return MathF.Max(from, MathF.Min(at, to - all));
        }
        if (down)
        {
            for (var l = 0; l < layers.Count; l++) depth[l] = layers[l].Where(IsBox).Max(n => blocks[n].h);
            var y = top + MathF.Max(0, (available - depth.Sum() - gaps.Sum()) / 2);
            for (var l = 0; l < layers.Count; l++)
            {
                start[l] = y;
                var x = Centered(layers[l], n => IsBox(n) ? boxW : 0, AreaLeft, AreaLeft + AreaWidth);
                foreach (var n in layers[l])
                {
                    if (!IsBox(n)) { lane[n] = x; x += gapAlong; continue; }
                    boxes[n] = (x, y + (depth[l] - blocks[n].h) / 2, boxW, blocks[n].h);
                    x += boxW + gapAlong;
                }
                y += depth[l] + (l < gaps.Length ? gaps[l] : 0);
            }
        }
        else
        {
            var x = AreaLeft + (AreaWidth - layers.Count * boxW - gaps.Sum()) / 2;
            for (var l = 0; l < layers.Count; l++)
            {
                (start[l], depth[l]) = (x, boxW);
                var layer = layers[l];
                var y = Centered(layer, n => IsBox(n) ? blocks[n].h : 0, top, MathF.Max(AreaBottom, top + layer.Where(IsBox).Sum(n => blocks[n].h) + gapAlong * (layer.Count - 1)));
                foreach (var n in layer)
                {
                    if (!IsBox(n)) { lane[n] = y; y += gapAlong; continue; }
                    boxes[n] = (x, y, boxW, blocks[n].h);
                    y += blocks[n].h + gapAlong;
                }
                x += boxW + (l < gaps.Length ? gaps[l] : 0);
            }
        }
        var lanes = Enumerable.Range(real, layerOf.Count - real).Select(n => lane[n]).ToList();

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
                var xOut = MathF.Min(boxes.Min(r => r.X), lanes.DefaultIfEmpty(float.MaxValue).Min()) - 40 - 28 * (outside - 1);
                var (ay, by) = (a.Y + a.H / 2, b.Y + b.H / 2);
                path = [(a.X, ay), (xOut, ay), (xOut, by), (b.X - 4, by)];
            }
            else
            {
                // Below the flow, unless a box lies under either end and none over both: then above, so the
                // arrow never runs through a box of its own column.
                bool Top(int n) => layers[layerOf[n]].First(IsBox) == n;
                bool Bottom(int n) => layers[layerOf[n]].Last(IsBox) == n;
                var (ax, bx) = (a.X + a.W / 2, b.X + b.W / 2);
                if (!(Bottom(from) && Bottom(to)) && Top(from) && Top(to))
                {
                    var yOut = MathF.Min(boxes.Min(r => r.Y), lanes.DefaultIfEmpty(float.MaxValue).Min()) - 40 - 28 * (outside - 1);
                    path = [(ax, a.Y), (ax, yOut), (bx, yOut), (bx, b.Y - 4)];
                    if (yOut < top) _out.Diagnostics.Add(Diagnostic.Warning("KW307", "This edge runs back over the flow, into the headline.", edge.Span,
                        "Fewer edges that run back, or `direction down`."));
                }
                else
                {
                    var yOut = MathF.Max(boxes.Max(r => r.Y + r.H), lanes.DefaultIfEmpty(float.MinValue).Max()) + 40 + 28 * (outside - 1);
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

        // Elbow connectors: out of the box, and in each gap it crosses, a turn onto the line of what comes
        // next (a lane, then the target), and in. The turns of a gap are half-way across it, so edges leaving
        // one box share their first stretch (a fork reads as a fork) and edges into one box share their last.
        float Line(int n) => IsBox(n) ? (down ? boxes[n].X + boxes[n].W / 2 : boxes[n].Y + boxes[n].H / 2) : lane[n];
        var turns = new List<(int Edge, int Gap, float From, float To)>();
        for (var i = 0; i < edges.Count; i++)
        {
            var chain = chains[i];
            if (layerOf[edges[i].To] <= layerOf[edges[i].From]) continue;
            for (var k = 0; k < chain.Count - 1; k++)
                turns.Add((i, layerOf[edges[i].From] + k, Line(chain[k]), Line(chain[k + 1])));
        }
        var shift = Tracks(turns);

        for (var i = 0; i < edges.Count; i++)
        {
            var (from, to, edge) = edges[i];
            if (layerOf[to] <= layerOf[from]) continue;
            var (a, b) = (boxes[from], boxes[to]);
            var chain = chains[i];
            var points = new List<(float X, float Y)>();
            var across = Line(from);
            points.Add(down ? (across, a.Y + a.H + 6) : (a.X + a.W + 6, across));
            for (var k = 0; k < chain.Count - 1; k++)
            {
                var g = layerOf[from] + k;
                var middle = start[g] + depth[g] + gaps[g] / 2 + shift.GetValueOrDefault((i, g));
                var next = Line(chain[k + 1]);
                points.Add(down ? (across, middle) : (middle, across));
                points.Add(down ? (next, middle) : (middle, next));
                across = next;
            }
            points.Add(down ? (across, b.Y - 6) : (b.X - 6, across));
            var path = Straighten(points);
            for (var k = 0; k < path.Count - 1; k++)
                _out.Elements.Add(new LineElement(path[k].X, path[k].Y, path[k + 1].X, path[k + 1].Y, _p.Muted, 3) { Arrow = k == path.Count - 2 });
            if (!down) foreach (var n in chain.Where(n => !IsBox(n))) Check(lane[n], edge.Span);
            if (edge.Label is { } text)
            {
                // Beside the last stretch, the one that belongs to this edge alone: running right, within the
                // half of the gap before the target, wrapped if the gap could not be made wide enough.
                var gap = gaps[layerOf[to] - 1];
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

    /// <summary>
    /// How far from the middle of its gap each turn runs across, by (edge, gap). Turns off one line or onto
    /// one line share a stretch; stretches that would lie on one another and mean different things get tracks
    /// of their own, side by side, in the order that crosses the fewest of their lines; the rest stay in the middle.
    /// </summary>
    internal static Dictionary<(int Edge, int Gap), float> Tracks(List<Turn> turns)
    {
        const float spacing = 14;
        var shift = new Dictionary<(int, int), float>();
        static bool Same(float a, float b) => MathF.Abs(a - b) < 1;
        static bool Inside(float at, Turn t) => at > MathF.Min(t.From, t.To) + 0.5f && at < MathF.Max(t.From, t.To) - 0.5f;
        foreach (var gap in turns.Where(t => !Same(t.From, t.To)).GroupBy(t => t.Gap))
        {
            // Turns off one line share their stretch across, as a fork does, and so do turns onto one line, as a
            // join does: one unit.
            var list = gap.ToList();
            var joined = Enumerable.Range(0, list.Count).ToArray();
            int Joined(int t) => joined[t] == t ? t : joined[t] = Joined(joined[t]);
            for (var s = 0; s < list.Count; s++)
                for (var t = s + 1; t < list.Count; t++)
                    if (Same(list[s].From, list[t].From) || Same(list[s].To, list[t].To)) joined[Joined(s)] = Joined(t);
            var units = Enumerable.Range(0, list.Count).GroupBy(Joined).Select(g => g.Select(t => list[t]).ToList()).ToList();
            (float Lo, float Hi) Span(List<Turn> u) => (u.Min(t => MathF.Min(t.From, t.To)), u.Max(t => MathF.Max(t.From, t.To)));
            // Stretches that overlap, or that meet end to end where one leaves on the line the other came in by
            // (on one track they would read as a single line going straight on).
            static bool Relay(List<Turn> u, List<Turn> v) => u.Any(a => v.Any(b => Same(a.To, b.From)));
            bool Clash(List<Turn> u, List<Turn> v)
            {
                var (a, b) = (Span(u), Span(v));
                return MathF.Min(a.Hi, b.Hi) - MathF.Max(a.Lo, b.Lo) > 1 || Relay(u, v) || Relay(v, u);
            }
            // With s's track before t's: s's lines out cross t's stretches, and t's lines in cross s's. And if s
            // leaves on the line t comes in by, the two run along each other between the tracks: worse than a crossing.
            int Crossings(List<Turn> s, List<Turn> t) =>
                s.Sum(a => t.Count(b => Inside(a.To, b))) + t.Select(b => b.From).Distinct().Sum(from => s.Count(a => Inside(from, a)))
                + (Relay(s, t) ? 2 : 0);

            var group = Enumerable.Range(0, units.Count).ToArray();
            int Root(int u) => group[u] == u ? u : group[u] = Root(group[u]);
            for (var u = 0; u < units.Count; u++)
                for (var v = u + 1; v < units.Count; v++)
                    if (Clash(units[u], units[v])) group[Root(u)] = Root(v);
            foreach (var component in Enumerable.Range(0, units.Count).GroupBy(Root).Select(g => g.OrderBy(u => units[u].Min(t => t.From)).ToList()))
            {
                if (component.Count < 2) continue;
                var best = component;
                if (component.Count <= 6)
                {
                    int Cost(List<int> order) => order.Select((u, i) => order.Skip(i + 1).Sum(v => Crossings(units[u], units[v]))).Sum();
                    var least = Cost(best);
                    foreach (var order in Orders(component))
                        if (Cost(order) is var cost && cost < least) (best, least) = (order, cost);
                }
                for (var j = 0; j < best.Count; j++)
                    foreach (var t in units[best[j]]) shift[(t.Edge, t.Gap)] = (j - (best.Count - 1) / 2f) * spacing;
            }
        }
        return shift;
    }

    private static IEnumerable<List<int>> Orders(List<int> items)
    {
        if (items.Count <= 1) { yield return items; yield break; }
        for (var i = 0; i < items.Count; i++)
            foreach (var rest in Orders(items.Where((_, k) => k != i).ToList()))
                yield return [items[i], .. rest];
    }

    /// <summary>The path without its repeated points and the corners that turn no corner.</summary>
    private static List<(float X, float Y)> Straighten(List<(float X, float Y)> points)
    {
        var path = new List<(float X, float Y)>();
        foreach (var p in points)
        {
            if (path.Count > 0 && MathF.Abs(path[^1].X - p.X) < 1 && MathF.Abs(path[^1].Y - p.Y) < 1) continue;
            // Three in a row on one line: the middle one is no corner.
            if (path.Count > 1 && ((MathF.Abs(path[^2].X - path[^1].X) < 1 && MathF.Abs(path[^1].X - p.X) < 1)
                                || (MathF.Abs(path[^2].Y - path[^1].Y) < 1 && MathF.Abs(path[^1].Y - p.Y) < 1)))
                path[^1] = p;
            else
                path.Add(p);
        }
        return path;
    }

    /// <summary>Barycenter sweeps: each node moves to the average position of its neighbours in the layer before (then after).</summary>
    private static void Order(List<List<int>> layers, List<(int From, int To)> edges)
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
