using Kakiwari.Language;

namespace Kakiwari.Tests;

public class ColorsEditorTests
{
    private const string Deck = "deck d\n  theme plain\n    colors\n      background #FAFAF8\n      surface #EDEDEA\n      text #1C1C1C\n      subtext #555555\n      emphasis #3D7DD8\n      color2 orange @fixed\n      color3 #43A65A\n\nslide text/statement\n  point p\n";

    [Fact]
    public void A_preset_writes_every_role_and_keeps_the_fixed_lines()
    {
        var (start, end, text) = ColorsEditor.Preset(Deck, 2, "ink")!.Value;
        Assert.Equal(3, start);
        Assert.Equal(10, end);
        Assert.Contains("      background #15181D\n", text);
        Assert.Contains("      color2 orange @fixed\n", text);   // kept as written, a name and all
        Assert.Equal(8, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);   // eight colors: background, text and the six
        // What it writes compiles to a clean deck.
        var lines = Deck.Split('\n').ToList();
        lines.RemoveRange(start, end - start);
        lines.Insert(start, text.TrimEnd('\n'));
        Assert.DoesNotContain(Compilation.Create(string.Join("\n", lines)).Diagnostics, d => d.Code is "KW205" or "KW206" or "KW201");
    }

    [Fact]
    public void A_color_changed_by_hand_makes_the_others_go_with_it_but_not_the_fixed_ones()
    {
        // The emphasis changed to a navy: color3 (not fixed) is made again; color2 (fixed) and the grounds stay.
        var changed = Deck.Replace("emphasis #3D7DD8", "emphasis #1B3A6B");
        var (_, _, text) = ColorsEditor.Adjust(changed, 7)!.Value;
        Assert.True(text.Contains("      emphasis #1B3A6B\n"), text);
        Assert.Contains("      color2 orange @fixed\n", text);
        Assert.Contains("      background #FAFAF8\n", text);
        Assert.DoesNotContain("color3 #43A65A", text);

        // The background changed to dark: the text and subtext follow; the six stay.
        var dark = Deck.Replace("background #FAFAF8", "background #102030");
        var (_, _, ground) = ColorsEditor.Adjust(dark, 3)!.Value;
        Assert.DoesNotContain("text #1C1C1C", ground);
        Assert.Contains("color3 #43A65A", ground);

        // A fixed line changed, or a line outside a colors block: nothing to do.
        Assert.Null(ColorsEditor.Adjust(Deck, 8));
        Assert.Null(ColorsEditor.Adjust(Deck, 12));
    }

    [Fact]
    public void A_surface_changed_to_dark_makes_the_grounds_and_text_go_with_it()
    {
        // The report: a dark green surface left the near-black text on it unreadable (2.3:1).
        var preset = "deck d\n  theme plain\n    colors\n      background #F5F2EA\n      surface #E9E3D5\n      text #1F1D1A\n      subtext #5A544B\n      emphasis #C0502A\n\nslide text/statement\n  point p\n";
        var changed = preset.Replace("surface #E9E3D5", "surface #106448");
        var (start, end, block) = ColorsEditor.Adjust(changed, 4)!.Value;
        var lines = changed.Split('\n').ToList();
        lines.RemoveRange(start, end - start);
        lines.Insert(start, block.TrimEnd('\n'));
        var adjusted = Compilation.Create(string.Join("\n", lines));
        Assert.Contains("      surface #106448\n", block);
        Assert.DoesNotContain(adjusted.Diagnostics, d => d.Code == "KW205");
        var t = adjusted.Deck.Theme;
        Assert.True(Rgb.Contrast(t.Fg, t.Bg2) >= 4.5 && Rgb.Contrast(t.Fg, t.Bg) >= 4.5);   // the text reads on both grounds

        // Before the editor has adjusted anything, every color is drawn as written, and what does not read is reported.
        var unadjusted = Compilation.Create(changed);
        Assert.Equal(Rgb.Parse("#106448"), unadjusted.Deck.Theme.Bg2);
        Assert.Contains(unadjusted.Diagnostics, d => d.Code == "KW205");

        // Written by hand alone, the deck makes the same: the surface written, the rest made to read.
        var alone = Compilation.Create("deck d\n  theme plain\n    colors\n      surface #106448\n\nslide text/statement\n  point p\n");
        Assert.DoesNotContain(alone.Diagnostics, d => d.Code == "KW205");
    }

    [Fact]
    public void The_keys_step_through_the_presets_with_ends_from_the_nearest()
    {
        static string Apply(string text, (int Start, int End, string Text) edit)
        {
            var lines = text.Split('\n').ToList();
            lines.RemoveRange(edit.Start, edit.End - edit.Start);
            lines.Insert(edit.Start, edit.Text.TrimEnd('\n'));
            return string.Join("\n", lines);
        }
        var deck = "deck d\n  theme plain\n    colors\n\nslide text/statement\n  point p\n";
        Assert.Equal(("paper", true), ColorsEditor.PresetOf(deck, 2));               // nothing written: paper
        var (name, edit, end) = ColorsEditor.StepPreset(deck, 2, 1);
        Assert.Equal("sakura", name);                                                // alphabetical: after paper
        deck = Apply(deck, edit!.Value);
        Assert.Equal(("sakura", true), ColorsEditor.PresetOf(deck, 2));
        deck = Apply(deck, ColorsEditor.Preset(deck, 2, "field")!.Value);
        Assert.Equal("first", ColorsEditor.StepPreset(Apply(deck, ColorsEditor.Preset(deck, 2, "calm")!.Value), 2, -1).End);
        Assert.Equal("last", ColorsEditor.StepPreset(Apply(deck, ColorsEditor.Preset(deck, 2, "vivid")!.Value), 2, 1).End);
        // Changed by hand: the first step goes to the nearest preset, not past it.
        var touched = deck.Replace("emphasis #2A7A5E", "emphasis #2B7B5F");
        Assert.Equal(("field", false), ColorsEditor.PresetOf(touched, 2));
        Assert.Equal("field", ColorsEditor.StepPreset(touched, 2, 1).Name);
        // A fixed line kept, the steps still go on.
        var kept = deck.Replace("    colors\n", "    colors\n      emphasis #1B3A6B @fixed\n");
        var step1 = ColorsEditor.StepPreset(kept, 2, 1);
        kept = Apply(kept, step1.Edit!.Value);
        Assert.Contains("emphasis #1B3A6B @fixed", kept);
        Assert.Equal((step1.Name!, true), ColorsEditor.PresetOf(kept, 2));
        Assert.NotEqual(step1.Name, ColorsEditor.StepPreset(kept, 2, 1).Name);
    }

    [Fact]
    public void A_text_no_ground_can_carry_is_deepened_in_its_hue_and_the_grounds_kept_plain()
    {
        // The report: vivid, text changed to #1976F1 (4.3:1 even on white). The background was tinted toward it
        // and read worse; now the background stays white, and the text is deepened, still blue, until it reads.
        var deck = "deck d\n  theme plain\n    colors\n\nslide text/statement\n  point p\n";
        var text = Apply(deck, ColorsEditor.Preset(deck, 2, "vivid")!.Value).Replace("text #111418", "text #1976F1");
        var textLine = text.Split('\n').ToList().FindIndex(l => l.Contains("text #1976F1"));
        var adjusted = Apply(text, ColorsEditor.Adjust(text, textLine)!.Value);
        var c = Compilation.Create(adjusted);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW205");
        Assert.Contains("background #FFFFFF", adjusted);
        var fg = c.Deck.Theme.Fg;
        Assert.InRange(fg.ToHsl().H, 205, 225);                     // still the blue chosen
        Assert.True(Rgb.Distance(fg, Rgb.Parse("#1976F1")) < 40);   // deepened only a little
        // The emphasis, as blue as the text, would not stand out: it trades places with the one of the six farthest
        // from the text, and the blue it was stays in the palette.
        var accent = c.Deck.Theme.Accent;
        Assert.True(Rgb.Distance(fg, accent) >= 25);
        Assert.Contains("#2270F0", adjusted);
        Assert.True(Rgb.Contrast(accent, c.Deck.Theme.Bg) >= 3.0);

        // The other way: the emphasis changed to look like the text, the text (not fixed) turns neutral.
        var blueText = adjusted;
        var emphasisLine = blueText.Split('\n').ToList().FindIndex(l => l.TrimStart().StartsWith("emphasis "));
        var sameBlue = string.Join("\n", blueText.Split('\n').Select((l, i) => i == emphasisLine ? "      emphasis #1A6AE0" : l));
        var back = Compilation.Create(Apply(sameBlue, ColorsEditor.Adjust(sameBlue, emphasisLine)!.Value)).Deck.Theme;
        Assert.Equal(Rgb.Parse("#1A6AE0"), back.Accent);
        Assert.True(Rgb.Distance(back.Fg, back.Accent) >= 25 && back.Fg.ToHsl().S < 0.15);   // the text turned neutral
    }

    private static string Apply(string text, (int Start, int End, string Text) edit)
    {
        var lines = text.Split('\n').ToList();
        lines.RemoveRange(edit.Start, edit.End - edit.Start);
        lines.Insert(edit.Start, edit.Text.TrimEnd('\n'));
        return string.Join("\n", lines);
    }

    [Fact]
    public void The_guide_lists_the_presets_as_they_are()
    {
        var guide = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "docs", "GUIDE_FOR_LLM.md"));
        foreach (var name in Hues.Names)
        {
            var row = guide.Split('\n').Single(l => l.StartsWith($"| `{name}`", StringComparison.Ordinal));
            foreach (var (_, color, colorName) in Hues.Preset(name)!)
                Assert.Contains(color.Hex, row);
            // Each of the six answers to the name the guide gives it (a drawing's `purple` is the deck's purple).
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(row, @"(#[0-9A-F]{6}) \((\w+)\)"))
                Assert.Equal(m.Groups[2].Value, Hues.NameOf(Rgb.Parse(m.Groups[1].Value)));
        }
    }

    [Fact]
    public void The_block_a_line_stands_under()
    {
        Assert.Equal([2], ColorsEditor.Blocks(Deck));
        Assert.Equal(2, ColorsEditor.BlockOf(Deck, 6));
        Assert.Null(ColorsEditor.BlockOf(Deck, 12));
    }
}
