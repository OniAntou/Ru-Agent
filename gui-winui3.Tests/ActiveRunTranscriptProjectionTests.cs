using System.Collections.ObjectModel;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class ActiveRunTranscriptProjectionTests
{
    [Fact]
    public void A_bubble_rebuilt_on_reopen_keeps_the_runs_start_for_its_live_clock()
    {
        // Regression: switching sessions and back rebuilt the live bubble stamped "now",
        // so the summary's elapsed clock restarted from 0:00.
        var messages = new List<ChatMessageItem>();
        var started = DateTime.Now.AddMinutes(-7);

        var adopted = ActiveRunTranscriptProjection.Adopt(messages, new(), "session-a", "run-active", started);

        Assert.Equal(started, adopted.Timestamp);
        // A later start never moves an older origin forward.
        ActiveRunTranscriptProjection.Adopt(messages, new(), "session-a", "run-active", DateTime.Now);
        Assert.Equal(started, adopted.Timestamp);
    }

    [Fact]
    public void Adopted_run_promotes_its_replayed_bubble_and_reattaches_live_activities()
    {
        var previous = new ChatMessageItem { Role = "assistant", SourceRunId = "run-old" };
        var replayedActivity = Activity("replayed");
        var active = new ChatMessageItem
        {
            Role = "assistant",
            SessionId = "session-a",
            SourceRunId = "run-active",
            AgentActivities = new() { replayedActivity },
        };
        var messages = new List<ChatMessageItem> { previous, active };
        var feed = new AgentActivityFeedPresenter();
        feed.RegisterReplayedMessages(messages);
        var liveActivities = new ObservableCollection<AgentActivityItem>();
        feed.Apply(ActivityModel("incoming"), liveActivities);
        feed.Apply(ActivityModel("replayed"), liveActivities);

        var adopted = ActiveRunTranscriptProjection.Adopt(
            messages, liveActivities, "session-a", "run-active");

        Assert.Same(active, adopted);
        Assert.False(previous.IsStreaming);
        Assert.True(active.IsStreaming);
        Assert.Equal("run-active", active.SourceRunId);
        Assert.Same(liveActivities, active.AgentActivities);
        Assert.Equal(new[] { "replayed", "incoming" }, liveActivities.Select(item => item.ActivityId));

        var update = feed.Apply(ActivityModel("replayed") with { Detail = "updated from live frame" }, liveActivities);
        Assert.NotNull(update);
        Assert.False(update.Value.Added);
        Assert.Same(replayedActivity, update.Value.Item);
        Assert.Equal("updated from live frame", replayedActivity.Detail);
        Assert.Equal(2, liveActivities.Count);

        var summary = AgentActivitySummaryProjection.ForMessage(active);
        Assert.Contains("Working", summary.Title, StringComparison.Ordinal);

        active.IsStreaming = false;
        Assert.DoesNotContain("Working", AgentActivitySummaryProjection.ForMessage(active).Title, StringComparison.Ordinal);
    }

    [Fact]
    public void Adopted_run_creates_one_live_bubble_only_when_replay_has_no_assistant_row()
    {
        var messages = new List<ChatMessageItem>
        {
            new() { Role = "user", Content = "prompt", SourceRunId = "run-active" },
        };
        var activities = new ObservableCollection<AgentActivityItem>();

        var adopted = ActiveRunTranscriptProjection.Adopt(messages, activities, "session-a", "run-active");

        Assert.Same(adopted, Assert.Single(messages, message => message.Role == "assistant"));
        Assert.True(adopted.IsStreaming);
        Assert.Same(activities, adopted.AgentActivities);
        Assert.Equal("session-a", adopted.SessionId);
        Assert.Equal("run-active", adopted.SourceRunId);

        Assert.Same(adopted, ActiveRunTranscriptProjection.Adopt(
            messages, activities, "session-a", "run-active"));
        Assert.Single(messages, message => message.Role == "assistant");
    }

    [Fact]
    public void Adopting_a_model_step_in_progress_keeps_its_thinking_row_for_previews_and_the_real_completion()
    {
        // Shape the Host's activity replay returns for a running step: the durable started
        // Thinking row with no duration/details yet. Reopening the session rebuilds it onto
        // an assistant bubble before the live feed reattaches.
        var started = new AgentActivityItem(new AgentActivityModel(
            "act_running_step",
            AgentActivityKind.Thinking,
            AgentActivityState.Started,
            FileName: null,
            LineStart: null,
            LineEnd: null,
            Symbol: null,
            Count: null,
            Added: null,
            Removed: null,
            DurationMs: null,
            SafeCode: "in_progress",
            ToolDisplay: null,
            DurableSequence: 4,
            TransientSequence: null));
        var replay = new SessionRunReplay("run-active", [started], [], StartedAt: DateTimeOffset.Now.AddSeconds(-5));
        var messages = SessionTranscriptBuilder.Build(
            [new SessionHistoryEntry("user", "prompt", "run-active")], [replay], "session-a");
        var presenter = new AgentActivityFeedPresenter();
        presenter.RegisterReplayedMessages(messages);
        var liveActivities = new ObservableCollection<AgentActivityItem>();

        var adopted = ActiveRunTranscriptProjection.Adopt(messages, liveActivities, "session-a", "run-active");

        var row = Assert.Single(liveActivities);
        Assert.Same(started, row);
        Assert.Same(liveActivities, adopted.AgentActivities);
        Assert.Equal(AgentActivityState.Started, row.State);
        Assert.True(row.IsRunning);

        // The first transient reasoning line names this rebuilt row and fills it in.
        Assert.True(presenter.ApplyThinkingPreview("act_running_step", "Inspecting the open files"));
        Assert.Equal("Inspecting the open files", row.ThinkingPreview);

        // The live completion frame updates that same row instead of adding a second one.
        var update = presenter.Apply(new AgentActivityModel(
            "act_running_step",
            AgentActivityKind.Thinking,
            AgentActivityState.Completed,
            FileName: null,
            LineStart: null,
            LineEnd: null,
            Symbol: null,
            Count: null,
            Added: null,
            Removed: null,
            DurationMs: 3200,
            SafeCode: "succeeded",
            ToolDisplay: null,
            DurableSequence: null,
            TransientSequence: null,
            Detail: "Inspected the open files"), liveActivities);

        Assert.NotNull(update);
        Assert.False(update.Value.Added);
        Assert.True(update.Value.Changed);
        Assert.Same(row, update.Value.Item);
        Assert.Same(row, Assert.Single(liveActivities));
        Assert.Equal(AgentActivityState.Completed, row.State);
        Assert.False(row.IsRunning);
        Assert.Equal(3200, row.DurationMs);
        Assert.Equal("Inspected the open files", row.Detail);
    }

    private static AgentActivityItem Activity(string id) => new(ActivityModel(id));

    private static AgentActivityModel ActivityModel(string id) => new(
        id,
        AgentActivityKind.Explore,
        AgentActivityState.Completed,
        null, null, null, null, null, null, null, null,
        "succeeded", "Read file", null, null);
}
