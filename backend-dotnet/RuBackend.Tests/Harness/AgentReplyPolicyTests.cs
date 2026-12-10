using RuAgent.Harness.Core;
using RuBackend.Business.Activity;
using RuBackend.Business.Sessions;
using RuBackend.Business.Settings;
using RuBackend.Conversation;
using RuBackend.Harness;
using Xunit;

using RuAgent.Protocol.Harness;
namespace RuBackend.Tests.Harness;

public sealed class AgentReplyPolicyTests
{
    private static readonly DateTimeOffset Epoch =
        new(2026, 8, 29, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Policy_collapses_whitespace_and_keeps_bracketed_text()
    {
        var policy = new AgentReplyPolicy(new MetadataPolicy());

        var reply = await policy.PrepareAsync(Run(), "Hay quá   [[VTS:smile]]  ", CancellationToken.None);

        Assert.Equal("Hay quá [[VTS:smile]]", reply.VisibleText);
    }

    [Fact]
    public async Task Policy_turns_a_blank_reply_into_the_controlled_safe_text()
    {
        var policy = new AgentReplyPolicy(new MetadataPolicy());

        var reply = await policy.PrepareAsync(Run(), "  \n ", CancellationToken.None);

        Assert.Equal(MetadataPolicy.EmptyResponseText, reply.VisibleText);
    }

    [Fact]
    public async Task Effect_sink_deduplicates_the_same_model_step()
    {
        var activity = new FakeActivityLogStore();
        var sink = new AgentReplyEffectSink(activity);
        var reply = new AgentReplyPresentation("visible");

        await sink.ApplyAsync(Run(), reply, new ModelStepId("step_11111111111111111111111111111111"), CancellationToken.None);
        await sink.ApplyAsync(Run(), reply, new ModelStepId("step_11111111111111111111111111111111"), CancellationToken.None);

        var evt = Assert.Single(activity.Events);
        Assert.Equal("agent", evt.Type);
        Assert.Equal(
            "agent:run_11111111111111111111111111111111:step_11111111111111111111111111111111:assistant",
            evt.EventId);
        Assert.Equal("visible", evt.Data["content"]!.GetValue<string>());
        Assert.False(evt.Data.ContainsKey("emotion"));
    }

    [Fact]
    public async Task User_activity_projector_is_idempotent_and_uses_safe_agent_shape()
    {
        var activity = new FakeActivityLogStore();
        var projector = new AgentConversationActivityProjector(activity);
        var intent = new EventId("evt_11111111111111111111111111111111");
        var run = Run();

        await projector.ProjectUserAsync(
            intent,
            run.RunId,
            run.SessionId.Value,
            "Xin chào [[VTS:private]]",
            CancellationToken.None);
        await projector.ProjectUserAsync(
            intent,
            run.RunId,
            run.SessionId.Value,
            "different replay",
            CancellationToken.None);

        var evt = Assert.Single(activity.Events);
        Assert.Equal("agent", evt.Type);
        Assert.Equal("user", evt.Data["role"]!.GetValue<string>());
        Assert.Equal("Xin chào [[VTS:private]]", evt.Data["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Assistant_activity_projector_is_idempotent_and_uses_safe_agent_shape()
    {
        var activity = new FakeActivityLogStore();
        var projector = new AgentConversationActivityProjector(activity);
        var intent = new EventId("evt_22222222222222222222222222222222");
        var run = Run();
        await projector.ProjectAssistantAsync(intent, run.RunId, run.SessionId.Value, "Done", CancellationToken.None);
        await projector.ProjectAssistantAsync(intent, run.RunId, run.SessionId.Value, "different replay", CancellationToken.None);
        var evt = Assert.Single(activity.Events);
        Assert.Equal("agent", evt.Type);
        Assert.Equal("assistant", evt.Data["role"]!.GetValue<string>());
    }

    [Fact]
    public void Transient_redactor_redacts_split_secrets_and_streams_bracketed_text()
    {
        var redactor = new AgentReplyTransientRedactor(
            new RuAgent.Harness.Persistence.Privacy.KnownSecretRedactor(["split-secret"]),
            new StreamSanitizer());
        var session = redactor.CreateSession();

        var visible = session.Append("before split-");
        visible += session.Append("secret [[VT");
        visible += session.Append("S:smile]]");
        visible += session.Complete();

        Assert.Equal("before [REDACTED] [[VTS:smile]]", visible);
        Assert.DoesNotContain("split-secret", visible, StringComparison.Ordinal);
    }

    [Fact]
    public void Transient_redactor_preserves_utf8_and_prefix_only_append_invariant()
    {
        var redactor = new AgentReplyTransientRedactor(
            RuAgent.Harness.Persistence.Privacy.KnownSecretRedactor.Empty,
            new StreamSanitizer());
        var session = redactor.CreateSession();

        var text = session.Append("Xin chào");
        text += session.Append("Xin chào anh");
        text += session.Complete();

        Assert.Equal("Xin chào anh", text);
    }

    private static AgentRun Run() => new(
        new RunId("run_11111111111111111111111111111111"),
        new SessionId("11111111111111111111111111111111"),
        new WorkspaceId("ws_11111111111111111111111111111111"),
        new HarnessRunStatus(HarnessRunState.Running),
        1,
        1,
        1,
        0,
        0,
        AgentPermissionPreset.Standard,
        1,
        new string('a', 64),
        Epoch,
        Epoch);

    private sealed class FakeActivityLogStore : IActivityLogStore
    {
        public List<ActivityEvent> Events { get; } = [];

        public Task AppendAsync(ActivityEvent activity, CancellationToken cancellationToken)
        {
            Events.Add(activity);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ActivityEvent>> ReadAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ActivityEvent>>(Events);

        public Task ClearAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
