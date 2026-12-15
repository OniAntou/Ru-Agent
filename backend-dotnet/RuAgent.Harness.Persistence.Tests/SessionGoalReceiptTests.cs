using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Context;
using Xunit;

namespace RuAgent.Harness.Persistence.Tests;

/// <summary>How a goal tool receipt changes the session goal (ADR 0069).</summary>
public sealed class SessionGoalReceiptTests
{
    private static readonly RunId FirstRun = new("run_" + new string('a', 32));
    private static readonly EventId FirstEvent = new("evt_" + new string('b', 32));
    private static readonly RunId LaterRun = new("run_" + new string('f', 32));
    private static readonly EventId LaterEvent = new("evt_" + new string('9', 32));

    private static SessionWorkState Empty() => new(new SessionId(new string('c', 32)), new WorkspaceId("ws_" + new string('d', 32)),
        new string('e', 64), FirstRun, 1, FirstEvent.Value, new SessionWorkFact("Move to the new client", FirstRun.Value, FirstEvent.Value),
        [], [], false, false, [], [], [], null, null, null);

    private static SessionWorkState Goal(SessionWorkState state, string arguments, bool succeeded = true, RunId? run = null, EventId? source = null)
    {
        using var args = JsonDocument.Parse(arguments);
        using var output = JsonDocument.Parse("{}");
        return SessionWorkStateReceiptReducer.Apply(state, new ModelToolCall("call", "goal", "1.0.0", args.RootElement.Clone()),
            output.RootElement.Clone(), succeeded, run ?? FirstRun, source ?? FirstEvent, DateTimeOffset.UtcNow)!;
    }

    [Fact]
    public void Set_stores_an_open_model_goal_with_its_source()
    {
        var state = Goal(Empty(), """{"action":"set","objective":"  Every service uses the new client  "}""");

        Assert.Equal(new SessionWorkItem("Every service uses the new client", SessionWorkItemStatus.Open,
            SessionWorkItemSource.Model, FirstRun.Value, FirstEvent.Value), state.Objective);
        Assert.False(state.HasUnrepresentedReceipts);
    }

    [Fact]
    public void Complete_marks_the_goal_done_from_the_completing_call_and_clear_removes_it()
    {
        var set = Goal(Empty(), """{"action":"set","objective":"Ship it"}""");
        var completed = Goal(set, """{"action":"complete"}""", run: LaterRun, source: LaterEvent);

        Assert.Equal(new SessionWorkItem("Ship it", SessionWorkItemStatus.Completed, SessionWorkItemSource.Model,
            LaterRun.Value, LaterEvent.Value), completed.Objective);
        Assert.Null(Goal(completed, """{"action":"clear"}""").Objective);
        Assert.Null(Goal(Empty(), """{"action":"complete"}""").Objective);
    }

    [Fact]
    public void A_failed_or_unreadable_goal_call_keeps_the_goal_and_marks_the_receipt_unrepresented()
    {
        var set = Goal(Empty(), """{"action":"set","objective":"Ship it"}""");

        var failed = Goal(set, """{"action":"clear"}""", succeeded: false);
        Assert.Equal(set.Objective, failed.Objective);
        Assert.True(failed.HasUnrepresentedReceipts);

        var tooLong = Goal(set, JsonSerializer.Serialize(new { action = "set", objective = new string('x', SessionWorkState.MaximumObjectiveCharacters + 1) }));
        Assert.Equal(set.Objective, tooLong.Objective);
        Assert.True(tooLong.HasUnrepresentedReceipts);

        Assert.True(Goal(set, """{"action":"pause"}""").HasUnrepresentedReceipts);
    }

    [Fact]
    public void Other_receipts_and_unrepresented_marks_carry_the_goal()
    {
        var set = Goal(Empty(), """{"action":"set","objective":"Ship it"}""");
        using var args = JsonDocument.Parse("""{"todos":[{"content":"Read the code","status":"pending"}]}""");
        var todo = SessionWorkStateReceiptReducer.Apply(set, new ModelToolCall("todo", "todo_write", "1.0.0", args.RootElement),
            null, true, FirstRun, FirstEvent, DateTimeOffset.UtcNow)!;

        Assert.Equal(set.Objective, todo.Objective);
        Assert.Equal(set.Objective, SessionWorkStateReceiptReducer.MarkUnrepresented(todo, LaterRun, LaterEvent).Objective);
        Assert.Equal(set.Objective, SessionWorkStateCodec.Deserialize(SessionWorkStateCodec.Serialize(todo)).Objective);
    }
}
