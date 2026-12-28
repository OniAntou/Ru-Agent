using Markdig.Extensions.Mathematics;
using Markdig.Syntax;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Documents;

namespace RuApp.Controls;

public sealed partial class MarkdownBlock
{
    private sealed record RenderedBlock(MarkdownRenderKey Key, Paragraph[] Paragraphs,
        List<(FrameworkElement Element, double Inset)> Embedded, bool Settled, List<QuoteSpan> Quotes,
        Run[] CodeRuns, bool IsChoices, CodeCardState? CodeCard);

    private readonly List<RenderedBlock> _renderedBlocks = [];

    /// <summary>
    /// First rendered row whose decoration (code chips, quote bars) must be rebuilt on the
    /// next draw. Appending streamed rows leaves the earlier rows' geometry in place; a
    /// width change or a layout-affecting card toggle falls back to a full redraw.
    /// </summary>
    private int _decorationsDirtyFrom;

    private void UpdateRenderedBlocks(string source, double bodySize)
    {
        var document = MarkdownEngine.Parse(source);
        var keys = MarkdownRenderPlan.Keys(document, source);
        bool sameSize = Math.Abs(bodySize - _lastRenderedSize) < 0.01;
        int retained = sameSize
            ? MarkdownRenderPlan.RetainedPrefix(_renderedBlocks.Select(row => row.Key).ToArray(), keys) : 0;
        retained = MarkdownPictures.Retained(retained,
            _renderedBlocks.Select(row => (row.Settled, row.Key.Source)).ToArray(),
            index => MarkdownPictures.IsSettled(index, document.Count, IsStreaming));
        var style = PictureStyle(bodySize);
        // A streaming code card changes its block key on every delta. Keep the card
        // (and its paragraph) in place when this exact position still renders as a
        // code card in the same language, instead of rebuilding the control and
        // losing wrap, line numbers, scroll offset and selection.
        if (sameSize && retained < _renderedBlocks.Count && retained < document.Count
            && _renderedBlocks[retained] is { CodeCard: { } card, Paragraphs.Length: 1 } previous
            && previous.Key.Kind == document[retained].GetType())
        {
            bool retainedSettled = MarkdownPictures.IsSettled(retained, document.Count, IsStreaming);
            var retainedPictures = new MarkdownPictureContext(retainedSettled, style);
            if (BlockRenderer.TryGetReusableCodeCard(document[retained], retainedPictures, AllowReplyWidgets,
                    card.Language, out var cardSource, out var complete))
            {
                card.Update(cardSource, complete);
                _renderedBlocks[retained] = previous with { Key = keys[retained], Settled = retainedSettled };
                // The card keeps the same inline code runs; only rows at or after it can
                // move, so leave earlier chips and quote bars in place.
                _decorationsDirtyFrom = Math.Min(_decorationsDirtyFrom, retained);
                retained++;
            }
        }
        _decorationsDirtyFrom = Math.Min(_decorationsDirtyFrom, retained);
        var staged = new List<RenderedBlock>();
        // Construct the changed suffix before touching the visible tree. Each
        // paragraph/InlineUIContainer keeps exactly one native parent.
        for (int index = retained; index < document.Count; index++)
        {
            var embedded = new List<(FrameworkElement Element, double Inset)>();
            bool settled = MarkdownPictures.IsSettled(index, document.Count, IsStreaming);
            var pictures = new MarkdownPictureContext(settled, style);
            var quotes = new List<QuoteSpan>();
            var renderer = new BlockRenderer(bodySize, Foreground,
                (element, inset) => FitEmbeddedBlock(element, inset, embedded), OpenLocalLink, pictures, quotes,
                AllowReplyWidgets
                    ? new ReplyWidgets(label => ChoiceSelected?.Invoke(this, new ReplyChoiceEventArgs(label)), () => ChoicesOpen)
                    : null,
                AllowSessionReferenceLinks,
                id => SessionReferenceOpened?.Invoke(id));
            var paragraphs = renderer.BuildBlocks(document[index], 0).ToArray();
            bool choices = document[index] is FencedCodeBlock { Parent: MarkdownDocument } fence
                && Services.ReplyChoices.IsChoices(fence.Info);
            var builtCard = document[index] is CodeBlock ? renderer.BuiltCodeCard : null;
            staged.Add(new(keys[index], paragraphs, embedded, settled, quotes, InlineCodeRuns(paragraphs),
                choices, builtCard));
        }

        int paragraphCount = _renderedBlocks.Take(retained).Sum(row => row.Paragraphs.Length);
        while (_richTextBlock.Blocks.Count > paragraphCount)
            _richTextBlock.Blocks.RemoveAt(_richTextBlock.Blocks.Count - 1);
        _renderedBlocks.RemoveRange(retained, _renderedBlocks.Count - retained);
        foreach (var row in staged)
        {
            foreach (var paragraph in row.Paragraphs) _richTextBlock.Blocks.Add(paragraph);
            _renderedBlocks.Add(row);
        }
        _embeddedBlocks.Clear();
        foreach (var row in _renderedBlocks) _embeddedBlocks.AddRange(row.Embedded);
        QueueQuoteBars();
    }

    /// <summary>
    /// The code spans of a block, in order: every run set in the mono face. Code cards
    /// live in their own control inside an InlineUIContainer, so they are not walked.
    /// </summary>
    private static Run[] InlineCodeRuns(IEnumerable<Paragraph> paragraphs)
    {
        var runs = new List<Run>();
        void Walk(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is Run { FontFamily.Source: var face } run && face == MonoFont.Source) runs.Add(run);
                else if (inline is Span span) Walk(span.Inlines);
            }
        }

        foreach (var paragraph in paragraphs) Walk(paragraph.Inlines);
        return runs.ToArray();
    }

    /// <summary>Pictures take the reader's theme, text color and size.</summary>
    private Services.SandboxRenderStyle PictureStyle(double bodySize)
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        string ink = Foreground is Microsoft.UI.Xaml.Media.SolidColorBrush { Color: var color } && color.A == 255
            ? MarkdownPictures.Ink(color.R, color.G, color.B)
            : dark ? "#e3e5e9" : "#0f172a";
        return new Services.SandboxRenderStyle(dark, ink, bodySize);
    }

    /// <summary>
    /// Renders again once a reply stops streaming: the tail is settled now, so the
    /// diagram or formula that was still arriving is drawn (see
    /// <see cref="MarkdownPictures.Retained"/>); every other block is kept.
    /// </summary>
    private void SettleStreamingTail()
    {
        if (_lastRenderedText is not { } source || !MarkdownPictures.MayHold(source)) return;
        _lastRenderedText = null;
        RenderMarkdown();
    }

    /// <summary>A theme change redraws every picture in the new colors.</summary>
    private void RedrawForTheme()
    {
        if (_lastRenderedText is not { } source || !MarkdownPictures.MayHold(source)) return;
        _renderedBlocks.Clear();
        _lastRenderedText = null;
        RenderMarkdown();
    }
}
