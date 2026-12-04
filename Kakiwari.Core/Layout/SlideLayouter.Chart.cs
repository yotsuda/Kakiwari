using System.Globalization;
using Kakiwari.Language;

namespace Kakiwari.Layout;

public sealed partial class SlideLayouter
{
    /// <summary>
    /// A chart drawn as plainly as a designer would: light gridlines at round numbers, values written on
    /// the marks instead of read off an axis, one color for the point being made (the categories
    /// marked `@key`, or the first series) and muted tones for the rest, a legend only when there is more than
    /// one series. Labels are measured like all text: a category label that does not fit its slot is reported.
    /// </summary>
    /// <summary>
    /// Gridlines and a table's rules are read against the ground. Where the backdrop draws thin lines across the room a
    /// chart stands in (a notebook's rules), the room is laid in the slide's ground first, so the chart's lines are
    /// never mistaken for the page's.
    /// </summary>
    private void ClearGround(float top)
    {
        var room = (X: AreaLeft, Y: top, W: AreaWidth, H: AreaBottom - top);
        static bool Meets((float X, float Y, float W, float H) a, (float X, float Y, float W, float H) b) =>
            a.X < b.X + b.W && a.X + a.W > b.X && a.Y < b.Y + b.H && a.Y + a.H > b.Y;
        var ruled = _out.Elements.Take(_out.Backdrop).Any(e => (e is LineElement || MathF.Min(e.Box.W, e.Box.H) <= 4) && Meets(e.Box, room));
        if (!ruled) return;
        const float pad = 24;
        _out.Elements.Add(new RectElement(room.X - pad, room.Y - pad / 2, room.W + 2 * pad, room.H + pad, _p.Bg, 12));
    }

    private void Chart(string type)
    {
        var top = Headline();
        var series = _slide.Series.Where(s => s.Points.Count > 0).ToList();
        if (series.Count == 0) return;
        ClearGround(top);
        var unit = _slide.Field("unit")?.Plain.Trim();

        var categories = series.SelectMany(s => s.Points.Select(p => p.Label)).Distinct().ToList();
        // The categories marked `@key` (the point is about them) and `@muted`.
        var keys = series.SelectMany(s => s.Points).Where(p => E(p) == Emphasis.Key).Select(p => p.Label).ToHashSet();
        var muted = series.SelectMany(s => s.Points).Where(p => E(p) == Emphasis.Muted).Select(p => p.Label).ToHashSet();
        var values = series.SelectMany(s => s.Points.Select(p => p.Value)).ToList();
        var (low, high, step) = NiceScale(Math.Min(0, values.Min()), Math.Max(0, values.Max()));
        // The axis needs only the decimals of its step; each value is written as it was given.
        var decimals = Decimals(step);

        // The color of each series: its own `@color`; else, with a series marked `@key`, the accent for it and
        // grey for the rest; else the palette's colors in order.
        var keyedSeries = series.Count > 1 && series.Any(s => SE(s) == Emphasis.Key);
        Rgb SeriesColor(int i) =>
            series[i].Color is { } own ? ColorOf(own, _p.Accent)
            : keyedSeries ? (SE(series[i]) == Emphasis.Key ? _p.Accent : _p.Muted.Mix(_p.Bg, Math.Min(0.6f, 0.3f + 0.12f * i)))
            : SE(series[i]) == Emphasis.Muted ? _p.Muted.Mix(_p.Bg, 0.45f)
            : _p.Hue(i);
        // A mark: its own `@color`, else quiet when other categories are the key, else its series' color.
        // Beside a key, a mark whose color means something keeps it, faded; one without goes grey.
        Rgb MarkColor(int s, string category)
        {
            var own = series[s].Points.FirstOrDefault(p => p.Label == category)?.Color;
            var quiet = muted.Contains(category) || (keys.Count > 0 && !keys.Contains(category));
            return own is not null ? (quiet ? Faded(ColorOf(own, SeriesColor(s))) : ColorOf(own, SeriesColor(s)))
                : quiet ? _p.Muted.Mix(_p.Bg, 0.45f) : SeriesColor(s);
        }

        var y = top;
        if (series.Count > 1) y = Legend(series, SeriesColor, y) + 16;
        var area = (X: AreaLeft, Y: y, W: AreaWidth, H: AreaBottom - y);

        switch (type)
        {
            case "bar": Bars(series, categories, low, high, step, decimals, unit, area, MarkColor); break;
            case "line": Lines(series, categories, low, high, step, decimals, unit, area, SeriesColor, keys); break;
            default: Columns(series, categories, low, high, step, decimals, unit, area, MarkColor); break;
        }
    }

    /// <summary>
    /// Shares of a whole: the slices clockwise from the top in the order written, the one marked `@key` (or,
    /// without one, the first) in the accent color and the rest in fading tints; beside the pie, a
    /// row per slice with its share and its label, measured like any text.
    /// </summary>
    private void Pie()
    {
        var top = Headline();
        var series = _slide.Series.FirstOrDefault(s => s.Points.Any(p => p.Value > 0));
        if (series is null) return;
        if (_slide.Series.Count > 1)
            _out.Diagnostics.Add(Diagnostic.Info("KW211", "A pie shows one series; the others are not shown.", _slide.Series[1].Span,
                "Choose `chart/column` to compare series, or keep one."));
        foreach (var p in series.Points.Where(p => p.Value <= 0))
            _out.Diagnostics.Add(Diagnostic.Warning("KW202", "A slice is a share above zero; this one is left out.", p.Span));
        var points = series.Points.Where(p => p.Value > 0).ToList();
        var total = points.Sum(p => p.Value);
        // Several slices may be the key (the three kinds of routine questions): they share the accent, cut apart
        // by thin lines, and read as one group against the grey rest.
        var anyKey = points.Any(p => E(p) == Emphasis.Key);
        Rgb Color(int i) => E(points[i]) != Emphasis.Key && (anyKey || E(points[i]) == Emphasis.Muted)
                ? (points[i].Color is { } faded ? Faded(ColorOf(faded, _p.Accent)) : _p.Muted.Mix(_p.Bg, Math.Min(0.8f, 0.25f + 0.12f * i) * Fade))
            : points[i].Color is { } own ? ColorOf(own, _p.Accent)
            : E(points[i]) == Emphasis.Key ? _p.Accent
            : _p.Hue(i);

        var height = AreaBottom - top;
        var d = MathF.Min(height, AreaWidth * 0.5f);
        var r = d / 2;
        var cx = AreaLeft + r;
        var cy = top + height / 2;
        var angle = -MathF.PI / 2;
        for (var i = 0; i < points.Count; i++)
        {
            using var part = Part(points[i].Span);
            var sweep = (float)(points[i].Value / total) * 2 * MathF.PI;
            var steps = Math.Max(2, (int)MathF.Ceiling(sweep / (MathF.PI / 90)));
            var outline = new List<(float X, float Y)> { (cx, cy) };
            for (var s = 0; s <= steps; s++)
            {
                var a = angle + sweep * s / steps;
                outline.Add((cx + r * MathF.Cos(a), cy + r * MathF.Sin(a)));
            }
            _out.Elements.Add(new PolygonElement(outline, Color(i)));
            angle += sweep;
        }
        // A thin cut of the background between the slices, so that two tints never run together.
        if (points.Count > 1)
        {
            angle = -MathF.PI / 2;
            foreach (var p in points)
            {
                _out.Elements.Add(new LineElement(cx, cy, cx + r * MathF.Cos(angle), cy + r * MathF.Sin(angle), _p.Bg, 3));
                angle += (float)(p.Value / total) * 2 * MathF.PI;
            }
        }

        var shareStyle = Sub with { Bold = true, Leading = 1.3f };
        var labelStyle = Body;
        var shares = points.Select(p => TextLayout.Typeset(PlainPara($"{Math.Round(p.Value / total * 100):0}%"), shareStyle, float.MaxValue, Wrap.None, fonts)).ToList();
        var shareW = shares.Max(s => s.Width);
        var x = cx + r + 72;
        var labelX = x + 18 + 20 + shareW + 20;
        var labelW = AreaRight - labelX;
        var labels = points.Select(p => TextLayout.Typeset(PlainPara(p.Label), labelStyle, labelW, Wrap.Pretty, fonts)).ToList();
        const float gap = 20;
        var rows = points.Select((_, i) => MathF.Max(shares[i].Height, labels[i].Height)).ToList();
        var y = cy - (rows.Sum() + gap * (rows.Count - 1)) / 2;
        y = MathF.Max(top, y);
        for (var i = 0; i < points.Count; i++)
        {
            using var part = Part(points[i].Span);
            _out.Elements.Add(new RectElement(x, y + (shareStyle.LineHeight - 18) / 2, 18, 18, Color(i), 3));
            Draw(shares[i], x + 38 + shareW - shares[i].Width, y, E(points[i]) == Emphasis.Key ? _p.Accent : _p.Fg, points[i].Span);
            Draw(labels[i], labelX, y + (shareStyle.LineHeight - labelStyle.LineHeight) / 2, _p.Fg, points[i].Span);
            y += rows[i] + gap;
            Check(y - gap, points[i].Span);
        }
    }

    /// <summary>
    /// Columns cut into parts: a series per part, stacked from the axis in the order written, the total
    /// written over each column. The series marked `@key` keeps the accent and the others fade; a value is
    /// written inside its part when the part is tall enough to hold it.
    /// </summary>
    private void Stacked()
    {
        var top = Headline();
        var series = _slide.Series.Where(s => s.Points.Count > 0).ToList();
        if (series.Count == 0) return;
        ClearGround(top);
        var unit = _slide.Field("unit")?.Plain.Trim();
        var categories = series.SelectMany(s => s.Points.Select(p => p.Label)).Distinct().ToList();
        foreach (var p in series.SelectMany(s => s.Points).Where(p => p.Value < 0))
            _out.Diagnostics.Add(Diagnostic.Warning("KW202", "A stacked part is a value above zero; this one is left out.", p.Span));
        double Total(string c) => series.Sum(s => Math.Max(0, s.Points.FirstOrDefault(p => p.Label == c)?.Value ?? 0));
        var (low, high, step) = NiceScale(0, categories.Max(Total));
        var decimals = Decimals(step);

        // A series is a part; which one the point is about is marked on the series itself.
        var keyed = series.Select((it, i) => (it, i)).Where(t => SE(t.it) == Emphasis.Key).Select(t => t.i).ToHashSet();
        Rgb Color(int s) => series[s].Color is { } own ? ColorOf(own, _p.Accent)
            : keyed.Count == 0 ? _p.Hue(s)
            : keyed.Contains(s) ? _p.Accent : _p.Muted.Mix(_p.Bg, Math.Min(0.7f, 0.2f + 0.15f * s));
        // A column (a point) can be the key too, as on `chart/column`: the others then go quiet.
        var keyedColumns = series.SelectMany(s => s.Points).Where(p => E(p) == Emphasis.Key).Select(p => p.Label).ToHashSet();
        Rgb PartColor(int s, DataPoint point) => keyedColumns.Count == 0 ? Color(s)
            : keyedColumns.Contains(point.Label) ? Color(s) : Color(s).Mix(_p.Bg, 0.6f);

        var y = Legend(series, Color, top) + 16;
        var area = (X: AreaLeft, Y: y, W: AreaWidth, H: AreaBottom - y);
        var labelStyle = Small with { Leading = 1.3f };
        var valueStyle = Small with { Bold = true };
        var tickW = Ticks(low, high, step, decimals).Max(t => TextLayout.NaturalWidth(PlainPara(t.Text), Small, fonts));
        var left = area.X + tickW + 20;
        var slot = (area.X + area.W - left) / categories.Count;
        var labels = categories.Select(c => TextLayout.Typeset(PlainPara(c), labelStyle, slot - 12, Wrap.Balance, fonts)).ToList();
        ReportCrowdedLabels(labels, series);
        var labelH = labels.Max(l => l.Height);
        var unitH = unit is null ? 0 : Small.LineHeight + 8;
        var plot = (X: left, Y: area.Y + unitH + valueStyle.LineHeight, W: area.X + area.W - left, H: area.H - unitH - valueStyle.LineHeight - labelH - 16);
        if (plot.H < 120) { Overflow(120 - plot.H, _slide.HeaderSpan); return; }
        float Y(double v) => plot.Y + plot.H - (float)((v - low) / (high - low)) * plot.H;
        GridAndUnit(low, high, step, decimals, unit, area, plot, horizontal: true, Y);

        var barW = slot * 0.56f;
        var places = series.SelectMany(s => s.Points).Select(p => p.Decimals).DefaultIfEmpty(0).Max();
        var bases = new double[categories.Count];
        for (var s = 0; s < series.Count; s++)
        {
            using var part = Part(series[s].Span);
            for (var c = 0; c < categories.Count; c++)
            {
                if (series[s].Points.FirstOrDefault(p => p.Label == categories[c]) is not { Value: > 0 } point) continue;
                var x = plot.X + c * slot + (slot - barW) / 2;
                var (y1, y2) = (Y(bases[c] + point.Value), Y(bases[c]));
                // A hairline of the background between parts, so that two tints never run together.
                _out.Elements.Add(new RectElement(x, y1, barW, MathF.Max(1, y2 - y1 - 2), PartColor(s, point)));
                var value = TextLayout.Typeset(PlainPara(ValueText(point)), valueStyle, barW, Wrap.None, fonts);
                if (y2 - y1 > value.Height + 8)
                    Draw(value, x + barW / 2 - value.Width / 2, (y1 + y2) / 2 - value.Height / 2, (Rgb.Contrast(PartColor(s, point), _p.Fg) >= Rgb.Contrast(PartColor(s, point), _p.Bg) ? _p.Fg : _p.Bg), point.Span);
                Region(point.Span, x, y1, barW, y2 - y1);
                bases[c] += point.Value;
                // The total over the column comes in with its last part.
                if (series.Skip(s + 1).All(n => n.Points.FirstOrDefault(p => p.Label == categories[c]) is not { Value: > 0 }))
                {
                    var total = TextLayout.Typeset(PlainPara(bases[c].ToString(places > 0 ? "#,0." + new string('0', places) : "#,0", CultureInfo.InvariantCulture)), valueStyle, slot, Wrap.None, fonts);
                    Draw(total, x + barW / 2 - total.Width / 2, y1 - total.Height - 4, _p.Fg, null);
                }
            }
        }
        for (var c = 0; c < categories.Count; c++)
            Draw(labels[c], plot.X + c * slot + 6, plot.Y + plot.H + 12, _p.Muted, null, centerIn: slot - 12);
        _out.Elements.Add(new LineElement(plot.X, Y(0), plot.X + plot.W, Y(0), _p.Fg, 2));
        Check(plot.Y + plot.H + 12 + labelH, _slide.Series[0].Span);
    }

    /// <summary>
    /// A total built step by step: each part a column floating from where the one before ended (up for a
    /// value above zero, down for one below), joined by a thin rule at that level, then the total from the
    /// axis. Parts are in the accent's tint, the one marked `@key` and the total in the accent.
    /// </summary>
    private void Waterfall()
    {
        var top = Headline();
        var points = _slide.Series.FirstOrDefault()?.Points.ToList() ?? [];
        if (points.Count == 0) return;
        ClearGround(top);
        if (_slide.Series.Count > 1)
            _out.Diagnostics.Add(Diagnostic.Info("KW211", "A waterfall shows one series; the others are not shown.", _slide.Series[1].Span,
                "Choose `chart/stacked` to show several."));
        var unit = _slide.Field("unit")?.Plain.Trim();
        var totalField = _slide.Field("total")?.Plain.Trim();
        var totalLabel = totalField is "none" ? null : totalField is { Length: > 0 } t ? t : deck.Lang == "ja" ? "合計" : "Total";

        var running = new List<(double From, double To)>();
        double sum = 0;
        foreach (var p in points) { running.Add((sum, sum + p.Value)); sum += p.Value; }
        var levels = running.SelectMany(r => new[] { r.From, r.To }).Append(0).ToList();
        var (low, high, step) = NiceScale(levels.Min(), levels.Max());
        var decimals = Decimals(step);

        var categories = points.Select(p => p.Label).ToList();
        if (totalLabel is not null) categories.Add(totalLabel);
        var anyKey = points.Any(p => E(p) == Emphasis.Key);
        Rgb Color(DataPoint p) => E(p) == Emphasis.Key ? _p.Accent
            : E(p) == Emphasis.Muted || anyKey || p.Value < 0 ? _p.Muted.Mix(_p.Bg, 0.45f)
            : _p.Accent.Mix(_p.Bg, 0.45f);

        var area = (X: AreaLeft, Y: top, W: AreaWidth, H: AreaBottom - top);
        var labelStyle = Small with { Leading = 1.3f };
        var valueStyle = Small with { Bold = true };
        var tickW = Ticks(low, high, step, decimals).Max(tk => TextLayout.NaturalWidth(PlainPara(tk.Text), Small, fonts));
        var left = area.X + tickW + 20;
        var slot = (area.X + area.W - left) / categories.Count;
        var labels = categories.Select(c => TextLayout.Typeset(PlainPara(c), labelStyle, slot - 12, Wrap.Balance, fonts)).ToList();
        ReportCrowdedLabels(labels, _slide.Series);
        var labelH = labels.Max(l => l.Height);
        var unitH = unit is null ? 0 : Small.LineHeight + 8;
        var calloutW = MathF.Min(MathF.Max(slot * 1.6f, 260), 440);
        var calloutH = CalloutRoom(_slide.Series.Take(1).ToList(), calloutW);
        var plot = (X: left, Y: area.Y + unitH + valueStyle.LineHeight + calloutH, W: area.X + area.W - left, H: area.H - unitH - valueStyle.LineHeight - calloutH - labelH - 16);
        if (plot.H < 120) { Overflow(120 - plot.H, _slide.HeaderSpan); return; }
        float Y(double v) => plot.Y + plot.H - (float)((v - low) / (high - low)) * plot.H;
        GridAndUnit(low, high, step, decimals, unit, area, plot, horizontal: true, Y);

        var barW = slot * 0.62f;
        float X(int c) => plot.X + c * slot + (slot - barW) / 2;
        for (var i = 0; i < points.Count; i++)
        {
            var p = points[i];
            using var part = Part(p.Span);
            var (y1, y2) = (Y(Math.Max(running[i].From, running[i].To)), Y(Math.Min(running[i].From, running[i].To)));
            _out.Elements.Add(new RectElement(X(i), y1, barW, MathF.Max(1, y2 - y1), Color(p)));
            var value = TextLayout.Typeset(PlainPara((p.Value > 0 && i > 0 ? "+" : "") + ValueText(p)), valueStyle, slot, Wrap.None, fonts);
            Draw(value, X(i) + barW / 2 - value.Width / 2, y1 - value.Height - 4, _p.Fg, p.Span);
            if (p.Callout is not null) DrawCallout(p, calloutW, X(i) + barW / 2, y1 - valueStyle.LineHeight - 12);
            Region(p.Span, X(i), y1, barW, y2 - y1);
            // The rule to the next column, at the level this one ends.
            var next = i + 1 < categories.Count ? X(i + 1) : -1;
            if (next >= 0) _out.Elements.Add(new LineElement(X(i) + barW, Y(running[i].To), next, Y(running[i].To), _p.Muted, 2));

            // The total comes in with the last part.
            if (i == points.Count - 1 && totalLabel is not null)
            {
                var c = categories.Count - 1;
                var (t1, t2) = (Y(Math.Max(0, sum)), Y(Math.Min(0, sum)));
                _out.Elements.Add(new RectElement(X(c), t1, barW, MathF.Max(1, t2 - t1), anyKey ? _p.Fg.Mix(_p.Bg, 0.4f) : _p.Accent));
                var places = points.Max(q => q.Decimals);
                var total = TextLayout.Typeset(PlainPara(sum.ToString(places > 0 ? "#,0." + new string('0', places) : "#,0", CultureInfo.InvariantCulture)), valueStyle, slot, Wrap.None, fonts);
                Draw(total, X(c) + barW / 2 - total.Width / 2, t1 - total.Height - 4, _p.Fg, _slide.Field("total")?.Span);
            }
        }
        for (var c = 0; c < categories.Count; c++)
            Draw(labels[c], plot.X + c * slot + 6, plot.Y + plot.H + 12, _p.Muted, null, centerIn: slot - 12);
        _out.Elements.Add(new LineElement(plot.X, Y(0), plot.X + plot.W, Y(0), _p.Fg, 2));
        Check(plot.Y + plot.H + 12 + labelH, _slide.Series[0].Span);
    }

    private float Legend(List<Series> series, Func<int, Rgb> color, float y)
    {
        var x = AreaLeft;
        for (var i = 0; i < series.Count; i++)
        {
            var name = TextLayout.Typeset(series[i].Name, Small, AreaWidth, Wrap.None, fonts);
            _out.Elements.Add(new RectElement(x, y + (Small.LineHeight - 18) / 2, 18, 18, color(i), 3));
            Draw(name, x + 28, y, _p.Fg, series[i].Name.Span);
            x += 28 + name.Width + 40;
        }
        return y + Small.LineHeight;
    }

    private void Columns(List<Series> series, List<string> categories, double low, double high, double step, int decimals,
        string? unit, (float X, float Y, float W, float H) area, Func<int, string, Rgb> color)
    {
        var labelStyle = Small with { Leading = 1.3f };
        var valueStyle = Small with { Bold = true };
        var tickW = Ticks(low, high, step, decimals).Max(t => TextLayout.NaturalWidth(PlainPara(t.Text), Small, fonts));
        var left = area.X + tickW + 20;
        var slot = (area.X + area.W - left) / categories.Count;

        var labels = categories.Select(c => TextLayout.Typeset(PlainPara(c), labelStyle, slot - 12, Wrap.Balance, fonts)).ToList();
        ReportCrowdedLabels(labels, series);
        var labelH = labels.Max(l => l.Height);
        var unitH = unit is null ? 0 : Small.LineHeight + 8;
        var calloutW = MathF.Min(MathF.Max(slot * 1.6f, 260), 440);
        var calloutH = CalloutRoom(series, calloutW);
        var plot = (X: left, Y: area.Y + unitH + valueStyle.LineHeight + calloutH, W: area.X + area.W - left, H: area.H - unitH - valueStyle.LineHeight - calloutH - labelH - 16);
        if (plot.H < 120) { Overflow(120 - plot.H, _slide.HeaderSpan); return; }

        float Y(double v) => plot.Y + plot.H - (float)((v - low) / (high - low)) * plot.H;
        GridAndUnit(low, high, step, decimals, unit, area, plot, horizontal: true, Y);

        var group = slot * (series.Count == 1 ? 0.62f : 0.8f);
        var barW = group / series.Count;
        var showValues = series.Count * categories.Count <= 24;
        for (var c = 0; c < categories.Count; c++)
        {
            var x0 = plot.X + c * slot + (slot - group) / 2;
            for (var s = 0; s < series.Count; s++)
            {
                if (series[s].Points.FirstOrDefault(p => p.Label == categories[c]) is not { } point) continue;
                using var part = Part(point.Span);
                var (y1, y2) = (Y(Math.Max(0, point.Value)), Y(Math.Min(0, point.Value)));
                var x = x0 + s * barW;
                _out.Elements.Add(new RectElement(x + 2, y1, barW - 4, MathF.Max(1, y2 - y1), color(s, categories[c])));
                if (showValues)
                {
                    var value = TextLayout.Typeset(PlainPara(ValueText(point)), valueStyle, slot, Wrap.None, fonts);
                    var vy = point.Value >= 0 ? y1 - value.Height - 4 : y2 + 4;
                    Draw(value, x + barW / 2 - value.Width / 2, vy, _p.Fg, point.Span);
                }
                if (point.Callout is not null)
                    DrawCallout(point, calloutW, x + barW / 2, (showValues && point.Value >= 0 ? y1 - valueStyle.LineHeight - 4 : y1) - 8);
                Region(point.Span, x, y1, barW, y2 - y1);
            }
            Draw(labels[c], plot.X + c * slot + 6, plot.Y + plot.H + 12, _p.Muted, null, centerIn: slot - 12);
        }
        _out.Elements.Add(new LineElement(plot.X, Y(0), plot.X + plot.W, Y(0), _p.Fg, 2));
        Check(plot.Y + plot.H + 12 + labelH, _slide.Series[0].Span);
    }

    private void Bars(List<Series> series, List<string> categories, double low, double high, double step, int decimals,
        string? unit, (float X, float Y, float W, float H) area, Func<int, string, Rgb> color)
    {
        var labelStyle = Small with { Leading = 1.3f };
        var valueStyle = Small with { Bold = true };
        var labelW = MathF.Min(area.W * 0.3f, categories.Max(c => TextLayout.NaturalWidth(PlainPara(c), labelStyle, fonts)) + 8);
        var valueW = series.SelectMany(s => s.Points).Max(v => TextLayout.NaturalWidth(PlainPara(ValueText(v)), valueStyle, fonts)) + 16;
        var unitH = unit is null ? 0 : Small.LineHeight + 8;
        // Callouts stand to the right of the values, in a column of their own.
        var calloutW = series.Any(s => s.Points.Any(p => p.Callout is not null)) ? MathF.Min(area.W * 0.26f, 420) : 0;
        var plot = (X: area.X + labelW + 20, Y: area.Y + unitH, W: area.W - labelW - 20 - valueW - (calloutW > 0 ? calloutW + 16 : 0), H: area.H - unitH - Small.LineHeight - 12);
        var row = plot.H / categories.Count;
        var minRow = Small.LineHeight * series.Count * 0.9f;
        if (row < minRow) Overflow((minRow - row) * categories.Count, _slide.Series[0].Span);
        row = MathF.Min(row, 120);
        // A few bars do not fill the body: the chart, its unit and its axis stand in the middle of it.
        var spare = plot.H - row * categories.Count;
        plot.H = row * categories.Count;
        if (spare > 0)
        {
            plot.Y += spare / 2;
            area.Y += spare / 2;
        }

        float X(double v) => plot.X + (float)((v - low) / (high - low)) * plot.W;
        GridAndUnit(low, high, step, decimals, unit, area, plot, horizontal: false, X);

        var group = row * 0.7f;
        var barH = group / series.Count;
        for (var c = 0; c < categories.Count; c++)
        {
            var y0 = plot.Y + c * row + (row - group) / 2;
            var label = TextLayout.Typeset(PlainPara(categories[c]), labelStyle, labelW, Wrap.Balance, fonts);
            ReportCrowdedLabels([label], series);
            Draw(label, area.X + labelW - label.Width, plot.Y + c * row + row / 2 - label.Height / 2, _p.Muted, null);
            for (var s = 0; s < series.Count; s++)
            {
                if (series[s].Points.FirstOrDefault(p => p.Label == categories[c]) is not { } point) continue;
                using var part = Part(point.Span);
                var (x1, x2) = (X(Math.Min(0, point.Value)), X(Math.Max(0, point.Value)));
                var y = y0 + s * barH;
                _out.Elements.Add(new RectElement(x1, y + 2, MathF.Max(1, x2 - x1), barH - 4, color(s, categories[c])));
                var value = TextLayout.Typeset(PlainPara(ValueText(point)), valueStyle, valueW, Wrap.None, fonts);
                Draw(value, x2 + 8, y + barH / 2 - value.Height / 2, _p.Fg, point.Span);
                if (point.Callout is not null)
                {
                    var note = TextLayout.Typeset(PlainPara(point.Callout), Small with { Leading = 1.3f }, calloutW, Wrap.Pretty, fonts);
                    Draw(note, x2 + 8 + value.Width + 24, y + barH / 2 - note.Height / 2, _p.Fg, point.Span);
                }
                Region(point.Span, x1, y, x2 - x1, barH);
            }
        }
        _out.Elements.Add(new LineElement(X(0), plot.Y, X(0), plot.Y + plot.H, _p.Fg, 2));
    }

    private void Lines(List<Series> series, List<string> categories, double low, double high, double step, int decimals,
        string? unit, (float X, float Y, float W, float H) area, Func<int, Rgb> color, IReadOnlySet<string> keys)
    {
        var labelStyle = Small with { Leading = 1.3f };
        var valueStyle = Small with { Bold = true };
        var tickW = Ticks(low, high, step, decimals).Max(t => TextLayout.NaturalWidth(PlainPara(t.Text), Small, fonts));
        var left = area.X + tickW + 20;
        var lastW = series.SelectMany(s => s.Points).Max(v => TextLayout.NaturalWidth(PlainPara(ValueText(v)), valueStyle, fonts));
        var right = area.X + area.W - lastW - 16;
        var slot = (right - left) / categories.Count;
        var labels = categories.Select(c => TextLayout.Typeset(PlainPara(c), labelStyle, slot - 8, Wrap.Balance, fonts)).ToList();
        ReportCrowdedLabels(labels, series);
        var labelH = labels.Max(l => l.Height);
        var unitH = unit is null ? 0 : Small.LineHeight + 8;
        var calloutW = MathF.Min(MathF.Max(slot * 1.6f, 260), 440);
        var calloutH = CalloutRoom(series, calloutW);
        var plot = (X: left, Y: area.Y + unitH + valueStyle.LineHeight + calloutH, W: right - left, H: area.H - unitH - valueStyle.LineHeight - calloutH - labelH - 16);
        if (plot.H < 120) { Overflow(120 - plot.H, _slide.HeaderSpan); return; }

        float Y(double v) => plot.Y + plot.H - (float)((v - low) / (high - low)) * plot.H;
        float Xc(int c) => plot.X + c * slot + slot / 2;
        GridAndUnit(low, high, step, decimals, unit, area, plot, horizontal: true, Y);
        if (low < 0) _out.Elements.Add(new LineElement(plot.X, Y(0), plot.X + plot.W, Y(0), _p.Fg, 2));

        // The muted series first, so the one in the accent color is drawn over them.
        foreach (var s in Enumerable.Range(0, series.Count).Reverse())
        {
            var points = categories.SelectMany((c, i) => series[s].Points.Where(p => p.Label == c).Take(1).Select(p => (i, p))).ToList();
            // Each stretch of the line comes in with the point it leads to, so a built line grows point by point.
            for (var k = 0; k + 1 < points.Count; k++)
            {
                using var part = Part(points[k + 1].p.Span);
                _out.Elements.Add(new LineElement(Xc(points[k].i), Y(points[k].p.Value), Xc(points[k + 1].i), Y(points[k + 1].p.Value), color(s), s == 0 ? 5 : 4));
            }
            foreach (var (i, p) in points)
            {
                using var part = Part(p.Span);
                _out.Elements.Add(new EllipseElement(Xc(i), Y(p.Value), s == 0 ? 8 : 6, color(s)));
                Region(p.Span, Xc(i) - 8, Y(p.Value) - 8, 16, 16);
            }
            // Values only where they matter: the last point, and the ones marked `@key`.
            foreach (var (i, p) in points.Where(t => t.i == points[^1].i || keys.Contains(categories[t.i])))
            {
                using var part = Part(p.Span);
                var value = TextLayout.Typeset(PlainPara(ValueText(p)), valueStyle, 300, Wrap.None, fonts);
                var last = i == points[^1].i;
                var (vx, vy) = last ? (Xc(i) + 14, Y(p.Value) - value.Height / 2) : (Xc(i) - value.Width / 2, Y(p.Value) - value.Height - 12);
                Draw(value, vx, vy, s == 0 ? _p.Fg : _p.Muted, p.Span);
            }
            foreach (var (i, p) in points.Where(t => t.p.Callout is not null))
            {
                using var part = Part(p.Span);
                var labelled = i == points[^1].i ? 0 : keys.Contains(categories[i]) ? valueStyle.LineHeight + 12 : 0;
                DrawCallout(p, calloutW, Xc(i), Y(p.Value) - 14 - labelled);
            }
        }
        for (var c = 0; c < categories.Count; c++)
            Draw(labels[c], plot.X + c * slot + 4, plot.Y + plot.H + 12, _p.Muted, null, centerIn: slot - 8);
        Check(plot.Y + plot.H + 12 + labelH, _slide.Series[0].Span);
    }

    /// <summary>Gridlines at each tick (light), their numbers, and the unit over the axis.</summary>
    private void GridAndUnit(double low, double high, double step, int decimals, string? unit, (float X, float Y, float W, float H) area,
        (float X, float Y, float W, float H) plot, bool horizontal, Func<double, float> at)
    {
        if (unit is not null)
        {
            var u = TextLayout.Typeset(PlainPara(unit), Small, area.W, Wrap.None, fonts);
            Draw(u, horizontal ? area.X : plot.X, area.Y, _p.Muted, _slide.Field("unit")!.Span);
        }
        foreach (var (v, text) in Ticks(low, high, step, decimals))
        {
            var p = at(v);
            var label = TextLayout.Typeset(PlainPara(text), Small, 400, Wrap.None, fonts);
            if (horizontal)
            {
                if (v != 0) _out.Elements.Add(new LineElement(plot.X, p, plot.X + plot.W, p, _p.Line, 1));
                Draw(label, plot.X - 20 - label.Width, p - Small.LineHeight / 2, _p.Muted, null);
            }
            else
            {
                if (v != 0) _out.Elements.Add(new LineElement(p, plot.Y, p, plot.Y + plot.H, _p.Line, 1));
                Draw(label, p - label.Width / 2, plot.Y + plot.H + 8, _p.Muted, null);
            }
        }
    }

    private void ReportCrowdedLabels(List<TextBlock> labels, List<Series> series)
    {
        if (labels.Any(l => l.Lines.Count > 2 || l.Broken))
        {
            _out.Diagnostics.Add(Diagnostic.Warning("KW307", "Category labels do not fit under their marks.", series[0].Span,
                "Shorten the labels, use fewer categories, or `type bar` (horizontal bars give labels room)."));
        }
    }

    /// <summary>An axis from <paramref name="low"/> to <paramref name="high"/> in round steps of 1, 2 or 5 × 10ⁿ, about five of them.</summary>
    internal static (double Low, double High, double Step) NiceScale(double low, double high)
    {
        if (high - low < 1e-9) high = low + 1;
        var raw = (high - low) / 5;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * magnitude).First(s => s >= raw);
        return (Math.Floor(low / step) * step, Math.Ceiling(high / step) * step, step);
    }

    private static IEnumerable<(double Value, string Text)> Ticks(double low, double high, double step, int decimals)
    {
        for (var v = low; v <= high + step / 1000; v += step)
        {
            var rounded = Math.Round(v, 10);
            yield return (rounded, Format(rounded, decimals));
        }
    }

    /// <summary>As many decimals as the axis step needs (2.5 needs one), and no more.</summary>
    private static int Decimals(double step) =>
        Math.Min(3, Math.Round(step, 3).ToString(CultureInfo.InvariantCulture).Split('.') is [_, var d] ? d.Length : 0);

    /// <summary>A point's `@callout`, set in small type, balanced over at most <paramref name="width"/>.</summary>
    private TextBlock CalloutBlock(DataPoint p, float width) =>
        TextLayout.Typeset(PlainPara(p.Callout!), Small with { Leading = 1.3f }, width, Wrap.Balance, fonts);

    /// <summary>The room above a plot that callouts set over its tallest marks need (0: none).</summary>
    private float CalloutRoom(List<Series> series, float width) =>
        series.SelectMany(s => s.Points).Where(p => p.Callout is not null).Select(p => CalloutBlock(p, width).Height + 10).DefaultIfEmpty(0).Max();

    /// <summary>A callout centered over a point, its last line just above <paramref name="bottom"/>, kept inside the slide's area.</summary>
    private void DrawCallout(DataPoint p, float width, float cx, float bottom)
    {
        var block = CalloutBlock(p, width);
        var x = Math.Clamp(cx - block.Width / 2, AreaLeft, AreaRight - block.Width);
        Draw(block, x, bottom - block.Height, _p.Fg, p.Span, centerIn: block.Width);
    }

    /// <summary>A value as written: as many decimals as it was written with (343, 7.8, 2.0), not as many as the most precise one.</summary>
    private static string ValueText(DataPoint p) =>
        p.Value.ToString(p.Decimals > 0 ? "#,0." + new string('0', Math.Min(p.Decimals, 6)) : "#,0", CultureInfo.InvariantCulture);

    private static string Format(double v, int decimals) => v.ToString("#,0." + new string('0', decimals), CultureInfo.InvariantCulture).TrimEnd('.');

    private static Para PlainPara(string text) => new([new Inline(text, InlineStyle.None)], default);
}
