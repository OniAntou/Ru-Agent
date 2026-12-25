using System.Text;

namespace RuAgent.Cli.Tui;

/// <summary>
/// Markdown for the transcript. A coding model's answer is mostly fenced code, inline
/// code, bold and lists; printed raw those read like a log dump, so the surface renders
/// them the way the WinUI chat does.
///
/// The block forms (fence, heading, bullet, ordered item, quote, rule) are decided per
/// line. The inline forms are decided per fragment, which means a marker can straddle
/// two streamed deltas: <see cref="Holdback"/> reports the trailing run that could still
/// grow into a marker so the caller keeps it back, and
/// <see cref="RenderInline"/> treats a leading <c>*</c> or <c>_</c> as an opener only
/// when a word character precedes it, so the closer of a bold run that began in an
/// earlier delta is never mistaken for a new opener.
///
/// Tables and one level of nested list are decided per line too: a pipe-bracketed row
/// becomes a joined row, a two-space-indented list item gets the extra indent, and
/// anything nested deeper falls back to plain indented text rather than a wrong-depth
/// bullet. No block state beyond the fence is carried between lines.
/// </summary>
public sealed partial class TuiMarkdown
{
    private const string FenceChars = "```";
    private const string Indent = "    ";
    private const string Gutter = "│ ";

    private string _fence = string.Empty;
    private int _codeLine;
    private string _fenceLanguage = string.Empty;

    /// <summary>True while the stream is inside a fenced code block.</summary>
    public bool InFence => _fence.Length > 0;

    /// <summary>
    /// Renders fenced code through <see cref="TuiCodeHighlight"/> (line-number gutter plus
    /// keyword/string/comment tint) instead of the plain gutter. Off by default, so the
    /// sequential fallback keeps its exact existing rows.
    /// </summary>
    public bool HighlightCode { get; set; }

    public IReadOnlyList<string> RenderLogicalLine(string line, int width) =>
        !InFence && IsTableCandidate(line) ? [line]
            : RenderLine(line, TryRule(line, out _) ? width : Math.Max(width, line.Length + 16));

    public string PreviewLine(string line, int width)
    {
        // Delimiters may still be arriving. Preview using a copy so a partial line
        // cannot change fence state or consume a code line number.
        var trimmed = line.TrimStart();
        if (!InFence && trimmed.Length > 0
            && (FenceChars.StartsWith(trimmed, StringComparison.Ordinal)
                || trimmed.StartsWith(FenceChars, StringComparison.Ordinal))) return string.Empty;
        var copy = new TuiMarkdown
        {
            HighlightCode = HighlightCode,
            _fence = _fence,
            _codeLine = _codeLine,
            _fenceLanguage = _fenceLanguage,
        };
        return string.Join("\n", copy.RenderLogicalLine(line, width));
    }

    private bool IsChoicesFence => string.Equals(_fenceLanguage, "choices", StringComparison.OrdinalIgnoreCase);

    /// <summary>Forgets the fence state; used when a tool block interrupts the prose.</summary>
    public void Reset()
    {
        _fence = string.Empty;
        _codeLine = 0;
        _fenceLanguage = string.Empty;
    }

    /// <summary>
    /// The opening fence becomes a dim language label (<c>── csharp ────</c>) when it names
    /// a language; a bare fence stays invisible so it contributes no row of its own.
    /// </summary>
    private static string FenceLanguage(string line) =>
        ChatDisplayText.Sanitize(line.Trim().TrimStart('`').Trim(), 32);

    private static IReadOnlyList<string> FenceLabelRow(string line, int width)
    {
        var language = FenceLanguage(line);
        if (language.Length == 0 || width <= 4)
        {
            return [];
        }

        var head = "  ── " + language + " ";
        var tail = Math.Max(0, width - TuiText.VisibleWidth(head));
        return
        [
            TuiPalette.Paint(head, TuiToken.Meta)
                + TuiPalette.Paint(new string('─', tail), TuiToken.Line),
        ];
    }

    /// <summary>
    /// The closing fence becomes a dim rule naming the language and how many code rows the
    /// block held. Without it a long block ends by simply stopping, which made it hard to
    /// tell the code had finished rather than been truncated.
    /// </summary>
    private static IReadOnlyList<string> FenceFooterRow(string language, int lines, int width)
    {
        if (width <= 4 || lines == 0)
        {
            return [];
        }

        var count = lines == 1 ? "1 line" : $"{lines} lines";
        var head = language.Length == 0 ? "  ── " + count + " " : "  ── " + language + " · " + count + " ";
        var tail = Math.Max(0, width - TuiText.VisibleWidth(head));
        return
        [
            TuiPalette.Paint(head, TuiToken.Meta)
                + TuiPalette.Paint(new string('─', tail), TuiToken.Line),
        ];
    }

    /// <summary>
    /// Renders one complete line (no trailing newline) into zero or more display rows.
    /// A fence opener and closer produce no row of their own.
    /// </summary>
    public IReadOnlyList<string> RenderLine(string line, int width)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (InFence)
        {
            if (IsFenceLine(line))
            {
                var footer = FenceFooterRow(_fenceLanguage, _codeLine, width);
                _fence = string.Empty;
                _codeLine = 0;
                _fenceLanguage = string.Empty;
                return footer;
            }

            // Suggested replies (ADR 0065) have no buttons here: list them to be typed.
            if (IsChoicesFence)
            {
                var choice = ChatDisplayText.Sanitize(line.Trim(), 200);
                return choice.Length == 0 ? [] : ["  • " + choice];
            }

            _codeLine++;
            if (HighlightCode)
            {
                return TuiCodeHighlight.RenderLine(line, _codeLine, width, TuiPalette.Level, _fenceLanguage);
            }

            return [CodeRow(line, width)];
        }

        if (IsFenceLine(line))
        {
            _fence = FenceChars;
            _codeLine = 0;
            _fenceLanguage = FenceLanguage(line);
            return FenceLabelRow(line, width);
        }

        if (line.Length == 0)
        {
            return [string.Empty];
        }

        if (TryRule(line, out var rule))
        {
            return [TuiPalette.DimPaint(TuiText.Pad("  " + rule, width))];
        }

        if (TryQuote(line, out var quote))
        {
            return Wrap(TuiPalette.DimPaint(Gutter) + RenderInline(quote, width, false, TuiToken.Soft), width, TuiText.VisibleWidth(Gutter));
        }

        if (TryHeading(line, out var heading, out var level))
        {
            var body = RenderInline(heading, width, false);
            return Wrap(TuiPalette.Paint(TuiPalette.BoldPaint(body), HeadingToken(level)), width, 0);
        }

        if (TryTable(line, out var table))
        {
            return Wrap(RenderInline(table, width, false), width, 0);
        }

        if (TryListItem(line, out var item))
        {
            var pad = new string(' ', item.Indent);
            if (item.Marker is { } number)
            {
                return Wrap(pad + TuiPalette.Paint(number, TuiToken.Meta) + "  " + RenderInline(item.Body, width, false),
                    width, item.Indent + number.Length + 2);
            }

            var (glyph, tone, ink) = BulletGlyph(item);
            return Wrap(pad + TuiPalette.Paint(glyph, tone) + "  " + RenderInline(ItemText(item), width, false, ink), width, item.Indent + 3);
        }

        return Wrap(RenderInline(line, width, false), width, 0);
    }

    /// <summary>
    /// The trailing run of marker characters a fragment ends on, which a following delta
    /// could still complete. Only the run at the very end counts: a marker character
    /// earlier in the buffer (the <c>_</c> in a tool-call wrapper, for instance) belongs
    /// to something else, and holding from there would swallow the text after it.
    /// </summary>
    public static int Holdback(string buffer)
    {
        if (string.IsNullOrEmpty(buffer))
        {
            return 0;
        }

        var start = buffer.Length;
        while (start > 0 && IsMarkerChar(buffer[start - 1]))
        {
            start--;
        }

        return buffer.Length - start;
    }

    /// <summary>
    /// Renders inline markdown. <paramref name="continuesWord"/> says the fragment starts
    /// in the middle of a word, which is what tells a bold closer from a bold opener.
    /// </summary>
    public static string RenderInline(string text, int width, bool continuesWord, TuiToken? ink = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(PresentationInline(text, continuesWord).Select(run => run.Dim
            ? TuiPalette.DimPaint(run.Text)
            : TuiPalette.Paint(
                run.Bold ? TuiPalette.BoldPaint(run.Text) : run.Text,
                ink is { } tone && run.Token == TuiToken.Ink ? tone : run.Token)));
    }

    private static bool IsMarkerChar(char c) =>
        c is '*' or '_' or '`' or '~' or '[' or ']' or '\\';


     /// <summary>
    /// A row the transcript's table renderer may group: outer pipes plus at least two
    /// separators. Inner-pipe prose stays on the normal inline path.
    /// </summary>
    private static bool IsTableCandidate(string line)
    {
        var trimmed = line.AsSpan().Trim();
        if (trimmed.Length < 3)
        {
            return false;
        }

        if (trimmed[0] != '|' && trimmed[^1] != '|')
        {
            return false;
        }

        var pipes = 0;
        foreach (var c in trimmed)
        {
            if (c == '|')
            {
                pipes++;
            }
        }

        return pipes >= 2;
    }

    private static bool IsFenceLine(string line)
    {
        var trimmed = line.AsSpan().TrimStart();
        return trimmed.StartsWith(FenceChars, StringComparison.Ordinal)
            || trimmed.StartsWith("~~~", StringComparison.Ordinal);
    }

    private static bool TryRule(string line, out string rule)
    {
        var trimmed = line.Trim();
        if (trimmed.Length >= 3
            && (trimmed.All(c => c == '-') || trimmed.All(c => c == '*') || trimmed.All(c => c == '_')))
        {
            rule = new string('─', 40);
            return true;
        }

        rule = string.Empty;
        return false;
    }

    private static bool TryQuote(string line, out string quoted)
    {
        var trimmed = line.TrimStart();
        if (trimmed.StartsWith("> ", StringComparison.Ordinal) || trimmed == ">")
        {
            quoted = trimmed.Length > 1 ? trimmed[2..] : string.Empty;
            return true;
        }

        quoted = string.Empty;
        return false;
    }

    private static bool TryHeading(string line, out string heading, out int level)
    {
        var trimmed = line.AsSpan().TrimStart();
        level = 0;
        while (level < trimmed.Length && trimmed[level] == '#')
        {
            level++;
        }

        if (level is 0 or > 6 || level >= trimmed.Length || trimmed[level] != ' ')
        {
            heading = string.Empty;
            level = 0;
            return false;
        }

        heading = trimmed[(level + 1)..].TrimEnd().ToString();
        return true;
    }

    private static bool TryBullet(string line, out string bullet)
    {
        var trimmed = line.AsSpan().TrimStart();
        if (trimmed.Length >= 2 && trimmed[0] is '-' or '*' or '+' && trimmed[1] == ' ')
        {
            bullet = trimmed[2..].TrimEnd().ToString();
            return true;
        }

        bullet = string.Empty;
        return false;
    }

    /// <summary>
    /// A pipe-bracketed table row: the leading and trailing pipes are fences, the cells
    /// between are trimmed and rejoined with a visible column separator. A second pipe is
    /// required, so a lone leading pipe stays prose.
    /// </summary>
    private static bool TryTable(string line, out string row)
    {
        var trimmed = line.Trim();
        if (trimmed.Length < 2 || trimmed[0] != '|' || trimmed.IndexOf('|', 1) < 0)
        {
            row = string.Empty;
            return false;
        }

        var cells = trimmed.Split('|');
        var start = cells[0].Length == 0 ? 1 : 0;
        var end = cells[^1].Length == 0 ? cells.Length - 1 : cells.Length;
        var parts = new List<string>(Math.Max(0, end - start));
        for (var i = start; i < end; i++)
        {
            parts.Add(cells[i].Trim());
        }

        row = string.Join(" │ ", parts);
        return row.Length > 0;
    }

    /// <summary>One list row: how deep it sits, its number (null for a bullet) and its text.</summary>
    private readonly record struct ListItem(int Depth, string? Marker, string Body)
    {
        /// <summary>Leading cells: two for the top level, two more for each level below.</summary>
        public int Indent => 2 + 2 * Depth;
    }

    /// <summary>
    /// A bullet or numbered item at any depth. The leading spaces set the depth, so a child
    /// written under a numbered item (three spaces) lands one level down just like a child
    /// written under a bullet (two spaces).
    /// </summary>
    private static bool TryListItem(string line, out ListItem item)
    {
        var spaces = 0;
        while (spaces < line.Length && line[spaces] == ' ')
        {
            spaces++;
        }

        var depth = Math.Min(4, spaces / 2);
        if (TryBullet(line, out var bullet))
        {
            item = new ListItem(depth, null, bullet);
            return true;
        }

        if (TryOrdered(line, out var marker, out var ordered))
        {
            item = new ListItem(depth, marker, ordered);
            return true;
        }

        item = default;
        return false;
    }

    /// <summary>
    /// The bullet glyph, its tone and the tone for the item's own text. A task item swaps the
    /// bullet for its state: done work recedes, open work stays at body weight.
    /// </summary>
    private static (string Glyph, TuiToken Tone, TuiToken? Ink) BulletGlyph(ListItem item)
    {
        if (item.Body.StartsWith("[x] ", StringComparison.OrdinalIgnoreCase))
        {
            return ("✓", TuiToken.Ok, TuiToken.Soft);
        }

        if (item.Body.StartsWith("[ ] ", StringComparison.Ordinal))
        {
            return ("○", TuiToken.Meta, null);
        }

        return (item.Depth >= 2 ? "◦" : "•", TuiToken.Meta, null);
    }

    /// <summary>The item's text with a leading task checkbox taken off.</summary>
    private static string ItemText(ListItem item) =>
        item.Marker is null && BulletGlyph(item).Glyph is "✓" or "○" ? item.Body[4..] : item.Body;

    /// <summary>Headings one and two are the section voice; deeper ones step back to grey.</summary>
    private static TuiToken HeadingToken(int level) => level <= 2 ? TuiToken.Warn : TuiToken.Soft;

    private static bool TryOrdered(string line, out string marker, out string body)
    {
        var trimmed = line.AsSpan().TrimStart();
        var digits = 0;
        while (digits < trimmed.Length && char.IsAsciiDigit(trimmed[digits]))
        {
            digits++;
        }

        if (digits is 0 or > 3
            || digits + 1 >= trimmed.Length
            || trimmed[digits] != '.'
            || trimmed[digits + 1] != ' ')
        {
            marker = string.Empty;
            body = string.Empty;
            return false;
        }

        marker = trimmed[..(digits + 1)].ToString();
        body = trimmed[(digits + 2)..].TrimEnd().ToString();
        return true;
    }

    private static string CodeRow(string line, int width)
    {
        var body = TuiText.Truncate(TuiText.Strip(line), Math.Max(1, width - TuiText.VisibleWidth(Gutter)));
        // Code is the content the operator came to read: paint it at ink weight and let the
        // gutter recede, instead of dimming both into one grey band.
        return TuiPalette.Paint(Gutter, TuiToken.Line) + TuiPalette.Paint(body, TuiToken.Ink);
    }

    /// <summary>
    /// Wraps styled text on visible width. The first row keeps its original prefix (the
    /// bullet, ordered marker or quote gutter); continuation rows re-emit the indentation.
    /// A quote gutter is repeated because it is part of the quote's shape, while a bullet
    /// marker belongs to the first row only and later rows align under its text.
    /// </summary>
    private static IReadOnlyList<string> Wrap(string styled, int width, int indent)
    {
        if (width <= 0)
        {
            return [styled];
        }

        var plain = TuiText.Strip(styled);
        if (TuiText.VisibleWidth(plain) <= width)
        {
            return [styled];
        }

        var (prefix, body) = SplitPrefix(styled, indent);
        var continuation = TuiText.Strip(prefix).Contains('│')
            ? prefix
            : new string(' ', indent);
        var rows = WrapStyled(body, width, indent, prefix, continuation);
        return rows.Count == 0 ? [styled] : rows;
    }

    /// <summary>Splits a styled line after the visible prefix width, keeping escapes whole.</summary>
    private static (string Prefix, string Body) SplitPrefix(string styled, int indent)
    {
        if (indent <= 0)
        {
            return (string.Empty, styled);
        }

        var index = 0;
        var used = 0;
        while (index < styled.Length && used < indent)
        {
            if (styled[index] == '\u001b')
            {
                index = TuiText.SkipEscapeSequence(styled, index);
                continue;
            }

            var (codePoint, consumed) = TuiText.ReadRune(styled, index);
            if (consumed <= 0)
            {
                break;
            }

            used += TuiText.RuneWidth(codePoint);
            index += consumed;
        }

        return (styled[..index], styled[index..]);
    }

    private static IReadOnlyList<string> WrapStyled(
        string styled, int width, int indent, string prefix, string continuation)
    {
        var rows = new List<string>();
        var current = new StringBuilder();
        var used = 0;
        var limit = Math.Max(1, width - indent);
        // SGR state carried into the next row: a styled run that crosses a wrap
        // boundary must keep its colour/bold on the continuation row, otherwise the
        // remainder of the run is painted plain.
        var activeSgr = string.Empty;
        var continuationStart = continuation;

        void Commit()
        {
            if (current.Length == 0)
            {
                return;
            }

            rows.Add((rows.Count == 0 ? prefix : continuationStart) + current);
            current.Clear();
            used = 0;
            continuationStart = continuation + activeSgr;
        }

        void Append(string text)
        {
            current.Append(text);
            activeSgr = TrackActiveSgr(activeSgr, text);
        }

        foreach (var run in SplitRuns(styled))
        {
            foreach (var word in run.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var text = word;
                var wordWidth = TuiText.VisibleWidth(text);
                if (wordWidth == 0)
                {
                    // A reset/escape-only fragment separates nothing: it belongs to the
                    // row exactly where it appeared and must not add a visible space.
                    Append(text);
                    continue;
                }

                if (used > 0 && used + 1 + wordWidth > limit)
                {
                    Commit();
                }

                if (used > 0)
                {
                    current.Append(' ');
                    used += 1;
                }

                if (wordWidth > limit)
                {
                    // A URL or hash wider than the line must wrap, not lose its tail. The
                    // first chunk joins the current row; later chunks become their own row
                    // and keep the continuation indentation.
                    var chunks = TuiText.HardWrapLine(text, limit);
                    for (var chunkIndex = 0; chunkIndex < chunks.Count; chunkIndex++)
                    {
                        var chunk = chunks[chunkIndex];
                        var chunkWidth = TuiText.VisibleWidth(chunk);
                        if (chunkWidth == 0)
                        {
                            Append(chunk);
                            continue;
                        }

                        if (used > 0 && used + 1 + chunkWidth > limit)
                        {
                            Commit();
                        }

                        if (used > 0)
                        {
                            current.Append(' ');
                            used += 1;
                        }

                        if (chunkIndex < chunks.Count - 1)
                        {
                            Append(chunk);
                            Commit();
                        }
                        else
                        {
                            Append(chunk);
                            used += chunkWidth;
                        }
                    }

                    continue;
                }

                Append(text);
                used += wordWidth;
            }
        }

        Commit();
        return rows;
    }

    /// <summary>
    /// The SGR state after appending <paramref name="text"/>: reset sequences clear
    /// it, a sequence that starts with a reset (e.g. <c>0;1</c>) replaces it, and any
    /// other SGR accumulates. Non-SGR escapes are ignored.
    /// </summary>
    private static string TrackActiveSgr(string active, string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            var escape = text.IndexOf('\u001b', index);
            if (escape < 0)
            {
                break;
            }

            if (escape + 1 >= text.Length || text[escape + 1] != '[')
            {
                index = escape + 1;
                continue;
            }

            var cursor = escape + 2;
            while (cursor < text.Length && (text[cursor] < '@' || text[cursor] > '~'))
            {
                cursor++;
            }

            if (cursor >= text.Length)
            {
                break;
            }

            var sequence = text[escape..(cursor + 1)];
            if (text[cursor] == 'm')
            {
                active = SgrAfter(active, sequence);
            }

            index = cursor + 1;
        }

        return active;
    }

    private static string SgrAfter(string active, string sequence)
    {
        var body = sequence[2..^1];
        if (body.Length == 0)
        {
            return string.Empty;
        }

        var parts = body.Split(';');
        var allReset = parts.All(part => part.Length == 0 || part == "0");
        if (allReset)
        {
            return string.Empty;
        }

        // A leading reset inside the sequence (0;1m) replaces the previous state;
        // re-emitting the whole sequence reproduces reset plus the new attributes.
        return parts[0].Length == 0 || parts[0] == "0" ? sequence : active + sequence;
    }

    private static IEnumerable<string> SplitRuns(string styled)
    {
        var buffer = new StringBuilder();
        foreach (var c in styled)
        {
            if (c == '\u001b')
            {
                if (buffer.Length > 0)
                {
                    yield return buffer.ToString();
                    buffer.Clear();
                }
            }

            buffer.Append(c);
        }

        if (buffer.Length > 0)
        {
            yield return buffer.ToString();
        }
    }
}
