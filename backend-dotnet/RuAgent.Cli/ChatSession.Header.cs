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
        // Before the first layout the native transcript has no width yet. It sits two cells
        // in from each edge, so the fallback is the terminal's usable width less those four
        // cells: a rule drawn to the wider figure wraps and leaves a stray dash on the next row.
        int ChatRenderWidth() => tgMode
            ? tgWindow!.Transcript.Viewport.Width > 0
                ? tgWindow.Transcript.Viewport.Width
                : Math.Max(Tui.TuiViewport.MinUsableWidth, Tui.TuiViewport.Width() - 2)
            : Tui.TuiViewport.Width();

        // Best effort: the header's percent and cost need the catalog's published context
        // window and rates; a catalog that cannot answer leaves both off rather than
        // inventing numbers.
        Task RefreshModelUsageInfoAsync(
            CancellationToken ct,
            string? retainedBackend = null,
            string? retainedModel = null,
            long? retainedContextWindow = null,
            string? retainedProtocol = null,
            bool isRetainedRun = false) =>
            modelUsage.RefreshAsync(usage, new ChatModelUsageSelection(
                isRetainedRun ? retainedBackend : backendName,
                isRetainedRun ? retainedModel : activeModel,
                isRetainedRun, retainedContextWindow, retainedProtocol), tgMode, ct);

        async Task ShowRetainedRunProviderAsync(GetAgentRunResponse run, bool deferUsage = false)
        {
            if (!tgMode)
            {
                return;
            }

            var retainedBackend = string.IsNullOrWhiteSpace(run.ProviderBackend) ? "(provider unknown)" : run.ProviderBackend;
            var retainedModel = string.IsNullOrWhiteSpace(run.ProviderModelLabel)
                ? string.IsNullOrWhiteSpace(run.ProviderModel) ? "(model unknown)" : run.ProviderModel
                : run.ProviderModelLabel;
            var retainedProvider = string.Join(" · ", new[]
            {
                retainedBackend,
                string.IsNullOrWhiteSpace(run.ProviderProtocol) ? "protocol unknown" : run.ProviderProtocol,
                string.IsNullOrWhiteSpace(run.ProviderCallingMode) ? "mode unknown" : run.ProviderCallingMode,
            });
            RunOnTgUi(() =>
            {
                tgWindow!.Composer.SetMeta(run.Preset, retainedModel, retainedProvider);
                // Retained run summaries do not expose their pinned reasoning level.
                tgWindow.Composer.SetReasoningEffort(null);
            });
            if (!deferUsage) await RefreshModelUsageInfoAsync(
                cancellationToken,
                run.ProviderBackend,
                run.ProviderModel,
                run.ContextWindowTokens,
                run.ProviderProtocol,
                isRetainedRun: true).ConfigureAwait(false);
        }

        // Best effort and bounded: a fresh session may not have a title until the host has
        // seen a message, so the header keeps the plain caption until one arrives. The probe
        // only runs where the header exists and has its own short HTTP deadline.
        bool AiTitleRefreshSupported => _settingsClient.LastAiTitlesAndSummariesEnabled == true;

        async Task RefreshSessionTitleAsync()
        {
            if (!tgMode || string.IsNullOrEmpty(sessionId))
            {
                return;
            }

            // Without an explicit host capability flag, keep the exact legacy probe behavior
            // (and request cadence) so hosts/fixtures without AI titles never see extra calls.
            if (!AiTitleRefreshSupported)
            {
                if (!string.IsNullOrWhiteSpace(sessionTitle) || sessionTitleProbes >= 3) return;
            }
            else if (!TgSessionTitleReader.NeedsAiTitleProbes(sessionTitleSource)
                || (string.IsNullOrWhiteSpace(sessionTitle) && sessionTitleProbes >= 3))
            {
                return;
            }

            sessionTitleProbes++;
            var targetSessionId = sessionId;
            var epoch = sessionTitleProbeEpoch;
            try
            {
                var info = await TgSessionTitleReader.ReadInfoAsync(
                    token => _sessionClient.GetSessionAsync(targetSessionId, token), cancellationToken).ConfigureAwait(false);
                ApplyProbedTitle(targetSessionId, epoch, info);
            }
            catch (OperationCanceledException)
            {
                // The enclosing turn was cancelled: the probe must not swallow the cleanup
                // and the server-side run cancel that follow it.
            }
            catch (Exception ex)
            {
                // The header keeps its caption when the title cannot be read.
                Tui.TuiDebug.Log("header", $"session title read failed: {CliErrorText.ShortMessage(ex.Message)}");
            }
        }

        private static readonly TimeSpan[] AiTitleProbeDelays =
        [
            TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(14),
        ];

        /// <summary>
        /// After a completed turn the Host names the chat asynchronously once. Probe a few
        /// times on a delay (never blocking turn cleanup) and stop as soon as title_source
        /// is ai or the reader switched sessions. The task handles its own exceptions.
        /// </summary>
        void ScheduleAiTitleProbesAfterTurn()
        {
            if (!AiTitleRefreshSupported || !tgMode || string.IsNullOrEmpty(sessionId)
                || !TgSessionTitleReader.NeedsAiTitleProbes(sessionTitleSource))
                return;

            var targetSessionId = sessionId;
            var epoch = ++sessionTitleProbeEpoch;
            sessionTitleProbeCts?.Cancel();
            var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            sessionTitleProbeCts = cts;
            var token = cts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    foreach (var delay in AiTitleProbeDelays)
                    {
                        await Task.Delay(delay, token).ConfigureAwait(false);
                        if (token.IsCancellationRequested || epoch != sessionTitleProbeEpoch
                            || !string.Equals(targetSessionId, sessionId, StringComparison.Ordinal))
                            return;
                        try
                        {
                            var info = await TgSessionTitleReader.ReadInfoAsync(
                                readToken => _sessionClient.GetSessionAsync(targetSessionId, readToken), token).ConfigureAwait(false);
                            ApplyProbedTitle(targetSessionId, epoch, info);
                            if (!TgSessionTitleReader.NeedsAiTitleProbes(sessionTitleSource)) return;
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            Tui.TuiDebug.Log("header", $"deferred title probe failed: {ex.GetType().Name}");
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    Tui.TuiDebug.Log("header", $"title probe schedule failed: {ex.GetType().Name}");
                }
                finally
                {
                    cts.Dispose();
                }
            }, CancellationToken.None);
        }

        void ApplyProbedTitle(string targetSessionId, int epoch, TgSessionTitleInfo? info)
        {
            if (info is null || epoch != sessionTitleProbeEpoch
                || !string.Equals(targetSessionId, sessionId, StringComparison.Ordinal))
                return;

            var nextTitle = TgSessionTitleReader.TitleToApply(sessionTitle, info.Value.Title, info.Value.Source);
            if (info.Value.Source is not null)
                sessionTitleSource = info.Value.Source;
            else if (string.IsNullOrWhiteSpace(sessionTitleSource) && !string.IsNullOrWhiteSpace(sessionTitle))
                sessionTitleSource = "prompt";

            if (nextTitle is null) return;
            sessionTitle = nextTitle;
            if (string.IsNullOrWhiteSpace(sessionTitleSource)) sessionTitleSource = "prompt";
            RunOnTgUi(() => tgWindow!.Header.SetTitle(sessionTitle));
        }

        // Every diagnostic line the REPL prints goes through here so --json keeps stdout
        // pure and TG mode lands the line in its transcript; sequential writes go to the
        // requested writer unchanged.
        Task WriteDiagnosticLineAsync(TextWriter writer, string line) =>
            (nativeCommandOutput is { } native
                ? ReferenceEquals(writer, _err) || ReferenceEquals(writer, _host._err) ? native.Error : native.Output
                : ResolveDiagnosticWriter(tgMode, tgWriter, writer)).WriteLineAsync(line);

        /// <summary>Drops the header's live subagent strip; a new turn starts with none.</summary>
        void ClearSubagentStrip()
        {
            subagentTracker.Reset();
            if (tgMode)
            {
                RunOnTgUi(() => tgWindow!.Header.SetSubagents([]));
            }
        }

        /// <summary>
        /// Runs one TG view mutation on the Terminal.Gui loop. The frame/probe paths resume
        /// on thread-pool continuations, so any direct view write from here would race the
        /// driver's draw; an already-disposed session drops the late mutation instead.
        /// </summary>
        void RunOnTgUi(Action action)
        {
            try
            {
                tgApp!.Invoke(action);
            }
            catch (NotInitializedException)
            {
                // The TG session wound down; late view mutations are dropped.
            }
        }

        async Task RefreshModelSelectionAsync(bool refreshUsage = true)
        {
            try
            {
                var s = await _settingsClient.GetAsync(cancellationToken).ConfigureAwait(false);
                var backend = AgentSlashCommands.ReadBackend(s);
                activeReasoningEffort = ReadReasoningEffort(s);
                if (!string.IsNullOrEmpty(backend))
                {
                    var selection = new CreateRunProviderSelection(backend,
                        AgentSlashCommands.ReadModel(s, backend) ?? string.Empty);
                    if (selection != modelSelection)
                    {
                        modelSelection = selection;
                        reasoningOptionCount = -1;
                        if (refreshUsage)
                            await RefreshModelUsageInfoAsync(cancellationToken).ConfigureAwait(false);
                    }
                    if (tgMode && reasoningOptionCount < 0)
                        reasoningOptionCount = await ReadReasoningOptionCountAsync(backend).ConfigureAwait(false);
                }
            }
            catch (Exception)
            {
                // Settings refresh is best-effort; retain the last selected provider/model.

            }

            if (tgMode)
            {
                // A /model or /backend switch must land on the TG composer meta row too.
                RunOnTgUi(() =>
                {
                    tgWindow!.Composer.SetMeta(cmd.Preset, activeModel, backendName);
                    tgWindow.Composer.SetReasoningEffort(activeReasoningEffort, reasoningOptionCount);
                });
            }
        }

        /// <summary>
        /// How many reasoning levels the active model publishes; -1 when the catalog cannot be
        /// read. The composer labels a model with none or one level as <c>Default</c>.
        /// </summary>
        async Task<int> ReadReasoningOptionCountAsync(string backend)
        {
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(3));
                var snapshot = await _settingsClient.GetReasoningAsync(backend, deadline.Token).ConfigureAwait(false);
                return snapshot.Options.Count;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or AgentApiException or IOException
                or UnauthorizedAccessException or OperationCanceledException)
            {
                Tui.TuiDebug.Log("reasoning", $"effort options unavailable: {ex.GetType().Name}");
                return -1;
            }
        }
    }
}
