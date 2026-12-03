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

    /// <param name="step">The step of a built slide to draw.</param>
    public void Show(SlideLayout? slide, FontSet fonts, Blank blank = Blank.None, int step = 0)
    {
        _slide = slide;
        _fonts = fonts;
        _blank = blank;
        _step = step;
        InvalidateVisual();
    }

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
        SkiaRenderer.Paint(canvas, _slide, _fonts, _slide.Steps.Count > 0 ? _step : null);
        canvas.Restore();
    }
}
