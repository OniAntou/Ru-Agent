using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Cli.Attachments;
using RuAgent.Cli.TerminalGui;
using RuAgent.Cli.Tui;
using RuAgent.Client;
using RuAgent.Protocol;
using RuAgent.Protocol.Harness;
using Terminal.Gui.App;


namespace RuAgent.Cli;

public sealed partial class AgentCommands
{
    private sealed partial class ChatSession
    {
        async Task HandlePromptLineAsync(
            string promptLine,
            CancellationToken ct,
            ChatSubmissionSnapshot? submission = null)
        {
            submission = submission?.BindInitialDraft(sessionId, initialDraftSessionId);
            var submissionSessionId = submission?.SessionId ?? sessionId;
            var submissionWorkspace = submission?.WorkspacePath ?? canonicalWorkspace;
            var submissionPreset = submission?.Preset ?? cmd.Preset;
            var isRetainedContinuation = IsRetainedContinuation(promptLine);
            var selection = modelSelection;
            if (tgMode && !isRetainedContinuation && string.IsNullOrEmpty(submission?.Model ?? selection.Model))
            {
                if (submission is not null)
                    HoldSubmissionForRetry(submission);
                chatEngine?.ShowFeedback(MissingModelHint, isError: true);
                return;
            }

            IReadOnlyList<Images.CliImageAttachment> submissionImages = submission is null
                ? submissions.Images
                : submission.Images;
            IReadOnlyList<Attachments.CliTextAttachment> submissionTexts = submission is null
                ? submissions.Texts
                : submission.Texts;
            if (submission is not null
                && !submission.MatchesContext(sessionId, canonicalWorkspace, cmd.Preset, selection.Backend, selection.Model))
            {
                HoldSubmissionForRetry(submission);
                await WriteDiagnosticLineAsync(_err, "submission_context_changed: queued prompt is held; use /exit, reopen the session and submit the task again").ConfigureAwait(false);
                return;
            }

            if (submission is not null && !isRetainedContinuation)
            {
                try
                {
                    var liveSettings = await ReadSubmissionSettingsAsync(ct).ConfigureAwait(false);
                    if (!submission.MatchesSelection(liveSettings))
                    {
                        HoldSubmissionForRetry(submission);
                        await WriteDiagnosticLineAsync(_err, "submission_context_changed: backend/model settings changed; use /exit, reopen the session and submit the task again").ConfigureAwait(false);
                        return;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    HoldSubmissionForRetry(submission);
                    await WriteDiagnosticLineAsync(_err, "submission_settings_unavailable: queued prompt is held; restore settings access, then /exit and reopen the session").ConfigureAwait(false);
                    return;
                }
            }

            // Continue recovers only the current session's known run. Without one,
            // the same word remains an ordinary prompt.
            if (isRetainedContinuation)
            {
                if (!cmd.Json && !tgMode)
                {
                    await _out.WriteLineAsync(Tui.ChatPromptEcho.Format(promptLine)).ConfigureAwait(false);
                }
                try
                {
                    await FollowRetainedRunAsync(ct).ConfigureAwait(false);
                }
                catch (RunParkedException)
                {
                    // Only the --json escape ends the chat: a scripted consumer answers the
                    // parked run out of band. A terminal keeps its REPL; the run is parked
                    // server-side and the notice already names `ru agent answer`.
                    if (cmd.Json) dispatcherExitCode = 0;
                    return;
                }
                return;
            }

            var hostAccepted = false;
            var createRunAttempted = false;
            var presetCommitted = false;
            string? createdEmptySessionId = null;
            RunStartCore.SessionPresetUpdateResult? presetUpdate = null;
            ChatSubmissionState.Transfer? transfer = null;
            IDisposable? runSettlement = null;
            try
            {
                if (sessionId.Length == 0)
                {
                    if (draftCreationFailed)
                    {
                        HoldSubmissionForRetry(submission);
                        await WriteDiagnosticLineAsync(_err, "session_create_failed: reopen chat or explicitly choose a session before sending.").ConfigureAwait(false);
                        return;
                    }
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        var created = await _sessionClient.CreateAsync(ct).ConfigureAwait(false);
                        if (!ChatSessionWorkflow.IsValidSessionId(created)) throw new InvalidOperationException("invalid_session_id");
                        sessionId = initialDraftSessionId = createdEmptySessionId = created;
                        submission = submission?.BindInitialDraft(sessionId, initialDraftSessionId);
                        submissionSessionId = sessionId;
                        // An advisor chosen before the session existed belongs to it from its first run.
                        await _slashCommands.ApplyPendingAdvisorAsync(sessionId, ct).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // A lost create acknowledgement may follow a committed POST. Never auto-repeat it.
                        draftCreationFailed = true;
                        HoldSubmissionForRetry(submission);
                        await WriteDiagnosticLineAsync(_err, "session_create_failed: no run was started; reopen chat or choose a session.").ConfigureAwait(false);
                        return;
                    }
                }

                // A new turn uses the current selection, not the provider pinned by a run that
                // was followed or continued earlier. Reset the composer meta before the run
                // starts; a Continue returned above and keeps the retained run's identity.
                if (tgMode)
                {
                    RunOnTgUi(() =>
                    {
                        tgWindow!.Composer.SetMeta(submissionPreset, activeModel, backendName ?? "(provider unknown)");
                        tgWindow.Composer.SetReasoningEffort(activeReasoningEffort);
                    });
                }

                ClearSubagentStrip();
                turn++;
                presetUpdate = await _runStartCore.UpdateSessionPresetAsync(
                    submissionSessionId,
                    submissionPreset,
                    cmd.ConfirmFullAccess,
                    ct).ConfigureAwait(false);
                if (presetUpdate is null)
                {
                    // A retryable preset conflict is not a reason to end the operator's
                    // session: the submission is held while the queue is paused and the composer stays live.
                    // The fail-closed restore paths below still exit when state is unsafe.
                    HoldSubmissionForRetry(submission);
                    return;
                }

                var idempotencyKey = submission?.IdempotencyKey ?? Guid.NewGuid().ToString("N");
                var promptText = Attachments.AttachedPrompt.Compose(promptLine, submissionTexts);
                var imagePayloads = submissionImages.Count == 0
                    ? null
                    : submissionImages.Select(image => image.ToDataUrl()).ToList();
                var attachmentLabels = new List<string>();
                for (var i = 0; i < submissionImages.Count; i++)
                {
                    attachmentLabels.Add($"[image {i + 1}: {submissionImages[i].FileName}]");
                }

                for (var i = 0; i < submissionTexts.Count; i++)
                {
                    attachmentLabels.Add($"[file {i + 1}: {submissionTexts[i].FileName}]");
                }

                var request = new CreateAgentRunRequest(
                    submissionSessionId,
                    submissionWorkspace,
                    promptText,
                    submissionPreset,
                    presetUpdate.Version,
                    idempotencyKey,
                    imagePayloads,
                    tgMode ? (submission is null ? selection : new CreateRunProviderSelection(submission.Backend, submission.Model)) : null);
                if (!ChatSubmissionState.IsWithinPromptBounds(promptText))
                {
                    HoldSubmissionForRetry(submission);
                    await WriteDiagnosticLineAsync(
                        _err,
                        $"prompt_too_large: the composed prompt is {promptText.Length:N0} characters / {Encoding.UTF8.GetByteCount(promptText):N0} UTF-8 bytes (limits {ChatSubmissionState.MaxComposedPromptChars:N0} characters and {AgentRunLimits.MaxPromptBytes:N0} bytes); remove a file with Backspace on an empty prompt or shorten the message, then send again; queued work is paused").ConfigureAwait(false);
                    return;
                }
                try
                {
                    runSession.BeginNewTurn(ct);
                    runSettlement = runSession.RetainRunSettlement();
                    // Parked state is per-turn: a new prompt starts clean, so the T1 cancel
                    // guard can never POST a cancel against a park left over from a prior turn.
                    sessionRenderer.Width = ChatRenderWidth();
                    sessionRenderer.Status.SetTokens(lastTotalTokens);
                    if (!cmd.Json && !tgMode)
                    {
                        // Files carried inside the text (steers the run never read) echo as labels too.
                        var (typedLine, carriedLabels) = Tui.ChatPromptEcho.SplitStored(promptLine);
                        var echoLabels = carriedLabels.Concat(attachmentLabels).ToList();
                        sessionRenderer.Surface.WriteLine(Tui.ChatPromptEcho.Format(
                            typedLine,
                            attachmentLabels: echoLabels.Count == 0 ? null : echoLabels));
                    }
                    sessionRenderer.BeginTurn();
                    createRunAttempted = true;
                    var resp = await _agentClient.CreateRunAsync(request, runSession.Token).ConfigureAwait(false);
                    hostAccepted = true;
                    if (tgMode) RunOnTgUi(() => tgWindow!.Hints.ClearWorkspaceBusy());
                    submissions.Accept();
                    RefreshAttachmentLabels();
                    chatEngine?.ResumeQueuedSubmissions();
                    runSession.AcceptCreatedRun(resp.RunId);
                    ownedRunId = resp.RunId;

                    if (submissionImages.Count > 0 || submissionTexts.Count > 0)
                    {
                        // The run owns the attachments now. The lists clear immediately, but
                        // the temp files wait for the trust gate: a declined challenge restores
                        // the lists intact, so the files must still exist then.
                        transfer = submissions.BeginTransfer(submissionImages, submissionTexts, submission is null);
                        RefreshAttachmentLabels();
                    }

                    var isTrustWait = string.Equals(
                        resp.Status,
                        "waiting_workspace_trust",
                        StringComparison.OrdinalIgnoreCase);

                    // The composer can ask, so ask here rather than parking the run. The old
                    // path wrote the instruction into the transcript and left the turn live,
                    // where the status row kept spinning "Thinking" and the sticky footer
                    // repainted the line away: the operator saw a slow model and a frozen
                    // prompt. Nothing is executing while the challenge is open, so answering it
                    // in place costs nothing and keeps trust an explicit human decision.
                    // --json never reaches the in-composer ask: it requires --trust-workspace,
                    // so the human notice stays on stderr through RunStartCore.HandleWorkspaceTrustAsync.
                    var trustDeclined = false;
                    var trusted = isTrustWait && !cmd.TrustWorkspace
                        ? await ResolveTrust().ConfigureAwait(false)
                        : await _runStartCore.HandleWorkspaceTrustAsync(
                                resp,
                                submissionSessionId,
                                submissionPreset,
                                cmd.TrustWorkspace,
                                cmd.Json,
                                runSession.Token)
                            .ConfigureAwait(false);

                    async Task<bool> ResolveTrust()
                    {
                        var outcome = await ResolveWorkspaceTrustInPlaceAsync(
                                resp,
                                submissionSessionId,
                                submissionPreset,
                                submissionWorkspace,
                                cmd.Json,
                                runSession.Token)
                            .ConfigureAwait(false);
                        trustDeclined = outcome.Declined;
                        return outcome.Trusted;
                    }

                    if (!trusted && isTrustWait)
                    {
                        // Either the operator declined — the run is cancelled — or there was no
                        // composer to ask in and the bounded code was already reported. Both end
                        // this turn: nothing is executing, and the live row must not keep spinning
                        // over a run that is not going to produce a reply. The attachments were
                        // never processed, so they come back for a retry.
                        if (transfer is not null)
                        {
                            transfer.ReturnToPending();
                            transfer = null;
                            RefreshAttachmentLabels();
                        }

                        await FinishTurnAsync().ConfigureAwait(false);
                        if (trustDeclined)
                        {
                            sessionRenderer.Note("workspace not trusted · this run was cancelled", Tui.TuiToken.Err);
                        }

                        return;
                    }

                    if (!trusted)
                    {
                        if (!await _runStartCore.RestorePresetOrReportAsync(presetUpdate).ConfigureAwait(false))
                        {
                            await FinishTurnAsync().ConfigureAwait(false);
                            dispatcherExitCode = 1;
                            return;
                        }

                        await FinishTurnAsync().ConfigureAwait(false);
                        // The create response was not a usable run (invalid binding or an
                        // unsafe status). The preset is restored, but this turn cannot
                        // continue: report a non-zero exit instead of asking for another
                        // prompt as if the turn had succeeded.
                        dispatcherExitCode = 1;
                        return;
                    }

                    presetCommitted = true;
                    transfer?.Dispose();
                    transfer = null;

                    await FollowRunAsync(resp.RunId, 0, runSession.Token).ConfigureAwait(false);
                    await FinishTurnAsync().ConfigureAwait(false);
                    ownedRunId = null;
                    runSession.ForgetCompletedRun();
                    // A run that failed on a limit goes on with the next fallback model before
                    // any queued prompt (ADR 0066).
                    await FollowModelFallbacksAsync(
                            resp.RunId, submissionSessionId, submissionWorkspace, submissionPreset, presetUpdate.Version, ct)
                        .ConfigureAwait(false);
                }
                catch (RunParkedException)
                {
                    // --json approval/input escape: the bounded notice already went to stderr,
                    // and the run is deliberately left waiting server-side. Ending the chat
                    // hands control back to the scripted consumer, which answers it with
                    // `ru agent approve` / `ru agent answer`. A terminal keeps its REPL.
                    await FinishTurnAsync().ConfigureAwait(false);
                    runSession.RememberFollowable(runSession.ActiveRunId);
                    if (cmd.Json) dispatcherExitCode = 0;
                    return;
                }
                catch (OperationCanceledException)
                {
                    if (!hostAccepted)
                    {
                        HoldSubmissionForRetry(submission);
                    }
                    else if (submission is not null)
                    {
                        foreach (var image in submission.Images)
                        {
                            DeleteTempFile(image);
                        }
                    }

                    // The token only stops local streaming; the run must be cancelled server-side
                    // too, like one-shot `agent run` and the GUI Stop, or it keeps the workspace
                    // lock -- unless the run parked itself, which makes it the user's to resume.
                    if (!presetCommitted
                        && !await _runStartCore.RestorePresetOrReportAsync(presetUpdate).ConfigureAwait(false))
                    {
                        await FinishTurnAsync().ConfigureAwait(false);
                        dispatcherExitCode = 1;
                        return;
                    }
                    await ReportInterruptionAsync().ConfigureAwait(false);
                }
                catch (AgentApiException ex) when (ex.ErrorCode == "workspace_busy")
                {
                    if (!hostAccepted)
                    {
                        // A queued submission was already claimed from the pending attachment
                        // list; hold it (and release its temp files) like every other
                        // pre-accept failure without automatically resubmitting it.
                        HoldSubmissionForRetry(submission);
                    }

                    if (!presetCommitted
                        && !await _runStartCore.RestorePresetOrReportAsync(presetUpdate).ConfigureAwait(false))
                    {
                        await FinishTurnAsync().ConfigureAwait(false);
                        dispatcherExitCode = 1;
                        return;
                    }
                    await FinishTurnAsync().ConfigureAwait(false);
                    await WriteBusyConflictAsync(ex, WriteDiagnosticLineAsync,
                        tgMode ? (runId, status) => RunOnTgUi(() => tgWindow!.Hints.SetWorkspaceBusy(runId, status)) : null)
                        .ConfigureAwait(false);
                }
                catch (AgentApiException ex)
                {
                    if (!hostAccepted)
                    {
                        HoldSubmissionForRetry(submission);
                    }
                    else if (submission is not null)
                    {
                        foreach (var image in submission.Images)
                        {
                            DeleteTempFile(image);
                        }
                    }

                    if (!presetCommitted
                        && !await _runStartCore.RestorePresetOrReportAsync(presetUpdate).ConfigureAwait(false))
                    {
                        await FinishTurnAsync().ConfigureAwait(false);
                        dispatcherExitCode = 1;
                        return;
                    }

                    // Pre-run rejections (missing credential, no model) already name
                    // themselves: one error line, no supplementary text. A malformed create
                    // response is different: the Host may have accepted a run we cannot bind,
                    // so fail closed instead of leaving the operator in an ambiguous REPL.
                    await FinishTurnAsync().ConfigureAwait(false);
                    await WriteDiagnosticLineAsync(_err, Tui.TuiPalette.Err(CliErrorText.Format(ex))).ConfigureAwait(false);
                    if (string.Equals(ex.ErrorCode, "invalid_response", StringComparison.Ordinal))
                    {
                        dispatcherExitCode = 1;
                    }
                }
                catch (Exception ex)
                {
                    if (!hostAccepted)
                    {
                        HoldSubmissionForRetry(submission);
                    }
                    else if (submission is not null)
                    {
                        foreach (var image in submission.Images)
                        {
                            DeleteTempFile(image);
                        }
                    }

                    if (!presetCommitted
                        && !await _runStartCore.RestorePresetOrReportAsync(presetUpdate).ConfigureAwait(false))
                    {
                        await FinishTurnAsync().ConfigureAwait(false);
                        dispatcherExitCode = 1;
                        return;
                    }
                    await FinishTurnAsync().ConfigureAwait(false);
                    await WriteDiagnosticLineAsync(_err, Tui.TuiPalette.Err($"run_error: {ex.Message}")).ConfigureAwait(false);
                }
                finally
                {
                    transfer?.Dispose();
                    runSettlement?.Dispose();
                }
            }
            finally
            {
                // A lazy session created for a prompt that never became a run would otherwise
                // pile up as an empty "Cuộc trò chuyện mới" row on every chat launch.
                if (createdEmptySessionId is { } fresh && !hostAccepted)
                    await CleanupUnusedFreshSessionAsync(fresh, !createRunAttempted).ConfigureAwait(false);
            }
            await _out.FlushAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Best-effort deletion of a freshly created session whose first run was never accepted.
        /// The Host deletes only rows that are still empty; clearing the local binding is safe
        /// only when no run POST was attempted, so an uncertain create cannot lose a live chat.
        /// </summary>
        private async Task CleanupUnusedFreshSessionAsync(string freshSessionId, bool safeToClearBinding)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _sessionClient.CleanupEmptySessionAsync(freshSessionId, timeout.Token).ConfigureAwait(false);
                if (safeToClearBinding)
                {
                    sessionId = string.Empty;
                    initialDraftSessionId = null;
                    draftCreationFailed = false;
                }
            }
            catch (Exception)
            {
                // Best effort: cleanup must never replace the original run failure.
            }
        }

        Task<bool> HandleSlashLineAsync(string slashLine) => HandleSlashLineAsync(slashLine, cancellationToken);

        async Task<bool> HandleSlashLineAsync(string slashLine, CancellationToken cancellationToken)
        {
            if (!cmd.Json && !tgMode)
            {
                await _out.WriteLineAsync(Tui.ChatPromptEcho.Format(slashLine)).ConfigureAwait(false);
            }
            var parts = slashLine.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            var slashCmd = parts[0].ToLowerInvariant();
            var arg = parts.Length > 1 ? parts[1].Trim() : null;
            if (Tui.ChatCommandCatalog.IsRemovedCommand(slashLine))
            {
                await WriteDiagnosticLineAsync(_err,
                    $"unknown command {slashCmd} · type /help for the command list").ConfigureAwait(false);
                return true;
            }
            if (slashCmd is "/subagents" && !await RequireSavedSessionAsync().ConfigureAwait(false)) return true;

            if (slashCmd == "/goal")
            {
                await ShowGoalAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (slashCmd == "/preset")
            {
                await ChangePresetAsync(arg).ConfigureAwait(false);
                return true;
            }

            if (slashCmd == "/customize")
            {
                await ShowCustomizeAsync(arg, cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (slashCmd == "/subagents")
            {
                await ShowSubagentsAsync(arg, runSession.ActiveRunId ?? runSession.ParkedRunId ?? runSession.FollowableRunId,
                    cmd.Json ? _out : humanOut, cmd.Json, cancellationToken).ConfigureAwait(false);
                return true;
            }
            if (slashCmd is "/exit")
            {
                await humanOut.WriteLineAsync(Tui.TuiPalette.DimPaint("Exiting interactive terminal. Goodbye!")).ConfigureAwait(false);
                await humanOut.FlushAsync().ConfigureAwait(false);
                dispatcherExitCode = 0;
                return true;
            }
            if (slashCmd == "/update")
            {
                var updateArguments = arg?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
                // TUI input is owned by its editor; never read Console.In here.
                if (!updateArguments.Contains("--yes", StringComparer.Ordinal) && !updateArguments.Contains("--check", StringComparer.Ordinal))
                    updateArguments = [.. updateArguments, "--check"];
                var result = await UpdateCommands.RunAsync(updateArguments, humanOut, _err, cancellationToken).ConfigureAwait(false);
                if (result == 10) dispatcherExitCode = 0;
                return true;
            }
            if (await HandleSessionWorkflowAsync(slashCmd, arg).ConfigureAwait(false))
            {
                await RefreshModelSelectionAsync().ConfigureAwait(false);
                return true;
            }
            if (await _slashCommands.TryHandleAsync(slashCmd, arg, string.IsNullOrEmpty(sessionId) ? null : sessionId, cmd.Preset, canonicalWorkspace, cancellationToken).ConfigureAwait(false))
            {
                await RefreshModelSelectionAsync().ConfigureAwait(false);
                return true;
            }
            var custom = CustomPromptCommands.Find(
                slashCmd, canonicalWorkspace, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            if (custom is not null)
            {
                await HandlePromptLineAsync(CustomPromptCommands.Expand(custom, arg), cancellationToken).ConfigureAwait(false);
                return true;
            }
            var customNames = CustomPromptCommands.List(canonicalWorkspace, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            var customHint = customNames.Count == 0 ? string.Empty : " Custom: " + string.Join(' ', customNames.Select(name => "/" + name)) + ".";
            await WriteDiagnosticLineAsync(_err,
                $"unknown command {slashCmd} · type /help for the command list{customHint}").ConfigureAwait(false);
            return true;
        }

        /// <summary>Local command output follows the native page that owns the command.</summary>
        async Task<bool> HandleSlashLineWithDocumentAsync(string slashLine, CancellationToken cancellationToken)
        {
            if (!tgMode || cmd.Json)
                return await HandleSlashLineAsync(slashLine, cancellationToken).ConfigureAwait(false);

            var command = slashLine.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
            var report = Tui.ChatCommandCatalog.IsReportCommand(command);
            var install = command.Equals("/update", StringComparison.OrdinalIgnoreCase)
                && slashLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("--yes", StringComparer.Ordinal);
            var handled = false;
            await RunCommandControlAsync(command.TrimStart('/'), async () =>
            {
                var previousWidth = _slashCommands.PanelWidth;
                if (report)
                    _slashCommands.PanelWidth = Math.Max(TuiPanel.MinWidth,
                        Math.Min(ChatRenderWidth(), Math.Min(TuiCard.MaxWidth, tgWindow!.Viewport.Width - 4) - TuiCard.PadX * 2));
                try { handled = await HandleSlashLineAsync(slashLine, cancellationToken).ConfigureAwait(false); }
                finally { _slashCommands.PanelWidth = previousWidth; }
            }, cancellationToken, report, captureWelcome: !install).ConfigureAwait(false);
            return handled;
        }
    }
}
