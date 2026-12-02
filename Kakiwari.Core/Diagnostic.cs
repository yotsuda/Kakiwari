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
    public static Diagnostic Error(string code, string message, TextSpan span, string? hint = null) =>
        new(Severity.Error, code, message, span, hint);

    public static Diagnostic Warning(string code, string message, TextSpan span, string? hint = null) =>
        new(Severity.Warning, code, message, span, hint);

    public static Diagnostic Info(string code, string message, TextSpan span, string? hint = null) =>
        new(Severity.Info, code, message, span, hint);
}
