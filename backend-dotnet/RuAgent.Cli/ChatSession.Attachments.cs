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
        void HoldSubmissionForRetry(ChatSubmissionSnapshot? submission)
        {
            if (submission is null)
            {
                return;
            }

            submissions.HoldForRetry(submission);
            RefreshAttachmentLabels();
            chatEngine?.PauseQueuedSubmissions();
        }

        static void DeleteTempPath(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Temp cleanup is best-effort; the file lives under %TEMP%.
            }
        }

        static void DeleteTempFile(Images.CliImageAttachment attachment) => ChatSubmissionState.Release([attachment]);

        string CurrentAttachmentLabel()
        {
            var count = submissions.Count;
            return count == 0
                ? workspaceLabel
                : $"[{count} attachment{(count == 1 ? string.Empty : "s")}] {workspaceLabel}";
        }

        void RefreshAttachmentLabels()
        {
            chatEngine?.RefreshAttachmentLabel();
        }

        async Task AttachImageAsync(string path, string? tempPath = null)
        {
            var attached = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Fast path: do not decode/resize an image that cannot be admitted.
                // TryAddImage below remains the authoritative, atomic check.
                if (submissions.ImageCount >= Images.CliImagePolicy.MaxImageCount)
                {
                    var fullMessage = Images.CliImagePolicy.TooManyImagesStatus;
                    if (tgMode) ShowPasteFeedback(fullMessage);
                    await WriteDiagnosticLineAsync(humanOut, fullMessage).ConfigureAwait(false);
                    return;
                }

                var (attachment, imageError) = await Images.CliImageFiles
                    .LoadAsync(path, canonicalWorkspace, cancellationToken)
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (attachment is null)
                {
                    await WriteAttachFeedbackAsync(imageError ?? "invalid_image: the attachment could not be loaded").ConfigureAwait(false);
                    return;
                }

                if (tempPath is not null)
                {
                    attachment = attachment with { TempPath = tempPath };
                }

                // Count and byte caps are checked and applied under the state's lock:
                // two concurrent loads must not both pass a check that the other one
                // already invalidated.
                if (!submissions.TryAddImage(
                        attachment,
                        Images.CliImagePolicy.MaxImageCount,
                        Images.CliImagePolicy.MaxTotalImageBytes,
                        out var totalBytes))
                {
                    var message = submissions.ImageCount >= Images.CliImagePolicy.MaxImageCount
                        ? Images.CliImagePolicy.TooManyImagesStatus
                        : $"image_too_large: this turn's images would total {Images.CliImageAttachment.FormatBytes(totalBytes)} (limit {Images.CliImageAttachment.FormatBytes(Images.CliImagePolicy.MaxTotalImageBytes)}); this image was not added";
                    if (tgMode) ShowPasteFeedback(message);
                    await WriteDiagnosticLineAsync(humanOut, message).ConfigureAwait(false);
                    return;
                }

                attached = true; // The pending state now owns cleanup of this image's temp file.
                RefreshAttachmentLabels();
                if (await ActiveModelRefusesImagesAsync().ConfigureAwait(false))
                {
                    await WriteAttachFeedbackAsync(
                        $"model_vision_unsupported: {activeModel} may not read images; switch to a vision model with /model").ConfigureAwait(false);
                }

                // The composer preview already shows pending images; printing an
                // "attached [n]" line on every paste only cluttered the TUI transcript.
                if (!tgMode)
                    await WriteDiagnosticLineAsync(humanOut, $"attached [{submissions.Count}] {attachment.Label}").ConfigureAwait(false);
            }
            finally
            {
                if (!attached) DeleteTempPath(tempPath);
            }
        }

        /// <summary>
        /// Attachment failures must be visible with a live TUI: stderr lands behind the frame,
        /// so the hint row mirrors the message there (classic mode keeps stderr only).
        /// </summary>
        /// <summary>
        /// Whether the Host's catalog says the active model reads no images. Best effort:
        /// an unreachable catalog or an unlisted model gives no warning, and the Host still
        /// sends such a model an unavailable-image notice (ADR 0040).
        /// </summary>
        async Task<bool> ActiveModelRefusesImagesAsync()
        {
            if (activeModel.Length == 0) return false;
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                return await _settingsClient.GetModelAcceptsImagesAsync(backendName, activeModel, deadline.Token)
                    .ConfigureAwait(false) == false;
            }
            catch (Exception error) when (error is HttpRequestException or AgentApiException or OperationCanceledException
                && !cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }

        /// <summary>
        /// Backspace on an empty prompt removes the last pending attachment. The terminal
        /// keeps no attachment commands, and before this a pending file could only be
        /// dropped by leaving the session.
        /// </summary>
        async Task DetachLastAsync()
        {
            // Detach removes the last attachment; texts follow images in the pending order.
            var texts = submissions.Texts;
            var removing = submissions.Count > submissions.ImageCount && texts.Count > 0 ? texts[^1] : null;
            var removed = submissions.Count == 0 ? null : submissions.Detach(submissions.Count);
            if (removed is null) return;
            // A copy staged for this attachment alone goes with it; once sent, a copy stays
            // for the run to read and is pruned later.
            if (removing is { IsStaged: true, ReferencePath: { } staged }
                && !submissions.Texts.Any(text => string.Equals(text.ReferencePath, staged, StringComparison.OrdinalIgnoreCase)))
            {
                RuAgent.Client.Attachments.AttachmentStaging.TryRemove(staged, canonicalWorkspace);
            }

            RefreshAttachmentLabels();
            // The live TUI updates its pending preview in place; a detach notice in the
            // hint row only crowded the prompt.
            if (tgMode) return;
            var remaining = submissions.Count;
            var message = remaining == 0
                ? $"detached {removed}"
                : $"detached {removed} · Backspace again removes the next ({remaining} left)";
            await WriteDiagnosticLineAsync(humanOut, message).ConfigureAwait(false);
        }

        async Task WriteAttachFeedbackAsync(string message)
        {
            if (tgMode)
            {
                ShowPasteFeedback(message);
            }

            await WriteDiagnosticLineAsync(_err, message).ConfigureAwait(false);
        }

        async Task AttachFileAsync(string path)
        {
            // An image goes to a vision model as an image; a model that reads none gets the
            // file's path instead of an "image unavailable" notice, and can still use the file.
            if (Images.CliImagePolicy.IsImageFile(path) && !await ActiveModelRefusesImagesAsync().ConfigureAwait(false))
            {
                await AttachImageAsync(path).ConfigureAwait(false);
                return;
            }

            var (attachment, textError) = await Attachments.CliTextFiles
                .LoadAsync(path, canonicalWorkspace, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (attachment is null)
            {
                await WriteAttachFeedbackAsync(textError ?? "unsupported_attachment: the file could not be loaded").ConfigureAwait(false);
                return;
            }

            // Refuse here rather than at send: the composed prompt (every pending file plus
            // the message) must fit the Host's character and UTF-8 byte bounds.
            var composed = Attachments.AttachedPrompt.Compose(string.Empty, [.. submissions.Texts, attachment]);
            if (!ChatSubmissionState.IsWithinPromptBounds(composed))
            {
                await WriteAttachFeedbackAsync(
                    $"attachment_too_large: {attachment.FileName} would make the prompt {composed.Length:N0} characters / {Encoding.UTF8.GetByteCount(composed):N0} UTF-8 bytes "
                    + $"(limits {ChatSubmissionState.MaxComposedPromptChars:N0} characters and {AgentRunLimits.MaxPromptBytes:N0} bytes); "
                    + "shorten the message, or remove an attachment with Backspace on an empty prompt").ConfigureAwait(false);
                return;
            }

            submissions.Add(attachment);
            RefreshAttachmentLabels();
            // The TUI preview already shows pending attachments; no transcript line here.
            if (!tgMode)
                await WriteDiagnosticLineAsync(humanOut, $"attached [{submissions.Count}] {attachment.Label}").ConfigureAwait(false);
        }

        /// <summary>
        /// Inserts pasted text at the TG cursor on the UI loop; the composer itself never
        /// sees the Ctrl+V (the clipboard read runs here), so the two cannot double-paste.
        /// </summary>
        void InsertIntoComposer(string text)
        {
            try
            {
                tgApp!.Invoke(() =>
                {
                    if (cancellationToken.IsCancellationRequested || attachmentTasks.IsStopped) return;
                    var input = tgWindow!.Composer.Input;
                    if (!input.TryInsertDraft(text))
                    {
                        tgWindow.Hints.ShowFeedback("paste too large · draft unchanged · limit 16000 characters", true);
                    }
                    else
                    {
                        TuiDebug.Log("paste", $"inserted {text.Length} characters at the composer cursor");
                    }
                });
            }
            catch (NotInitializedException)
            {
                TuiDebug.Log("paste", "tg session wound down before the paste landed");
            }
        }

        void ShowPasteFeedback(string message, bool isError = true)
        {
            try
            {
                tgApp?.Invoke(() =>
                {
                    if (!cancellationToken.IsCancellationRequested && !attachmentTasks.IsStopped)
                        tgWindow?.Hints.ShowFeedback(message, isError);
                });
            }
            catch (NotInitializedException)
            {
                // The TG session wound down before the feedback landed.
            }
        }

        async Task ClipboardAttachAsync()
        {
            var clipboard = Images.CliClipboard.TryReadImagePath();
            TuiDebug.Log("paste", $"image read: path={clipboard.Path} error={clipboard.Error}");
            if (clipboard.Path is null)
            {
                // A text-only clipboard still pastes: Ctrl+V would otherwise swallow the
                // keystroke with only an error line.
                if (tgMode)
                {
                    var text = Images.CliClipboard.TryReadText();
                    cancellationToken.ThrowIfCancellationRequested();
                    TuiDebug.Log("paste", $"text read: length={text?.Length ?? 0}");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        InsertIntoComposer(text);
                        return;
                    }

                    // The diagnostic line writes behind the live TUI; the hint row is the
                    // feedback the composer can actually see.
                    ShowPasteFeedback(clipboard.Error ?? "clipboard_has_no_image: copy a screenshot or an image file first");
                    return;
                }

                await WriteDiagnosticLineAsync(_err, clipboard.Error ?? "clipboard_has_no_image: copy a screenshot or an image file first").ConfigureAwait(false);
                return;
            }

            var name = Path.GetFileName(clipboard.Path);
            var isTemp = name.StartsWith("ru-img-", StringComparison.Ordinal)
                && string.Equals(Path.GetDirectoryName(clipboard.Path), Path.GetTempPath().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            await AttachImageAsync(clipboard.Path, isTemp ? clipboard.Path : null).ConfigureAwait(false);
        }

        bool IsDroppedAttachmentPath(string candidate)
        {
            if (candidate.Length > AgentCliParser.MaxFilePathLength)
            {
                return false;
            }

            // A bare file name ("README.md") stays a prompt: only a rooted path or one
            // with a separator reads as a drop, so ordinary prose cannot attach by accident.
            if (!Path.IsPathRooted(candidate)
                && !candidate.Contains('/')
                && !candidate.Contains('\\'))
            {
                return false;
            }

            // Any existing file attaches (ADR 0053): the model gets its path and decides how
            // to read it. The whole line must be the path, so prose cannot attach by accident.
            try
            {
                return File.Exists(Images.CliImageFiles.ResolvePath(candidate, canonicalWorkspace));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }
    }
}
