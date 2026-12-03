using System.Globalization;

namespace Kakiwari.Show;

/// <summary>
/// The viewer's words, in the system's display language: Japanese on a Japanese Windows, English
/// elsewhere. Each word is written once in each language, side by side, so a new language is one more column.
/// </summary>
public static class Ui
{
    private static readonly bool Japanese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

    private static string Say(string english, string japanese) => Japanese ? japanese : english;

    public static string Next => Say("Next", "次");
    public static string Step(int step, int count) => Say($"step {step} / {count}", $"段 {step} / {count}");
    public static string LastSlide => Say("(last slide: next is a black screen)", "(最後のスライド。次は黒い画面)");
    public static string Over => Say("(the end)", "(終わり)");
    public static string EndOfShow => Say("End of the slides (← to go back)", "スライドショーの終わり（← で戻る）");
    public static string NoNotes => Say("(no notes)", "（ノートなし）");
    public static string BlackScreen => Say("Black screen (B to return)", "黒画面（B で戻る）");
    public static string WhiteScreen => Say("White screen (W to return)", "白画面（W で戻る）");
    public static string Errors(int count) => Say(count == 1 ? "1 error" : $"{count} errors", $"{count} 件のエラー");
    public static string Keys => Say(
        "→ next  ← back  number↵ go to  B black  W white  T timer  Esc quit",
        "→ 次  ← 前  番号↵ 移動  B 黒  W 白  T 計時  Esc 終了");
    public static string SwapScreens => Say("⇄ Swap screens (S)", "⇄ 画面を入れ替え (S)");
    public static string ShowSlides => Say("▶ Show the slides (S)", "▶ スライドショーを表示 (S)");
    public static string ShowPresenter => Say("☰ Show the presenter view (S)", "☰ 発表者ツールを表示 (S)");
    public static string SlidesOn(int number, int width, int height) => Say(
        $"Slides on display {number} ({width}×{height}) · next (M)",
        $"スライドショー: ディスプレイ {number}（{width}×{height}）· 次へ (M)");
    public static string Pace(int minutes, bool late, TimeSpan drift) => Say(
        $"Plan {minutes} min · {(late ? "behind" : "ahead")} {(int)drift.TotalMinutes}:{drift.Seconds:00}",
        $"予定 {minutes} 分 ・ {(late ? "遅れ" : "先行")} {(int)drift.TotalMinutes}:{drift.Seconds:00}");
    public static string PaceNotStarted(int minutes) => Say(
        $"Plan {minutes} min · the timer starts at the first click",
        $"予定 {minutes} 分 ・ 最初のクリックで計り始めます");
}
