using Kakiwari.Language;
using Kakiwari.Syntax;

namespace Kakiwari.Layout;

/// <summary>What a slide is drawn from: positioned, measured, final. The SVG and Skia renderers only paint it.</summary>
public abstract record Element;

public sealed record RectElement(float X, float Y, float W, float H, Rgb Fill, float Radius = 0) : Element;

public sealed record LineElement(float X1, float Y1, float X2, float Y2, Rgb Stroke, float Width) : Element;

public sealed record EllipseElement(float Cx, float Cy, float R, Rgb Fill) : Element;

/// <summary>One run of text in one style, its left end at <see cref="X"/> and its baseline at <see cref="Baseline"/>.</summary>
public sealed record TextElement(float X, float Baseline, string Text, float Size, FaceKind Face, Rgb Fill) : Element;

public sealed record ImageElement(float X, float Y, float W, float H, byte[] Data, string MediaType) : Element;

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
