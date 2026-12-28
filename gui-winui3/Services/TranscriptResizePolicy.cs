using System;
using System.Collections.Generic;

namespace RuApp.Services;

/// <summary>
/// Decides whether a live width preview can reflow the visible transcript within the
/// frame budget, or whether the rows should keep their current width during the gesture
/// and be laid out once when it ends. The estimate is deliberately conservative: a long
/// Markdown row, or one carrying code cards, costs far more than its character count
/// suggests, while ordinary short chat rows stay cheap enough to preview live.
/// </summary>
public static class TranscriptResizePolicy
{
    /// <summary>Estimated layout units one live preview may spend reflowing visible rows.</summary>
    public const long LiveReflowBudget = 6_000;

    /// <summary>One fenced-code marker run: an opening or closing fence.</summary>
    public const long CodeFenceRunCost = 2_000;

    /// <summary>One inline-code marker run: the opening or closing backticks of a span.</summary>
    public const long InlineCodeRunCost = 100;

    /// <summary>How long after the last root/window resize report the deferred rows settle.</summary>
    public const int DeferredReflowDelayMilliseconds = 140;

    /// <summary>
    /// A cheap estimate of what reflowing one rendered Markdown row costs. Code cards and
    /// inline code carry embedded controls and decoration redraws, so backtick runs are
    /// weighted well above plain prose.
    /// </summary>
    public static long ReflowWeight(string? markdown)
    {
        if (string.IsNullOrEmpty(markdown)) return 0;
        long weight = markdown.Length;
        int index = 0;
        while (index < markdown.Length)
        {
            if (markdown[index] != '`')
            {
                index++;
                continue;
            }

            int start = index;
            while (index < markdown.Length && markdown[index] == '`') index++;
            weight += index - start >= 3 ? CodeFenceRunCost : InlineCodeRunCost;
        }

        return weight;
    }

    /// <summary>True when the visible rows are too expensive to reflow on every drag frame.</summary>
    public static bool ShouldDeferLiveReflow(IEnumerable<string?> visibleMarkdown)
    {
        ArgumentNullException.ThrowIfNull(visibleMarkdown);
        long weight = 0;
        foreach (var markdown in visibleMarkdown)
        {
            weight += ReflowWeight(markdown);
            if (weight >= LiveReflowBudget) return true;
        }

        return false;
    }
}
