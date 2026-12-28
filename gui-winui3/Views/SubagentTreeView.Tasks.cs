using System.Collections.ObjectModel;
using RuAgent.Protocol.Subagents;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// The read-only Shared work board for the chat the observer is bound to. Reads page through
/// the Host's opaque cursor and never mutate a task; a failed read is reported inside the
/// panel so the subagent list keeps working.
/// </summary>
public sealed partial class SubagentTreeView
{
    private const int TaskPageSize = 100;
    // The Host caps a session at 256 tasks; three pages cover all of them.
    private const int MaxTaskPages = 3;

    private SubagentTaskListResponse? _taskPage;
    private bool _taskReadFailed;

    public ObservableCollection<SubagentTaskRow> TaskRows { get; } = [];
    public SubagentTaskListResponse? TaskPage => _taskPage;

    private async Task<(SubagentTaskListResponse? Page, bool Failed)> ReadTasksAsync(ISubagentClient client, string root,
        CancellationToken ct)
    {
        try
        {
            var items = new List<SubagentTaskItem>();
            var total = 0;
            string? cursor = null;
            for (var page = 0; page < MaxTaskPages; page++)
            {
                var response = await client.ListSubagentTasksAsync(root, null, null, null, null, TaskPageSize, cursor, ct);
                ct.ThrowIfCancellationRequested();
                items.AddRange(response.Tasks);
                total = response.Total;
                cursor = response.NextCursor;
                if (cursor is null) break;
            }
            return (new SubagentTaskListResponse(items, total, cursor), false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[Subagents] Task board read failed: {error.GetType().Name}");
            return (null, true);
        }
    }

    private void ApplyTaskRows()
    {
        var rows = SubagentTaskPresentation.Rows(_taskPage);
        if (TaskRows.SequenceEqual(rows)) return;
        TaskRows.Clear();
        foreach (var row in rows) TaskRows.Add(row);
    }
}
