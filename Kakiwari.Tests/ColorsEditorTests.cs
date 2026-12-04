using Kakiwari.Language;

namespace Kakiwari.Tests;

public class ColorsEditorTests
{
    private const string Deck = "deck d\n  colors\n    background #FAFAF8\n    surface #EDEDEA\n    text #1C1C1C\n    subtext #555555\n    emphasis #3D7DD8 blue\n    color2 #F58C2B orange @fixed\n    color3 #43A65A green\n\nslide text/statement\n  point p\n";

    [Fact]
    public void A_preset_writes_every_role_and_keeps_the_fixed_lines()
    {
        var (start, end, text) = ColorsEditor.Preset(Deck, 1, "ink")!.Value;
        Assert.Equal(2, start);
        Assert.Equal(9, end);
        Assert.Contains("    background #15181D\n", text);
        Assert.Contains("    color2 #F58C2B orange @fixed\n", text);
        Assert.Equal(10, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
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
        var changed = Deck.Replace("emphasis #3D7DD8 blue", "emphasis #1B3A6B");
        var (_, _, text) = ColorsEditor.Adjust(changed, 6)!.Value;
        Assert.True(text.Contains("    emphasis #1B3A6B\n"), text);
        Assert.Contains("    color2 #F58C2B orange @fixed\n", text);
        Assert.Contains("    background #FAFAF8\n", text);
        Assert.DoesNotContain("color3 #43A65A", text);

        // The background changed to dark: the text and subtext follow; the six stay.
        var dark = Deck.Replace("background #FAFAF8", "background #102030");
        var (_, _, ground) = ColorsEditor.Adjust(dark, 2)!.Value;
        Assert.DoesNotContain("text #1C1C1C", ground);
        Assert.Contains("color3 #43A65A green", ground);

        // A fixed line changed, or a line outside a colors block: nothing to do.
        Assert.Null(ColorsEditor.Adjust(Deck, 7));
        Assert.Null(ColorsEditor.Adjust(Deck, 11));
    }

    [Fact]
    public void The_guide_lists_the_presets_as_they_are()
    {
        var guide = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "docs", "GUIDE_FOR_LLM.md"));
        foreach (var name in Hues.Names)
        {
            var row = guide.Split('\n').Single(l => l.StartsWith($"| `{name}`", StringComparison.Ordinal));
            foreach (var (_, color, colorName) in Hues.Preset(name)!)
                Assert.Contains(color.Hex + (colorName is null ? "" : " " + colorName), row);
        }
    }

    [Fact]
    public void The_block_a_line_stands_under()
    {
        Assert.Equal([1], ColorsEditor.Blocks(Deck));
        Assert.Equal(1, ColorsEditor.BlockOf(Deck, 5));
        Assert.Null(ColorsEditor.BlockOf(Deck, 11));
    }
}