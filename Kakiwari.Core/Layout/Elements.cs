using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari.Layout;

/// <summary>What a slide is drawn from: positioned, measured, final. The SVG and Skia renderers only paint it.</summary>
public abstract record Element;

public sealed record RectElement(float X, float Y, float W, float H, Rgb Fill, float Radius = 0) : Element;

/// <summary>A vertical fade of one color, from <see cref="AlphaTop"/> to <see cref="AlphaBottom"/>: the scrim under text on a photo.</summary>
public sealed record GradientElement(float X, float Y, float W, float H, Rgb Color, float AlphaTop, float AlphaBottom) : Element;

public sealed record LineElement(float X1, float Y1, float X2, float Y2, Rgb Stroke, float Width) : Element;

public sealed record EllipseElement(float Cx, float Cy, float R, Rgb Fill) : Element;

/// <summary>One run of text in one style, its left end at <see cref="X"/> and its baseline at <see cref="Baseline"/>.</summary>
public sealed record TextElement(float X, float Baseline, string Text, float Size, FaceKind Face, Rgb Fill) : Element;

/// <summary>
/// A picture in the box X, Y, W, H. <see cref="Crop"/>, in the picture's own pixels, is the part shown;
/// without it the whole picture is shown (the box already has its proportions).
/// </summary>
public sealed record ImageElement(float X, float Y, float W, float H, ImageData Image) : Element
{
    public (float X, float Y, float W, float H)? Crop { get; init; }
}

/// <summary>An image file, read once: its bytes, media type and size in pixels.</summary>
public sealed record ImageData(byte[] Data, string MediaType, int Width, int Height, string Path);

public sealed class SlideLayout
{
    public const float Width = 1920;
    public const float Height = 1080;

    public required int Index { get; init; }
    public required Rgb Background { get; init; }
    public List<Element> Elements { get; } = [];
    public List<Diagnostic> Diagnostics { get; } = [];

    /// <summary>The source span of each laid-out block, with its box: for going from the picture back to the text.</summary>
    public List<(TextSpan Span, float X, float Y, float W, float H)> Regions { get; } = [];
}
