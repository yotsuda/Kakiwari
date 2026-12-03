namespace Kakiwari.Layout;

public enum CodeToken { Plain, Keyword, String, Comment, Number, Added, Removed }

/// <summary>
/// Colors code by the language its fence names (```csharp). A small scanner, not a parser: keywords,
/// strings, comments and numbers, which is what a slide needs to read as code. Block comments carry
/// over from line to line. An unknown language is shown plain.
/// </summary>
public static class CodeHighlighter
{
    private sealed record Language(
        HashSet<string> Keywords,
        string[] LineComments,
        (string Open, string Close)? BlockComment,
        string Quotes,
        bool IgnoreCase = false,
        bool FirstWordIsKeyword = false);

    private static HashSet<string> Words(string words, bool ignoreCase = false) =>
        new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly Language CSharp = new(Words(
        "abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in init int interface internal is lock long namespace new null object operator out override params private protected public readonly record ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile when where while with yield get set required"),
        ["//"], ("/*", "*/"), "\"'");

    private static readonly Language JavaScript = new(Words(
        "async await break case catch class const continue debugger default delete do else enum export extends false finally for from function if implements import in instanceof interface let new null of package private protected public return static super switch this throw true try type typeof undefined var void while with yield readonly keyof as any number string boolean"),
        ["//"], ("/*", "*/"), "\"'`");

    private static readonly Language Python = new(Words(
        "and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield self match case"),
        ["#"], null, "\"'");

    private static readonly Language PowerShell = new(Words(
        "begin break catch class continue data do dynamicparam else elseif end enum exit filter finally for foreach from function if in param process return switch throw trap try until using while true false null", ignoreCase: true),
        ["#"], ("<#", "#>"), "\"'", IgnoreCase: true);

    private static readonly Language Json = new(Words("true false null"), [], null, "\"");

    private static readonly Language Shell = new(Words(
        "if then else elif fi for while until do done case esac in function return export local readonly echo exit set unset source"),
        ["#"], null, "\"'");

    private static readonly Language Sql = new(Words(
        "select from where and or not insert into values update set delete create table alter drop index join left right inner outer on group by order having limit offset as distinct union all null is like in between case when then else end primary key references default", ignoreCase: true),
        ["--"], ("/*", "*/"), "'", IgnoreCase: true);

    private static readonly Language Kakiwari = new(Words(""), ["//"], null, "`", FirstWordIsKeyword: true);

    private static Language? Find(string name) => name.Trim().ToLowerInvariant() switch
    {
        "cs" or "csharp" or "c#" => CSharp,
        "js" or "javascript" or "ts" or "typescript" or "jsx" or "tsx" => JavaScript,
        "py" or "python" => Python,
        "ps1" or "powershell" or "pwsh" => PowerShell,
        "json" => Json,
        "sh" or "bash" or "shell" or "zsh" => Shell,
        "sql" => Sql,
        "kakiwari" or "kwr" => Kakiwari,
        _ => null,
    };

    public static List<List<(string Text, CodeToken Kind)>> Highlight(IReadOnlyList<string> lines, string language)
    {
        switch (language.Trim().ToLowerInvariant())
        {
            case "diff" or "patch": return lines.Select(Diff).ToList();
            case "http": return Http(lines);
        }
        var lang = Find(language);
        var result = new List<List<(string, CodeToken)>>();
        var inBlock = false;
        foreach (var line in lines)
        {
            if (lang is null) { result.Add([(line, CodeToken.Plain)]); continue; }
            result.Add(Line(line, lang, ref inBlock));
        }
        return result;
    }

    private static List<(string, CodeToken)> Line(string line, Language lang, ref bool inBlock)
    {
        var runs = new List<(string Text, CodeToken Kind)>();
        void Add(string text, CodeToken kind)
        {
            if (text.Length == 0) return;
            if (runs.Count > 0 && runs[^1].Kind == kind) runs[^1] = (runs[^1].Text + text, kind);
            else runs.Add((text, kind));
        }

        var i = 0;
        var firstWord = lang.FirstWordIsKeyword;
        while (i < line.Length)
        {
            if (inBlock)
            {
                var end = line.IndexOf(lang.BlockComment!.Value.Close, i, StringComparison.Ordinal);
                var stop = end < 0 ? line.Length : end + lang.BlockComment.Value.Close.Length;
                Add(line[i..stop], CodeToken.Comment);
                i = stop;
                if (end >= 0) inBlock = false;
                continue;
            }
            if (lang.BlockComment is { } block && string.CompareOrdinal(line, i, block.Open, 0, block.Open.Length) == 0)
            {
                inBlock = true;
                Add(block.Open, CodeToken.Comment);
                i += block.Open.Length;
                continue;
            }
            if (lang.LineComments.FirstOrDefault(c => string.CompareOrdinal(line, i, c, 0, c.Length) == 0) is { } comment
                && (comment != "#" || lang != Shell || i == 0 || char.IsWhiteSpace(line[i - 1])))
            {
                Add(line[i..], CodeToken.Comment);
                break;
            }

            var c = line[i];
            if (lang.Quotes.Contains(c))
            {
                var j = i + 1;
                while (j < line.Length && line[j] != c) j += line[j] == '\\' && j + 1 < line.Length ? 2 : 1;
                j = Math.Min(j + 1, line.Length);
                Add(line[i..j], CodeToken.String);
                i = j;
                continue;
            }
            if (char.IsDigit(c) && (i == 0 || !IsWord(line[i - 1])))
            {
                var j = i;
                while (j < line.Length && (char.IsLetterOrDigit(line[j]) || line[j] is '.' or '_')) j++;
                Add(line[i..j], CodeToken.Number);
                i = j;
                continue;
            }
            if (IsWord(c) && !char.IsDigit(c))
            {
                var j = i;
                while (j < line.Length && (IsWord(line[j]) || (lang.FirstWordIsKeyword && line[j] == '-'))) j++;
                var word = line[i..j];
                var keyword = firstWord ? runs.All(r => string.IsNullOrWhiteSpace(r.Text)) : lang.Keywords.Contains(word);
                Add(word, keyword ? CodeToken.Keyword : CodeToken.Plain);
                firstWord = false;
                i = j;
                continue;
            }
            Add(c.ToString(), CodeToken.Plain);
            i++;
        }
        return runs;
    }

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>A line of a diff: added (+), removed (-), a hunk header (@@) as a comment, the rest as context.</summary>
    private static List<(string, CodeToken)> Diff(string line) => line switch
    {
        _ when line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal) => [(line, CodeToken.Comment)],
        _ when line.StartsWith("@@", StringComparison.Ordinal) => [(line, CodeToken.Comment)],
        _ when line.StartsWith('+') => [(line, CodeToken.Added)],
        _ when line.StartsWith('-') => [(line, CodeToken.Removed)],
        _ => [(line, CodeToken.Plain)],
    };

    /// <summary>
    /// An HTTP message: the request or status line (its method or version a keyword, a status code a
    /// number), then headers (the name a keyword), then after a blank line the body, plain.
    /// </summary>
    private static List<List<(string, CodeToken)>> Http(IReadOnlyList<string> lines)
    {
        var result = new List<List<(string, CodeToken)>>();
        var inBody = false;
        var start = true;
        foreach (var line in lines)
        {
            if (inBody || line.Length == 0) { inBody |= !start && line.Length == 0; result.Add([(line, CodeToken.Plain)]); continue; }
            if (start)
            {
                start = false;
                var parts = line.Split(' ', 3);
                var runs = new List<(string, CodeToken)> { (parts[0], CodeToken.Keyword) };
                for (var k = 1; k < parts.Length; k++)
                    runs.Add((" " + parts[k], k == 1 && parts[0].StartsWith("HTTP/", StringComparison.Ordinal) ? CodeToken.Number : CodeToken.Plain));
                result.Add(runs);
                continue;
            }
            var colon = line.IndexOf(':');
            result.Add(colon > 0 ? [(line[..(colon + 1)], CodeToken.Keyword), (line[(colon + 1)..], CodeToken.String)] : [(line, CodeToken.Plain)]);
        }
        return result;
    }
}
