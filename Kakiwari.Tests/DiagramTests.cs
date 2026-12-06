using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class DiagramTests
{
    private static Compilation Compile(string text) => Compilation.Create(text);

    [Theory]
    [InlineData("process/cycle")]
    [InlineData("relation/radial")]
    public void Boxes_of_one_height_hold_less_words_in_their_middle(string kind)
    {
        // One stage says much, the others little: every box takes the tallest height, and a short one centers its words.
        var c = Compile($"slide {kind}\n  point p\n  - 分割\n    データを訓練・検証・テストに分ける、長い説明がここに続いて何行にもなる\n  - 訓練\n    短い\n  - 評価\n    短い\n");
        var boxes = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.W > 200 && r.H > 60 && r.Fill != c.Slides[0].Background).ToList();
        var words = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var shortBox = boxes.Single(b => words.Any(t => t.Text == "訓練" && t.X > b.X && t.X < b.X + b.W && t.Baseline > b.Y && t.Baseline < b.Y + b.H));
        var inside = words.Where(t => t.X > shortBox.X && t.X < shortBox.X + shortBox.W && t.Baseline > shortBox.Y && t.Baseline < shortBox.Y + shortBox.H).ToList();
        var above = inside.Min(t => t.Baseline - t.Size * 0.88f) - shortBox.Y;
        var below = shortBox.Y + shortBox.H - inside.Max(t => t.Baseline + t.Size * 0.12f);
        Assert.True(MathF.Abs(above - below) < 12, $"{above} above, {below} below");
    }

    [Fact]
    public void A_timeline_event_s_text_wrapping_in_its_column_is_not_a_line_broken_again()
    {
        static string Event(string time, string text) => $"  - {time}\n    Certificate rotation starts\n{text}";
        var events = string.Concat(Enumerable.Range(0, 6).Select(i => Event($"18:0{i}", "    Automated, as every 30 days, with the full chain\n")));
        var c = Compile($"slide process/timeline\n  point p\n{events}");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW317");
        // A text the author broke in two, each half broken again in the column: that is still said.
        var broken = string.Concat(Enumerable.Range(0, 6).Select(i => Event($"18:0{i}", "    Automated, as every thirty days\n    with the full chain of certificates\n")));
        Assert.Contains(Compile($"slide process/timeline\n  point p\n{broken}").Diagnostics, d => d.Code == "KW317");
    }

    [Fact]
    public void Two_circles_leave_their_gaps_alike_and_the_shared_words_in_the_middle()
    {
        // Across the row: the left edge, the left set's words, the shared words, the right set's words, the right edge.
        var c = Compile("slide relation/venn\n  point p\n  center 汎化誤差\n  - バイアス^2^\n    モデルが単純すぎて、真の関数からずれる\n  - バリアンス\n    データが変わるたびに、予測が大きく揺れる\n");
        var circles = c.Slides[0].Elements.OfType<EllipseElement>().OrderBy(e => e.Cx).ToList();
        var r = circles[0].R;
        var (outerLeft, overlapLeft, overlapRight, outerRight) = (circles[0].Cx - r, circles[1].Cx - r, circles[0].Cx + r, circles[1].Cx + r);
        var fonts = FontSet.Default;
        var words = c.Slides[0].Elements.OfType<TextElement>().Where(t => MathF.Abs(t.Baseline - circles[0].Cy) < r && t.X > outerLeft && t.X < outerRight && t.Text.Trim().Length > 0)
            .Select(t => (t.Text, Left: t.X, Right: t.X + fonts.Measure(t.Face, t.Size, t.Text))).ToList();
        // The shared words, and the sets' words on either side of the middle.
        var middle = (circles[0].Cx + circles[1].Cx) / 2;
        var shared = words.Where(w => w.Text == "汎化誤差").ToList();
        var left = words.Except(shared).Where(w => (w.Left + w.Right) / 2 < middle).ToList();
        var right = words.Except(shared).Where(w => (w.Left + w.Right) / 2 > middle).ToList();
        float[] gaps =
        [
            left.Min(w => w.Left) - outerLeft, shared.Min(w => w.Left) - left.Max(w => w.Right),
            right.Min(w => w.Left) - shared.Max(w => w.Right), outerRight - right.Max(w => w.Right),
        ];
        var all = string.Join(", ", gaps);
        Assert.All(gaps, g => Assert.True(g >= 12, all));
        // A side's two gaps alike (the sides differ by half the difference of the sets' widths).
        Assert.Equal(gaps[0], gaps[1], 2f);
        Assert.Equal(gaps[2], gaps[3], 2f);
        // The shared words in the middle of the overlap, as far from its edges as the wider set's words are from the
        // edge they come near: each edge runs down the middle of the gap it crosses.
        var (inLeft, inRight) = (shared.Min(w => w.Left) - overlapLeft, overlapRight - shared.Max(w => w.Right));
        Assert.Equal(inLeft, inRight, 2f);
        var clear = MathF.Min(overlapLeft - left.Max(w => w.Right), right.Min(w => w.Left) - overlapRight);
        Assert.Equal(inLeft, clear, 4f);
    }

    [Fact]
    public void A_venn_s_shared_part_is_as_small_as_its_words()
    {
        float Spread(string center)
        {
            var c = Compile($"slide relation/venn\n  point p\n  center {center}\n  - A\n  - B\n  - C\n");
            var circles = c.Slides[0].Elements.OfType<EllipseElement>().ToList();
            var (gx, gy) = (circles.Average(e => e.Cx), circles.Average(e => e.Cy));
            // The words stand inside every circle.
            var words = c.Slides[0].Elements.OfType<TextElement>().Where(t => center.StartsWith(t.Text, StringComparison.Ordinal)).ToList();
            foreach (var t in words)
                foreach (var e in circles)
                    Assert.True(MathF.Pow(t.X - e.Cx, 2) + MathF.Pow(t.Baseline - e.Cy, 2) < e.R * e.R, $"{center}: '{t.Text}' outside a circle");
            // In the middle: centered across on the circles' middle.
            var box = c.Slides[0].Elements.OfType<TextBox>().Single(b => b.Lines.Any(l => l.Any(r => center.StartsWith(r.Text.Trim(), StringComparison.Ordinal) && r.Text.Trim().Length > 2)));
            Assert.Equal(gx, box.X + box.W / 2, 2f);
            return MathF.Sqrt(MathF.Pow(circles[1].Cx - gx, 2) + MathF.Pow(circles[1].Cy - gy, 2)) / circles[1].R;
        }
        // A short word lets the circles barely overlap; a long one draws them together.
        var (shortWord, longWords) = (Spread("Ours"), Spread("What all three of them share"));
        Assert.True(longWords < shortWord, $"{longWords} vs {shortWord}");
    }

    [Fact]
    public void A_venn_sets_its_names_smaller_together_before_breaking_one_inside_a_word()
    {
        // The lecture's three sets: バリアンス at the largest size would break as バリア|ンス.
        var c = Compile("deck d\n  theme notebook\n\nslide relation/venn\n  point 誤差は、偏り（バイアス）とばらつき（バリアンス）とノイズの和になる\n  center 汎化誤差\n"
            + "  - バイアス^2^\n    モデルが単純すぎて、真の関数からずれる\n  - バリアンス\n    データが変わるたびに、予測が大きく揺れる\n  - ノイズ σ^2^\n    どんなモデルでも消せない\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code is "KW315" or "KW307");
        var words = c.Slides[0].Elements.OfType<TextElement>().ToList();
        Assert.Contains(words, t => t.Text == "バリアンス");
        var sizes = words.Where(t => t.Text is "バリアンス" or "バイアス" or "ノイズ σ" or "ノイズ").Select(t => t.Size).Distinct();
        Assert.Single(sizes);                                   // the names at one size
        // The top circle's own part is wide: its words take its width, in two lines rather than four.
        Assert.Contains(words, t => t.Text.StartsWith("モデルが単純すぎて", StringComparison.Ordinal));
    }

    [Fact]
    public void A_venn_name_wider_than_its_own_part_is_pointed_out_not_shrunk()
    {
        // The lecture's slide with its kicker: the circles are smaller, and バリアンス, whole at the names' size,
        // is wider than the lower left circle's own part (it touched the circle's edge and the top circle).
        var c = Compile("deck d\n  theme notebook\n\nslide relation/venn\n  kicker ③ バイアスとバリアンス\n  point 誤差は、偏り（バイアス）とばらつき（バリアンス）とノイズの和になる\n  center 汎化誤差\n"
            + "  - バイアス^2^\n    モデルが単純すぎて、真の関数からずれる\n  - バリアンス\n    データが変わるたびに、予測が大きく揺れる\n  - ノイズ σ^2^\n    どんなモデルでも消せない\n");
        var wide = Assert.Single(c.Diagnostics, d => d.Code == "KW307");
        Assert.Contains("wider than this set's own part", wide.Message);
        var names = c.Slides[0].Elements.OfType<TextElement>().Where(t => t.Text is "バリアンス" or "バイアス").Select(t => t.Size).Distinct();
        Assert.Single(names);                                   // still the names' one size
    }

    private const string Tree = """
        slide hierarchy/tree
          point p
          - Root
            weekly
            - Left
              - A
              - B
            - Right
        """;

    [Fact]
    public void Diagrams_sample_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "diagrams.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
    }

    [Fact]
    public void Nodes_nest_by_indentation_and_other_lines_are_text()
    {
        var root = Assert.Single(Compile(Tree).Deck.Slides[0].Items);
        Assert.Equal("Root", root.Head.Plain);
        Assert.Equal("weekly", Assert.Single(root.Text).Plain);
        Assert.Equal(["Left", "Right"], root.Children.Select(c => c.Head.Plain));
        Assert.Equal(["A", "B"], root.Children[0].Children.Select(c => c.Head.Plain));
        Assert.Equal("A", Tree.Substring(root.Children[0].Children[0].Head.Span.Start, 1));
    }

    [Fact]
    public void A_parent_stands_centered_over_its_children()
    {
        var c = Compile(Tree);
        var boxes = c.Slides[0].Elements.OfType<RectElement>().ToList();
        float CenterOf(string label)
        {
            var text = c.Slides[0].Elements.OfType<TextElement>().First(t => t.Text == label);
            var box = boxes.First(b => text.X >= b.X && text.X <= b.X + b.W && text.Baseline >= b.Y && text.Baseline <= b.Y + b.H);
            return box.X + box.W / 2;
        }
        Assert.Equal((CenterOf("A") + CenterOf("B")) / 2, CenterOf("Left"), 1);
        Assert.Equal((CenterOf("Left") + CenterOf("Right")) / 2, CenterOf("Root"), 1);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
    }

    [Fact]
    public void A_crowded_tree_is_reported()
    {
        var leaves = string.Join("\n", Enumerable.Range(1, 12).Select(i => $"    - Leaf {i}"));
        var c = Compile($"slide hierarchy/tree\n  point p\n  - Root\n{leaves}");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void A_tall_tree_overflows_like_anything_else()
    {
        var text = string.Join("\n", Enumerable.Range(0, 6).Select(i => new string(' ', 2 + 2 * i) + $"- Level {i}\n" + new string(' ', 4 + 2 * i) + "a line of text under the label"));
        var c = Compile("slide hierarchy/tree\n  point p\n" + text);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW301");
    }

    [Fact]
    public void Timeline_events_sit_in_order_on_one_line()
    {
        var c = Compile("slide process/timeline\n  point p\n  - 2026\n    Start\n  - 2027\n    Middle\n    more\n  - 2028\n    End");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
        var dots = c.Slides[0].Elements.OfType<EllipseElement>().ToList();
        Assert.Equal(3, dots.Count);
        Assert.Single(dots.Select(d => d.Cy).Distinct());
        Assert.True(dots[0].Cx < dots[1].Cx && dots[1].Cx < dots[2].Cx);
    }

    [Fact]
    public void Cycle_joins_each_stage_to_the_next_with_an_arrow()
    {
        var c = Compile("slide process/cycle\n  point p\n  - One\n  - Two\n  - Three\n  - Four");
        var arrows = c.Slides[0].Elements.OfType<LineElement>().Where(l => l.Arrow).ToList();
        Assert.Equal(4, arrows.Count);
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
    }

    [Fact]
    public void Matrix_quadrants_overflow_at_their_own_edge()
    {
        var fits = Compile("slide relation/matrix\n  point p\n  - A\n  - B\n  - C\n  - D");
        Assert.DoesNotContain(fits.Diagnostics, d => d.Code.StartsWith("KW3", StringComparison.Ordinal));
        var lines = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"    line {i} of a quadrant that says far too much"));
        var full = Compile($"slide relation/matrix\n  point p\n  - A\n{lines}\n  - B\n  - C\n  - D");
        Assert.Contains(full.Diagnostics, d => d.Code == "KW301");
        Assert.Equal(1, Compile("slide relation/matrix\n  point p\n  - A\n  - B\n  - C").Diagnostics.Count(d => d.Code == "KW204"));
    }

    [Fact]
    public void Pyramid_narrows_upward_and_funnel_downward()
    {
        static float TopWidth(Compilation c, int band)
        {
            var p = c.Slides[0].Elements.OfType<PolygonElement>().ElementAt(band).Points;
            return p[1].X - p[0].X;
        }
        var pyramid = Compile("slide hierarchy/pyramid\n  point p\n  - A\n  - B\n  - C");
        var funnel = Compile("slide process/funnel\n  point p\n  - A\n  - B\n  - C");
        Assert.True(TopWidth(pyramid, 0) < TopWidth(pyramid, 2));
        Assert.True(TopWidth(funnel, 0) > TopWidth(funnel, 2));
        var crowded = Compile("slide hierarchy/pyramid\n  point p\n  - A label far too long to sit inside the narrow top band\n  - B");
        Assert.Contains(crowded.Diagnostics, d => d.Code == "KW307");
    }

    [Fact]
    public void Flow_layers_follow_the_arrows_and_cycles_do_not_hang()
    {
        Assert.Equal([0, 1, 2, 1], SlideLayouter.Layers(4, [(0, 1), (1, 2), (0, 3)]));
        // A cycle: the edge that closes it is set aside, the rest still layers.
        Assert.Equal([0, 1, 2], SlideLayouter.Layers(3, [(0, 1), (1, 2), (2, 0)]));
    }

    [Fact]
    public void Flow_draws_forward_edges_left_to_right_and_back_edges_round_the_outside()
    {
        var c = Compile("slide process/flow\n  point p\n  - A #a\n  - B #b\n  - C #c\n  edge a -> b\n  edge b -> c\n  edge c -> a again");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        var boxes = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.Radius >= 10).ToList();   // the nodes, not the label backgrounds
        Assert.True(boxes[0].X < boxes[1].X && boxes[1].X < boxes[2].X);
        var arrows = c.Slides[0].Elements.OfType<LineElement>().Where(l => l.Arrow).ToList();
        Assert.Equal(3, arrows.Count);
        // The edge back to the first box runs below all of them.
        var lowest = c.Slides[0].Elements.OfType<LineElement>().Max(l => MathF.Max(l.Y1, l.Y2));
        Assert.True(lowest > boxes.Max(b => b.Y + b.H));
    }

    [Theory]
    [InlineData("right")]
    [InlineData("down")]
    public void An_edge_that_skips_layers_runs_between_the_boxes_it_passes_not_under_them(string direction)
    {
        var c = Compile($"slide process/flow\n  point p\n  direction {direction}\n  - Intake #a\n  - Review #b\n  - Approve #c\n  - Issue #d\n" +
                        "  edge a -> b\n  edge b -> c\n  edge c -> d\n  edge a -> d urgent\n  edge a -> c");
        var boxes = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.Radius >= 10).ToList();
        var lines = c.Slides[0].Elements.OfType<LineElement>().ToList();
        Assert.Equal(5, lines.Count(l => l.Arrow));
        foreach (var b in boxes)
            Assert.DoesNotContain(lines, l => Through(l, b));
        // A straight run stays on one line: the lanes stand beside the boxes, not between them.
        Assert.Single(boxes.Select(b => MathF.Round(direction == "down" ? b.X + b.W / 2 : b.Y + b.H / 2)).Distinct());

        // Does the segment pass through the box's inside (not merely meet its edge)?
        static bool Through(LineElement l, RectElement b) =>
            MathF.Max(l.X1, l.X2) > b.X + 1 && MathF.Min(l.X1, l.X2) < b.X + b.W - 1 &&
            MathF.Max(l.Y1, l.Y2) > b.Y + 1 && MathF.Min(l.Y1, l.Y2) < b.Y + b.H - 1;
    }

    [Fact]
    public void Lanes_that_meet_end_to_end_in_a_gap_take_tracks_of_their_own()
    {
        // Running down, a -> d and b -> e both pass beside the boxes; in the gap above d one turns in to d
        // and the other turns onto the lane beside d. On one track the two would read as one straight line.
        var c = Compile("slide process/flow\n  point p\n  direction down\n  - A #a\n  - B #b\n  - C #c\n  - D #d\n  - E #e\n" +
                        "  edge a -> b\n  edge b -> c\n  edge c -> d\n  edge a -> d\n  edge d -> e\n  edge b -> e");
        var boxes = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.Radius >= 10).ToList();
        var right = boxes.Max(b => b.X + b.W);
        var beside = c.Slides[0].Elements.OfType<LineElement>().Where(l => l.X1 == l.X2 && l.X1 > right).ToList();
        Assert.True(beside.Count >= 3);
        foreach (var (s, t) in beside.SelectMany((s, i) => beside.Skip(i + 1).Select(t => (s, t))))
            if (MathF.Abs(s.X1 - t.X1) < 1)
                Assert.True(MathF.Min(MathF.Max(s.Y1, s.Y2), MathF.Max(t.Y1, t.Y2)) < MathF.Max(MathF.Min(s.Y1, s.Y2), MathF.Min(t.Y1, t.Y2)) - 4,
                    $"two lines beside the boxes meet at x {s.X1:0}");
    }

    [Fact]
    public void A_long_edge_label_widens_its_own_gap_and_never_starves_the_boxes()
    {
        // Five layers, a fork, one long label, and an edge back from the upper box of the last layer.
        const string flow = """
            slide process/flow
              point p
              - 取締役会で承認 #approve
              - 北米拠点の立ち上げ #launch
              - 四半期レビュー #review
              - 計画どおり #ok
              - 計画を下回る #ng
              - 投資を継続 #continue
              - 配分を国内へ戻す #revert
              edge approve -> launch
              edge launch -> review
              edge review -> ok
              edge review -> ng
              edge ok -> continue
              edge ng -> revert 2 四半期続けて未達なら
              edge continue -> review 次の四半期
            """;
        var c = Compile(flow);
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error || d.Code is "KW307" or "KW315");
        var boxes = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.Radius >= 10).ToList();
        Assert.All(boxes, b => Assert.True(b.W > 180, $"a box {b.W:0} px wide"));
        // The gap the label is on is wider than the others.
        var columns = boxes.Select(b => b.X).Distinct().Order().ToList();
        var gaps = columns.Zip(columns.Skip(1), (a, b) => b - a - boxes[0].W).ToList();
        Assert.Equal(gaps.Max(), gaps[^1], 1);
        Assert.True(gaps[^1] > gaps[0] + 40);
        // The edge back runs above the flow: the box under its start is not crossed.
        var highest = c.Slides[0].Elements.OfType<LineElement>().Min(l => MathF.Min(l.Y1, l.Y2));
        Assert.True(highest < boxes.Min(b => b.Y));
    }

    [Fact]
    public void A_handshake_of_seven_messages_fits_and_a_loop_on_the_last_lifeline_keeps_its_label_inside()
    {
        const string sequence = """
            slide process/sequence
              kicker Mechanism
              point The gateway closed every handshake because our chain was incomplete
              - Checkout service #checkout
              - Sidecar proxy #proxy
              - Card gateway #gateway
              edge checkout -> proxy POST /charge
              edge proxy -> gateway ClientHello
              edge gateway -> proxy ServerHello, asks for a client certificate
              edge proxy -> gateway Leaf certificate only, no intermediate
              edge gateway -> gateway Cannot build a path to a trusted root
              edge gateway -> proxy alert: unknown_ca, connection closed
              edge proxy -> checkout 502 Bad Gateway
            """;
        var c = Compile(sequence);
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        var texts = c.Slides[0].Elements.OfType<TextElement>().ToList();
        var lifeline = texts.First(t => t.Text == "Card gateway");
        var loop = texts.First(t => t.Text.StartsWith("Cannot build", StringComparison.Ordinal));
        // The last participant has no room to its right: the loop's label stands left of its lifeline.
        Assert.True(loop.X < lifeline.X + 40);
        Assert.All(texts, t => Assert.True(t.X < SlideLayouter.Right, $"\"{t.Text}\" starts past the body"));
    }

    [Fact]
    public void Flow_edges_must_name_nodes_that_exist()
    {
        var c = Compile("slide process/flow\n  point p\n  - API #api\n  - DB #db\n  edge api -> dbb\n  edge api db");
        var unknown = Assert.Single(c.Diagnostics, d => d.Code == "KW201");
        Assert.Equal("Did you mean `db`?", unknown.Hint);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW202" && d.Message.Contains("edge"));
        Assert.Contains(Compile("slide process/flow\n  point p\n  - A #a\n  - B #a\n  edge a -> a").Diagnostics, d => d.Code == "KW207");
    }

    [Fact]
    public void A_gantt_draws_a_bar_per_period_and_the_running_ones_in_the_accent()
    {
        var c = Compile("slide process/gantt\n  point p\n  - Old\n    2018 – 2021.9 – 2024\n    archived\n  - New\n    2022 –\n  - Odd\n    sometime");
        var accent = c.Deck.Theme.Accent;
        var bars = c.Slides[0].Elements.OfType<RectElement>().Where(r => r.H == 24).ToList();
        Assert.Equal(2, bars.Count);
        Assert.Single(bars, b => b.Fill == accent);                              // New runs on
        Assert.True(bars[0].X < bars[1].X);                                      // 2018 before 2022
        Assert.Contains(c.Slides[0].Elements, e => e is LineElement { Width: 4 }); // Old's tail
        Assert.Contains(c.Diagnostics, d => d.Code == "KW202" && d.Severity == Severity.Warning);   // Odd has no period
        Assert.Contains(c.Slides[0].Elements, e => e is TextElement t && t.Text == "2021");
    }

    [Fact]
    public void A_flow_without_edges_joins_its_items_in_order()
    {
        var c = Compile("slide process/flow\n  point p\n  - Write the point\n  - Measure\n  - Fix");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity != Severity.Info && d.Code != "KW401");
        Assert.Equal(2, c.Slides[0].Elements.OfType<LineElement>().Count(l => l.Arrow));
    }

    [Fact]
    public void A_word_too_wide_for_its_box_is_reported()
    {
        var nodes = string.Join("\n", Enumerable.Range(1, 7).Select(i => $"  - Supercalifragilistic{i} #n{i}"));
        var edges = string.Join("\n", Enumerable.Range(1, 6).Select(i => $"  edge n{i} -> n{i + 1}"));
        var c = Compile($"slide process/flow\n  point p\n{nodes}\n{edges}");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW315");
    }

    [Fact]
    public void Timeline_needs_two_events()
    {
        var c = Compile("slide process/timeline\n  point p\n  - 2026\n    Only");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW204");
    }
}
