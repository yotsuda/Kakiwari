using Kakiwari.Syntax;

namespace Kakiwari;

public enum Severity { Error, Warning, Info }

/// <summary>
/// One finding about a deck. <see cref="Code"/> is stable (KW1xx syntax, KW2xx meaning, KW3xx what the
/// layout measured, KW4xx the deck as a whole). <see cref="Hint"/> says what to do about it, written for
/// the author who has to act on it, very often an AI.
/// </summary>
public sealed record Diagnostic(Severity Severity, string Code, string Message, TextSpan Span, string? Hint = null)
{
    /// <summary>Ready changes that settle it, as the editor offers them (a quick fix): the first is the one to take.</summary>
    public IReadOnlyList<Fix> Fixes { get; init; } = [];

    public static Diagnostic Error(string code, string message, TextSpan span, string? hint = null) =>
        new(Severity.Error, code, message, span, hint);

    public static Diagnostic Warning(string code, string message, TextSpan span, string? hint = null) =>
        new(Severity.Warning, code, message, span, hint);

    public static Diagnostic Info(string code, string message, TextSpan span, string? hint = null) =>
        new(Severity.Info, code, message, span, hint);
}

/// <summary>
/// A quick fix: in the finding's span, the first match of <see cref="Pattern"/> (a regular expression) replaced
/// by <see cref="Replacement"/> (with its <c>$1</c> groups). The layout, which does not hold the source, says
/// what to change; the editor finds it. <see cref="Before"/> characters before the span are searched too (the
/// space before a mark that is taken out with it), and <see cref="After"/> characters after it (the marks at
/// the end of the line, kept on it when the line is split).
/// </summary>
public sealed record Fix(string Title, string Pattern, string Replacement, int Before = 0, int After = 0);

