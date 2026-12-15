using System.Text.Json;
using RuAgent.Cli.Tui;

namespace RuAgent.Cli;

public sealed partial class AgentCommands
{
    private sealed partial class ChatSession
    {
        /// <summary>
        /// Shows the session goal (ADR 0069). It is read-only here: the user changes the goal by
        /// asking Ru, which calls the goal tool in the open.
        /// </summary>
        private async Task ShowGoalAsync(CancellationToken ct)
        {
            if (!await RequireSavedSessionAsync().ConfigureAwait(false)) return;
            var output = cmd.Json ? _out : humanOut;
            var run = runSession.ActiveRunId ?? runSession.ParkedRunId ?? runSession.FollowableRunId;
            try
            {
                var (goal, status) = run is null ? (null, "none") : await ReadGoalAsync(run, ct).ConfigureAwait(false);
                if (cmd.Json)
                {
                    await output.WriteLineAsync(JsonSerializer.Serialize(new { v = 1, type = "goal", goal, status })).ConfigureAwait(false);
                    return;
                }

                await output.WriteLineAsync(goal is null
                    ? TuiPalette.DimPaint("No session goal. Ask Ru to keep one, for example: \"keep the goal: every test passes\".")
                    : $"Goal ({status}): {ChatDisplayText.Sanitize(goal, 600)}").ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                var message = ex is RuAgent.Client.AgentApiException api ? CliErrorText.Format(api) : CliErrorText.ShortMessage(ex.Message);
                await WriteDiagnosticLineAsync(_err, "goal_error: " + ChatDisplayText.Sanitize(message, 256)).ConfigureAwait(false);
            }
        }

        private async Task<(string? Goal, string Status)> ReadGoalAsync(string run, CancellationToken ct)
        {
            var response = await _agentClient.DispatchCommandAsync(run, "/goal", ct).ConfigureAwait(false);
            if (response.Status != "succeeded" || response.Code != "goal"
                || response.Data is not JsonElement { ValueKind: JsonValueKind.Object } data)
                throw new RuAgent.Client.AgentApiException("goal_invalid_response", "Unexpected command result.");
            var goal = data.TryGetProperty("goal", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
            var status = data.TryGetProperty("status", out var state) && state.ValueKind == JsonValueKind.String ? state.GetString()! : "none";
            return (goal, goal is null ? "none" : status);
        }
    }
}
