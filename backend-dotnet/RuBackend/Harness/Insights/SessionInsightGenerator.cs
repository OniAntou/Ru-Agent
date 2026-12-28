using System.Buffers;
using System.Globalization;
using System.Text.Json;
using RuAgent.Harness.Core;
using RuAgent.Harness.Core.Prompting;
using RuAgent.Harness.Persistence.Privacy;
using RuAgent.Runtime.Adapters.Bootstrap;
using RuAgent.Runtime.Adapters.Models;
using RuAgent.Runtime.Model;
using RuBackend.Harness.ModelRunner;
using RuBackend.Providers;

namespace RuBackend.Harness.Insights;

/// <summary>
/// Tool-less model calls on the run's own pinned provider/model/protocol and lowest
/// published reasoning effort (ADR 0076). Never substitutes another model, never
/// executes returned tool calls, and never commits model.step_started/completed.
/// </summary>
public sealed class SessionInsightGenerator : ISessionInsightGenerator
{
    private const long RequestSafetyMarginTokens = 64;
    private const int MaxInsightOutputTokens = 2_048;

    private readonly ModelStepService _stepService;
    private readonly Func<RunId, CancellationToken, Task<ProviderBootstrapData>> _resolveSnapshot;
    private readonly IIdGenerator _ids;
    private readonly KnownSecretRedactor _secrets;

    public SessionInsightGenerator(
        ModelStepService stepService, AgentProviderSnapshotFactory snapshots, IIdGenerator ids, KnownSecretRedactor? secrets = null)
    {
        _stepService = stepService ?? throw new ArgumentNullException(nameof(stepService));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _secrets = secrets ?? KnownSecretRedactor.Empty;
        ArgumentNullException.ThrowIfNull(snapshots);
        _resolveSnapshot = snapshots.GetAsync;
    }

    internal SessionInsightGenerator(
        ModelStepService stepService,
        Func<RunId, CancellationToken, Task<ProviderBootstrapData>> resolveSnapshot,
        IIdGenerator ids,
        KnownSecretRedactor? secrets = null)
    {
        _stepService = stepService ?? throw new ArgumentNullException(nameof(stepService));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _secrets = secrets ?? KnownSecretRedactor.Empty;
        _resolveSnapshot = resolveSnapshot ?? throw new ArgumentNullException(nameof(resolveSnapshot));
    }

    internal TimeSpan TimeoutOverride { get; set; } = TimeSpan.FromSeconds(40);

    public Task<SessionInsightCallResult> GenerateTitleAsync(
        AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken) =>
        GenerateAsync(run, SessionInsightText.BuildTitlePrompt(userRequest, outcome), title: true, cancellationToken);

    public Task<SessionInsightCallResult> GenerateTurnSummaryAsync(
        AgentRun run, string userRequest, string activityDigest, string replyExcerpt, CancellationToken cancellationToken) =>
        GenerateAsync(run, SessionInsightText.BuildTurnSummaryPrompt(userRequest, activityDigest, replyExcerpt),
            title: false, cancellationToken);

    private async Task<SessionInsightCallResult> GenerateAsync(
        AgentRun run, string prompt, bool title, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Contains('\0'))
            return new SessionInsightCallResult(null, null, "ai_summary_input_invalid", string.Empty);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeoutOverride);
        try
        {
            var bootstrap = (await _resolveSnapshot(run.RunId, timeout.Token).ConfigureAwait(false)).WithReducedEffort();
            var cap = RequestedOutputCap(bootstrap);
            var summaryBootstrap = new ProviderBootstrapData(
                bootstrap.Backend, bootstrap.Protocol, bootstrap.Endpoint, bootstrap.Model, bootstrap.Credential,
                bootstrap.RequestOptions, cap,
                useMaxCompletionTokens: bootstrap.UseMaxCompletionTokens,
                contextWindowTokens: bootstrap.ContextWindowTokens,
                outputTokenReserve: cap,
                replayChatReasoning: bootstrap.ReplayChatReasoning,
                acceptsImageInput: false,
                sessionHeaderName: bootstrap.SessionHeaderName);

            var promptContext = BuildPromptContext(summaryBootstrap.Model);
            var stepId = _ids.NewModelStepId();
            var generation = new ModelGenerationRequest(
                prompt, Array.Empty<ModelTurn>(), promptContext, new ModelGenerationSettings(),
                summaryBootstrap, sessionId: run.SessionId);
            var prepared = _stepService.PrepareRequest(generation, stepId.Value, requireExactProjection: false);
            if (prepared.EstimatedInputTokens >= 0
                && prepared.EstimatedInputTokens > prepared.MaxPromptTokens - RequestSafetyMarginTokens)
            {
                return new SessionInsightCallResult(null, null, "ai_summary_input_too_large", summaryBootstrap.Model);
            }

            var result = await _stepService.RunPreparedAsync(prepared, null, timeout.Token, stepId.Value).ConfigureAwait(false);
            // Auxiliary usage deliberately omits generation_ms so it can never be read as reply speed.
            var usage = NormalizeUsage(result.Usage, summaryBootstrap.Model);
            if (result.ToolCalls.Count > 0)
                return new SessionInsightCallResult(null, usage, "ai_summary_tool_rejected", summaryBootstrap.Model);
            if (result.FinishReason != "stop" || string.IsNullOrWhiteSpace(result.Text))
                return new SessionInsightCallResult(null, usage, "ai_summary_incomplete", summaryBootstrap.Model);

            var redacted = _secrets.Redact(result.Text);
            var cleaned = title ? SessionInsightText.CleanTitle(redacted) : SessionInsightText.CleanSummary(redacted);
            return cleaned is { Length: > 0 }
                ? new SessionInsightCallResult(cleaned, usage, null, summaryBootstrap.Model)
                : new SessionInsightCallResult(null, usage, "ai_summary_invalid", summaryBootstrap.Model);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new SessionInsightCallResult(null, null, "ai_summary_timeout", string.Empty);
        }
        catch (ModelStepException error)
        {
            var code = error.Code == "context_window_exceeded" ? "ai_summary_input_too_large"
                : error.Code is "provider_rate_limited" or "provider_timeout" or "provider_server_error"
                    or "provider_transport_error" or "provider_quota_exhausted" ? "ai_summary_provider_busy"
                : "ai_summary_provider_failed";
            return new SessionInsightCallResult(null, null, code, string.Empty);
        }
        catch (Exception error) when (error is ModelRunnerProtocolException or ProviderCatalogException or ArgumentException)
        {
            return new SessionInsightCallResult(null, null, "ai_summary_unavailable", string.Empty);
        }
    }

    internal static int RequestedOutputCap(ProviderBootstrapData bootstrap) =>
        (int)Math.Min(MaxInsightOutputTokens, Math.Max(1, bootstrap.OutputTokenReserve));

    private static ModelUsage? NormalizeUsage(ModelUsage? usage, string modelId) =>
        usage is null ? null : new ModelUsage(
            usage.InputTokens, usage.OutputTokens, usage.TotalTokens, usage.CacheReadInputTokens,
            usage.CacheWriteInputTokens, usage.Model ?? modelId, usage.InputTokensIncludeCache);

    internal static SystemPromptContext BuildPromptContext(string model) => new(
        SystemPromptContext.PromptContextSchemaVersion,
        SystemPromptContext.RequiredAgentProfile,
        "standard",
        new PromptEnvironment(model, "windows", "en-US", "UTC",
            DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null),
        Array.Empty<PromptInstructionBlock>(),
        Array.Empty<PromptCapability>(),
        new PromptRuntimeContext(Array.Empty<PromptReference>()));

    internal static byte[] SerializeUsage(ModelUsage usage)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer)) usage.WriteTo(writer);
        return buffer.WrittenSpan.ToArray();
    }
}
