namespace Kakiwari.Layout;

/// <summary>
/// How a part of a built slide comes in. The kind chooses it from what the part means: a bar grows from
/// its axis, a slice opens round the pie, a step appears in reading order, a card rises into place.
/// </summary>
public enum Entrance
{
    Fade,
    /// <summary>A little from below, fading in.</summary>
    Rise,
    /// <summary>Uncovered from the bottom edge up (a column grows from its axis).</summary>
    WipeUp,
    /// <summary>Uncovered from the left edge (a bar from its axis, a row, a step in reading order).</summary>
    WipeRight,
    /// <summary>Uncovered from the top edge down (a funnel's band).</summary>
    WipeDown,
    /// <summary>Uncovered round a center, clockwise from twelve o'clock (a pie's slice).</summary>
    Sweep,
}

/// <summary>
/// One part of a built slide: the click it comes at (0: there from the start), the box around what it
/// drew, how it comes in, whether it is the key (which comes in with more weight), and its elements, as
/// indexes into <see cref="SlideLayout.Elements"/>. A sweep turns round (<see cref="Cx"/>, <see cref="Cy"/>) from <see cref="From"/>
/// through <see cref="Degrees"/>, clockwise from twelve o'clock: a slice opens over its own angle.
/// </summary>
public sealed record BuildPart(int Step, float X, float Y, float W, float H, Entrance Entrance, bool Key, IReadOnlyList<int> Elements)
{
    /// <summary>What the part is, as written: an item's label, a table row's first cell, a panel's heading.</summary>
    public string Label { get; init; } = "";
    /// <summary>The step as written (`@step(n)`, or the place in the order written); <see cref="Step"/> is the click it comes at.</summary>
    public int Written { get; init; }
    public float Cx { get; init; }
    public float Cy { get; init; }
    public float From { get; init; }
    public float Degrees { get; init; } = 360;
}

/// <summary>How a built slide goes from step to step: parts come in (<c>@build</c>) or the accent moves (<c>@build(focus)</c>).</summary>
public enum BuildMode { None, Reveal, Focus }

/// <summary>
/// A motion theme: the character of every movement in a deck, chosen once (<c>motion</c> in the brief or
/// the theme). The kinds decide what moves and which way; the theme decides how long, how far, and with
/// what spirit, so every page moves alike. A new theme is one more entry in <see cref="All"/>.
/// </summary>
/// <param name="Duration">How long a part takes to come in, in milliseconds (0: it appears at once).</param>
/// <param name="KeyFactor">How much longer the part marked <c>@key</c> takes, so the point lands with weight.</param>
/// <param name="Stagger">Between parts that come in on the same click, in milliseconds.</param>
/// <param name="Overshoot">A rise goes a little past its place and settles back.</param>
/// <param name="Rise">How far below its place a rising part starts, in layout pixels.</param>
/// <param name="Crossfade">How long the accent takes to move under <c>@build(focus)</c>, in milliseconds.</param>
public sealed record Motion(string Name, string Doc, int Duration, float KeyFactor, int Stagger, bool Overshoot, float Rise, int Crossfade)
{
    public static readonly Motion Calm = new("calm", "Unhurried and quiet: parts glide into place, the key a little slower.", 800, 1.4f, 0, false, 28, 600);
    public static readonly Motion Lively = new("lively", "More spirit: parts on the same click follow one another, rise further and settle with a small bounce; the key takes its time.", 1050, 1.6f, 180, true, 64, 550);
    public static readonly Motion None = new("none", "No movement: each step appears at once.", 0, 1, 0, false, 0, 0);

    public static readonly IReadOnlyList<Motion> All = [Calm, Lively, None];

    public static Motion? Get(string name) => All.FirstOrDefault(m => m.Name == name);
}

/// <summary>Where an element is in the middle of coming in: how opaque, how far below its place, and what of it is uncovered.</summary>
/// <param name="Clip">The rectangle uncovered so far (a wipe), or none.</param>
/// <param name="Wedge">The center, the angle the sweep starts at and how far it has turned, clockwise from twelve o'clock in degrees (a sweep), or none.</param>
public readonly record struct Pose(float Alpha, float Dy, (float X, float Y, float W, float H)? Clip, (float Cx, float Cy, float From, float Degrees)? Wedge)
{
    public static readonly Pose Still = new(1, 0, null, null);
}

/// <summary>
/// The movement from one step of a built slide to the next, the same for every renderer: the HTML player
/// replays <see cref="Entering"/> in the browser, PowerPoint gets the nearest effects it has, and
/// <see cref="Frame"/> gives the picture at any moment (for tests, or to draw a movement part-way).
/// </summary>
public static class Transition
{
    /// <summary>One element coming in: its part, how, when (from the click) and for how long.</summary>
    public sealed record Arrival(Element Element, BuildPart Part, int Delay, int Duration);

    /// <summary>
    /// The elements that come in on the click to <paramref name="step"/> of a slide marked <c>@build</c>,
    /// each with its timing: parts of the same click follow one another by the theme's stagger, and the key
    /// takes longer. Empty for a focus step, for step 0, or under a theme without movement.
    /// </summary>
    public static IReadOnlyList<Arrival> Entering(SlideLayout slide, int step, Motion motion)
    {
        if (slide.Build != BuildMode.Reveal || step <= 0 || step >= slide.Steps.Count || motion.Duration == 0) return [];
        var before = new HashSet<Element>(slide.Steps[step - 1], ReferenceEqualityComparer.Instance);
        var index = new Dictionary<Element, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < slide.Elements.Count; i++) index.TryAdd(slide.Elements[i], i);
        var partOf = new Dictionary<int, BuildPart>();
        foreach (var part in slide.Parts)
            foreach (var i in part.Elements) partOf.TryAdd(i, part);

        var arrivals = new List<Arrival>();
        var ranks = new Dictionary<BuildPart, int>(ReferenceEqualityComparer.Instance);
        foreach (var e in slide.Steps[step])
        {
            if (before.Contains(e) || !index.TryGetValue(e, out var i) || !partOf.TryGetValue(i, out var part)) continue;
            if (!ranks.TryGetValue(part, out var rank)) ranks[part] = rank = ranks.Count;
            arrivals.Add(new Arrival(e, part, rank * motion.Stagger, (int)(motion.Duration * (part.Key ? motion.KeyFactor : 1))));
        }
        return arrivals;
    }

    /// <summary>How long the click to <paramref name="step"/> moves for, in milliseconds (0: nothing moves).</summary>
    public static int Length(SlideLayout slide, int step, Motion motion) => slide.Build switch
    {
        BuildMode.Focus when step > 0 && step < slide.Steps.Count => motion.Crossfade,
        BuildMode.Reveal => Entering(slide, step, motion).Select(a => a.Delay + a.Duration).DefaultIfEmpty(0).Max(),
        _ => 0,
    };

    /// <summary>
    /// The picture <paramref name="ms"/> milliseconds after the click to <paramref name="step"/>: every element to
    /// draw, in order, with its pose. A reveal draws the step with its new parts part-way in; a focus step
    /// draws the step before, with this step fading in over it.
    /// </summary>
    public static IEnumerable<(Element Element, Pose Pose)> Frame(SlideLayout slide, int step, double ms, Motion motion)
    {
        if (slide.Build == BuildMode.Focus && step > 0 && step < slide.Steps.Count && ms < motion.Crossfade)
        {
            var t = (float)Ease(ms / motion.Crossfade);
            foreach (var e in slide.Steps[step - 1]) yield return (e, Pose.Still);
            foreach (var e in slide.Steps[step]) yield return (e, Pose.Still with { Alpha = t });
            yield break;
        }
        var arriving = Entering(slide, step, motion).ToDictionary<Arrival, Element, Arrival>(a => a.Element, a => a, ReferenceEqualityComparer.Instance);
        var elements = step < slide.Steps.Count ? slide.Steps[step] : slide.Elements;
        foreach (var e in elements)
            yield return (e, arriving.TryGetValue(e, out var a) ? PoseAt(a, ms, motion) : Pose.Still);
    }

    /// <summary>An arriving element's pose at a moment after the click.</summary>
    public static Pose PoseAt(Arrival a, double ms, Motion motion)
    {
        var p = Math.Clamp((ms - a.Delay) / Math.Max(1, a.Duration), 0, 1);
        if (p >= 1) return Pose.Still;
        var part = a.Part;
        var t = (float)Ease(p);
        const float pad = 6;   // so a wipe's edge never shaves an antialiased border
        var (x, y, w, h) = (part.X - pad, part.Y - pad, part.W + 2 * pad, part.H + 2 * pad);
        return part.Entrance switch
        {
            Entrance.Fade => new Pose(t, 0, null, null),
            Entrance.Rise => new Pose((float)Ease(p * 1.6),(1 - (float)(motion.Overshoot ? Back(p) : Ease(p))) * motion.Rise, null, null),
            Entrance.WipeUp => new Pose(1, 0, (x, y + h * (1 - t), w, h * t), null),
            Entrance.WipeRight => new Pose(1, 0, (x, y, w * t, h), null),
            Entrance.WipeDown => new Pose(1, 0, (x, y, w, h * t), null),
            // Only the slice turns; its label and legend entry, away from the circle, fade in meanwhile.
            Entrance.Sweep when a.Element is PolygonElement => new Pose(1, 0, null, (part.Cx, part.Cy, part.From, part.Degrees * t)),
            Entrance.Sweep => new Pose(t, 0, null, null),
            _ => Pose.Still,
        };
    }

    /// <summary>
    /// Ease in and out (CSS <c>cubic-bezier(0.4, 0, 0.2, 1)</c>): starts from rest, so the first frames do
    /// not jump, moves most in the middle, and lands softly.
    /// </summary>
    public static double Ease(double p) => Bezier(0.4, 0, 0.2, 1, p);

    /// <summary>From rest, a little past the end, and back (<c>cubic-bezier(0.45, 0, 0.3, 1.3)</c>).</summary>
    public static double Back(double p) => Bezier(0.45, 0, 0.3, 1.3, p);

    /// <summary>
    /// A CSS cubic Bézier timing curve through (0, 0), (x1, y1), (x2, y2), (1, 1): the y where x is
    /// <paramref name="p"/>. The HTML player computes the same curve.
    /// </summary>
    public static double Bezier(double x1, double y1, double x2, double y2, double p)
    {
        p = Math.Clamp(p, 0, 1);
        static double At(double a, double b, double t) => 3 * a * (1 - t) * (1 - t) * t + 3 * b * (1 - t) * t * t + t * t * t;
        // Solve x(t) = p by bisection (x rises monotonically for these curves), then read y(t).
        double lo = 0, hi = 1, t = p;
        for (var i = 0; i < 30; i++)
        {
            t = (lo + hi) / 2;
            if (At(x1, x2, t) < p) lo = t; else hi = t;
        }
        return At(y1, y2, t);
    }
}
