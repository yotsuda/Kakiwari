using System.Text.RegularExpressions;
using Kakiwari.Language;

namespace Kakiwari;

/// <summary>
/// What the editor does to a <c>colors</c> block: write a preset into it, or, when one color is changed by
/// hand, make the others go with it again. Lines marked <c>@fixed</c> are never touched; they are what the
/// rest is made to go with. Each answer is the block's lines to put in place (first line, line after the last,
/// the new text), or null when there is nothing to change; the editor applies it as an ordinary edit.
/// </summary>
public static class ColorsEditor
{
    /// <param name="Written">The color name the line has in place of a value (`emphasis orange`), kept as written.</param>
    private sealed record Entry(int Line, string Role, Rgb Color, string? Name, bool Fixed, string? Written = null);

    private static readonly Regex ColorsLine = new(@"^(\s*)colors\s*$");
    private static readonly Regex RoleLine = new(@"^(\s+)(\S+)\s+(#[0-9A-Fa-f]{6}|[a-z]+)(\s+@fixed)?\s*$");

    /// <summary>The <c>colors</c> lines of a document, by line number: where the editor offers its presets.</summary>
    public static IReadOnlyList<int> Blocks(string text) =>
        text.Split('\n').Select((l, i) => (l.TrimEnd('\r'), i)).Where(t => ColorsLine.IsMatch(t.Item1)).Select(t => t.i).ToList();

    /// <summary>The <c>colors</c> line whose block holds <paramref name="line"/> (or which is that line).</summary>
    public static int? BlockOf(string text, int line)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        if (line < 0 || line >= lines.Length) return null;
        if (ColorsLine.IsMatch(lines[line])) return line;
        // The line it stands under: the nearest above it that is indented less.
        var indent = Indent(lines[line]);
        for (var i = line - 1; i >= 0; i--)
        {
            if (lines[i].Trim().Length == 0) continue;
            if (Indent(lines[i]) < indent) return ColorsLine.IsMatch(lines[i]) ? i : null;
        }
        return null;
    }

    /// <summary>The preset written into the block: every role it sets, the <c>@fixed</c> lines kept, and the rest made to go with them.</summary>
    public static (int Start, int End, string Text)? Preset(string text, int colorsLine, string preset)
    {
        if (Hues.Get(preset) is not { } hues || Hues.Preset(preset) is not { } lines) return null;
        var (all, indent, start, end) = Read(text, colorsLine);
        var kept = all.Where(e => e.Fixed).ToList();
        var theme = Theme.Get(hues).WithAuthored(kept.Select(e => (e.Role, e.Color, e.Name)).ToList(), kept.Select(e => e.Role).ToHashSet()).Theme;
        var roles = lines.Select(l => l.Role).Concat(kept.Select(e => e.Role)).Distinct().ToList();
        var body = string.Join("\n", roles.Select(role =>
            kept.FirstOrDefault(e => e.Role == role) is { } k ? Format(indent, k, true) : Format(indent, role, theme)));
        return (start, end, body + "\n");
    }

    /// <summary>
    /// The preset the block is, or is nearest (its colors as close as can be to one of the presets): the name,
    /// and whether it is that preset exactly. A block with no colors in it is <paramref name="unwritten"/>: the
    /// palette the deck has without one (its theme's, `paper` for `plain`).
    /// </summary>
    public static (string Name, bool Exact) PresetOf(string text, int colorsLine, string unwritten = "paper")
    {
        var (all, _, start, end) = Read(text, colorsLine);
        var free = all.Where(e => !e.Fixed).ToList();
        if (free.Count == 0) return (unwritten, true);
        // Exactly a preset: the block is what writing that preset into it gives (its fixed lines and all).
        var block = string.Join("\n", text.Split('\n').Skip(start).Take(end - start).Select(l => l.TrimEnd('\r'))) + "\n";
        if (Hues.Names.FirstOrDefault(n => Preset(text, colorsLine, n)?.Text == block) is { } exact) return (exact, true);
        var nearest = Hues.Names.MinBy(n =>
        {
            var lines = Hues.Preset(n)!;
            return free.Sum(e => lines.Where(l => l.Role == e.Role).Select(l => Rgb.Distance(l.Color, e.Color)).DefaultIfEmpty(0).First());
        })!;
        return (nearest, false);
    }

    /// <summary>
    /// The next or previous preset written into the block (Ctrl+Shift+Down/Up on the `colors` line), along
    /// the presets in their order, with ends. A block that has been changed by hand steps to the preset it is
    /// nearest first. The name it steps to and the edit; or, at an end, which end.
    /// </summary>
    public static (string? Name, (int Start, int End, string Text)? Edit, string? End) StepPreset(string text, int colorsLine, int step, string unwritten = "paper")
    {
        var (now, exact) = PresetOf(text, colorsLine, unwritten);
        var names = Hues.Names.ToList();
        var target = exact ? names.IndexOf(now) + Math.Sign(step) : names.IndexOf(now);
        if (target < 0) return (null, null, "first");
        if (target >= names.Count) return (null, null, "last");
        return (names[target], Preset(text, colorsLine, names[target]), null);
    }

    /// <summary>
    /// After the color on <paramref name="changedLine"/> was changed by hand: the block with every other color
    /// not marked <c>@fixed</c> made again to go with it and with the fixed ones (from one of the five, the
    /// others around the wheel; from the background or the text, the surface, subtext and line).
    /// </summary>
    public static (int Start, int End, string Text)? Adjust(string text, int changedLine)
    {
        if (BlockOf(text, changedLine) is not { } colorsLine) return null;
        var (all, indent, start, end) = Read(text, colorsLine);
        if (all.FirstOrDefault(e => e.Line == changedLine) is not { Fixed: false } changed) return null;
        // Text or subtext no ground can make readable (a mid blue on a light deck): the color itself is deepened, in
        // its hue, as little as reads, and the line rewritten; then the rest goes with that.
        if (changed.Role is "text" or "subtext" && Deepened(changed.Color, all) is { } deeper)
        {
            all = all.Select(e => e == changed ? e with { Color = deeper, Written = null } : e).ToList();
            changed = all.First(e => e.Line == changedLine);
        }
        // Where things stand now, every line written; then what the change and the fixed lines say, the rest made again.
        var now = Theme.Get("paper").WithAuthored(all.Select(e => (e.Role, e.Color, e.Name)).ToList(), all.Where(e => e.Fixed || e == changed).Select(e => e.Role).ToHashSet()).Theme;
        // Only the changed color's own group goes with it: a ground changed, the grounds and text are made again
        // and the five stay; one of the five changed, the other four are made again and the grounds stay.
        static bool OfTheSix(string role) => Hues.SlotOf(role) is not null;
        var anchors = all.Where(e => e.Fixed || e == changed || OfTheSix(e.Role) != OfTheSix(changed.Role)).Select(e => (e.Role, e.Color, e.Name)).ToList();
        // The changed color and the fixed ones stay; the rest of the group gives way to them.
        var theme = now.WithAuthored(anchors, all.Where(e => e.Fixed || e == changed).Select(e => e.Role).ToHashSet()).Theme;
        // A ground changed so far that the emphasis no longer stands on it: the emphasis (unless fixed) is
        // deepened in the definition too, so that it reads on every slide.
        var emphasis = all.FirstOrDefault(e => e.Role == "emphasis");
        var redo = emphasis is { Fixed: false } && emphasis != changed && !OfTheSix(changed.Role)
            && (Rgb.Contrast(theme.Accent, theme.Bg) < 3.0 || Rgb.Contrast(theme.OnAccent, theme.Accent) < 4.5);
        var rewrite = new HashSet<string>();
        if (redo) { theme = theme.WithColor("emphasis", Theme.Readable(theme.Accent, theme.Bg))!; rewrite.Add("emphasis"); }
        // Strong words must stand out from the text: the emphasis and the text may not look alike (a blue text and a
        // blue emphasis). Whichever was not changed (and is not fixed) gives way: the text changed, the emphasis
        // trades places with the one of the five farthest from the text; the emphasis changed, the text turns neutral.
        Entry? Line(string role) => all.FirstOrDefault(e => e.Role == role);
        if (Alike(theme.Fg, theme.Accent))
        {
            if (!OfTheSix(changed.Role) && Line("emphasis") is { Fixed: false } && emphasis != changed)
            {
                var other = Hues.SlotNames.Skip(1).Select(Line).OfType<Entry>().Where(e => !e.Fixed)
                    .Select(e => (e.Role, Color: theme.Hues.Area(e.Role)!.Value))
                    .Where(o => !Alike(theme.Fg, Theme.Readable(o.Color, theme.Bg)))
                    .OrderByDescending(o => Rgb.Distance(o.Color, theme.Fg)).FirstOrDefault();
                if (other.Role is not null)
                {
                    var was = theme.Hues.Area("emphasis")!.Value;
                    theme = theme.WithColor("emphasis", Theme.Readable(other.Color, theme.Bg))!.WithColor(other.Role, was)!;
                    rewrite.Add("emphasis");
                    rewrite.Add(other.Role);
                }
            }
            else if (OfTheSix(changed.Role) && Line("text") is { Fixed: false })
            {
                var lightDeck = theme.Bg.Luminance > 0.2;
                theme = theme.WithColor("text", lightDeck ? new Rgb(28, 29, 32) : new Rgb(236, 236, 234))!;
                rewrite.Add("text");
                if (Line("subtext") is { Fixed: false })
                {
                    theme = theme.WithColor("subtext", Hues.SubtextFor(theme.Bg, theme.Bg2, theme.Fg))!;
                    rewrite.Add("subtext");
                }
            }
        }
        // The inverse page's emphasis follows the emphasis and the text: either changed (or given way), it is made again.
        if (Line("inv-emphasis") is { Fixed: false } inv && inv != changed && (changed.Role is "emphasis" or "text" || rewrite.Contains("emphasis") || rewrite.Contains("text")))
        {
            theme = theme.WithColor("inv-emphasis", Theme.Readable(theme.Accent, theme.Fg))!;
            rewrite.Add("inv-emphasis");
        }
        bool Keep(Entry e) => e.Fixed || e == changed || (OfTheSix(e.Role) != OfTheSix(changed.Role) && !rewrite.Contains(e.Role));
        var body = string.Join("\n", all.Select(e => Keep(e) ? Format(indent, e, e.Fixed) : Format(indent, e.Role, theme)));
        var old = string.Join("\n", text.Split('\n').Skip(start).Take(end - start).Select(l => l.TrimEnd('\r')));
        return body == old ? null : (start, end, body + "\n");
    }

    /// <summary>
    /// A text color that cannot read (4.5:1) even on the best ground of its kind (white for dark text, near black
    /// for light), deepened toward that kind's far end until it does; null when it reads, or could with the grounds made for it.
    /// </summary>
    private static Rgb? Deepened(Rgb c, List<Entry> all)
    {
        var bg = all.FirstOrDefault(e => e.Role == "background")?.Color ?? new Rgb(255, 255, 255);
        var lightDeck = bg.Luminance > 0.2;
        var best = lightDeck ? new Rgb(255, 255, 255) : new Rgb(14, 15, 18);
        if (Rgb.Contrast(c, best) >= 4.75) return null;
        var toward = lightDeck ? new Rgb(0, 0, 0) : new Rgb(255, 255, 255);
        // A little past the floor, so that a surface a shade off the background still carries it.
        for (var i = 0; i < 40 && Rgb.Contrast(c, best) < 4.75; i++) c = c.Mix(toward, 0.03);
        return c;
    }

    /// <summary>Two colors a reader would take for the same (a strong word in the emphasis among words in the text).</summary>
    private static bool Alike(Rgb a, Rgb b) => Rgb.Distance(a, b) < 25;

    private static (List<Entry> All, string Indent, int Start, int End) Read(string text, int colorsLine)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var own = Indent(lines[colorsLine]);
        var entries = new List<Entry>();
        var indent = new string(' ', own + 2);
        var end = colorsLine + 1;
        for (var i = colorsLine + 1; i < lines.Length && (lines[i].Trim().Length == 0 ? false : Indent(lines[i]) > own); i++)
        {
            end = i + 1;
            if (RoleLine.Match(lines[i]) is not { Success: true } m) continue;
            var value = m.Groups[3].Value;
            if (!Rgb.TryParse(value, out var rgb) && !Hues.Reference.TryGetValue(value, out rgb)) continue;
            indent = m.Groups[1].Value;
            entries.Add(new Entry(i, m.Groups[2].Value, rgb, null, m.Groups[4].Success, value[0] != '#' ? value : null));
        }
        return (entries, indent, colorsLine + 1, end);
    }

    /// <summary>A line kept as it is: its value as written (a color name stays a name).</summary>
    private static string Format(string indent, Entry e, bool isFixed) =>
        $"{indent}{e.Role} {e.Written ?? e.Color.Hex}{(isFixed ? " @fixed" : "")}";

    /// <summary>A role's line with the color the theme has for it.</summary>
    private static string Format(string indent, string role, Theme theme)
    {
        var slot = Hues.SlotOf(role);
        var slotName = slot is { } s && s < theme.Hues.OrderNames.Count ? theme.Hues.OrderNames[s] : null;
        var color = role switch
        {
            "background" => theme.Bg,
            "surface" => theme.Bg2,
            "text" => theme.Fg,
            "subtext" => theme.Muted,
            "line" => theme.Line,
            "on-emphasis" => theme.OnAccent,
            "inv-emphasis" => theme.InvAccent,
            _ => slotName is not null ? theme.Hues.Area(slotName)!.Value : theme.Accent,
        };
        return $"{indent}{role} {color.Hex}";
    }

    private static int Indent(string line) => line.Length - line.TrimStart(' ').Length;
}
