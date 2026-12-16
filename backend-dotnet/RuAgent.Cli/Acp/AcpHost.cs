using System.Runtime.CompilerServices;
using RuAgent.Client;

namespace RuAgent.Cli.Acp;

/// <summary>A named ACP failure: the JSON-RPC code plus Ru's bounded code in <c>error.data.code</c>.</summary>
public sealed class AcpException(int rpcCode, string code, string message) : Exception(message)
{
    public int RpcCode { get; } = rpcCode;

    public string Code { get; } = code;
}

/// <summary>A run's state when its event stream ends.</summary>
public sealed record AcpRunState(string Status, string? ErrorCode);

/// <summary>
/// The Public Host operations an ACP session needs. Every one goes through the same Host API the
/// CLI and <c>ru agent rpc</c> use, so tools still run only through the Broker (ADR 0072).
/// </summary>
public interface IAcpHost
{
    Task<string> CreateSessionAsync(CancellationToken ct);

    /// <summary>Starts a root run with the spawn flags' preset and trust; throws <see cref="AcpException"/>.</summary>
    Task<string> StartRunAsync(string sessionId, string workspace, string prompt, CancellationToken ct);

    IAsyncEnumerable<SseFrame> ReadEventsAsync(string runId, long afterSequence, CancellationToken ct);

    Task<AcpRunState> GetRunAsync(string runId, CancellationToken ct);

    /// <summary>The prose of one model step, or null when the step carried none.</summary>
    Task<string?> ReadReplyTextAsync(string runId, string payloadRef, CancellationToken ct);

    Task ResolveApprovalAsync(string runId, string approvalId, bool allow, CancellationToken ct);

    Task CancelRunAsync(string runId, CancellationToken ct);
}

/// <summary>The spawn flags: the only source of an ACP run's preset and workspace trust.</summary>
public sealed record AcpOptions(string Preset = "standard", bool TrustWorkspace = false, bool ConfirmFullAccess = false);

/// <summary><see cref="IAcpHost"/> over the Public Host's HTTP API.</summary>
public sealed class AcpHttpHost(
    SessionApiClient sessions,
    AgentApiClient agent,
    AgentSseClient events,
    RunStarter runStarter,
    AcpOptions options) : IAcpHost
{
    public Task<string> CreateSessionAsync(CancellationToken ct) => sessions.CreateAsync(ct);

    public async Task<string> StartRunAsync(string sessionId, string workspace, string prompt, CancellationToken ct)
    {
        try
        {
            var outcome = await runStarter.StartAsync(
                new RunStartRequest(workspace, prompt, options.Preset, sessionId, options.TrustWorkspace,
                    options.ConfirmFullAccess, Json: true),
                onSessionCreated: null, ct).ConfigureAwait(false);
            return outcome.RunId;
        }
        catch (RunStartException ex)
        {
            throw new AcpException(AcpProtocol.ApplicationError, ex.Code, ex.Line);
        }
        catch (AgentApiException ex)
        {
            throw new AcpException(AcpProtocol.ApplicationError, string.IsNullOrEmpty(ex.ErrorCode) ? "run_start_failed" : ex.ErrorCode, ex.Message);
        }
    }

    public async IAsyncEnumerable<SseFrame> ReadEventsAsync(string runId, long afterSequence,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var frame in events.ReadEventsAsync(runId, afterSequence, ct).ConfigureAwait(false))
            yield return frame;
    }

    public async Task<AcpRunState> GetRunAsync(string runId, CancellationToken ct)
    {
        var run = await agent.GetRunAsync(runId, ct).ConfigureAwait(false);
        return new AcpRunState(run.Status, run.TerminalErrorCode);
    }

    public async Task<string?> ReadReplyTextAsync(string runId, string payloadRef, CancellationToken ct)
    {
        var content = await agent.GetPayloadContentAsync(runId, payloadRef, ct).ConfigureAwait(false);
        return content is { Kind: "assistanttext", Encoding: "utf8text" } && content.Content.Length > 0 ? content.Content : null;
    }

    public async Task ResolveApprovalAsync(string runId, string approvalId, bool allow, CancellationToken ct)
    {
        if (allow) await agent.ApproveAsync(runId, approvalId, "allow_once", ct).ConfigureAwait(false);
        else await agent.DenyAsync(runId, approvalId, ct).ConfigureAwait(false);
    }

    public Task CancelRunAsync(string runId, CancellationToken ct) => agent.CancelAsync(runId, ct);
}
