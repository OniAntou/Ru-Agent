namespace RuAgent.Cli.Tui;

/// <summary>
/// Lexical styles for fenced code lines: a right-aligned line-number gutter in the
/// existing <c>│ </c> style followed by keyword/string/comment/number spans painted
/// through <see cref="TuiPalette"/>. Stateless and per-line: a block comment must close
/// on the same line (an unterminated one tints to the end of the line) and no language
/// grammar survives between calls, so the transcript can render streamed lines one at a
/// time. When the fence names a language, that language's comment markers, string quotes
/// and keyword family are used; an unnamed or unknown fence keeps the language-agnostic
/// generic lexer. No regex or grammar library is involved.
/// </summary>
public static class TuiCodeHighlight
{
    private static readonly HashSet<string> GenericKeywords = new(
        "abstract and as async await base bool break byte case catch char class const continue decimal def default defer del do double elif else enum event except explicit export extends extern False false final finally fixed float for foreach from function get global goto if implements implicit import in int interface internal is lambda let lock long namespace new None none nonlocal not null object operator or out override params partial pass private protected public raise readonly ref return sbyte sealed set short sizeof stackalloc static string struct switch this throw True true trap try typeof uint ulong unchecked unsafe ushort using var virtual void volatile while with yield"
            .Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.Ordinal);

    private static readonly HashSet<string> DataKeywords = new(
        "true false null yes no on off True False None".Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> PythonKeywords = new(
        "and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield match case self"
            .Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.Ordinal);

    private static readonly HashSet<string> ShellKeywords = new(
        "if then else elif fi for while do done case esac function in return local export echo exit param begin process end foreach switch try catch finally throw elseif filter set unset source alias"
            .Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> SqlKeywords = new(
        "select from where and or not insert into values update set delete create table alter drop index join left right inner outer on group by order having limit offset as distinct null is in like between union all primary key foreign references with case when then else end"
            .Split(' ', StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase);

    private sealed record Profile(
        string[] LineComments,
        (string Open, string Close)[] BlockComments,
        char[] Quotes,
        HashSet<string> Keywords,
        bool Html = false,
        bool VerbatimAt = false);

    private static readonly Profile CLike = new(["//"], [("/*", "*/")], ['"', '\''], GenericKeywords);
    private static readonly Profile JavaScript = new(["//"], [("/*", "*/")], ['"', '\'', '`'], GenericKeywords);
    private static readonly Profile CSharp = new(["//"], [("/*", "*/")], ['"', '\''], GenericKeywords, VerbatimAt: true);
    private static readonly Profile Hash = new(["#"], [], ['"', '\''], GenericKeywords);
    private static readonly Profile Python = new(["#"], [], ['"', '\''], PythonKeywords);
    private static readonly Profile Shell = new(["#"], [], ['"', '\'', '`'], ShellKeywords);
    private static readonly Profile Data = new(["#"], [], ['"', '\''], DataKeywords);
    private static readonly Profile PowerShell = new(["#"], [("<#", "#>")], ['"', '\''], ShellKeywords);
    private static readonly Profile Sql = new(["--"], [("/*", "*/")], ['"', '\'', '`'], SqlKeywords);
    private static readonly Profile Html = new([], [("<!--", "-->")], ['"', '\''], DataKeywords, Html: true);
    private static readonly Profile Css = new(["//"], [("/*", "*/")], ['"', '\''], DataKeywords);
    private static readonly Profile Lisp = new([";"], [], ['"'], DataKeywords);

    /// <summary>
    /// Renders one code line for <paramref name="width"/> cells as a single row: the
    /// <c>{number,3} │ </c> gutter then the complete tinted body. The surface wraps it
    /// for its viewport without discarding source text. Colour degrades with
    /// <paramref name="level"/>; the palette level is restored before returning and
    /// <see cref="TuiColorLevel.None"/> emits no escapes.
    /// </summary>
    public static IReadOnlyList<string> RenderLine(string line, int lineNumber, int width, TuiColorLevel level, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        using var scope = TuiPalette.PinLevel(level);

        var gutter = $"{lineNumber,3} │ ";
        var body = string.Concat(Tokenize(line, language).Select(run => TuiPalette.Paint(run.Text, run.Token)));
        return [TuiPalette.DimPaint(gutter) + body];
    }

    public static IReadOnlyList<TranscriptRun> Tokenize(string line, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        var profile = ProfileFor(language);
        return profile is null ? TokenizeGeneric(line) : TokenizeWithProfile(line, profile);
    }

    /// <summary>Null means an unnamed or unrecognised fence: keep the generic lexer.</summary>
    private static Profile? ProfileFor(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;
        var name = language.Trim();
        var space = name.IndexOfAny([' ', '\t', ',']);
        if (space >= 0) name = name[..space];
        name = name.TrimStart('.').ToLowerInvariant();

        return name switch
        {
            "cs" or "csharp" or "c#" => CSharp,
            "c" or "h" or "cpp" or "cxx" or "cc" or "hpp" or "java" or "go" or "rs" or "rust" or "swift" or "kt" or "kotlin" or "php" or "dart" or "scala" or "zig" => CLike,
            "js" or "jsx" or "ts" or "tsx" or "javascript" or "typescript" or "mjs" or "cjs" or "json" or "jsonc" => JavaScript,
            "py" or "pyw" or "python" => Python,
            "sh" or "bash" or "zsh" or "shell" or "fish" => Shell,
            "ps1" or "psm1" or "psd1" or "powershell" => PowerShell,
            "yaml" or "yml" or "toml" or "ini" or "conf" or "cfg" or "env" or "properties" => Data,
            "sql" or "sqlite" or "plsql" or "tsql" => Sql,
            "html" or "htm" or "xml" or "xaml" or "svg" or "csproj" or "props" or "targets" or "vue" or "svelte" or "razor" or "cshtml" => Html,
            "css" or "scss" or "less" => Css,
            "rb" or "ruby" or "pl" or "perl" or "r" or "makefile" or "dockerfile" => Hash,
            "lisp" or "elisp" or "clj" or "clojure" => Lisp,
            _ => null,
        };
    }

    /// <summary>The original language-agnostic lexer, kept intact for unnamed fences.</summary>
    private static IReadOnlyList<TranscriptRun> TokenizeGeneric(string line)
    {
        var output = new TranscriptRunBuilder();
        var index = 0;
        while (index < line.Length)
        {
            if (line[index] == '/' && index + 1 < line.Length && line[index + 1] == '/')
            {
                output.Append(line[index..], TuiToken.Meta);
                break;
            }

            if (line[index] == '/' && index + 1 < line.Length && line[index + 1] == '*')
            {
                var close = line.IndexOf("*/", index + 2, StringComparison.Ordinal);
                var stop = close < 0 ? line.Length : close + 2;
                output.Append(line[index..stop], TuiToken.Meta);
                index = stop;
                continue;
            }

            var c = line[index];
            if (c == '"' || c == '\'')
            {
                var stop = index + 1;
                while (stop < line.Length)
                {
                    if (line[stop] == '\\' && stop + 1 < line.Length)
                    {
                        stop += 2;
                        continue;
                    }

                    stop++;
                    if (line[stop - 1] == c)
                    {
                        break;
                    }
                }

                output.Append(line[index..stop], TuiToken.Ok);
                index = stop;
                continue;
            }

            if (char.IsAsciiDigit(c))
            {
                var stop = index + 1;
                while (stop < line.Length && (char.IsAsciiDigit(line[stop]) || line[stop] is '.' or '_'))
                {
                    stop++;
                }

                output.Append(line[index..stop], TuiToken.Brand);
                index = stop;
                continue;
            }

            if (IsWordChar(c))
            {
                var stop = index + 1;
                while (stop < line.Length && IsWordChar(line[stop]))
                {
                    stop++;
                }

                var word = line[index..stop];
                output.Append(word, GenericKeywords.Contains(word) ? TuiToken.Brand2 : TuiToken.Ink);
                index = stop;
                continue;
            }

            output.Append(c);
            index++;
        }

        return output.Line().Runs;
    }

    private static IReadOnlyList<TranscriptRun> TokenizeWithProfile(string line, Profile profile)
    {
        var output = new TranscriptRunBuilder();
        var index = 0;
        while (index < line.Length)
        {
            // Multi-character comment openers and triple-quoted strings come before
            // single-character line comments and ordinary quotes.
            var matched = false;
            foreach (var (open, close) in profile.BlockComments)
            {
                if (!line.AsSpan(index).StartsWith(open, StringComparison.Ordinal)) continue;
                var end = line.IndexOf(close, index + open.Length, StringComparison.Ordinal);
                var stop = end < 0 ? line.Length : end + close.Length;
                output.Append(line[index..stop], TuiToken.Meta);
                index = stop;
                matched = true;
                break;
            }
            if (matched) continue;

            if (profile.VerbatimAt && line[index] == '@' && index + 1 < line.Length && line[index + 1] == '"')
            {
                var stop = index + 2;
                while (stop < line.Length)
                {
                    if (line[stop] == '"')
                    {
                        stop++;
                        if (stop < line.Length && line[stop] == '"') { stop++; continue; }
                        break;
                    }
                    stop++;
                }
                output.Append(line[index..stop], TuiToken.Ok);
                index = stop;
                continue;
            }

            var c = line[index];
            if (c is '"' or '\'')
            {
                var triple = index + 2 < line.Length && line[index + 1] == c && line[index + 2] == c
                    ? new string(c, 3) : null;
                if (triple is not null)
                {
                    var end = line.IndexOf(triple, index + 3, StringComparison.Ordinal);
                    var stop = end < 0 ? line.Length : end + 3;
                    output.Append(line[index..stop], TuiToken.Ok);
                    index = stop;
                    continue;
                }

                var stop2 = index + 1;
                while (stop2 < line.Length)
                {
                    if (line[stop2] == '\\' && stop2 + 1 < line.Length && c != '`')
                    {
                        stop2 += 2;
                        continue;
                    }
                    stop2++;
                    if (line[stop2 - 1] == c) break;
                }
                output.Append(line[index..stop2], TuiToken.Ok);
                index = stop2;
                continue;
            }

            if (Array.IndexOf(profile.Quotes, c) >= 0 && c is not ('"' or '\''))
            {
                var stop = line.IndexOf(c, index + 1);
                stop = stop < 0 ? line.Length : stop + 1;
                output.Append(line[index..stop], TuiToken.Ok);
                index = stop;
                continue;
            }

            if (profile.Html && c == '<')
            {
                var close = line.IndexOf('>', index + 1);
                var stop = close < 0 ? line.Length : close + 1;
                AppendHtmlTag(output, line[index..stop]);
                index = stop;
                continue;
            }

            if (profile.LineComments.Any(marker => line.AsSpan(index).StartsWith(marker, StringComparison.Ordinal)))
            {
                output.Append(line[index..], TuiToken.Meta);
                break;
            }

            if (char.IsAsciiDigit(c))
            {
                var stop = index + 1;
                while (stop < line.Length && (char.IsAsciiDigit(line[stop]) || line[stop] is '.' or '_'))
                {
                    stop++;
                }
                output.Append(line[index..stop], TuiToken.Brand);
                index = stop;
                continue;
            }

            if (IsWordChar(c))
            {
                var stop = index + 1;
                while (stop < line.Length && IsWordChar(line[stop]))
                {
                    stop++;
                }
                var word = line[index..stop];
                output.Append(word, profile.Keywords.Contains(word) ? TuiToken.Brand2 : TuiToken.Ink);
                index = stop;
                continue;
            }

            output.Append(c);
            index++;
        }

        return output.Line().Runs;
    }

    private static void AppendHtmlTag(TranscriptRunBuilder output, string tag)
    {
        var i = 0;
        while (i < tag.Length && tag[i] is not ('>' or ' ' or '/' or '\t'))
        {
            i++;
        }
        output.Append(tag[..i], TuiToken.Brand2);
        while (i < tag.Length)
        {
            var c = tag[i];
            if (c is '"' or '\'')
            {
                var stop = tag.IndexOf(c, i + 1);
                stop = stop < 0 ? tag.Length : stop + 1;
                output.Append(tag[i..stop], TuiToken.Ok);
                i = stop;
                continue;
            }
            if (char.IsLetter(c))
            {
                var stop = i + 1;
                while (stop < tag.Length && IsWordChar(tag[stop])) stop++;
                output.Append(tag[i..stop], TuiToken.Brand);
                i = stop;
                continue;
            }
            output.Append(c);
            i++;
        }
    }

    private static bool IsWordChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '$' or '@';
}