using Kakiwari.Layout;
using Kakiwari.Render;
using SkiaSharp;
using SkiaSharp.Views.Desktop;
using SkiaSharp.Views.WPF;

namespace Kakiwari.Show;

/// <summary>What a slide view shows instead of the slide: nothing (black) or a white screen.</summary>
public enum Blank { None, Black, White }

/// <summary>
/// One slide, drawn by the same <see cref="SkiaRenderer"/> as the PNG and the PDF, scaled to fit and
/// centered with black bars, at the window's own pixel density.
/// </summary>
public sealed class SlideView : SKElement
{
    private SlideLayout? _slide;
    private FontSet? _fonts;
    private Blank _blank;
    private int _step;
    private Motion? _motion;
    private readonly System.Diagnostics.Stopwatch _since = new();
    private bool _moving;
    private readonly SkiaRenderer.PictureCache _pictures = new();

    /// <param name="step">The step of a built slide to draw.</param>
    /// <param name="motion">
    /// The deck's motion theme. Given, a step that follows the one on screen (the same slide, one click on)
    /// comes in moving; any other change (back, another slide, an edit) shows at once.
    /// </param>
    public void Show(SlideLayout? slide, FontSet fonts, Blank blank = Blank.None, int step = 0, Motion? motion = null)
    {
        var onward = motion is not null && slide is not null && _slide is not null && blank == Blank.None
            && slide.Index == _slide.Index && step == _step + 1 && Transition.Length(slide, step, motion) > 0;
        if (!ReferenceEquals(slide, _slide))
        {
            _pictures.Dispose();   // the recorded elements belong to the slide that was on screen
        }
        _slide = slide;
        _fonts = fonts;
        _blank = blank;
        _step = step;
        _motion = motion;
        if (onward) StartMoving(); else StopMoving();
        InvalidateVisual();
    }

    private void StartMoving()
    {
        _since.Restart();
        if (_moving) return;
        _moving = true;
        System.Windows.Media.CompositionTarget.Rendering += OnFrame;
    }

    private void StopMoving()
    {
        if (!_moving) return;
        _moving = false;
        System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var (w, h) = (e.Info.Width, e.Info.Height);
        canvas.Clear(_blank == Blank.White ? SKColors.White : SKColors.Black);
        if (_slide is null || _fonts is null || _blank != Blank.None) return;

        var scale = Math.Min(w / SlideLayout.Width, h / SlideLayout.Height);
        canvas.Save();
        canvas.Translate((w - SlideLayout.Width * scale) / 2, (h - SlideLayout.Height * scale) / 2);
        canvas.Scale(scale);
        canvas.ClipRect(SKRect.Create(SlideLayout.Width, SlideLayout.Height));
        if (_moving && _motion is not null)
        {
            if (!SkiaRenderer.PaintMoving(canvas, _slide, _fonts, _step, _since.Elapsed.TotalMilliseconds, _motion, _pictures)) StopMoving();
        }
        else SkiaRenderer.Paint(canvas, _slide, _fonts, _slide.Steps.Count > 0 ? _step : null);
        canvas.Restore();
    }
}
