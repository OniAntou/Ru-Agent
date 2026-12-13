using System.Text.Json.Nodes;
using RuAgent.Broker.Configuration;
using RuAgent.Broker.Runtime;
using RuAgent.Broker.Tests.Support;
using RuAgent.Broker.Tools;
using RuAgent.Broker.Tools.Terminal;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using BrokerRunLease = RuAgent.Broker.Runtime.BrokerRunLease;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed partial class ToolExecutionServiceTests
{
    [Fact]
    public async Task Read_hashing_observes_tool_cancellation()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-read-cancel-" + Guid.NewGuid().ToString("N"));
        var workspace = Path.Combine(root, "workspace");
        var sessionRoot = Path.Combine(root, "session");
        Directory.CreateDirectory(workspace);
        Directory.CreateDirectory(sessionRoot);
        using (var sparse = File.Create(Path.Combine(workspace, "large.bin")))
        {
            sparse.SetLength(512L * 1024 * 1024);
        }

        var session = CreateSession(sessionRoot);
        const string sessionId = "session-read-cancel";
        session.Open(sessionId, new HashSet<string>([RuAgent.Broker.Policy.ToolScope.SystemRead], StringComparer.Ordinal));
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
            var result = await new ToolExecutionService(session, workspace).ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "read-cancel-1",
                    AgentMessageTypes.ToolExecute,
                    sessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "read",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["arguments"] = new JsonObject { ["path"] = "large.bin", ["limit"] = 1 },
                    }),
                cancellation.Token);

            Assert.Equal(ToolResultStatuses.Cancelled, result.Status);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Help_docs_executes_without_workspace_or_approval()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-help-service-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var session = CreateSession(Path.Combine(root, "session"));
        session.Open(
            "session-help",
            new HashSet<string>([RuAgent.Broker.Policy.ToolScope.WorkspaceRead, RuAgent.Broker.Policy.ToolScope.SystemRead], StringComparer.Ordinal));
        var workspace = Path.Combine(root, "empty-workspace");
        Directory.CreateDirectory(workspace);
        try
        {
            var service = new ToolExecutionService(session, workspace);
            var result = await service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "help-" + Guid.NewGuid().ToString("N"),
                    AgentMessageTypes.ToolExecute,
                    "session-help",
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "help",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = "session-help",
                        ["arguments"] = new JsonObject { ["query"] = "approvals", ["max_results"] = 1 },
                    }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
            Assert.Equal("approvals", result.Output["query"]!.GetValue<string>());
            Assert.True(result.Output["results"] is JsonArray);
            Assert.False(result.Output.ContainsKey("approval_id"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Full_access_external_read_uses_ephemeral_root_without_session_grant()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-full-read-" + Guid.NewGuid().ToString("N"));
        var workspaceRoot = Path.Combine(root, "workspace");
        var externalRoot = Path.Combine(root, "external");
        Directory.CreateDirectory(workspaceRoot);
        Directory.CreateDirectory(externalRoot);
        File.WriteAllText(Path.Combine(externalRoot, "probe.txt"), "external-content");
        var session = CreateSession(Path.Combine(root, "session"));
        var snapshot = EnvelopeTestSnapshots.FullAccessEmpty();
        const string sessionId = "session-full-read";
        const string runId = "run_full_read_11111111111111";
        var lease = BrokerRunLease.CreateValidated(
            runId,
            sessionId,
            snapshot.Workspace.WorkspaceId,
            workspaceRoot,
            snapshot.Workspace.VolumeSerialNumber,
            snapshot.Workspace.RootFileId,
            snapshot.Workspace.DisplayIdentityHash,
            snapshot.Preset,
            snapshot.Version,
            EnvelopeTestSnapshots.HashOf(snapshot),
            DateTimeOffset.UtcNow.AddMinutes(5),
            snapshot);
        Assert.True(session.TryOpenRunLease(lease, out var leaseError), leaseError);
        try
        {
            var service = new ToolExecutionService(session, workspaceRoot);
            var result = await service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "read-full-1",
                    AgentMessageTypes.ToolExecute,
                    sessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "read",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = runId,
                        ["arguments"] = new JsonObject
                        {
                            ["path"] = Path.Combine(externalRoot, "probe.txt"),
                        },
                    }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
            Assert.Equal("external-content", result.Output["content"]!.GetValue<string>());
            Assert.Empty(session.DirectoryGrants.GetGrantedDirectories(sessionId));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Full_access_external_roots_are_not_retained_in_global_toolset_cache()
    {
        var fixture = CreateFullAccessService("ru-full-cache-");
        try
        {
            for (var index = 0; index < 2; index++)
            {
                var external = Path.Combine(fixture.Root, "external-" + index);
                Directory.CreateDirectory(external);
                File.WriteAllText(Path.Combine(external, "probe.txt"), "cache-marker-" + index);
                var result = await fixture.Service.ExecuteAuthenticatedV2Async(
                    new AgentEnvelope(
                        AgentEnvelopeCodec.ProtocolVersionV2,
                        "full-cache-" + index,
                        AgentMessageTypes.ToolExecute,
                        fixture.SessionId,
                        null,
                        30_000,
                        new JsonObject
                        {
                            ["tool_id"] = "read",
                            ["tool_version"] = "1.0.0",
                            ["capability_class"] = "internal",
                            ["run_id"] = fixture.RunId,
                            ["arguments"] = new JsonObject
                            {
                                ["path"] = Path.Combine(external, "probe.txt"),
                            },
                        }),
                    CancellationToken.None);
                Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
            }

            Assert.Equal(1, fixture.Service.CachedRootToolSetCount);
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    [Fact]
    public async Task Execution_entry_refuses_a_legacy_envelope_before_the_adapter()
    {
        var fixture = CreateFullAccessService("ru-marker-legacy-");
        try
        {
            var external = Path.Combine(fixture.Root, "external");
            Directory.CreateDirectory(external);
            File.WriteAllText(Path.Combine(external, "probe.txt"), "must-not-be-read");
            var result = await fixture.Service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    1,
                    "marker-legacy-read",
                    AgentMessageTypes.ToolExecute,
                    fixture.SessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "read",
                        ["tool_version"] = "1.0.0",
                        ["run_id"] = fixture.RunId,
                        ["authorization_token"] = "forged-token",
                        ["arguments"] = new JsonObject
                        {
                            ["path"] = Path.Combine(external, "probe.txt"),
                        },
                    }),
                CancellationToken.None);

            // Authorization is bound to an authenticated v2 tool.execute envelope:
            // a v1 envelope is refused before root selection or any adapter work,
            // even with forged run and token fields on a full-access lease.
            Assert.Equal(ToolResultStatuses.Denied, result.Status);
            Assert.Equal("tool_execute_v2_required", result.ErrorCode);
            Assert.False(result.AdapterInvoked);
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    [Fact]
    public async Task Authorized_terminal_run_can_use_an_outside_working_directory()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-service-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var outsideDirectory = Path.Combine(root, "outside");
        Directory.CreateDirectory(outsideDirectory);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var now = DateTimeOffset.UtcNow;
        var session = CreateSession(Path.Combine(root, "session"), now);
        session.Open(
            "session-terminal-unrestricted",
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var malformed = await service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "malformed-" + Guid.NewGuid().ToString("N"),
                    AgentMessageTypes.ToolExecute,
                    "session-terminal-unrestricted",
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "run_process",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["arguments"] = new JsonObject { ["network"] = true },
                    }),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Failed, malformed.Status);
            Assert.Equal("invalid_arguments", malformed.ErrorCode);
            Assert.False(malformed.AdapterInvoked);
            Assert.False(malformed.Output.ContainsKey("approval_id"));

            // The external working directory and network intent were decided by
            // BrokerExecutionRuntime policy before dispatch; the authorized
            // execution itself is not workspace-confined.
            var envelope = new AgentEnvelope(
                AgentEnvelopeCodec.ProtocolVersionV2,
                "req-" + Guid.NewGuid().ToString("N"),
                AgentMessageTypes.ToolExecute,
                "session-terminal-unrestricted",
                null,
                30_000,
                new JsonObject
                {
                    ["tool_id"] = "run_process",
                    ["tool_version"] = "1.0.0",
                    ["capability_class"] = "internal",
                    ["arguments"] = new JsonObject
                    {
                        ["executable"] = "cmd.exe",
                        ["arguments"] = new JsonArray("/d", "/c", "echo", "1"),
                        ["working_directory"] = outsideDirectory,
                        ["network_intent"] = true,
                    },
                });

            var result = await service.ExecuteAuthenticatedV2Async(envelope, CancellationToken.None);

            Assert.True(result.Status == ToolResultStatuses.Succeeded, result.ErrorCode + ": " + result.SafeSummary);
            Assert.True(result.AdapterInvoked);
            Assert.True(
                result.Output["working_directory"]!.GetValue<string>() is "."
                || string.Equals(
                    result.Output["working_directory"]!.GetValue<string>(),
                    Path.GetFullPath(outsideDirectory),
                    StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Schema_validator_rejects_missing_required_property()
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["required"] = new JsonArray("operation"),
            ["properties"] = new JsonObject
            {
                ["operation"] = new JsonObject { ["type"] = "string" },
            },
        };

        var error = Assert.Throws<ToolSchemaException>(() =>
            ToolSchemaValidator.Validate(schema, new JsonObject()));

        Assert.Equal("invalid_arguments", error.Code);
    }

    [Fact]
    public void Schema_validator_rejects_unsupported_keywords()
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["oneOf"] = new JsonArray(),
        };

        var error = Assert.Throws<ToolSchemaException>(() =>
            ToolSchemaValidator.Validate(schema, new JsonObject()));

        Assert.Equal("unsupported_tool_schema", error.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Schema_validator_enforces_integer_bounds(int level)
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["level"] = new JsonObject
                {
                    ["type"] = "integer",
                    ["minimum"] = 0,
                    ["maximum"] = 100,
                },
            },
        };

        var error = Assert.Throws<ToolSchemaException>(() =>
            ToolSchemaValidator.Validate(schema, new JsonObject { ["level"] = level }));

        Assert.Equal("invalid_arguments", error.Code);
    }

    [Fact]
    public void Schema_validator_accepts_an_in_range_integer()
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["level"] = new JsonObject
                {
                    ["type"] = "integer",
                    ["minimum"] = 0,
                    ["maximum"] = 100,
                },
            },
        };

        ToolSchemaValidator.Validate(schema, new JsonObject { ["level"] = 2 });
    }

    [Fact]
    public async Task Authorized_recognized_terminal_run_executes_with_streaming_receipt_fields()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-recognized-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        File.WriteAllText(Path.Combine(workspaceRoot, "listed.txt"), "x");
        var session = CreateSession(Path.Combine(root, "session"));
        session.Open(
            "session-terminal-recognized",
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var result = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request("session-terminal-recognized", "req-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "rg",
                    ["arguments"] = new JsonArray("--files"),
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
            Assert.True(result.AdapterInvoked);
            Assert.Equal(0, result.Output["exit_code"]!.GetValue<int>());
            Assert.Contains("listed.txt", result.Output["stdout_head"]!.GetValue<string>());
            Assert.True(result.Output["stdout_bytes"]!.GetValue<long>() > 0);
            Assert.True(
                result.Output["working_directory"]!.GetValue<string>() is "."
                || string.Equals(
                    result.Output["working_directory"]!.GetValue<string>(),
                    Path.GetFullPath(workspaceRoot),
                    StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A truncated receipt names its spool so the swallowed middle pages back
    /// without re-running the command. The read itself needs no approval, and
    /// an unknown spool id fails closed instead of asking.
    /// </summary>
    [Fact]
    public async Task Truncated_terminal_output_pages_back_from_spool_without_rerunning()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-spool-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-spool";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var runRequestId = "req-spool-" + Guid.NewGuid().ToString("N");
            var result = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, runRequestId, new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray("/c", "for /L %i in (1,1,3000) do @echo output-line-padding-0123456789"),
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
            Assert.True(result.Output["stdout_dropped_bytes"]!.GetValue<long>() > 0);
            Assert.Equal(runRequestId, result.Output["spool_id"]!.GetValue<string>());
            var totalChars = result.Output["stdout_bytes"]!.GetValue<long>();
            Assert.True(totalChars > 9000 + 100);

            var page = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-page-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = runRequestId,
                    ["offset"] = 9000,
                    ["limit"] = 100,
                }, toolId: "terminal_read"),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, page.Status);
            Assert.True(page.AdapterInvoked);
            Assert.Contains("output-line-padding", page.Output["page"]!.GetValue<string>(), StringComparison.Ordinal);
            Assert.Equal(9000, page.Output["offset"]!.GetValue<int>());

            var missing = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-missing-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = "req-no-such-spool",
                }, toolId: "terminal_read"),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, missing.Status);
            Assert.Equal("unknown_spool_output", missing.ErrorCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Terminal_read_reports_truncation_when_the_spool_is_gone()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-evicted-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-evicted";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var registry = new BackgroundTaskRegistry();
        // No spool entry exists for this task id: the read must fall back to the
        // registry's window and still report that the window was a truncated head.
        var spools = new TerminalOutputSpool(Path.Combine(root, "spool"));
        var service = new ToolExecutionService(
            session,
            workspaceRoot,
            terminalSpool: spools,
            backgroundTaskRegistry: registry);
        try
        {
            const string executionId = "req-evicted-spool";
            Assert.True(registry.TryStart(sessionId, executionId, 60_000, isBackground: true, out _));
            registry.Append(sessionId, executionId, "head-only");
            registry.Complete(
                sessionId,
                executionId,
                ToolResultStatuses.Succeeded,
                0,
                "head-only",
                textTruncated: true);

            var page = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-read-evicted-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = executionId,
                }, toolId: "terminal_read"),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, page.Status);
            Assert.Equal("head-only", page.Output["page"]!.GetValue<string>());
            Assert.True(page.Output["spool_truncated"]!.GetValue<bool>());
            Assert.False(page.Output["truncated"]!.GetValue<bool>());
        }
        finally
        {
            service.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Terminal_read_waits_for_a_background_task_change()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-wait-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-wait";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var registry = new BackgroundTaskRegistry();
        var service = new ToolExecutionService(
            session,
            workspaceRoot,
            terminalSpool: new TerminalOutputSpool(Path.Combine(root, "spool")),
            backgroundTaskRegistry: registry);
        try
        {
            const string executionId = "req-wait-task";
            Assert.True(registry.TryStart(sessionId, executionId, 60_000, isBackground: true, out _));

            var reading = service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-wait-read-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = executionId,
                    ["wait_ms"] = 5_000,
                }, toolId: "terminal_read"),
                CancellationToken.None);
            registry.Append(sessionId, executionId, "compiled ok");

            var page = await reading;
            Assert.Equal(ToolResultStatuses.Succeeded, page.Status);
            Assert.Equal("compiled ok", page.Output["page"]!.GetValue<string>());
            Assert.Equal("running", page.Output["state"]!.GetValue<string>());
            Assert.True(page.Output["changed"]!.GetValue<bool>());
            Assert.InRange(page.Output["waited_ms"]!.GetValue<int>(), 0, 5_000);

            // A finished task answers at once and reports the settled state
            // rather than burning the wait window.
            registry.Complete(sessionId, executionId, ToolResultStatuses.Succeeded, 0, "compiled ok");
            var settled = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-wait-settled-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = executionId,
                    ["wait_ms"] = 5_000,
                }, toolId: "terminal_read"),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Succeeded, settled.Status);
            Assert.Equal("exited", settled.Output["state"]!.GetValue<string>());
            Assert.Equal(0, settled.Output["exit_code"]!.GetValue<int>());
            Assert.False(settled.Output["changed"]!.GetValue<bool>());

            // An unknown id still fails closed instead of waiting on nothing.
            var unknown = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-wait-unknown-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = "req-no-such-spool",
                    ["wait_ms"] = 5_000,
                }, toolId: "terminal_read"),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Failed, unknown.Status);
            Assert.Equal("unknown_spool_output", unknown.ErrorCode);
        }
        finally
        {
            service.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Session_task_read_pages_the_tail_by_default_and_fails_closed()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-task-read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-task-read";
        session.Open(
            sessionId,
            new HashSet<string>([RuAgent.Broker.Policy.ToolScope.TerminalExecute], StringComparer.Ordinal));
        var registry = new BackgroundTaskRegistry();
        var service = new ToolExecutionService(
            session,
            workspaceRoot,
            terminalSpool: new TerminalOutputSpool(Path.Combine(root, "spool")),
            backgroundTaskRegistry: registry);
        try
        {
            const string executionId = "req-read-task";
            const string text = "line one\nline two\nline three";
            Assert.True(registry.TryStart(sessionId, executionId, 60_000, isBackground: true, out _));
            registry.Append(sessionId, executionId, text);
            registry.Complete(sessionId, executionId, ToolResultStatuses.Succeeded, 0, text);

            // No offset asks for the tail, which is what a reader wants first.
            var tail = service.HandleSessionTasks(sessionId, new SessionTaskRequest(ReadExecutionId: executionId));
            Assert.Equal(text, tail["page"]!.GetValue<string>());
            Assert.Equal(0, tail["offset"]!.GetValue<int>());
            Assert.Equal(text.Length, tail["total_chars"]!.GetValue<int>());
            Assert.False(tail["has_before"]!.GetValue<bool>());
            Assert.False(tail["truncated"]!.GetValue<bool>());
            Assert.Equal("exited", tail["state"]!.GetValue<string>());
            Assert.Equal(0, tail["exit_code"]!.GetValue<int>());

            var head = service.HandleSessionTasks(sessionId,
                new SessionTaskRequest(ReadExecutionId: executionId, Offset: 0, Limit: 5));
            Assert.Equal("line ", head["page"]!.GetValue<string>());
            Assert.True(head["truncated"]!.GetValue<bool>());
            Assert.False(head["has_before"]!.GetValue<bool>());

            var middle = service.HandleSessionTasks(sessionId,
                new SessionTaskRequest(ReadExecutionId: executionId, Offset: 9, Limit: 8));
            Assert.Equal("line two", middle["page"]!.GetValue<string>());
            Assert.True(middle["has_before"]!.GetValue<bool>());
            Assert.True(middle["truncated"]!.GetValue<bool>());

            var error = Assert.Throws<ArgumentException>(() =>
                service.HandleSessionTasks(sessionId, new SessionTaskRequest(ReadExecutionId: "req-no-such-task")));
            Assert.Equal("unknown_spool_output", error.Message);
            Assert.Throws<ArgumentException>(() =>
                service.HandleSessionTasks(sessionId, new SessionTaskRequest(ReadExecutionId: executionId, Limit: 0)));
        }
        finally
        {
            service.Dispose();
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Terminal_timeout_over_the_hard_maximum_denies_before_the_adapter()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-max-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        session.Open(
            "session-terminal-max",
            new HashSet<string>([RuAgent.Broker.Policy.ToolScope.TerminalExecute], StringComparer.Ordinal));        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            // The contract schema caps timeout_ms at the 30-minute hard maximum, so an
            // over-the-cap request is rejected during validation, before any adapter work.
            var result = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request("session-terminal-max", "req-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "rg",
                    ["arguments"] = new JsonArray("--files"),
                    ["timeout_ms"] = 1_900_000,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, result.Status);
            Assert.False(result.AdapterInvoked);
            Assert.Equal("invalid_arguments", result.ErrorCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A background run returns immediately with its execution id, pages live
    /// output while it runs, and stops on mode kill. The task is owned by the
    /// session registry, not by the tool call, so the call returns before the
    /// process finishes.
    /// </summary>
    [Fact]
    public async Task Background_terminal_task_starts_polls_live_output_and_kills()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-background-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-background";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var runRequestId = "req-bg-" + Guid.NewGuid().ToString("N");
            var started = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, runRequestId, new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray("/c", "echo bg-hello & ping -n 30 127.0.0.1 > nul"),
                    ["background"] = true,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, started.Status);
            Assert.Equal(runRequestId, started.Output["execution_id"]!.GetValue<string>());
            Assert.Equal("running", started.Output["state"]!.GetValue<string>());
            Assert.Equal(runRequestId, started.Output["spool_id"]!.GetValue<string>());
            var listed = Assert.Single(service.HandleSessionTasks(sessionId, new SessionTaskRequest())["tasks"]!.AsArray());
            Assert.Contains("bg-hello", listed!["command"]!.GetValue<string>());
            Assert.DoesNotContain("command", service.HandleSessionTasks("foreign-session", new SessionTaskRequest()).ToJsonString());

            // While the task runs, a read reports the live state. The output
            // itself may still be in flight under a loaded test host; the
            // completion test below pins the content.
            var live = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-live-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = runRequestId,
                }, toolId: "terminal_read"),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Succeeded, live.Status);
            Assert.Equal("running", live.Output["state"]!.GetValue<string>());

            var killed = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-kill-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = runRequestId,
                }, toolId: "terminal_stop"),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, killed.Status);
            Assert.Equal("killing", killed.Output["state"]!.GetValue<string>());

            var final = await WaitForBackgroundStateAsync(service, sessionId, runRequestId, "killed");
            Assert.Equal("killed", final.Output["state"]!.GetValue<string>());
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    [Fact]
    public async Task RemovingSessionReapsBackgroundProcessBeforeReturning()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-close-background-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-close-background";
        session.Open(sessionId, new HashSet<string>([RuAgent.Broker.Policy.ToolScope.TerminalExecute], StringComparer.Ordinal));
        await using var service = new ToolExecutionService(session, root);
        var pidFile = Path.Combine(root, "pid.txt");
        try
        {
            var started = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-close-background", new JsonObject
                {
                    ["executable"] = TerminalTestSupport.PowerShellExecutable,
                    ["arguments"] = new JsonArray(TerminalTestSupport.PowerShellArgs(
                        $"[IO.File]::WriteAllText('{pidFile.Replace("'", "''")}', [string]$PID); Start-Sleep -Seconds 60")
                        .Select(value => JsonValue.Create(value)).ToArray()),
                    ["background"] = true,
                }), CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Succeeded, started.Status);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(pidFile)) await Task.Delay(20, deadline.Token);
            // The file exists before PowerShell closes it; retry the read until the writer releases it.
            int processId;
            while (true)
            {
                try { processId = int.Parse(await File.ReadAllTextAsync(pidFile, deadline.Token)); break; }
                catch (Exception ex) when (ex is IOException or FormatException) { await Task.Delay(20, deadline.Token); }
            }
            using var process = System.Diagnostics.Process.GetProcessById(processId);

            await service.RemoveSessionAsync(sessionId);

            Assert.True(process.HasExited);
            Assert.Empty(service.HandleSessionTasks(sessionId, new SessionTaskRequest())["tasks"]!.AsArray());
        }
        finally
        {
            await service.DisposeAsync();
            TemporaryDirectories.DeleteEventually(root);
        }
    }

    [Fact]
    public async Task Background_terminal_task_reports_exit_code_when_it_finishes()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-background-done-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-background-done";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var runRequestId = "req-bg-done-" + Guid.NewGuid().ToString("N");
            var started = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, runRequestId, new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray("/c", "echo bg-done"),
                    ["background"] = true,
                }),
                CancellationToken.None);

            Assert.Equal("running", started.Output["state"]!.GetValue<string>());

            var done = await WaitForBackgroundStateAsync(service, sessionId, runRequestId, "exited");
            Assert.Equal(0, done.Output["exit_code"]!.GetValue<int>());
            Assert.Contains("bg-done", done.Output["page"]!.GetValue<string>(), StringComparison.Ordinal);
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    [Fact]
    public async Task Background_task_cap_and_unknown_ids_fail_closed()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-background-cap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-background-cap";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(
            session,
            workspaceRoot,
            terminalConcurrencyOptions: new TerminalConcurrencyOptions(TerminalLimits.MaxBackgroundTasksPerSession));
        try
        {
            var ids = new List<string>();
            for (var index = 0; index < TerminalLimits.MaxBackgroundTasksPerSession; index++)
            {
                var id = $"req-bg-cap-{index}-" + Guid.NewGuid().ToString("N");
                ids.Add(id);
                var started = await service.ExecuteAuthenticatedV2Async(
                    TerminalV2Request(sessionId, id, new JsonObject
                    {
                        ["executable"] = "cmd.exe",
                        ["arguments"] = new JsonArray("/c", "ping -n 30 127.0.0.1 > nul"),
                        ["background"] = true,
                    }),
                    CancellationToken.None);
                Assert.Equal("running", started.Output["state"]!.GetValue<string>());
            }

            var over = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-bg-over-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray("/c", "ping -n 30 127.0.0.1 > nul"),
                    // Foreground launches reserve the same slot because they
                    // may outlive their wait window and become background.
                    ["timeout_ms"] = 1_000,
                }),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Failed, over.Status);
            Assert.Equal("background_task_limit_reached", over.ErrorCode);

            var unknown = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-kill-unknown-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = "req-no-such-task",
                }, toolId: "terminal_stop"),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Failed, unknown.Status);
            Assert.Equal("unknown_background_task", unknown.ErrorCode);

            foreach (var id in ids)
            {
                var kill = await service.ExecuteAuthenticatedV2Async(
                    TerminalV2Request(sessionId, "req-kill-" + Guid.NewGuid().ToString("N"), new JsonObject
                    {
                        ["execution_id"] = id,
                    }, toolId: "terminal_stop"),
                    CancellationToken.None);
                Assert.Equal(ToolResultStatuses.Succeeded, kill.Status);
            }

            await WaitForBackgroundStateAsync(service, sessionId, ids[0], "killed");
            var notRunning = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-kill-again-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = ids[0],
                }, toolId: "terminal_stop"),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Failed, notRunning.Status);
            Assert.Equal("background_task_not_running", notRunning.ErrorCode);
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    /// <summary>
    /// A foreground command that outlives its approved window is moved to the
    /// background instead of being killed; the receipt carries the execution id
    /// so the model can page or stop it.
    /// </summary>
    [Fact]
    public async Task Foreground_command_moves_to_background_after_its_window()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-move-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-move";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var runRequestId = "req-move-" + Guid.NewGuid().ToString("N");
            var started = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, runRequestId, new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray("/c", "ping -n 30 127.0.0.1 > nul"),
                    ["timeout_ms"] = 1_000,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, started.Status);
            Assert.True(started.Output["moved_to_background"]!.GetValue<bool>());
            Assert.Equal(runRequestId, started.Output["execution_id"]!.GetValue<string>());
            Assert.Equal("running", started.Output["state"]!.GetValue<string>());

            var killed = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-kill-move-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = runRequestId,
                }, toolId: "terminal_stop"),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Succeeded, killed.Status);

            await WaitForBackgroundStateAsync(service, sessionId, runRequestId, "killed");
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    /// <summary>
    /// The envelope deadline is a control-RPC budget, not a terminal bound: a
    /// command that outlives it still runs to its own timeout (previously it was
    /// cancelled at the envelope deadline, roughly ten seconds in production).
    /// </summary>
    [Fact]
    public async Task Envelope_deadline_does_not_cancel_a_longer_terminal_command()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-deadline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-terminal-deadline";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var envelope = new AgentEnvelope(
                AgentEnvelopeCodec.ProtocolVersionV2,
                "req-deadline-" + Guid.NewGuid().ToString("N"),
                AgentMessageTypes.ToolExecute,
                sessionId,
                null,
                2_000,
                new JsonObject
                {
                    ["tool_id"] = "run_process",
                    ["tool_version"] = "1.0.0",
                    ["capability_class"] = "internal",
                    ["run_id"] = "run_" + Guid.NewGuid().ToString("N"),
                    ["arguments"] = new JsonObject
                    {
                        ["executable"] = "cmd.exe",
                        ["arguments"] = new JsonArray("/c", "ping -n 4 127.0.0.1 > nul"),
                        ["timeout_ms"] = 120_000,
                    },
                });

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var result = await service.ExecuteAuthenticatedV2Async(envelope, CancellationToken.None);
            stopwatch.Stop();

            Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
            Assert.Equal(0, result.Output["exit_code"]!.GetValue<int>());
            Assert.True(
                stopwatch.ElapsedMilliseconds > 2_000,
                $"command was cancelled at the envelope deadline after {stopwatch.ElapsedMilliseconds}ms");
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    /// <summary>
    /// The executor's argv bounds are the Protocol schema bounds. A stricter executor cap
    /// would reject a call that schema validation and policy evaluation already accepted,
    /// after its single-use authorization token had been consumed.
    /// </summary>
    [Fact]
    public async Task Run_process_accepts_the_protocol_argument_bounds()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-argv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-protocol-argv-bounds";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            // Exactly the Protocol maximum: 128 argument entries (well past the old 64).
            var manyArguments = new List<string> { "/c", "echo" };
            manyArguments.AddRange(Enumerable.Repeat("x", 126));
            var many = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-argv-many-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray(manyArguments.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
                    ["timeout_ms"] = 30_000,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, many.Status);
            Assert.Equal(0, many.Output["exit_code"]!.GetValue<int>());

            // One argument far past the old 1,024-character cap, still inside 4,096.
            var longArgument = new string('a', 1_500);
            var one = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-argv-long-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray("/c", "echo", longArgument),
                    ["timeout_ms"] = 30_000,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Succeeded, one.Status);
            Assert.Equal(0, one.Output["exit_code"]!.GetValue<int>());
            Assert.Contains(longArgument, one.Output["stdout_head"]!.GetValue<string>(), StringComparison.Ordinal);
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    /// <summary>
    /// Above the Protocol maximum the executor still fails the call with the named
    /// invalid_arguments code rather than attempting a launch.
    /// </summary>
    [Fact]
    public async Task Run_process_rejects_more_than_the_protocol_argument_count()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-argv-over-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-protocol-argv-over";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            var overArgumentCount = new List<string> { "/c", "echo" };
            overArgumentCount.AddRange(Enumerable.Repeat("x", TerminalLimits.MaxArguments - 1));
            var result = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-argv-over-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray(overArgumentCount.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
                    ["timeout_ms"] = 30_000,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, result.Status);
            Assert.Equal("invalid_arguments", result.ErrorCode);
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    /// <summary>
    /// A command line Windows can never launch is refused by name before the process is
    /// started, with the repair hint the model can act on, instead of a late
    /// <c>process_start_failed</c> after the approval work.
    /// </summary>
    [Fact]
    public async Task Run_process_rejects_a_command_line_over_the_windows_limit()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-terminal-line-limit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspaceRoot = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspaceRoot);
        var session = CreateSession(Path.Combine(root, "session"));
        const string sessionId = "session-command-line-limit";
        session.Open(
            sessionId,
            new HashSet<string>(
                [RuAgent.Broker.Policy.ToolScope.TerminalExecute],
                StringComparer.Ordinal));
        var service = new ToolExecutionService(session, workspaceRoot);
        try
        {
            // Each argument is inside MaxArgumentChars, but eight of them build a
            // command line past what CreateProcessW accepts.
            var overLimit = Enumerable.Repeat(new string('a', TerminalLimits.MaxArgumentChars), 8).ToArray();
            var result = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-line-over-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["executable"] = "cmd.exe",
                    ["arguments"] = new JsonArray(overLimit.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
                    ["timeout_ms"] = 30_000,
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, result.Status);
            Assert.Equal("command_line_too_long", result.ErrorCode);
            Assert.Equal(
                "Windows cannot launch a command line longer than 30,000 characters. "
                + "Split the script into several calls, or write it to a file and run it with run_process.",
                result.SafeSummary);
            // An empty output means no process record was produced: the launch was refused.
            Assert.Empty(result.Output);
        }
        finally
        {
            await DeleteBackgroundRootAsync(root);
        }
    }

    private static async Task DeleteBackgroundRootAsync(string root)
    {
        // The killed process tree releases its working-directory handle a
        // moment after the parent exits; retry instead of racing the OS. The
        // window is generous because the suite runs many real processes in
        // parallel and termination is asynchronous.
        for (var attempt = 0; attempt < 300; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException)
            {
                await Task.Delay(100);
            }
            catch (UnauthorizedAccessException)
            {
                await Task.Delay(100);
            }
        }

        Directory.Delete(root, recursive: true);
    }

    private static async Task<ToolResult> WaitForBackgroundStateAsync(
        ToolExecutionService service,
        string sessionId,
        string executionId,
        string expectedState)
    {
        ToolResult? last = null;
        for (var attempt = 0; attempt < 300; attempt++)
        {
            var page = await service.ExecuteAuthenticatedV2Async(
                TerminalV2Request(sessionId, "req-state-" + Guid.NewGuid().ToString("N"), new JsonObject
                {
                    ["execution_id"] = executionId,
                }, toolId: "terminal_read"),
                CancellationToken.None);
            last = page;
            if (page.Status == ToolResultStatuses.Succeeded
                && page.Output["state"] is System.Text.Json.Nodes.JsonNode state
                && string.Equals(state.GetValue<string>(), expectedState, StringComparison.Ordinal))
            {
                return page;
            }

            await Task.Delay(50);
        }

        throw new Xunit.Sdk.XunitException(
            $"Background task never reached state '{expectedState}' (last={last?.Status}/{last?.ErrorCode}/{last?.Output["state"]?.GetValue<string>()}).");
    }

    /// <summary>
    /// The product path: the runtime already evaluated policy and consumed the
    /// authorization token, so the service executes without a manifest approval gate.
    /// </summary>
    private static AgentEnvelope TerminalV2Request(string sessionId, string requestId, JsonObject arguments, string toolId = "run_process") => new(
        AgentEnvelopeCodec.ProtocolVersionV2,
        requestId,
        AgentMessageTypes.ToolExecute,
        sessionId,
        null,
        30_000,
        new JsonObject
        {
            ["tool_id"] = toolId,
            ["tool_version"] = "1.0.0",
            ["capability_class"] = "internal",
            ["run_id"] = "run_" + Guid.NewGuid().ToString("N"),
            ["arguments"] = arguments,
        });

    /// <summary>
    /// Each execution service cleans only its own configured spool root: an
    /// embedded runtime must be able to start without deleting another
    /// runtime's spilled terminal output.
    /// </summary>
    [Fact]
    public void CleanStaleSpoolFiles_only_cleans_the_configured_root()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-spool-isolation-" + Guid.NewGuid().ToString("N"));
        var spoolA = Path.Combine(root, "spool-a");
        var spoolB = Path.Combine(root, "spool-b");
        var workspaceA = Path.Combine(root, "workspace-a");
        var workspaceB = Path.Combine(root, "workspace-b");
        Directory.CreateDirectory(spoolA);
        Directory.CreateDirectory(spoolB);
        Directory.CreateDirectory(workspaceA);
        Directory.CreateDirectory(workspaceB);
        File.WriteAllText(Path.Combine(spoolA, "stale-a.log"), "a");
        File.WriteAllText(Path.Combine(spoolB, "stale-b.log"), "b");
        try
        {
            var session = BrokerSession.CreateForHost(
                Path.Combine(root, "session"),
                DateTimeOffset.UtcNow.AddMinutes(30));
            var serviceA = new ToolExecutionService(session, workspaceA, terminalSpoolRoot: spoolA);
            var serviceB = new ToolExecutionService(session, workspaceB, terminalSpoolRoot: spoolB);

            serviceA.CleanStaleSpoolFiles();

            Assert.False(Directory.Exists(spoolA));
            Assert.True(File.Exists(Path.Combine(spoolB, "stale-b.log")));
            serviceB.CleanStaleSpoolFiles();
            Assert.False(Directory.Exists(spoolB));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }


    /// <summary>
    /// The descriptor-free session the in-process execution authority runs on:
    /// a temp root and a bounded lifetime, no broker.json and no bearer.
    /// </summary>
    /// <summary>
    /// ADR 0026: the Host's per-run image-input decision rides on the envelope. With it
    /// the receipt carries the image beside small JSON; without it, or when only the
    /// model's arguments claim it, an image read fails by name and returns no bytes.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Read_returns_an_image_only_when_the_envelope_accepts_image_input(
        bool envelopeAccepts,
        bool argumentsClaim)
    {
        var fixture = CreateFullAccessService("ru-image-read-");
        try
        {
            var bytes = TestImages.Png(32, 16, totalBytes: 512);
            File.WriteAllBytes(Path.Combine(fixture.Root, "workspace", "shot.png"), bytes);
            var arguments = new JsonObject { ["path"] = "shot.png" };
            if (argumentsClaim)
            {
                arguments["image_input"] = true;
            }

            var result = await fixture.Service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "image-read-1",
                    AgentMessageTypes.ToolExecute,
                    fixture.SessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "read",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = fixture.RunId,
                        ["image_input"] = envelopeAccepts,
                        ["arguments"] = arguments,
                    }),
                CancellationToken.None);

            if (envelopeAccepts)
            {
                Assert.Equal(ToolResultStatuses.Succeeded, result.Status);
                Assert.Equal(bytes, result.Image!.Bytes.ToArray());
                Assert.Equal("image/png", result.Output["media_type"]!.GetValue<string>());
                Assert.False(result.Output.ContainsKey("content"));
            }
            else
            {
                Assert.NotEqual(ToolResultStatuses.Succeeded, result.Status);
                Assert.Null(result.Image);
                // A flag in the model's arguments is not a schema field, so it is rejected
                // outright rather than read as the Host's decision.
                Assert.Equal(argumentsClaim ? "invalid_arguments" : "image_unsupported_by_model", result.ErrorCode);
                if (!argumentsClaim)
                {
                    Assert.Contains("does not accept image input", result.SafeSummary, StringComparison.Ordinal);
                }
            }
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    private static BrokerSession CreateSession(string sessionRoot, DateTimeOffset? now = null)
    {
        Directory.CreateDirectory(sessionRoot);
        return BrokerSession.CreateForHost(
            sessionRoot,
            (now ?? DateTimeOffset.UtcNow).AddMinutes(5),
            now: now);
    }

    private static (string Root, string SessionId, string RunId, BrokerSession Session, ToolExecutionService Service) CreateFullAccessService(string prefix) =>
        CreateLeaseService(prefix, EnvelopeTestSnapshots.FullAccessEmpty());

    private static (string Root, string SessionId, string RunId, BrokerSession Session, ToolExecutionService Service) CreateLeaseService(
        string prefix,
        BrokerPolicySnapshotWire snapshot)
    {
        var root = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        var workspace = Path.Combine(root, "workspace");
        Directory.CreateDirectory(workspace);
        var session = CreateSession(Path.Combine(root, "session"));
        var sessionId = "session-" + snapshot.Preset + "-" + Guid.NewGuid().ToString("N");
        var runId = "run_" + Guid.NewGuid().ToString("N");
        var lease = BrokerRunLease.CreateValidated(
            runId,
            sessionId,
            snapshot.Workspace.WorkspaceId,
            workspace,
            snapshot.Workspace.VolumeSerialNumber,
            snapshot.Workspace.RootFileId,
            snapshot.Workspace.DisplayIdentityHash,
            snapshot.Preset,
            snapshot.Version,
            EnvelopeTestSnapshots.HashOf(snapshot),
            DateTimeOffset.UtcNow.AddMinutes(5),
            snapshot);
        Assert.True(session.TryOpenRunLease(lease, out var leaseError), leaseError);
        return (root, sessionId, runId, session, new ToolExecutionService(session, workspace));
    }

    [Fact]
    public async Task Tool_execute_without_valid_authorization_is_stale()
    {
        // V2 path: approval token must be valid bound to snapshot+intent; without it tool must not execute.
        // Here we simulate by trying to consume an ApprovalTokenService token with mismatched intent hash.
        var service = new RuAgent.Broker.Policy.ApprovalTokenService();
        var token = service.Issue("run_11111111111111111111111111111111", "session-1", "files.read", "1.0.0", "hash", TimeSpan.FromSeconds(30), snapshotVersion: 5, intentHash: new string('a', 64));
        var wrong = new RuAgent.Broker.Policy.ApprovalBinding("run_11111111111111111111111111111111", "session-1", "files.read", "1.0.0", "hash", DateTimeOffset.UtcNow.AddMinutes(5), SnapshotVersion: 5, IntentHash: new string('b', 64));
        Assert.False(service.TryConsume(token, wrong, out _));
    }

    /// <summary>
    /// A failed file call names the repair, not just the failure: the delete
    /// turn that met a directory died with a bare code and took the run with
    /// it, because the model could not tell a directory from a missing file.
    /// </summary>
    [Fact]
    public async Task Failed_file_calls_carry_repair_hints()
    {
        var fixture = CreateFullAccessService("ru-io-hint-");
        var workspace = Path.Combine(fixture.Root, "workspace");
        try
        {
            Directory.CreateDirectory(Path.Combine(workspace, "adir"));
            File.WriteAllText(Path.Combine(workspace, "taken.txt"), "x");

            var deleted = await fixture.Service.ExecuteAuthenticatedV2Async(
                CodingToolEnvelope(fixture, "ru-io-1", "file_delete", new JsonObject
                {
                    ["path"] = "adir",
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, deleted.Status);
            Assert.Equal("is_directory", deleted.ErrorCode);
            Assert.Contains("directory", deleted.SafeSummary, StringComparison.OrdinalIgnoreCase);

            var missing = await fixture.Service.ExecuteAuthenticatedV2Async(
                CodingToolEnvelope(fixture, "ru-io-2", "file_delete", new JsonObject
                {
                    ["path"] = "nope.txt",
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, missing.Status);
            Assert.Equal("file_not_found", missing.ErrorCode);
            Assert.Contains("does not exist", missing.SafeSummary, StringComparison.OrdinalIgnoreCase);

            var exists = await fixture.Service.ExecuteAuthenticatedV2Async(
                CodingToolEnvelope(fixture, "ru-io-3", "write_file", new JsonObject
                {
                    ["path"] = "taken.txt",
                    ["content"] = "new",
                }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, exists.Status);
            Assert.Equal("file_exists", exists.ErrorCode);
            Assert.Contains("write_file", exists.SafeSummary, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("overwrite", exists.SafeSummary, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("same path and content", exists.SafeSummary, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    /// <summary>
    /// Output past the in-memory window must stay retrievable: it spills to a
    /// session spool file and pages back through the same read_output call,
    /// whose receipt names the file.
    /// </summary>
    [Fact]
    public async Task Spilled_terminal_output_pages_past_the_in_memory_window()
    {
        var fixture = CreateFullAccessService("ru-spool-spill-");
        try
        {
            var run = await fixture.Service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "spill-run",
                    AgentMessageTypes.ToolExecute,
                    fixture.SessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "run_process",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = fixture.RunId,
                        ["arguments"] = new JsonObject
                        {
                            ["executable"] = "python",
                            ["arguments"] = new JsonArray(
                                "-c",
                                "import sys;sys.stdout.buffer.write(b'0123456789012345678901234567890123456789\\n'*20000)"),
                            ["working_directory"] = ".",
                        },
                    }),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Succeeded, run.Status);
            Assert.True(run.Output.ContainsKey("spool_path"), run.Output.ToJsonString());

            var page = await fixture.Service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "spill-page",
                    AgentMessageTypes.ToolExecute,
                    fixture.SessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "terminal_read",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = fixture.RunId,
                        ["arguments"] = new JsonObject
                        {
                            ["execution_id"] = "spill-run",
                            ["offset"] = 400_000,
                            ["limit"] = 1000,
                        },
                    }),
                CancellationToken.None);
            Assert.Equal(ToolResultStatuses.Succeeded, page.Status);
            Assert.Equal(820_000, page.Output["total_chars"]!.GetValue<int>());
            Assert.StartsWith("456789", page.Output["page"]!.GetValue<string>());
            Assert.True(page.Output.ContainsKey("spool_path"));
        }
        finally
        {
            await fixture.Service.RemoveSessionAsync(fixture.SessionId);
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    private static AgentEnvelope CodingToolEnvelope(
        (string Root, string SessionId, string RunId, BrokerSession Session, ToolExecutionService Service) fixture,
        string requestId,
        string toolId,
        JsonObject arguments) => new(
            AgentEnvelopeCodec.ProtocolVersionV2,
            requestId,
            AgentMessageTypes.ToolExecute,
            fixture.SessionId,
            null,
            30_000,
            new JsonObject
            {
                ["tool_id"] = toolId,
                ["tool_version"] = "1.0.0",
                ["capability_class"] = "internal",
                ["run_id"] = fixture.RunId,
                ["arguments"] = arguments,
            });

    [Fact]
    public async Task Ambiguous_edit_fails_with_match_count_repair_hint()
    {
        var fixture = CreateFullAccessService("ru-edit-hint-");
        var workspace = Path.Combine(fixture.Root, "workspace");
        try
        {
            File.WriteAllText(Path.Combine(workspace, "dup.txt"), "val = 1\nval = 1\n");
            var result = await fixture.Service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "edit-hint-1",
                    AgentMessageTypes.ToolExecute,
                    fixture.SessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "edit_file",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = fixture.RunId,
                        ["arguments"] = new JsonObject
                        {
                            ["path"] = "dup.txt",
                            ["edits"] = new JsonArray(new JsonObject { ["old_string"] = "val = 1", ["new_string"] = "val = 2" }),
                        },
                    }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, result.Status);
            Assert.Equal("edit_not_unique", result.ErrorCode);
            Assert.Contains("2", result.SafeSummary, StringComparison.Ordinal);
            Assert.Equal("val = 1\nval = 1\n", File.ReadAllText(Path.Combine(workspace, "dup.txt")));
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }

    [Fact]
    public async Task Missing_edit_target_fails_with_reread_hint()
    {
        var fixture = CreateFullAccessService("ru-edit-miss-");
        var workspace = Path.Combine(fixture.Root, "workspace");
        try
        {
            File.WriteAllText(Path.Combine(workspace, "one.txt"), "hello\n");
            var result = await fixture.Service.ExecuteAuthenticatedV2Async(
                new AgentEnvelope(
                    AgentEnvelopeCodec.ProtocolVersionV2,
                    "edit-miss-1",
                    AgentMessageTypes.ToolExecute,
                    fixture.SessionId,
                    null,
                    30_000,
                    new JsonObject
                    {
                        ["tool_id"] = "edit_file",
                        ["tool_version"] = "1.0.0",
                        ["capability_class"] = "internal",
                        ["run_id"] = fixture.RunId,
                        ["arguments"] = new JsonObject
                        {
                            ["path"] = "one.txt",
                            ["edits"] = new JsonArray(new JsonObject { ["old_string"] = "absent", ["new_string"] = "x" }),
                        },
                    }),
                CancellationToken.None);

            Assert.Equal(ToolResultStatuses.Failed, result.Status);
            Assert.Equal("edit_no_match", result.ErrorCode);
            Assert.Contains("Re-read", result.SafeSummary, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(fixture.Root, recursive: true);
        }
    }
}
