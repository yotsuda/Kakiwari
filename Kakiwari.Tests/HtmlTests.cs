using Kakiwari.Render;

namespace Kakiwari.Tests;

public class HtmlTests
{
    [Fact]
    public void One_file_with_every_slide_and_its_text_outlined()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "samples", "kakiwari.kwr");
        var c = Compilation.Create(File.ReadAllText(path), path);
        var html = HtmlWriter.Write(c);

        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Equal(c.Slides.Count, html.Split("<section class=\"slide\">").Length - 1);
        Assert.DoesNotContain("<text ", html);          // no dependence on the reader's fonts
        Assert.Contains("<path d=\"M", html);
        Assert.Contains("崩れの原因は、", html);        // the words stay, for search and screen readers
        Assert.DoesNotContain("src=\"http", html);      // nothing fetched from elsewhere
        Assert.Contains("<title>Kakiwari：AI が組むスライド</title>", html);
        // The words are an aria-label, not an SVG <title>, which a browser floats as a tooltip over the slides.
        Assert.Single(html.Split("<title>")[1..]);
        Assert.Contains("aria-label=\"", html);
    }

    [Fact]
    public void A_chart_shows_each_value_as_written()
    {
        // The trial: 2.0 beside 3.5 and 2.5 came out as "2".
        var c = Compilation.Create("slide chart/bar\n  point p\n  - 営業 3.5\n  - CS 2.0\n  - APAC 2.5\n  - 本社 1200\n");
        var texts = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().Select(t => t.Text).ToList();
        Assert.Contains("2.0", texts);
        Assert.Contains("1,200", texts);
    }

    [Fact]
    public void The_story_lists_what_each_click_of_a_built_slide_shows()
    {
        var c = Compilation.Create("slide chart/column @build\n  point p\n  - Q1 4\n  - Q2 5 @key\n\nslide list/cards @build(focus)\n  point q\n  - A\n  - B\n");
        var story = Report.Story(c);
        Assert.Contains("steps (reveal): 1 headline · 2 Q1 4 · 3 Q2 5 (key)", story);
        Assert.Contains("steps (focus): 1 everything · 2 focus on A · 3 focus on B", story);
    }

    [Fact]
    public void A_figure_can_show_the_value_before_it()
    {
        var c = Compilation.Create("slide list/stats\n  point p\n  - 118% @was(107%)\n    NRR\n  - 4.1 倍\n    LTV / CAC\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Code.StartsWith("KW2", StringComparison.Ordinal));
        var texts = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().ToList();
        var before = Assert.Single(texts, t => t.Text.StartsWith("107%", StringComparison.Ordinal));
        Assert.True(before.Baseline < texts.First(t => t.Text == "118%").Baseline);
        // The figures stand on one line, with or without a value before them.
        Assert.Equal(texts.First(t => t.Text == "118%").Baseline, texts.First(t => t.Text.StartsWith("4.1", StringComparison.Ordinal)).Baseline);
    }

    [Fact]
    public void Without_lang_the_deck_s_own_words_decide_it()
    {
        Assert.Contains("<html lang=\"en\">", HtmlWriter.Write(Compilation.Create("slide text/statement\n  point Plain English\n")));
        Assert.Contains("<html lang=\"ja\">", HtmlWriter.Write(Compilation.Create("slide text/statement\n  point 日本語の主張\n")));
        Assert.Contains("<html lang=\"en\">", HtmlWriter.Write(Compilation.Create("deck d\n  lang en\n\nslide text/statement\n  point 日本語\n")));
    }

    [Theory]
    [InlineData("column")]
    [InlineData("bar")]
    [InlineData("line")]
    public void A_callout_is_set_beside_its_point(string kind)
    {
        var c = Compilation.Create($"slide chart/{kind}\n  point p\n  - Q1 4.2\n  - Q2 4.8 @callout(New onboarding)\n  - Q3 5.5\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning && d.Code != "KW401");
        Assert.Contains(c.Slides[0].Elements, e => e is Kakiwari.Layout.TextElement { Text: "New onboarding" } || e is Kakiwari.Layout.TextElement t && t.Text.StartsWith("New", StringComparison.Ordinal));
    }

    [Fact]
    public void A_waterfall_steps_from_where_the_last_part_ended_and_adds_the_total()
    {
        var c = Compilation.Create("deck d\n  lang en\n\nslide chart/waterfall\n  point p\n  - Start 30\n  - New 9.5\n  - Lost -4.0\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        var texts = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().Select(t => t.Text).ToList();
        Assert.Contains("Total", texts);
        Assert.Contains("35.5", texts);
        Assert.Contains("+9.5", texts);
        Assert.Contains("-4.0", texts);
    }

    [Fact]
    public void A_sequence_draws_messages_between_lifelines_in_order()
    {
        var c = Compilation.Create("slide process/sequence @build\n  point p\n  - Browser #b\n  - Server #s\n  edge b -> s Hello?\n  edge s -> b Hello.\n  edge b -> b Think\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity is Severity.Error);
        var arrows = c.Slides[0].Elements.OfType<Kakiwari.Layout.LineElement>().Where(l => l.Arrow).ToList();
        Assert.Equal(3, arrows.Count);
        Assert.True(arrows[0].X2 > arrows[0].X1 && arrows[1].X2 < arrows[1].X1);   // there, then back
        Assert.True(arrows[1].Y1 > arrows[0].Y1);                                    // top to bottom
        Assert.Contains("2 Hello? · 3 Hello. · 4 Think", Report.Story(c));
        Assert.Contains(Compilation.Create("slide process/sequence\n  point p\n  - A\n  - B\n  edge A -> C hi\n").Diagnostics, d => d.Code == "KW201");
    }

    [Fact]
    public void Note_lines_can_say_at_which_step_they_are_said()
    {
        var c = Compilation.Create("slide chart/column @build\n  point p\n  - Q1 4\n  - Q2 5 @step(3)\n  note Sales grew.\n    First quarter. @step(1)\n    The jump. @step(3)\n");
        Assert.DoesNotContain(c.Diagnostics, d => d.Severity == Severity.Error);
        var html = HtmlWriter.Write(c);
        Assert.Contains("{\"text\":\"Sales grew.\",\"step\":null}", html);
        Assert.Contains("{\"text\":\"First quarter.\",\"step\":1}", html);
        Assert.Contains("{\"text\":\"The jump.\",\"step\":2}", html);   // step 3 is the second click
        Assert.Contains(Compilation.Create("slide list/cards\n  point p\n  - A\n    text @step(1)\n").Diagnostics, d => d.Code == "KW203");   // only in a note
    }

    [Fact]
    public void An_empty_corner_makes_the_first_column_the_rows_headings()
    {
        var c = Compilation.Create("slide chart/table\n  point p\n  | | DNS | TCP |\n  | Job | find | connect |\n");
        var job = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().First(t => t.Text == "Job");
        var find = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().First(t => t.Text == "find");
        Assert.Equal(Kakiwari.Layout.FaceKind.Bold, job.Face);
        Assert.Equal(Kakiwari.Layout.FaceKind.Regular, find.Face);
    }

    [Fact]
    public void A_number_in_a_section_title_is_reported_but_a_year_is_not()
    {
        Assert.Contains(Compilation.Create("section 1. DNS\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code == "KW214");
        Assert.DoesNotContain(Compilation.Create("section 2026 年の振り返り\n\nslide text/statement\n  point p\n").Diagnostics, d => d.Code == "KW214");
    }

    [Fact]
    public void A_stacked_chart_writes_each_total_over_its_column()
    {
        var c = Compilation.Create("slide chart/stacked @build\n  point p\n  - A\n    - FY25 12\n    - FY26 13\n  - B @key\n    - FY25 6\n    - FY26 8\n");
        var texts = c.Slides[0].Elements.OfType<Kakiwari.Layout.TextElement>().Select(t => t.Text).ToList();
        Assert.Contains("18", texts);
        Assert.Contains("21", texts);
        Assert.Contains("steps (reveal): 1 headline · 2 A · 3 B (key)", Report.Story(c));   // a part per series
    }

    [Fact]
    public void The_story_marks_a_skipped_slide()
    {
        var c = Compilation.Create("slide text/statement\n  point A\n\nslide text/statement @skip\n  point B\n");
        var story = Report.Story(c);
        Assert.Contains("1 presented, 1 skipped", story);
        Assert.Contains("B  (skip", story);
    }

    [Fact]
    public void The_preview_svg_keeps_text_as_text()
    {
        var c = Compilation.Create("slide text/statement\n  point A claim");
        Assert.Contains("<text ", SvgRenderer.Render(c.Slides[0], c.Fonts));
    }
}
