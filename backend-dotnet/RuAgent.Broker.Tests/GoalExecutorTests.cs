using System.Text.Json.Nodes;
using RuAgent.Broker.Runtime;
using RuAgent.Broker.Tools;
using RuAgent.Protocol;
using Xunit;

namespace RuAgent.Broker.Tests;

/// <summary>
/// The goal executor (ADR 0069), driven through the service so the manifest binding, the
/// schema and the policy class are exercised with it. It validates and echoes; the Host's
/// receipt reducer is what stores the goal.
/// </summary>
public sealed class GoalExecutorTests
{
    [Theory]
    [InlineData("""{"action":"set","objective":"  Every service uses the new client "}""", "Session goal set.", "open")]
    [InlineData("""{"action":"complete"}""", "Session goal marked complete.", "completed")]
    [InlineData("""{"action":"clear"}""", "Session goal cleared.", "cleared")]
    public async Task Each_action_succeeds_with_its_summary(string arguments, string summary, string goalStatus)
    {
        using var fixture = Fixture.Create();
        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(Envelope(arguments), CancellationToken.None);

        Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
        Assert.Equal(summary, result.SafeSummary);
        Assert.Contains($"\"goal_status\":\"{goalStatus}\"", result.Output?.ToJsonString() ?? "", StringComparison.Ordinal);
        if (goalStatus == "open")
            Assert.Contains("\"goal\":\"Every service uses the new client\"", result.Output!.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"action":"set"}""")]
    [InlineData("""{"action":"set","objective":"   "}""")]
    [InlineData("""{"action":"complete","objective":"Ship it"}""")]
    [InlineData("""{"action":"clear","objective":"Ship it"}""")]
    public async Task A_call_that_does_not_fit_its_action_is_refused(string arguments)
    {
        using var fixture = Fixture.Create();
        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(Envelope(arguments), CancellationToken.None);

        Assert.NotEqual(ToolResultStatuses.Succeeded, result.Status);
        Assert.Equal("goal_invalid", result.ErrorCode);
    }

    [Theory]
    [InlineData("""{"action":"pause"}""")]
    [InlineData("""{"objective":"Ship it"}""")]
    [InlineData("""{"action":"set","objective":"Ship it","owner":"me"}""")]
    public async Task The_schema_refuses_unknown_actions_and_fields(string arguments)
    {
        using var fixture = Fixture.Create();
        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(Envelope(arguments), CancellationToken.None);

        Assert.Equal("invalid_arguments", result.ErrorCode);
    }

    [Fact]
    public async Task An_objective_over_the_limit_is_refused()
    {
        using var fixture = Fixture.Create();
        var arguments = new JsonObject
        {
            ["action"] = "set",
            ["objective"] = new string('x', AgentToolDefinitionCatalog.MaximumGoalLength + 1),
        };
        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(Envelope(arguments.ToJsonString()), CancellationToken.None);

        Assert.NotEqual(ToolResultStatuses.Succeeded, result.Status);
    }

    private static AgentEnvelope Envelope(string arguments) =>
        new(
            AgentEnvelopeCodec.ProtocolVersionV2,
            $"req_{Guid.NewGuid():N}",
            AgentMessageTypes.ToolExecute,
            Fixture.SessionId,
            null,
            30_000,
            new JsonObject
            {
                ["tool_id"] = "goal",
                ["tool_version"] = "1.0.0",
                ["arguments"] = JsonNode.Parse(arguments),
            });

    private sealed class Fixture : IDisposable
    {
        public const string SessionId = "goal-session";

        private Fixture(string root, BrokerSession session)
        {
            Root = root;
            Session = session;
        }

        public string Root { get; }

        public BrokerSession Session { get; }

        public static Fixture Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "ru-goal-service-" + Guid.NewGuid().ToString("N"));
            var sessionRoot = Path.Combine(root, "session");
            Directory.CreateDirectory(sessionRoot);
            return new Fixture(root, BrokerSession.CreateForHost(sessionRoot, DateTimeOffset.UtcNow.AddMinutes(5)));
        }

        public ToolExecutionService CreateService()
        {
            Session.Open(SessionId, new HashSet<string>([RuAgent.Broker.Policy.ToolScope.SystemRead], StringComparer.Ordinal));
            return new ToolExecutionService(Session, Root);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { }
        }
    }
}
