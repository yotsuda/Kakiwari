using System.Text.RegularExpressions;
using Kakiwari.Language;

namespace Kakiwari.Layout;

public sealed partial class SlideLayouter
{
    /// <summary>
    /// Periods on one time axis, a row each: the label (and its note) on the left, a bar for when it was
    /// alive. The first line under an item is its period, <c>2018 – 2021.9</c>; a third date,
    /// <c>2018 – 2021.9 – 2026.6</c>, adds a thin tail for the time it lingered (kept but no longer
    /// developed); an open end, <c>2023.11 –</c>, runs to the end of the axis. What is still running is
    /// drawn in the accent color, what has ended muted: the point of such a chart is usually which survive.
    /// The axis is a column per year, from the first year written to the last.
    /// </summary>
    private void Gantt()
    {
        var top = Headline();
        var items = Shown(_slide.Items);
        if (items.Count == 0) return;

        var rows = new List<(Item Item, Period? Period, IReadOnlyList<Para> Note)>();
        foreach (var item in items)
        {
            var period = item.Text.Count > 0 ? Period.Parse(item.Text[0].Plain) : null;
            if (period is null)
                _out.Diagnostics.Add(Diagnostic.Warning("KW202", "This item has no period, so it has no bar.", item.Head.Span,
                    "Write its period on the first line under it: `2018 – 2021.9`, `2023.11 –` (still running), or `2018 – 2021.9 – 2026.6` (with a tail)."));
            rows.Add((item, period, period is null ? item.Text : item.Text.Skip(1).ToList()));
        }
        var periods = rows.Where(r => r.Period is not null).Select(r => r.Period!).ToList();
        if (periods.Count == 0) return;
        var first = (int)MathF.Floor(periods.Min(p => p.Start));
        var last = (int)MathF.Ceiling(periods.Max(p => p.Latest));
        if (last <= first) last = first + 1;

        // Rows are read across, label to bar: set close, the note right under its label.
        var labelStyle = Body with { Bold = true, Leading = 1.2f };
        var noteStyle = Small with { Leading = 1.2f };
        var labelW = MathF.Min(AreaWidth * 0.34f, rows.Max(r => MathF.Max(
            TextLayout.NaturalWidth(r.Item.Head, labelStyle, fonts),
            r.Note.Select(n => TextLayout.NaturalWidth(n, noteStyle, fonts)).DefaultIfEmpty(0).Max())));
        var axisX = AreaLeft + labelW + 32;
        var axisW = AreaRight - axisX;
        var years = last - first;
        float X(float t) => axisX + (t - first) / years * axisW;

        // The years over the axis, each in the middle of its column; light lines between them.
        var yearStyle = Small;
        var yearY = top;
        var step = axisW / years < TextLayout.NaturalWidth(PlainPara("0000"), yearStyle, fonts) + 16 ? 2 : 1;
        for (var y = first; y < last; y += step)
        {
            var label = TextLayout.Typeset(PlainPara(y.ToString()), yearStyle, float.MaxValue, Wrap.None, fonts);
            Draw(label, X(y + 0.5f) - label.Width / 2, yearY, _p.Muted, _slide.HeaderSpan);
        }
        var bodyTop = yearY + yearStyle.LineHeight + 6;

        var laid = rows.Select(r => (r.Item, r.Period, r.Note,
            Label: TextLayout.Typeset(r.Item.Head, labelStyle, labelW, Wrap.Pretty, fonts),
            Notes: r.Note.Select(n => TextLayout.Typeset(n, noteStyle, labelW, Wrap.Pretty, fonts)).ToList())).ToList();
        const float pad = 7;
        var heights = laid.Select(l => 2 * pad + l.Label.Height + l.Notes.Sum(n => n.Height)).ToList();
        var bottom = bodyTop + heights.Sum();
        for (var y = first; y <= last; y++)
            _out.Elements.Add(new LineElement(X(y), bodyTop, X(y), bottom, _p.Line, 1));

        var rowTop = bodyTop;
        for (var i = 0; i < laid.Count; i++)
        {
            var (item, period, note, label, notes) = laid[i];
            using var part = Part(item.Span);
            var h = heights[i];
            var ty = Draw(label, AreaLeft, rowTop + pad, E(item) == Emphasis.Key ? _p.Accent : TextOf(item, _p.Fg), item.Head.Span);
            for (var n = 0; n < notes.Count; n++) ty = Draw(notes[n], AreaLeft, ty, _p.Muted, note[n].Span);

            if (period is not null)
            {
                // What runs on is in the accent; with a key, the key row alone.
                var running = period.End is null;
                var lit = E(item) == Emphasis.Key || (running && !AnyKey && E(item) != Emphasis.Muted);
                var color = lit ? _p.Accent : _p.Muted.Mix(_p.Bg, 0.25f);
                var end = period.End ?? last;
                const float barH = 24;
                var cy = rowTop + h / 2;
                _out.Elements.Add(new RectElement(X(period.Start), cy - barH / 2, MathF.Max(6, X(end) - X(period.Start)), barH, color, 4));
                if (period.Tail is { } tail && tail > end)
                    _out.Elements.Add(new LineElement(X(end), cy, X(tail), cy, _p.Muted.Mix(_p.Bg, 0.35f), 4));
            }
            rowTop += h;
            _out.Elements.Add(new LineElement(AreaLeft, rowTop, AreaRight, rowTop, _p.Line, 1));
            Region(item.Span, AreaLeft, rowTop - h, AreaWidth, h);
            Check(rowTop, item.Span);
        }
    }

    /// <summary>A period in years as fractions (2021.75 is October 2021): a start, an end (none: still running), a tail.</summary>
    private sealed record Period(float Start, float? End, float? Tail)
    {
        public float Latest => Math.Max(Start, Math.Max(End ?? Start, Tail ?? Start));

        private static readonly Regex Date = new(@"(\d{4})(?:\s*(?:[./\-]|年)\s*(\d{1,2})月?)?");
        private static readonly Regex Separator = new(@"\s*(?:–|—|〜|～|\.\.|->|→|\s-\s)\s*");

        /// <summary><c>2018 – 2021.9</c>, <c>2023.11 –</c>, <c>2018 – 2021.9 – 2026.6</c>; null if it is not a period.</summary>
        public static Period? Parse(string text)
        {
            var parts = Separator.Split(text.Trim());
            if (parts.Length < 2 || parts.Length > 3) return null;
            float? Point(string s, bool isEnd)
            {
                var m = Date.Match(s);
                if (!m.Success || m.Index != 0) return null;
                var year = int.Parse(m.Groups[1].Value);
                if (m.Groups[2].Success)
                {
                    var month = Math.Clamp(int.Parse(m.Groups[2].Value), 1, 12);
                    return year + (isEnd ? month : month - 1) / 12f;
                }
                return isEnd ? year + 1 : year;
            }
            var start = Point(parts[0], false);
            if (start is null) return null;
            var openEnd = parts[1].Trim().Length == 0;
            var end = openEnd ? null : Point(parts[1], true);
            if (!openEnd && end is null) return null;
            float? tail = parts.Length == 3 ? Point(parts[2], true) : null;
            if (parts.Length == 3 && tail is null) return null;
            return new Period(start.Value, end, tail);
        }
    }
}
