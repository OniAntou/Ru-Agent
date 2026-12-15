using System.Text;
using RuAgent.Harness.Core.Context;
using Xunit;

namespace RuAgent.Harness.Core.Tests;

/// <summary>The session goal in the work state (ADR 0069).</summary>
public sealed class SessionGoalStateTests
{
    private const string Run = "run_33333333333333333333333333333333";
    private const string Event = "evt_44444444444444444444444444444444";

    private static SessionWorkState State(SessionWorkItem? objective) => new(
        new SessionId("11111111111111111111111111111111"),
        new WorkspaceId("ws_22222222222222222222222222222222"),
        new string('a', 64),
        new RunId(Run),
        1,
        Event,
        new SessionWorkFact("Move every service to the new client", Run, Event),
        [], [], false, false, [], [], [], null, null, objective);

    private static SessionWorkItem Goal(string text, SessionWorkItemStatus status = SessionWorkItemStatus.Open) =>
        new(text, status, SessionWorkItemSource.Model, Run, Event);

    [Fact]
    public void Codec_roundtrips_the_goal_and_a_state_without_one_keeps_the_old_shape()
    {
        var restored = SessionWorkStateCodec.Deserialize(SessionWorkStateCodec.Serialize(State(Goal("Every service uses the new client"))));
        Assert.Equal(Goal("Every service uses the new client"), restored.Objective);

        var bytes = SessionWorkStateCodec.Serialize(State(null));
        Assert.DoesNotContain("objective", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        Assert.Null(SessionWorkStateCodec.Deserialize(bytes).Objective);
    }

    [Fact]
    public void Codec_rejects_a_goal_with_unknown_fields()
    {
        var json = Encoding.UTF8.GetString(SessionWorkStateCodec.Serialize(State(Goal("Ship it"))));
        var tampered = json.Replace("\"text\":\"Ship it\"", "\"text\":\"Ship it\",\"extra\":1", StringComparison.Ordinal);
        Assert.NotEqual(json, tampered);
        Assert.Throws<InvalidDataException>(() => SessionWorkStateCodec.Deserialize(Encoding.UTF8.GetBytes(tampered)));
    }

    [Fact]
    public void A_goal_is_bounded_and_is_only_open_or_completed()
    {
        Assert.Throws<ArgumentException>(() => State(Goal(new string('x', SessionWorkState.MaximumObjectiveCharacters + 1))));
        Assert.Throws<ArgumentException>(() => State(Goal("Ship it", SessionWorkItemStatus.Unknown)));
        Assert.Equal(SessionWorkState.MaximumObjectiveCharacters,
            State(Goal(new string('x', SessionWorkState.MaximumObjectiveCharacters))).Objective!.Text.Length);
    }

    [Fact]
    public void A_new_run_keeps_the_goal_while_the_user_goal_moves_on()
    {
        var next = SessionWorkStateReducer.StartRun(State(Goal("Every service uses the new client")),
            new SessionId("11111111111111111111111111111111"), new WorkspaceId("ws_22222222222222222222222222222222"),
            new string('a', 64), new RunId("run_55555555555555555555555555555555"),
            new EventId("evt_66666666666666666666666666666666"), "now fix the billing service");

        Assert.Equal(Goal("Every service uses the new client"), next.Objective);
        Assert.Equal("now fix the billing service", next.UserGoal.Text);
    }

    [Fact]
    public void The_goal_is_rendered_apart_from_the_latest_request_with_its_status()
    {
        var open = SessionWorkStateRenderer.Render(State(Goal("Every service uses the new client")));
        Assert.Contains($"Session goal [open; set by the model with the goal tool; run:{Run}; event:{Event}]: Every service uses the new client", open, StringComparison.Ordinal);
        Assert.True(open.IndexOf("Session goal", StringComparison.Ordinal) < open.IndexOf("User goal", StringComparison.Ordinal));

        var done = SessionWorkStateRenderer.Render(State(Goal("Every service uses the new client", SessionWorkItemStatus.Completed)));
        Assert.Contains("Session goal [completed;", done, StringComparison.Ordinal);
        Assert.DoesNotContain("Session goal", SessionWorkStateRenderer.Render(State(null)), StringComparison.Ordinal);
    }
}
