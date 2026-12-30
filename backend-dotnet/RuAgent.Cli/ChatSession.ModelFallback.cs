using System.Text.Json.Nodes;
using RuAgent.Client;
using RuAgent.Protocol.Harness;

namespace RuAgent.Cli;

public sealed partial class AgentCommands
{
    private sealed partial class ChatSession
    {
        /// <summary>
        /// Follows the user's model fallback chain (ADR 0066) after a turn ends. The Host
        /// decides: it reports a fallback only for a run that failed on a quota, payment or
        /// rate limit while the chain still has a model, picks that model and repeats the
        /// failed run's request. This only names the failed run, says the model changed,
        /// keeps the chat on the new model and follows the new run. The Host caps a chain at
        /// five models (the selected model and four fallbacks), so the loop ends on its own;
        /// any read or create failure ends it too.
        /// </summary>
        async Task FollowModelFallbacksAsync(
            string failedRunId,
            string submissionSessionId,
            string workspace,
            string preset,
            long presetVersion,
            CancellationToken ct)
        {
            if (cmd.Json) return;
            var runId = failedRunId;
            while (!ct.IsCancellationRequested)
            {
                GetAgentRunResponse failed;
                try
                {
                    failed = await _agentClient.GetRunAsync(runId, ct).ConfigureAwait(false);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    return;
                }

                if (!failed.ModelFallbackAvailable) return;
                var request = new CreateAgentRunRequest(
                    submissionSessionId,
                    workspace,
                    string.Empty,
                    preset,
                    presetVersion,
                    Guid.NewGuid().ToString("N"),
                    FallbackOfRunId: runId);

                try
                {
                    // The prompt's own run settlement stays held until the submission ends, so it
                    // covers every fallback run too: a second lease here would refuse to start.
                    runSession.BeginNewTurn(ct);
                    sessionRenderer.BeginTurn();
                    var created = await _agentClient.CreateRunAsync(request, runSession.Token).ConfigureAwait(false);
                    runSession.AcceptCreatedRun(created.RunId);
                    ownedRunId = created.RunId;
                    sessionRenderer.Note(
                        ChatSessionTurnReplay.ModelFallbackNotice(
                            created.ProviderModel, created.ProviderBackend, created.ModelFallback?.SourceCode),
                        Tui.TuiToken.Warn);
                    try
                    {
                        await FollowRunAsync(created.RunId, 0, runSession.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        // After the follow, so the new run's first deltas are not lost to a
                        // late subscription; still before any queued prompt starts.
                        await StayOnFallbackModelAsync(
                            created.ProviderBackend, created.ProviderModel, created.ModelFallback?.ReasoningEffort).ConfigureAwait(false);
                    }

                    await FinishTurnAsync().ConfigureAwait(false);
                    ownedRunId = null;
                    runSession.ForgetCompletedRun();
                    runId = created.RunId;
                }
                catch (OperationCanceledException)
                {
                    await ReportInterruptionAsync().ConfigureAwait(false);
                    return;
                }
                catch (AgentApiException ex)
                {
                    await FinishTurnAsync().ConfigureAwait(false);
                    await WriteDiagnosticLineAsync(_err, Tui.TuiPalette.Err(CliErrorText.Format(ex))).ConfigureAwait(false);
                    return;
                }
            }
        }

        /// <summary>
        /// Saves the model that answered as the chat's model (the session stays on it), at the
        /// effort the user's chain gave it, and moves queued prompts that named the exhausted
        /// model along with it, so they are not held as if the operator had switched models
        /// under them.
        /// </summary>
        async Task StayOnFallbackModelAsync(string? backend, string? model, string? effort)
        {
            if (string.IsNullOrEmpty(backend) || string.IsNullOrEmpty(model)) return;
            var previous = modelSelection;
            try
            {
                await _settingsClient.UpdateAsync(
                    new JsonObject { ["backend_choice"] = backend, ["selected_model"] = model },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await WriteDiagnosticLineAsync(_err,
                    "model_save_failed: the fallback model answers this turn, but the chat model was not changed").ConfigureAwait(false);
                return;
            }

            await AdoptFallbackEffortAsync(backend, model, effort).ConfigureAwait(false);
            await RefreshModelSelectionAsync().ConfigureAwait(false);
            chatEngine?.RepointQueued(previous.Backend, previous.Model, modelSelection.Backend, modelSelection.Model);
        }

        /// <summary>
        /// Saves the chain's effort as the fallback model's effort, as /reasoning would, when
        /// the model's catalog offers it; otherwise the model keeps its own saved effort.
        /// </summary>
        async Task AdoptFallbackEffortAsync(string backend, string model, string? effort)
        {
            if (effort is null) return;
            try
            {
                var snapshot = await _settingsClient.GetReasoningAsync(backend, cancellationToken).ConfigureAwait(false);
                if (!ChatSessionFallbackEffort.ShouldSave(snapshot, model, effort)) return;

                await _settingsClient.UpdateAsync(new JsonObject
                {
                    ["reasoning_effort"] = effort,
                    ["reasoning_model"] = snapshot.SelectedModel,
                    ["reasoning_identity"] = snapshot.Identity,
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                await WriteDiagnosticLineAsync(_err,
                    "reasoning_save_failed: the chat stays on the fallback model with its own reasoning effort").ConfigureAwait(false);
            }
        }
    }
}

/// <summary>Whether a fallback's chain effort replaces the model's saved one (ADR 0066).</summary>
internal static class ChatSessionFallbackEffort
{
    /// <summary>
    /// True when <paramref name="snapshot"/> is the fallback model's and offers
    /// <paramref name="effort"/> ("default" is always legal) that is not already saved.
    /// </summary>
    internal static bool ShouldSave(ModelReasoningSnapshot snapshot, string model, string effort) =>
        string.Equals(snapshot.SelectedModel, model, StringComparison.Ordinal)
        && !string.IsNullOrEmpty(snapshot.Identity)
        && !string.Equals(snapshot.SelectedEffort, effort, StringComparison.OrdinalIgnoreCase)
        && (string.Equals(effort, "default", StringComparison.OrdinalIgnoreCase)
            || snapshot.Options.Contains(effort, StringComparer.OrdinalIgnoreCase));
}
