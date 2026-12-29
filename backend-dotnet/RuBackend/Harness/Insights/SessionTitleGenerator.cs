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
/// Tool-less title call on the run's own pinned provider/model/protocol and lowest
/// published reasoning effort (ADR 0076). Never substitutes another model, never
/// executes returned tool calls, and never commits model.step_started/completed.
/// </summary>
public sealed class SessionTitleGenerator : ISessionTitleGenerator
{
    private const long RequestSafetyMarginTokens = 64;
    private const int MaxTitleOutputTokens = 2_048;

    private readonly ModelStepService _stepService;
    private readonly Func<RunId, CancellationToken, Task<ProviderBootstrapData>> _resolveSnapshot;
    private readonly IIdGenerator _ids;
    private readonly KnownSecretRedactor _secrets;

    public SessionTitleGenerator(
        ModelStepService stepService, AgentProviderSnapshotFactory snapshots, IIdGenerator ids, KnownSecretRedactor? secrets = null)
    {
        _stepService = stepService ?? throw new ArgumentNullException(nameof(stepService));
        _ids = ids ?? throw new ArgumentNullException(nameof(ids));
        _secrets = secrets ?? KnownSecretRedactor.Empty;
        ArgumentNullException.ThrowIfNull(snapshots);
        _resolveSnapshot = snapshots.GetAsync;
    }

    internal SessionTitleGenerator(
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

    public Task<SessionTitleCallResult> GenerateTitleAsync(
        AgentRun run, string userRequest, string outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var prompt = SessionTitleText.BuildTitlePrompt(userRequest, outcome);
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Contains('\0'))
            return Task.FromResult(new SessionTitleCallResult(null, null, "ai_title_input_invalid", string.Empty));
        return GenerateAsync(run, prompt, cancellationToken);
    }

    private async Task<SessionTitleCallResult> GenerateAsync(
        AgentRun run, string prompt, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeoutOverride);
        try
        {
            var bootstrap = (await _resolveSnapshot(run.RunId, timeout.Token).ConfigureAwait(false)).WithReducedEffort();
            var cap = RequestedOutputCap(bootstrap);
            var titleBootstrap = new ProviderBootstrapData(
                bootstrap.Backend, bootstrap.Protocol, bootstrap.Endpoint, bootstrap.Model, bootstrap.Credential,
                bootstrap.RequestOptions, cap,
                useMaxCompletionTokens: bootstrap.UseMaxCompletionTokens,
                contextWindowTokens: bootstrap.ContextWindowTokens,
                outputTokenReserve: cap,
                replayChatReasoning: bootstrap.ReplayChatReasoning,
                acceptsImageInput: false,
                sessionHeaderName: bootstrap.SessionHeaderName);

            var promptContext = BuildPromptContext(titleBootstrap.Model);
            var stepId = _ids.NewModelStepId();
            var generation = new ModelGenerationRequest(
                prompt, Array.Empty<ModelTurn>(), promptContext, new ModelGenerationSettings(),
                titleBootstrap, sessionId: run.SessionId);
            var prepared = _stepService.PrepareRequest(generation, stepId.Value, requireExactProjection: false);
            if (prepared.EstimatedInputTokens >= 0
                && prepared.EstimatedInputTokens > prepared.MaxPromptTokens - RequestSafetyMarginTokens)
            {
                return new SessionTitleCallResult(null, null, "ai_title_input_too_large", titleBootstrap.Model);
            }

            var result = await _stepService.RunPreparedAsync(prepared, null, timeout.Token, stepId.Value).ConfigureAwait(false);
            // Auxiliary usage deliberately omits generation_ms so it can never be read as reply speed.
            var usage = NormalizeUsage(result.Usage, titleBootstrap.Model);
            if (result.ToolCalls.Count > 0)
                return new SessionTitleCallResult(null, usage, "ai_title_tool_rejected", titleBootstrap.Model);
            if (result.FinishReason != "stop" || string.IsNullOrWhiteSpace(result.Text))
                return new SessionTitleCallResult(null, usage, "ai_title_incomplete", titleBootstrap.Model);

            var redacted = _secrets.Redact(result.Text);
            var cleaned = SessionTitleText.CleanTitle(redacted);
            return cleaned is { Length: > 0 }
                ? new SessionTitleCallResult(cleaned, usage, null, titleBootstrap.Model)
                : new SessionTitleCallResult(null, usage, "ai_title_invalid", titleBootstrap.Model);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new SessionTitleCallResult(null, null, "ai_title_timeout", string.Empty);
        }
        catch (ModelStepException error)
        {
            var code = error.Code == "context_window_exceeded" ? "ai_title_input_too_large"
                : error.Code is "provider_rate_limited" or "provider_timeout" or "provider_server_error"
                    or "provider_transport_error" or "provider_quota_exhausted" ? "ai_title_provider_busy"
                : "ai_title_provider_failed";
            return new SessionTitleCallResult(null, null, code, string.Empty);
        }
        catch (Exception error) when (error is ModelRunnerProtocolException or ProviderCatalogException or ArgumentException)
        {
            return new SessionTitleCallResult(null, null, "ai_title_unavailable", string.Empty);
        }
    }

    internal static int RequestedOutputCap(ProviderBootstrapData bootstrap) =>
        (int)Math.Min(MaxTitleOutputTokens, Math.Max(1, bootstrap.OutputTokenReserve));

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
