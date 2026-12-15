using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The composer's <c>/goal</c> command (ADR 0069). It shows the session goal and never reaches the
/// agent; the user changes the goal by asking Ru, which calls the goal tool in the open.
/// </summary>
public sealed partial class ChatView
{
    /// <summary>Handles a sent <c>/goal</c> line; false when the text is not that command.</summary>
    private bool TryHandleGoalCommand(string text, int attachmentCount)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (attachmentCount != 0 || parts.Length == 0 || !parts[0].Equals("/goal", StringComparison.OrdinalIgnoreCase)) return false;
        Composer.ClearText();
        if (parts.Length > 1)
        {
            ShowAgentInlineStatus("/goal only shows the goal. To change it, ask Ru, for example: keep the goal: every test passes.");
            return true;
        }

        _ = ShowGoalAsync();
        return true;
    }

    private async Task ShowGoalAsync()
    {
        var runId = ResolveSidePanelTaskRunId();
        var controller = _agentController;
        if (string.IsNullOrWhiteSpace(runId) || controller is null)
        {
            ShowAgentInlineStatus("No session goal yet. Ask Ru to keep one.");
            return;
        }

        // The answer belongs to the chat that asked; a chat opened meanwhile does not show it.
        var sessionGeneration = _sessionOpenGeneration;
        string line;
        try
        {
            var response = await controller.DispatchCommandAsync(runId, "/goal", CancellationToken.None).ConfigureAwait(true);
            line = ComposerSlashCommands.DescribeGoal(response.Status, response.Data);
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[ChatView] Goal read failed: {error.GetType().Name}");
            line = "The session goal could not be read.";
        }

        if (sessionGeneration == _sessionOpenGeneration) ShowAgentInlineStatus(line);
    }
}
