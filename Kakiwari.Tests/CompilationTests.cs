using Kakiwari.Language;
using Kakiwari.Layout;

namespace Kakiwari.Tests;

public class CompilationTests
{
    private static Compilation Compile(string text) => Compilation.Create(text);

    private static string Codes(Compilation c) => string.Join(" ", c.Diagnostics.Select(d => d.Code));

    [Fact]
    public void Sample_deck_is_clean()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "kakiwari.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        Assert.Empty(c.Diagnostics.Where(d => d.Severity != Severity.Info));
        Assert.Equal(12, c.Slides.Count);
    }

    [Fact]
    public void Unknown_words_get_a_suggestion()
    {
        var c = Compile("deck x\n  goal g\n  audience a\n\nslide cardz\n  point p\n\nslide text/statement\n  piont p");
        var kind = c.Diagnostics.First(d => d.Message.Contains("cardz"));
        Assert.Equal("Did you mean `list/cards`?", kind.Hint);
        var field = c.Diagnostics.First(d => d.Message.Contains("piont"));
        Assert.Equal("Did you mean `point`?", field.Hint);
        Assert.Contains("KW202", Codes(c)); // the statement still has no point
    }

    [Fact]
    public void Item_counts_are_checked()
    {
        var c = Compile("slide list/cards\n  point p\n  - only one");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW204" && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Overflow_is_measured_and_points_at_the_block()
    {
        var body = string.Join("\n", Enumerable.Range(1, 14).Select(i => $"    これは {i} 行目の、かなり長い説明の文です。読み手はここまで読みません。"));
        var text = $"slide list/cards\n  point あふれる\n  - 一\n{body}\n  - 二\n    短い";
        var c = Compile(text);
        var overflow = Assert.Single(c.Diagnostics, d => d.Code == "KW301");
        Assert.Equal(Severity.Error, overflow.Severity);
        Assert.InRange(overflow.Span.Start, text.IndexOf("- 一", StringComparison.Ordinal), text.IndexOf("- 二", StringComparison.Ordinal));
    }

    [Fact]
    public void Short_text_fits()
    {
        var c = Compile("slide list/cards\n  point fits\n  - a\n    one line\n  - b\n    another");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code == "KW301");
    }

    [Fact]
    public void Long_headline_is_flagged()
    {
        var c = Compile("slide text/plain\n  point " + string.Concat(Enumerable.Repeat("とても長い見出しの文が続いていく、", 8)) + "\n  - a\n  - b");
        Assert.Contains(c.Diagnostics, d => d.Code == "KW311");
    }

    [Fact]
    public void Wide_code_line_is_flagged_on_its_line()
    {
        var c = Compile("slide text/code\n  point p\n  ```\n  short\n  " + new string('x', 140) + "\n  ```");
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW302");
        Assert.Equal(4, c.Tree.Text.GetLinePosition(d.Span.Start).Line);
    }

    [Fact]
    public void Poor_accent_contrast_is_flagged()
    {
        var c = Compile("deck d\n  theme plain\n    colors\n      background #FFFFFF @fixed\n      text #F0E8D0 @fixed\n\nslide text/statement\n  point p");   // both fixed: kept, so reported
        Assert.Contains(c.Diagnostics, d => d.Code == "KW205");
    }

    [Fact]
    public void Three_slides_of_one_kind_in_a_row_are_reported_once()
    {
        var cards = "slide list/cards\n  point p\n  - a\n  - b\n\n";
        var c = Compile(string.Concat(Enumerable.Repeat(cards, 4)) + "slide text/statement\n  point s\n");
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW405");
        Assert.Contains("1–3", d.Message);
        Assert.DoesNotContain(Compile(cards + cards + "slide text/statement\n  point s\n\n" + cards).Diagnostics, d => d.Code == "KW405");
    }

    [Fact]
    public void A_long_section_is_pointed_out()
    {
        var slides = string.Concat(Enumerable.Range(1, 7).Select(i => $"slide text/statement\n  point p{i}\n\n"));
        var c = Compile("section Long\n  story s\n\n" + slides);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW406");
    }

    [Fact]
    public void Built_in_palettes_meet_contrast()
    {
        foreach (var name in Hues.Names)
        {
            var t = Theme.Get(name);
            Assert.True(Rgb.Contrast(t.Fg, t.Bg) >= 4.5, name + " fg");
            Assert.True(Rgb.Contrast(t.Fg, t.Bg2) >= 4.5, name + " fg/bg2");
            Assert.True(Rgb.Contrast(t.Muted, t.Bg) >= 4.5, name + " muted");
            Assert.True(Rgb.Contrast(t.Muted, t.Bg2) >= 4.5, name + " muted/bg2");
            Assert.True(Rgb.Contrast(t.Accent, t.Bg) >= 3.0, $"{name} accent {t.Accent} on {t.Bg}: {Rgb.Contrast(t.Accent, t.Bg):0.00}");
            Assert.True(Rgb.Contrast(t.OnAccent, t.Accent) >= 4.5, name + " on accent");
        }
    }

    [Fact]
    public void Editing_one_slide_lays_out_one_slide()
    {
        var text = "slide text/statement\n  point one\n\nslide text/statement\n  point two\n\nslide text/statement\n  point three\n";
        var first = Compile(text);
        Assert.Equal(3, first.LaidOut);

        var second = Compilation.Create(text.Replace("two", "two, edited"), previous: first);
        Assert.Equal(1, second.LaidOut);

        // Inserting a slide above moves page numbers, not layouts.
        var third = Compilation.Create("slide text/statement\n  point zero\n\n" + text, previous: first);
        Assert.Equal(1, third.LaidOut);
        Assert.Equal(4, third.Slides.Count);
    }

    [Fact]
    public void A_skipped_slide_is_kept_but_not_numbered_and_not_presented()
    {
        var c = Compile("slide text/statement\n  point one\n\nslide text/statement @skip\n  point two\n\nslide text/statement\n  point three\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW2", StringComparison.Ordinal));   // @skip is a known mark, in its place
        Assert.Equal(3, c.Slides.Count);
        Assert.Equal([0, 2], c.Presented.Select(s => s.Index));
        Assert.DoesNotContain(c.Slides[1].Elements, e => e is Kakiwari.Layout.TextElement { Text: "2" });   // no page number
        Assert.Contains(c.Slides[2].Elements, e => e is Kakiwari.Layout.TextElement { Text: "2" });         // the next page is 2, not 3
        Assert.Equal(2,Kakiwari.Render.HtmlWriter.Write(c).Split("<section class=\"slide\">").Length - 1);
    }

    [Fact]
    public void A_matrix_item_can_be_placed_by_its_quadrant()
    {
        var c = Compile("slide relation/matrix\n  point p\n  - Deep @at(tr)\n  - Trust @at(bl)\n  - Check intent\n  - Check edges\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        var texts = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().ToDictionary(t => t.Text, t => (t.X, t.Baseline));
        Assert.True(texts["Deep"].X > texts["Check intent"].X && Math.Abs(texts["Deep"].Baseline - texts["Check intent"].Baseline) < 1);   // top right
        Assert.True(texts["Trust"].Baseline > texts["Deep"].Baseline && Math.Abs(texts["Trust"].X - texts["Check intent"].X) < 1);       // bottom left
        Assert.Contains(Compile("slide relation/matrix\n  point p\n  - A @at(top)\n  - B\n  - C\n  - D\n").Diagnostics, d => d.Code == "KW206");
    }

    [Fact]
    public void Keys_in_two_panels_are_reported()
    {
        var c = Compile("slide layout/split\n  point p\n  panel chart/pie\n    - A 50 @key\n    - B 50\n  panel chart/bar\n    - X 3\n    - Y 4 @key\n");
        Assert.Single(c.Diagnostics, d => d.Code == "KW216");
    }

    [Fact]
    public void A_handout_slide_is_not_presented_but_printed_and_numbered()
    {
        // The trial: supplements for the handout vanished from the PDF under @skip.
        var c = Compile("slide text/statement\n  point one\n\nslide text/statement @skip\n  point spare\n\nslide text/statement @handout\n  point more\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW2", StringComparison.Ordinal));
        Assert.Equal([0], c.Presented.Select(s => s.Index));
        Assert.Equal([0, 2], c.Printed.Select(s => s.Index));
        Assert.Contains(c.Slides[2].Elements, e => e is Kakiwari.Layout.TextElement { Text: "2" });   // page 2 of the PDF
        Assert.Equal(1, Kakiwari.Render.HtmlWriter.Write(c).Split("<section class=\"slide\">").Length - 1);
        Assert.Contains("for the handout only", Report.Story(c));
    }

    [Fact]
    public void A_mark_on_a_line_of_text_is_reported_and_not_drawn()
    {
        // The trial: `@key` at the end of a card's text was drawn as "@key", silently.
        var c = Compile("slide list/cards\n  point p\n  - 送り直す\n    もう一度送る @key\n  - 分ける\n    小さくする @todo(例)\n  - 宛先\n    me @example\n");
        var d = Assert.Single(c.Diagnostics, d => d.Code == "KW203");
        Assert.Contains("@key", d.Message);
        Assert.Contains(c.Diagnostics, d => d.Code == "KW212");
        var texts = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().Select(t => t.Text).ToList();
        Assert.DoesNotContain(texts, t => t.Contains("@key") || t.Contains("@todo"));
        Assert.Contains(texts, t => t.Contains("@example"));   // not a mark: text
    }

    [Fact]
    public void Lines_written_together_are_one_paragraph_and_a_blank_line_starts_another()
    {
        // The trial: breaking a card's sentence in two left a paragraph's space between the halves.
        static float Gap(string body)
        {
            var c = Compile("slide list/cards\n  point p\n  - 送る\n" + body + "  - 分ける\n    小さく\n");
            var ys = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().Where(t => t.Text is "届かなかった小包は" or "もう一度送る").Select(t => t.Baseline).ToList();
            Assert.Equal(2, ys.Count);
            return ys[1] - ys[0];
        }
        var joined = Gap("    届かなかった小包は\n    もう一度送る\n");
        var apart = Gap("    届かなかった小包は\n\n    もう一度送る\n");
        Assert.True(apart > joined + 5, $"joined {joined}, apart {apart}");
    }

    [Fact]
    public void Cached_diagnostics_move_with_their_slide()
    {
        var bad = "slide text/code\n  point p\n  ```\n  " + new string('x', 140) + "\n  ```\n";
        var first = Compile(bad);
        var moved = Compilation.Create("slide text/statement\n  point new first\n\n" + bad, previous: first);
        var d = Assert.Single(moved.Diagnostics, d => d.Code == "KW302");
        Assert.Equal(6, moved.Tree.Text.GetLinePosition(d.Span.Start).Line);
    }
}

public class TextLayoutTests
{
    private static readonly FontSet Fonts = FontSet.Default;

    private static List<string> Lines(string text, float width, Wrap wrap = Wrap.Pretty, float size = 40)
    {
        var block = TextLayout.Typeset(Binder.ParsePara(text, default), new TextStyle(size), width, wrap, Fonts);
        return block.Lines.Select(l => string.Concat(l.Runs.Select(r => r.Text))).ToList();
    }

    [Fact]
    public void No_line_starts_with_closing_punctuation()
    {
        // Narrow enough to force many breaks; 、 and 。 must stay with what precedes them.
        foreach (var width in new[] { 200f, 240f, 280f, 320f })
        {
            var lines = Lines("日本語の文は、句読点を行頭に置かない。「括弧」も同じだ。", width);
            Assert.All(lines.Skip(1), l => Assert.DoesNotContain(l[0], "、。」"));
            Assert.All(lines.Take(lines.Count - 1), l => Assert.DoesNotContain(l[^1], "「"));
        }
    }

    [Fact]
    public void Japanese_breaks_between_phrases()
    {
        var lines = Lines("崩れの原因は、測らずに見積もること", 1664, Wrap.Balance, 112);
        Assert.Equal(["崩れの原因は、", "測らずに見積もること"], lines);
    }

    [Fact]
    public void A_headline_breaks_after_a_colon_rather_than_before_a_latin_letter()
    {
        var lines = Lines("決めてほしいこと：道 C で進めるか", 1664, Wrap.Balance, 112);
        Assert.Equal(["決めてほしいこと：", "道 C で進めるか"], lines);
    }

    [Fact]
    public void A_word_in_kana_and_kanji_is_not_split()
    {
        foreach (var width in new[] { 300f, 340f, 380f, 420f, 460f, 500f })
        {
            var lines = Lines("実際のフォントで組み、はみ出しを数える", width, Wrap.Pretty, 32);
            Assert.DoesNotContain(lines, l => l.EndsWith("はみ", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_phrase_too_long_for_the_line_still_keeps_kinsoku()
    {
        // One long kana phrase with no break point: split by characters, but 、 never starts a line.
        var lines = Lines("あいうえおかきくけこ、さしすせそたちつてと", 150, Wrap.Pretty, 32);
        Assert.True(lines.Count > 1);
        Assert.All(lines.Skip(1), l => Assert.NotEqual('、', l[0]));
    }

    [Fact]
    public void A_number_keeps_its_counter_and_a_latin_word_its_particle()
    {
        // The trials: 「10 / 社未満」「CSS / から」. A space between a Latin word and Japanese is not a break.
        foreach (var width in Enumerable.Range(0, 30).Select(k => 260f + k * 20))
        {
            var lines = Lines("APAC の受注が 10 社未満なら HTML と CSS から毎回組み立てる", width, Wrap.Pretty, 32);
            Assert.DoesNotContain(lines, l => l.EndsWith("10", StringComparison.Ordinal) || l.EndsWith("CSS", StringComparison.Ordinal) || l.EndsWith("APAC", StringComparison.Ordinal));
            Assert.DoesNotContain(lines.Skip(1), l => l.StartsWith('社') || l.StartsWith('か') || l.StartsWith('の'));
        }
    }

    [Fact]
    public void A_short_accent_is_not_torn()
    {
        foreach (var width in Enumerable.Range(0, 20).Select(k => 400f + k * 30))
        {
            var lines = Lines("一瞬のうちに、**4つの仕事**が動いている", width, Wrap.Balance, 48);
            Assert.Contains(lines, l => l.Contains("4つの仕事", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_phrase_too_long_for_the_line_breaks_at_its_seams_not_inside_a_word()
    {
        // 誰がどう気づくか has no break between phrases; in a narrow card it went 気 / づくか, with KW315.
        foreach (var width in new[] { 120f, 140f, 160f, 180f, 200f })   // 気づくか alone fits (4 × 28)
        {
            var block = TextLayout.Typeset(Binder.ParsePara("誰がどう気づくか", default), new TextStyle(28), width, Wrap.Pretty, Fonts);
            var lines = block.Lines.Select(l => string.Concat(l.Runs.Select(r => r.Text))).ToList();
            Assert.False(block.Broken);
            Assert.DoesNotContain(lines, l => l.EndsWith('気'));
        }
    }

    [Fact]
    public void A_headline_does_not_part_a_latin_word_from_its_verb_when_the_model_sees_a_phrase()
    {
        // ml-lecture: 課題：自分のデータで λ を / 変え、… — the rules saw no phrase before λ.
        foreach (var width in Enumerable.Range(0, 17).Select(k => 900f + k * 50))
        {
            var lines = Lines("課題：自分のデータで λ を変え、検証誤差の曲線を描いて提出する", width, Wrap.Balance, 72);
            Assert.DoesNotContain(lines, l => l.EndsWith("λ を", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Phrases_come_from_the_model_where_the_kana_rules_see_none()
    {
        // A phrase that starts with kana (どう) is a free break; one character at a run's start is not (は|み出し).
        var starts = Phrases.Starts("誰がどう気づくか");
        Assert.True(starts["誰が".Length]);
        Assert.False(starts["誰がどう気".Length]);
        Assert.False(Phrases.Starts("はみ出し")[1]);
        // The line fills up to どう instead of leaving 誰がどう気づくか whole for the next line.
        var lines = Lines("これを見て、誰がどう気づくか", 295, Wrap.Pretty, 28);
        Assert.Equal(["これを見て、誰がどう", "気づくか"], lines);
    }

    [Theory]
    [InlineData("プレビュー", 40f)]
    [InlineData("直して再挑戦", 30f)]
    [InlineData("「括弧」。", 20f)]
    [InlineData("𠮷野家の𠮷", 10f)]
    public async Task Text_narrower_than_one_glued_piece_still_ends(string text, float width)
    {
        // Balance narrows the measure below a kinsoku-glued piece; splitting must always make progress
        // (a TimeoutException if line breaking does not end).
        var lines = await Task.Run(() => Lines(text, width, Wrap.Balance, 24)).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(text, string.Concat(lines));
    }

    [Fact]
    public void Latin_breaks_at_spaces_only()
    {
        var lines = Lines("Typography exists to honor content", 300);
        Assert.All(lines, l => Assert.False(l.StartsWith(' ') || l.EndsWith(' ')));
        Assert.Equal("Typography exists to honor content", string.Join(" ", lines));
    }

    [Fact]
    public void A_word_wider_than_the_line_is_split_rather_than_overflowing()
    {
        var lines = Lines("Supercalifragilisticexpialidocious", 200);
        Assert.True(lines.Count > 1);
        Assert.Equal("Supercalifragilisticexpialidocious", string.Concat(lines));
    }

    [Fact]
    public void Balanced_lines_are_even()
    {
        var greedy = Lines("one two three four five six seven eight nine ten eleven", 900, Wrap.Pretty, 56);
        var balanced = Lines("one two three four five six seven eight nine ten eleven", 900, Wrap.Balance, 56);
        Assert.Equal(greedy.Count, balanced.Count);
        Assert.True(Math.Abs(balanced[0].Length - balanced[^1].Length) <= Math.Abs(greedy[0].Length - greedy[^1].Length));
    }
}
