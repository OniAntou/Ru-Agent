using System;
using System.Threading;
using System.Threading.Tasks;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Views
{
    public sealed partial class ChatView
    {
        /// <summary>
        /// Follows a model fallback (ADR 0066) when the turn that just ended failed on a limit
        /// and the Host says its fallback chain has a model left. The Host picks the model and
        /// repeats the request; this view only names the failed run, then draws the switch as
        /// one notice row, moves the model picker to the new model and repoints queued turns
        /// that still name the old one. False means no fallback started, so queued turns run.
        /// </summary>
        private async Task<bool> TryStartModelFallbackAsync(string? runId, CancellationToken cancellationToken)
        {
            if (runId is null || _apiService is null || _activeSessionId is not { } sessionId) return false;
            var failed = await _apiService.GetRunAsync(runId, cancellationToken);
            if (failed is null) GuiDiagnosticWriter.AppendTraceLine("[ChatView] Model fallback check could not read the run");
            if (failed is not { ModelFallbackAvailable: true }
                || !string.Equals(failed.SessionId, sessionId, StringComparison.Ordinal)
                || !string.Equals(_activeSessionId, sessionId, StringComparison.Ordinal)
                || !ModelSelection.TryCaptureRunSelection(out var currentSelection))
            {
                if (failed is { ModelFallbackAvailable: true })
                    GuiDiagnosticWriter.AppendTraceLine("[ChatView] Model fallback skipped: the chat moved on or has no model selected");
                return false;
            }

            // Turns queued under the exhausted model follow the chat to the new one.
            bool accepted = false;
            try
            {
                await SendAgentTurnAsync(
                    string.Empty,
                    cancellationToken,
                    currentSelection,
                    allowSessionRecovery: false,
                    addUserMessage: false,
                    fallbackOfRunId: runId,
                    onAccepted: () =>
                    {
                        accepted = true;
                        AdoptModelFallback(currentSelection);
                    });
            }
            catch (AgentApiException error) when (!accepted)
            {
                GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Model fallback refused: {error.ErrorCode}");
                // The Host refused (another client already fell back, or the chain ran out):
                // the failure above stands and queued turns go on as after any failure.
                ShowAgentInlineStatus(AgentFailurePresentation.RenderStartFailure(
                    error.ErrorCode, error.Message, error.BlockingRunId, error.BlockingRunStatus));
            }

            // Once accepted, the fallback turn's own completion drained the queue (or held it
            // after a Stop); draining again here would start a queued turn the user stopped.
            return accepted;
        }

        /// <summary>Runs once the Host accepted the fallback run, on the UI thread.</summary>
        private void AdoptModelFallback(CreateRunProviderSelection? previous)
        {
            if (_agentController?.CurrentRun is not { ModelFallback: { } fallback } run
                || run.ProviderBackend is not { } backend
                || run.ProviderModel is not { } model)
            {
                return;
            }

            var notice = new ChatMessageItem
            {
                Role = ModelFallbackPresentation.Role,
                Content = ModelFallbackPresentation.Notice(model, backend, fallback.SourceCode),
                SessionId = _activeSessionId,
                SourceRunId = run.RunId,
                ArrivesLive = true,
            };
            int replyIndex = _activeAgentAssistantMessage is { } reply ? Messages.IndexOf(reply) : -1;
            if (replyIndex >= 0) Messages.Insert(replyIndex, notice);
            else Messages.Add(notice);

            // The session stays on the model that answered, at the effort the user's chain gave
            // it: later turns start there instead of asking the exhausted model again.
            var next = new CreateRunProviderSelection(backend, model);
            if (previous is not null) Composer.Queue.Repoint(previous, next);
            UpdateQueuedTurnsPanel();
            _ = ModelSelection.AdoptFallbackAsync(model, backend, fallback.ReasoningEffort);
        }
    }
}
