using System.Text.Json.Nodes;
using RuAgent.Broker.Runtime;
using RuAgent.Broker.Tools;
using RuAgent.Protocol;
using Xunit;

namespace RuAgent.Broker.Tests;

/// <summary>
/// The present executor (ADR 0070), driven through the service so the manifest binding, the
/// schema and the policy class are exercised with it. It declares a file and never reads it.
/// </summary>
public sealed class PresentExecutorTests
{
    [Fact]
    public async Task An_existing_workspace_file_is_declared_with_its_name_size_and_description()
    {
        using var fixture = Fixture.Create();
        Directory.CreateDirectory(Path.Combine(fixture.Root, "out"));
        File.WriteAllText(Path.Combine(fixture.Root, "out", "report.md"), "# Q3\n");

        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(
            Envelope("""{"path":"out\\report.md","description":"  Q3   sales\nsummary "}"""), CancellationToken.None);

        Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
        Assert.Equal("File shown to the user.", result.SafeSummary);
        var output = result.Output!.ToJsonString();
        Assert.Contains("\"path\":\"out/report.md\"", output, StringComparison.Ordinal);
        Assert.Contains("\"file_name\":\"report.md\"", output, StringComparison.Ordinal);
        Assert.Contains("\"bytes\":5", output, StringComparison.Ordinal);
        Assert.Contains("\"description\":\"Q3 sales summary\"", output, StringComparison.Ordinal);
        Assert.DoesNotContain("# Q3", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"path":"missing.md"}""", "present_not_found")]
    [InlineData("""{"path":"folder"}""", "present_not_a_file")]
    [InlineData("""{"path":"broker.json"}""", "present_path_protected")]
    public async Task A_path_that_is_not_a_presentable_file_is_refused(string arguments, string code)
    {
        using var fixture = Fixture.Create();
        Directory.CreateDirectory(Path.Combine(fixture.Root, "folder"));
        File.WriteAllText(Path.Combine(fixture.Root, "broker.json"), "{}");

        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(Envelope(arguments), CancellationToken.None);

        Assert.NotEqual(ToolResultStatuses.Succeeded, result.Status);
        Assert.Equal(code, result.ErrorCode);
    }

    [Theory]
    [InlineData("""{"path":"a.md","description":""}""")]
    [InlineData("""{"path":"a.md","open":true}""")]
    [InlineData("""{"description":"no path"}""")]
    public async Task The_schema_refuses_unknown_fields_and_empty_values(string arguments)
    {
        using var fixture = Fixture.Create();
        File.WriteAllText(Path.Combine(fixture.Root, "a.md"), "a");
        var result = await fixture.CreateService().ExecuteAuthenticatedV2Async(Envelope(arguments), CancellationToken.None);

        Assert.Equal("invalid_arguments", result.ErrorCode);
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
                ["tool_id"] = "present",
                ["tool_version"] = "1.0.0",
                ["arguments"] = JsonNode.Parse(arguments),
            });

    private sealed class Fixture : IDisposable
    {
        public const string SessionId = "present-session";

        private Fixture(string root, BrokerSession session)
        {
            Root = root;
            Session = session;
        }

        public string Root { get; }

        public BrokerSession Session { get; }

        public static Fixture Create()
        {
            var root = Path.Combine(Path.GetTempPath(), "ru-present-service-" + Guid.NewGuid().ToString("N"));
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
