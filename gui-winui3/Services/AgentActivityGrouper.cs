using RuAgent.Protocol.Harness;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// Feed presentation policy applied in place after every activity mutation:
/// - Thinking rows always stay in the feed (running shows "Thinking", settled
///   shows "Thought for Xs"): hiding them left the assistant bubble empty
///   while the model worked, unlike Codex/OpenCode.
/// - Consecutive identical completed rows (same kind and target) keep the
///   last one.
/// - Consecutive completed reads (or lists) of different targets keep one
///   summary row at the first row ("Read 3 files", "Listed 2 folders"), hide
///   the following rows and carry their original lines as expandable details.
///   Running, waiting, failed and image-bearing rows stay visible and break
///   the run.
/// - A long run of screenshots (computer use takes one per step) keeps only the
///   newest at card size; the older ones draw as one compact line each.
/// Running, waiting and failed rows are never collapsed.
/// </summary>
internal static class AgentActivityGrouper
{
    /// <summary>
    /// How many screenshot rows a feed holds before the older ones compact. Two frames still
    /// read as a before/after pair; the third makes it a run.
    /// </summary>
    internal const int CompactScreenshotThreshold = 3;

    public static void Reconcile(IList<AgentActivityItem> items)
    {
        if (items is null)
        {
            return;
        }

        var visible = new bool[items.Count];
        var durations = new int[items.Count];
        var repeated = new bool[items.Count];
        var compact = new bool[items.Count];
        var groupKinds = new AgentActivityFeedGroupKind[items.Count];
        var groupCounts = new int[items.Count];
        var groupDetails = new List<AgentActivityFeedGroupDetail>?[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            // Narration is the model's own sentence, and the same sentence
            // streams into the prose beside it: showing the row too prints
            // every narration twice. The prose keeps the words.
            visible[i] = items[i].Kind != AgentActivityKind.Narration;
        }

        CollapseConsecutiveReadsAndLists(items, visible, durations, groupKinds, groupCounts, groupDetails);
        CollapseIdenticalCompleted(items, visible, durations, repeated);
        CompactOlderScreenshots(items, visible, compact);
        // Publish only final derived values. Resetting bindings first briefly
        // revealed collapsed rows/details on every unrelated feed update.
        for (int i = 0; i < items.Count; i++)
        {
            items[i].IsVisibleInFeed = visible[i];
            items[i].CollapsedDurationMs = durations[i];
            // Publish the final membership in one pass: a row leaving a group clears
            // its summary only after its visibility is settled.
            items[i].SetFeedGroup(visible[i] ? groupKinds[i] : AgentActivityFeedGroupKind.None,
                visible[i] ? groupCounts[i] : 0,
                visible[i] ? groupDetails[i] : null);
            items[i].SetDetailRepeated(repeated[i]);
            items[i].SetToolImageCompact(compact[i]);
        }
    }

    /// <summary>
    /// Marks every screenshot row but the newest as compact once the feed holds a run of them.
    /// Only screenshots compact: an image the agent read from the workspace is content the
    /// reader asked about and keeps its card. A shorter list stays expanded so a single
    /// screenshot and a before/after pair never shrink.
    /// </summary>
    private static void CompactOlderScreenshots(IList<AgentActivityItem> items, bool[] visible, bool[] compact)
    {
        var screenshots = new List<int>();
        for (int i = 0; i < items.Count; i++)
        {
            if (visible[i] && items[i].ShowToolImageCard && items[i].IsToolImageScreenshot)
            {
                screenshots.Add(i);
            }
        }

        if (screenshots.Count < CompactScreenshotThreshold)
        {
            return;
        }

        for (int n = 0; n < screenshots.Count - 1; n++)
        {
            compact[screenshots[n]] = true;
        }
    }

    /// <summary>
    /// Settles rows still in the running state when the run ends: an activity
    /// frame can lose the race with the run's terminal transition, and a row left
    /// running would keep its progress affordance forever.
    /// </summary>
    public static void SettleRunningRows(IList<AgentActivityItem> items)
    {
        if (items is null)
        {
            return;
        }

        foreach (var item in items)
        {
            item.SettleInterruptedRun();
        }
    }

    /// <summary>
    /// Folds a run of consecutive completed read rows (or list rows) into its first
    /// row, which stays the stable header when more rows join. The count is distinct
    /// targets: reading the same file twice counts once, and a row without a target
    /// name counts as its own. The original lines become the expandable details. A
    /// one-target run falls through to the identical-row collapse; image rows are
    /// content and never fold.
    /// </summary>
    private static void CollapseConsecutiveReadsAndLists(
        IList<AgentActivityItem> items, bool[] visible, int[] durations,
        AgentActivityFeedGroupKind[] groupKinds, int[] groupCounts,
        List<AgentActivityFeedGroupDetail>?[] groupDetails)
    {
        int index = 0;
        while (index < items.Count)
        {
            var kind = GroupKindFor(items[index]);
            if (kind == AgentActivityFeedGroupKind.None || !CanJoinGroup(items[index], visible[index]))
            {
                index++;
                continue;
            }

            int start = index;
            var identities = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (index < items.Count
                && GroupKindFor(items[index]) == kind
                && CanJoinGroup(items[index], visible[index]))
            {
                identities.Add(GroupIdentity(items[index]));
                index++;
            }

            int end = index - 1;
            if (end - start + 1 < 2 || identities.Count < 2)
            {
                continue;
            }

            var details = new List<AgentActivityFeedGroupDetail>(end - start + 1);
            for (int member = start; member <= end; member++)
            {
                details.Add(items[member].BuildFeedGroupDetail());
            }

            for (int member = start + 1; member <= end; member++)
            {
                durations[start] += (items[member].DurationMs ?? 0) + durations[member];
                visible[member] = false;
            }

            groupKinds[start] = kind;
            groupCounts[start] = identities.Count;
            groupDetails[start] = details;
        }
    }

    private static bool CanJoinGroup(AgentActivityItem item, bool visible) =>
        visible
        && item.State == AgentActivityState.Completed
        && item.ImagePayloadId is null;

    /// <summary>
    /// The read/list families the separate summary already recognizes: regular
    /// reads (including legacy Explore rows that name a file), tool lists and
    /// legacy unnamed Explore rows. Help-docs and glob searches stay their own rows.
    /// </summary>
    private static AgentActivityFeedGroupKind GroupKindFor(AgentActivityItem item) => item.Kind switch
    {
        AgentActivityKind.Analyze when item.ToolDisplay != "Docs" => AgentActivityFeedGroupKind.Read,
        AgentActivityKind.Explore when item.ToolDisplay == "List" => AgentActivityFeedGroupKind.List,
        AgentActivityKind.Explore when item.ToolDisplay == "Glob" => AgentActivityFeedGroupKind.None,
        AgentActivityKind.Explore when !string.IsNullOrWhiteSpace(item.FileName) => AgentActivityFeedGroupKind.Read,
        AgentActivityKind.Explore => AgentActivityFeedGroupKind.List,
        _ => AgentActivityFeedGroupKind.None,
    };

    private static string GroupIdentity(AgentActivityItem item) =>
        !string.IsNullOrWhiteSpace(item.FileName)
            ? "file:" + item.FileName!.Trim()
            : "activity:" + item.ActivityId;

    private static void CollapseIdenticalCompleted(
        IList<AgentActivityItem> items, bool[] visible, int[] durations, bool[] repeated)
    {
        for (int i = 1; i < items.Count; i++)
        {
            var previous = items[i - 1];
            var current = items[i];
            if (!visible[i]
                || current.State != AgentActivityState.Completed
                || previous.State != AgentActivityState.Completed
                || !visible[i - 1])
            {
                continue;
            }

            // A row carrying a tool image is content the row exists for. Two screenshots
            // with the same label would otherwise fold into one and take a picture away,
            // so an image on either side of the pair keeps both rows in the feed.
            if (current.ImagePayloadId is not null || previous.ImagePayloadId is not null)
            {
                continue;
            }

            // Thinking rows never collapse -- their duration is the only report
            // of where the step's time went -- but a model that reuses one
            // deliberation across steps used to print that same paragraph once
            // per step. The row stays, with its own duration; only the repeat is
            // dropped, and the value stays on the item.
            if (current.Kind == AgentActivityKind.Thinking)
            {
                if (previous.Kind == AgentActivityKind.Thinking
                    && string.Equals(current.Detail, previous.Detail, StringComparison.Ordinal))
                {
                    repeated[i] = true;
                }

                continue;
            }

            // The key covers everything the row renders (kind, target, counts,
            // deltas, detail preview, safe code). DurationMs is excluded on
            // purpose: only Thinking renders a duration and Thinking never
            // collapses, so two otherwise identical rows read exactly the same.
            if (current.Kind == previous.Kind
                && string.Equals(current.FileName, previous.FileName, StringComparison.Ordinal)
                && string.Equals(current.Symbol, previous.Symbol, StringComparison.Ordinal)
                && string.Equals(current.ToolDisplay, previous.ToolDisplay, StringComparison.Ordinal)
                && Nullable.Equals(current.Count, previous.Count)
                && Nullable.Equals(current.Added, previous.Added)
                && Nullable.Equals(current.Removed, previous.Removed)
                && string.Equals(current.Detail, previous.Detail, StringComparison.Ordinal)
                && string.Equals(current.SafeCode, previous.SafeCode, StringComparison.Ordinal))
            {
                // Fold the hidden row's duration into the survivor so the total
                // time is preserved instead of silently dropped.
                durations[i] += (previous.DurationMs ?? 0) + durations[i - 1];
                visible[i - 1] = false;
            }
        }
    }
}
