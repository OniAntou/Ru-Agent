namespace RuAgent.Cli.Tui;

public sealed partial class TuiMarkdown
{
    /// <summary>Preview without advancing fence state or consuming a code-line number.</summary>
    public IReadOnlyList<TranscriptLine> PreviewPresentation(string line, int width)
    {
        var trimmed = line.TrimStart();
        if (!InFence && trimmed.Length > 0
            && (FenceChars.StartsWith(trimmed, StringComparison.Ordinal)
                || trimmed.StartsWith(FenceChars, StringComparison.Ordinal))) return [];
        var copy = new TuiMarkdown
        {
            HighlightCode = HighlightCode,
            _fence = _fence,
            _codeLine = _codeLine,
            _fenceLanguage = _fenceLanguage,
        };
        return copy.RenderPresentation(line, width);
    }

    /// <summary>
    /// The kind of block a complete raw line starts or continues. The transcript buffers the
    /// paragraph kinds and commits every other kind immediately, which is what lets a reflowed
    /// paragraph replace its preview instead of printing one row per source line.
    /// </summary>
    internal enum TuiLineKind
    {
        Blank,
        Paragraph,
        Heading,
        List,
        Quote,
        Rule,
        Fence,
        Table,
    }

    internal TuiLineKind Classify(string line)
    {
        if (InFence) return TuiLineKind.Fence;
        if (line.Length == 0) return TuiLineKind.Blank;
        if (IsFenceLine(line)) return TuiLineKind.Fence;
        if (TryRule(line, out _)) return TuiLineKind.Rule;
        if (TryQuote(line, out _)) return TuiLineKind.Quote;
        if (TryHeading(line, out _, out _)) return TuiLineKind.Heading;
        if (IsTableCandidate(line)) return TuiLineKind.Table;
        if (TryListItem(line, out _))
        {
            return TuiLineKind.List;
        }

        return TuiLineKind.Paragraph;
    }

    /// <summary>
    /// The closing rule for a fenced block: the language and number of code rows it held.
    /// Matches the classic renderer so replay and live frames tell the same story.
    /// </summary>
    private static IReadOnlyList<TranscriptLine> PresentationFenceFooter(string language, int lines, int width)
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
            new TranscriptRunBuilder()
                .Append(head, TuiToken.Meta)
                .Append(new string('─', tail), TuiToken.Line)
                .Line(),
        ];
    }
    /// <summary>One reflowed paragraph: soft line breaks become spaces, inline styles stay.</summary>
    public IReadOnlyList<TranscriptLine> RenderParagraphPresentation(string text) =>
        [new(PresentationInline(text))];

    /// <summary>Logical display rows with semantic styles; the screen alone wraps them.</summary>
    public IReadOnlyList<TranscriptLine> RenderPresentation(string line, int width)
    {
        ArgumentNullException.ThrowIfNull(line);
        // The screen needs the raw characters of a table row, including its pipes, before
        // it can recognize and re-render the table. Only an outer-pipe row qualifies: a
        // sentence that merely mentions a pipe (a shell command, a regex) used to lose all
        // of its inline markdown because of this early return.
        if (!InFence && IsTableCandidate(line)) return [TranscriptLine.Plain(line)];
        if (InFence)
        {
            if (IsFenceLine(line))
            {
                var footer = PresentationFenceFooter(_fenceLanguage, _codeLine, width);
                _fence = string.Empty;
                _codeLine = 0;
                _fenceLanguage = string.Empty;
                return footer;
            }
            var code = new TranscriptRunBuilder();
            if (IsChoicesFence)
            {
                var choice = line.Trim();
                return choice.Length == 0 ? [] : [code.Append("  • ", TuiToken.Meta).Append(choice, TuiToken.Ink).Line()];
            }

            _codeLine++;
            if (HighlightCode)
                return [code.Append($"{_codeLine,3} ", TuiToken.Line).Append("│ ", TuiToken.Line)
                    .Append(TuiCodeHighlight.Tokenize(line, _fenceLanguage)).Line()];
            return [code.Append(Gutter, TuiToken.Line).Append(line, TuiToken.Ink).Line()];
        }
        if (IsFenceLine(line))
        {
            _fence = FenceChars;
            _codeLine = 0;
            _fenceLanguage = FenceLanguage(line);
            if (_fenceLanguage.Length == 0 || width <= 4) return [];
            var head = "  ── " + _fenceLanguage + " ";
            return [new TranscriptRunBuilder().Append(head, TuiToken.Meta)
                .Append(new string('─', Math.Max(0, width - TuiText.VisibleWidth(head))), TuiToken.Line).Line()];
        }
        if (line.Length == 0) return [TranscriptLine.Plain(string.Empty)];
        if (TryRule(line, out var rule))
            return [new TranscriptRunBuilder().Append(TuiText.Pad("  " + rule, width), dim: true).Line()];
        if (TryQuote(line, out var quote))
            return [new TranscriptRunBuilder().Append(Gutter, dim: true).Append(Tone(PresentationInline(quote), TuiToken.Soft)).Line()];
        if (TryHeading(line, out var heading, out var level))
        {
            // Preserve the existing heading/inline reset boundaries without sending
            // those boundaries through ANSI. A styled inline closes the outer paint.
            var activeHeading = true;
            var runs = new List<TranscriptRun>();
            foreach (var run in PresentationInline(heading))
            {
                runs.Add(run with { Token = activeHeading && run.Token == TuiToken.Ink ? HeadingToken(level) : run.Token,
                    Bold = run.Bold || activeHeading });
                if (run.Token != TuiToken.Ink || run.Bold || run.Dim) activeHeading = false;
            }
            return [new(runs)];
        }
        if (TryTable(line, out var table)) return [new(PresentationInline(table))];
        if (TryListItem(line, out var item))
        {
            var row = new TranscriptRunBuilder().Append(new string(' ', item.Indent));
            if (item.Marker is { } number)
                return [row.Append(number, TuiToken.Meta).Append("  ").Append(PresentationInline(item.Body)).Line()];
            var (glyph, tone, ink) = BulletGlyph(item);
            var text = PresentationInline(ItemText(item));
            return [row.Append(glyph, tone).Append("  ").Append(ink is { } soft ? Tone(text, soft) : text).Line()];
        }
        return [new(PresentationInline(line))];
    }

    /// <summary>Re-tones the plain-ink runs of a fragment; styled runs (code, links) keep their own colour.</summary>
    private static IReadOnlyList<TranscriptRun> Tone(IReadOnlyList<TranscriptRun> runs, TuiToken ink) =>
        runs.Select(run => run.Token == TuiToken.Ink ? run with { Token = ink } : run).ToList();

    /// <summary>
    /// Inline runs for one fragment. Parsing goes through Markdig (CommonMark), so nesting,
    /// escapes and delimiters that arrive only half-complete degrade to literal text instead
    /// of being paired by a scanner.
    /// </summary>
    internal static IReadOnlyList<TranscriptRun> PresentationInline(string text, bool continuesWord = false)
    {
        // Kept for call-site compatibility: the old scanner needed the flag to tell an
        // emphasis closer from an opener. A real parser resolves that from the delimiters.
        _ = continuesWord;
        return MarkdigInline.Parse(text);
    }
}
