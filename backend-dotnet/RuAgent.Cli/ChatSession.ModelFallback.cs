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
        /// three models, so the loop ends on its own; any read or create failure ends it too.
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

                IDisposable? settlement = null;
                try
                {
                    runSession.BeginNewTurn(ct);
                    settlement = runSession.RetainRunSettlement();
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
                        await StayOnFallbackModelAsync(created.ProviderBackend, created.ProviderModel).ConfigureAwait(false);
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
                finally
                {
                    settlement?.Dispose();
                }
            }
        }

        /// <summary>
        /// Saves the model that answered as the chat's model (the session stays on it) and
        /// moves queued prompts that named the exhausted model along with it, so they are
        /// not held as if the operator had switched models under them.
        /// </summary>
        async Task StayOnFallbackModelAsync(string? backend, string? model)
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

            await RefreshModelSelectionAsync().ConfigureAwait(false);
            chatEngine?.RepointQueued(previous.Backend, previous.Model, modelSelection.Backend, modelSelection.Model);
        }
    }
}
