using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using Xunit;

namespace RuApp.Tests;

public sealed partial class SessionSidebarViewModelTests : IDisposable
{
    private const string AppRoot = @"D:\LLM";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-sidebar-vm-" + Guid.NewGuid().ToString("N"));

    public SessionSidebarViewModelTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Section_chrome_renders_before_any_session_arrives()
    {
        var viewModel = NewViewModel(new FakeSessions());

        viewModel.SetAppRoot(AppRoot);

        Assert.NotEmpty(viewModel.Rows);
        Assert.Contains(viewModel.Rows, row => row is SidebarSectionRow);
        Assert.Empty(viewModel.Sessions);
    }

    [Fact]
    public async Task A_refresh_merges_rows_in_place_and_an_unchanged_poll_does_not_rerender()
    {
        var backend = new FakeSessions(Session("a", "First"), Session("b", "Second"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        Assert.True(await viewModel.RefreshAsync());
        var first = viewModel.Sessions.Single(session => session.Id == "a");
        int renders = 0;
        viewModel.Rendered += () => renders++;

        Assert.True(await viewModel.RefreshAsync());
        Assert.Equal(0, renders);

        backend.Rows[0] = Session("a", "Renamed");
        Assert.True(await viewModel.RefreshAsync());
        Assert.Same(first, viewModel.Sessions.Single(session => session.Id == "a"));
        Assert.Equal("Renamed", first.Title);
        Assert.Equal(1, renders);
    }

    [Fact]
    public async Task Delete_removes_the_row_as_soon_as_the_host_confirms()
    {
        var backend = new FakeSessions(Session("a", "First"), Session("b", "Second"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        bool removedBeforeRefresh = false;
        backend.OnList = () => removedBeforeRefresh = viewModel.Sessions.All(session => session.Id != "a");
        backend.Remove("a");

        var result = await viewModel.DeleteAsync("a", openSessionId: "b", new FakePrompts());

        Assert.True(result.IsRemoved);
        Assert.True(removedBeforeRefresh);
        Assert.IsType<SessionDeletionFollowUp.Nothing>(result.FollowUp);
        Assert.Equal(["b"], viewModel.Sessions.Select(session => session.Id));
    }

    [Fact]
    public async Task Deleting_the_open_session_returns_to_the_new_chat_screen()
    {
        var backend = new FakeSessions(Session("a", "First"), Session("b", "Second"));
        var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        backend.Remove("a");

        var result = await viewModel.DeleteAsync("a", openSessionId: "a", new FakePrompts());

        // Another chat is never opened in its place: the shell goes home.
        Assert.IsType<SessionDeletionFollowUp.StartNewChat>(result.FollowUp);
        Assert.Equal(["b"], viewModel.Sessions.Select(session => session.Id));
    }

    [Fact]
    public async Task Deleting_the_last_session_starts_a_new_chat()
    {
        var backend = new FakeSessions(Session("a", "Only"));
        var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        backend.Remove("a");

        var result = await viewModel.DeleteAsync("a", openSessionId: "a", new FakePrompts());

        Assert.IsType<SessionDeletionFollowUp.StartNewChat>(result.FollowUp);
    }

    [Fact]
    public async Task A_declined_or_failed_delete_keeps_the_row()
    {
        var backend = new FakeSessions(Session("a", "First"));
        var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();

        var declined = await viewModel.DeleteAsync("a", null, new FakePrompts { Confirm = false });
        Assert.False(declined.IsRemoved);
        Assert.Empty(backend.Deleted);

        backend.DeleteOutcome = new ApiService.SessionDeletionOutcome(false, false, "Không xoá được session, hãy thử lại.");
        var prompts = new FakePrompts();
        var failed = await viewModel.DeleteAsync("a", null, prompts);

        Assert.False(failed.IsRemoved);
        Assert.Equal("Không xoá được session, hãy thử lại.", prompts.FailureMessage);
        Assert.Single(viewModel.Sessions);
    }

    [Fact]
    public async Task A_partial_delete_counts_as_removed_and_retries_only_while_still_partial()
    {
        var backend = new FakeSessions(Session("a", "First"), Session("b", "Second"));
        var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        backend.Remove("a");
        backend.DeleteOutcome = new ApiService.SessionDeletionOutcome(false, true, "artifacts left");
        var prompts = new FakePrompts { RetryAnswers = new Queue<bool>([true, true]) };

        var result = await viewModel.DeleteAsync("a", "b", prompts);
        Assert.True(result.IsRemoved);
        Assert.True(result.IsPartial);
        Assert.DoesNotContain(viewModel.Sessions, session => session.Id == "a");

        // First retry is still partial, the second can no longer say "partial": unconfirmed.
        backend.DeleteOutcomes.Enqueue(new ApiService.SessionDeletionOutcome(false, true, "still left"));
        backend.DeleteOutcomes.Enqueue(new ApiService.SessionDeletionOutcome(false, false, "Session không tồn tại."));
        await viewModel.RetryCleanupAsync("a", result.PartialMessage, prompts);

        Assert.Equal(["artifacts left", "still left"], prompts.RetryMessages);
        Assert.True(prompts.ShowedUnconfirmed);
        Assert.Equal(3, backend.Deleted.Count);
    }

    [Fact]
    public async Task An_empty_draft_is_visible_only_while_open_and_a_started_one_stays()
    {
        var backend = new FakeSessions(Session("old", "Existing"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();

        var draft = await viewModel.CreateDraftAsync(SidebarSessionOrganization.RecentsKey, AppRoot);
        Assert.NotNull(draft);
        Assert.Equal(SessionDraftPresentation.PlaceholderTitle, viewModel.Sessions[0].Title);
        Assert.Equal(draft!.Id, viewModel.ActiveSessionId);

        // Leaving an unstarted draft hides it; its Host record is only tidied if still empty.
        viewModel.Select(viewModel.Sessions.Single(session => session.Id == "old"));
        Assert.DoesNotContain(viewModel.Sessions, session => session.Id == draft.Id);
        Assert.Empty(backend.Deleted);
        await backend.WaitForCleanupAsync(draft.Id);

        var started = await viewModel.CreateDraftAsync(SidebarSessionOrganization.RecentsKey, AppRoot);
        viewModel.MarkStarted(started!.Id, "  fix   the build please ");
        viewModel.Select(viewModel.Sessions.Single(session => session.Id == "old"));
        var kept = viewModel.Sessions.Single(session => session.Id == started.Id);
        Assert.Equal("fix the build please", kept.Title);
    }

    [Fact]
    public async Task Empty_gui_drafts_left_by_an_earlier_run_are_tidied_once()
    {
        var leftover = Session("leftover", "Cuộc trò chuyện mới");
        leftover.MessageCount = 0;
        leftover.ClientSource = "gui";
        var cli = Session("cli-empty", "CLI");
        cli.MessageCount = 0;
        cli.ClientSource = "cli";
        var fresh = Session("fresh", "New");
        fresh.MessageCount = 0;
        fresh.ClientSource = "gui";
        fresh.CreatedAt = "2026-10-21T00:00:00Z";
        var started = Session("started", "Work");
        started.ClientSource = "gui";
        var backend = new FakeSessions(leftover, cli, fresh, started);
        var viewModel = new SessionSidebarViewModel(
            backend,
            action => action(),
            new SidebarOrganizationStore(Path.Combine(_root, "organization.json")),
            new WorkspaceGroupPreferenceStore(Path.Combine(_root, "groups.json")),
            new WorkspacePinStore(Path.Combine(_root, "pins.json")),
            new SessionWorkspaceMapStore(Path.Combine(_root, "workspaces.json")))
        {
            DraftCleanupDelay = TimeSpan.Zero,
            OpenedAt = DateTimeOffset.Parse("2026-10-20T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        };
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);

        Assert.True(await viewModel.RefreshAsync());
        await backend.WaitForCleanupAsync("leftover");
        Assert.True(await viewModel.RefreshAsync());
        await Task.Delay(50);

        // Only the GUI's own empty session from before this run goes; a CLI session, one
        // created since the app opened and a started chat stay, and each is asked once.
        Assert.Equal(["leftover"], backend.CleanedUp.ToArray());
    }

    [Fact]
    public async Task A_create_overtaken_by_a_newer_navigation_is_dropped()
    {
        var backend = new FakeSessions(Session("old", "Existing"));
        var gate = new TaskCompletionSource<SessionInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        backend.CreateHook = () => gate.Task;
        var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();

        var pending = viewModel.CreateDraftAsync(null, null);
        viewModel.Select(viewModel.Sessions.Single());
        gate.SetResult(Session("late", string.Empty));

        Assert.Null(await pending);
        Assert.DoesNotContain(viewModel.Sessions, session => session.Id == "late");
        await backend.WaitForCleanupAsync("late");
    }

    [Fact]
    public async Task New_chat_spam_keeps_the_open_empty_draft_and_creates_one_session()
    {
        var backend = new FakeSessions();
        var viewModel = NewViewModel(backend);
        var first = await viewModel.CreateDraftAsync(null, null);
        viewModel.NoteOpened(first!.Id);

        for (var click = 0; click < 10; click++)
            Assert.Same(first, await viewModel.CreateDraftAsync(null, null));

        Assert.Equal(1, backend.CreatedCount);
        Assert.Single(viewModel.Sessions, session => session.Id == first.Id);
    }

    [Fact]
    public async Task Clicks_during_an_in_flight_create_are_ignored()
    {
        var backend = new FakeSessions();
        var gate = new TaskCompletionSource<SessionInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        backend.CreateHook = () => gate.Task;
        var viewModel = NewViewModel(backend);

        var pending = viewModel.CreateDraftAsync(null, null);
        Assert.Null(await viewModel.CreateDraftAsync(null, null));
        gate.SetResult(Session("only", string.Empty));

        Assert.Equal("only", (await pending)!.Id);
        Assert.Equal(1, backend.CreateCalls);
    }

    [Fact]
    public async Task A_failed_create_reports_a_status()
    {
        var backend = new FakeSessions { CreateHook = () => Task.FromResult<SessionInfo?>(null) };
        var viewModel = NewViewModel(backend);
        string? status = null;
        viewModel.ActionFailed += message => status = message;

        Assert.Null(await viewModel.CreateDraftAsync(null, null));
        Assert.Equal("Could not create a new chat session", status);
    }

    [Fact]
    public async Task Selecting_a_session_falls_back_to_the_workspace_recorded_for_its_draft()
    {
        var backend = new FakeSessions();
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        var draft = await viewModel.CreateDraftAsync("group", @"D:\work\api");
        draft!.WorkspacePath = null;

        Assert.Equal(@"D:\work\api", viewModel.Select(draft));
    }

    [Fact]
    public async Task Reading_a_sessions_workspace_does_not_select_it_or_discard_the_open_draft()
    {
        var backend = new FakeSessions(Session("old", "Existing"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        var draft = await viewModel.CreateDraftAsync("group", @"D:\work\api");
        draft!.WorkspacePath = null;
        viewModel.NoteOpened("old");
        string? workspaceKey = viewModel.SelectedWorkspaceKey;

        Assert.Equal(@"D:\work\api", viewModel.WorkspaceFor(draft));
        Assert.Equal("old", viewModel.ActiveSessionId);
        Assert.Equal(workspaceKey, viewModel.SelectedWorkspaceKey);
        Assert.Contains(viewModel.Sessions, session => session.Id == draft.Id);
    }

    [Fact]
    public async Task Reusing_the_open_unstarted_draft_is_not_treated_as_a_new_draft()
    {
        var viewModel = NewViewModel(new FakeSessions(Session("old", "Existing")));
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        var draft = await viewModel.CreateDraftAsync("group", @"D:\work\api");

        // The same workspace keeps the open draft; another workspace or no workspace starts a new one.
        Assert.False(viewModel.WouldCreateNewDraft("group"));
        Assert.True(viewModel.WouldCreateNewDraft("other"));
        Assert.True(viewModel.WouldCreateNewDraft(null));
        viewModel.Select(viewModel.Sessions.Single(session => session.Id == "old"));
        Assert.True(viewModel.WouldCreateNewDraft("group"));
    }

    [Fact]
    public async Task A_cli_session_can_only_move_within_its_own_group()
    {
        var cli = Session("cli", "Terminal run");
        cli.ClientSource = "cli";
        var backend = new FakeSessions(cli, Session("gui", "Desktop"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();

        Assert.DoesNotContain(viewModel.MoveTargets("cli"), target => target.Text == "Recents");
        Assert.Contains(viewModel.MoveTargets("gui"), target => target.Text == "Recents");
    }

    [Fact]
    public async Task Moving_into_a_group_expands_it_and_keeps_the_open_session_in_it()
    {
        var backend = new FakeSessions(Session("a", "First"), Session("b", "Second"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        await viewModel.RefreshAsync();
        viewModel.Select(viewModel.Sessions.Single(session => session.Id == "a"));
        viewModel.Pin(@"D:\work\api");
        var group = viewModel.Groups.Single(candidate => candidate.Path is not null
            && candidate.Path.EndsWith("api", StringComparison.OrdinalIgnoreCase));

        Assert.True(viewModel.Move("a", group.Key, group.Path, null));

        Assert.Equal(group.Key, viewModel.SelectedWorkspaceKey);
        Assert.Contains(viewModel.Groups.Single(candidate => candidate.Key == group.Key).Sessions, session => session.Id == "a");
    }

    [Fact]
    public async Task Section_folding_keeps_all_sessions_and_selecting_one_restores_its_group()
    {
        var first = Session("a", "First");
        var backend = new FakeSessions(first, Session("b", "Second"));
        await using var vm = NewViewModel(backend);
        vm.SetAppRoot(AppRoot);
        vm.SetRefreshActive(true);
        await vm.RefreshAsync();
        Assert.Equal(2, vm.Rows.OfType<SessionInfo>().Count());
        vm.ToggleSection(SidebarSessionOrganization.RecentsKey);
        Assert.Empty(vm.Rows.OfType<SessionInfo>());
        Assert.Equal(2, vm.Sessions.Count);
        vm.Select(first);
        Assert.Equal(2, vm.Rows.OfType<SessionInfo>().Count());
    }

    [Fact]
    public async Task Load_more_appends_pages_without_replacing_existing_session_rows()
    {
        var backend = new FakeSessions(Enumerable.Range(0, 101)
            .Select(index => Session(index.ToString(), $"Session {index:D3}"))
            .ToArray());
        var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);

        Assert.True(await viewModel.RefreshAsync());
        var first = viewModel.Sessions[0];
        Assert.Equal(100, viewModel.Sessions.Count);
        Assert.True(viewModel.CanLoadMore);

        Assert.True(await viewModel.LoadMoreAsync());

        Assert.Equal(101, viewModel.Sessions.Count);
        Assert.Same(first, viewModel.Sessions[0]);
        Assert.False(viewModel.CanLoadMore);
        Assert.Equal(new string?[] { null, "100" }, backend.Requests.Select(request => request.Cursor));
    }

    [Fact]
    public async Task Load_more_clears_cursor_after_remaining_sessions_are_deleted()
    {
        var backend = new FakeSessions(Enumerable.Range(0, 101)
            .Select(index => Session(index.ToString(), $"Session {index:D3}"))
            .ToArray());
        await using var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        Assert.True(await viewModel.RefreshAsync());
        Assert.True(viewModel.CanLoadMore);

        backend.Remove("100");

        Assert.True(await viewModel.LoadMoreAsync());

        Assert.Equal(100, viewModel.Sessions.Count);
        Assert.False(viewModel.CanLoadMore);
        Assert.False(viewModel.IsTruncated);
        Assert.Equal(2, backend.Requests.Count);
        Assert.False(await viewModel.LoadMoreAsync());
        Assert.Equal(2, backend.Requests.Count);
    }

    [Fact]
    public async Task Load_more_rejects_a_cursor_that_does_not_advance()
    {
        var backend = new FakeSessions(Enumerable.Range(0, 101)
            .Select(index => Session(index.ToString(), $"Session {index:D3}"))
            .ToArray());
        await using var viewModel = NewViewModel(backend);
        viewModel.SetRefreshActive(true);
        Assert.True(await viewModel.RefreshAsync());
        var existingRows = viewModel.Sessions.ToArray();
        backend.PageOverride = (cursor, _) => new SessionListPageResponse
        {
            Status = "ok",
            Sessions = [Session("duplicate", "Duplicate page")],
            NextCursor = cursor,
        };

        Assert.False(await viewModel.LoadMoreAsync());

        Assert.Equal(existingRows.Select(session => session.Id), viewModel.Sessions.Select(session => session.Id));
        Assert.DoesNotContain(viewModel.Sessions, session => session.Id == "duplicate");
        Assert.True(viewModel.CanLoadMore);
    }

    [Fact]
    public async Task Search_query_filters_server_pages_and_keeps_cli_and_workspace_placement()
    {
        var workspace = Session("workspace", "Needle workspace");
        workspace.WorkspacePath = @"D:\work\app";
        var cli = Session("cli", "Needle terminal");
        cli.ClientSource = "cli";
        var backend = new FakeSessions(workspace, cli, Session("other", "Unmatched"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(AppRoot);
        viewModel.SetRefreshActive(true);
        viewModel.SetSearchQuery("needle");

        Assert.True(await viewModel.RefreshLatestAsync());

        Assert.Equal(["workspace", "cli"], viewModel.Sessions.Select(session => session.Id));
        Assert.Contains(viewModel.Rows.OfType<WorkspaceGroupRow>(), row => row.Group.Sessions.Any(session => session.Id == "workspace"));
        Assert.Contains(viewModel.Rows.OfType<SidebarSectionRow>(), row => row.Key == SidebarSessionOrganization.CliKey);
        Assert.All(backend.Requests, request => Assert.Equal("needle", request.Query));
    }

    [Fact]
    public async Task Deleting_a_workspace_group_targets_only_that_group_and_reports_counts()
    {
        var first = Session("a", "First");
        first.WorkspacePath = @"D:\work\app";
        var second = Session("b", "Second");
        second.WorkspacePath = @"D:\work\app";
        var other = Session("c", "Other");
        other.WorkspacePath = @"D:\work\other";
        var backend = new FakeSessions(first, second, other);
        backend.DeleteOutcomes.Enqueue(new ApiService.SessionDeletionOutcome(true, false, null));
        backend.DeleteOutcomes.Enqueue(new ApiService.SessionDeletionOutcome(true, true, "cleanup pending"));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(null);
        viewModel.SetRefreshActive(true);
        Assert.True(await viewModel.RefreshLatestAsync());

        var plan = await viewModel.PlanWorkspaceDeletionAsync(SidebarSessionOrganization.PathKey(@"D:\work\app"));
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.SessionIds.Count);

        var result = await viewModel.DeleteWorkspaceSessionsAsync(plan);

        Assert.Equal(2, result.Total);
        Assert.Equal(2, result.Deleted);
        Assert.Equal(1, result.Partial);
        Assert.Equal(0, result.Failed);
        Assert.Equal(["a", "b"], backend.Deleted);
    }

    [Fact]
    public async Task Workspace_delete_counts_a_failed_session_without_aborting_the_rest()
    {
        var first = Session("a", "First");
        first.WorkspacePath = @"D:\work\app";
        var second = Session("b", "Second");
        second.WorkspacePath = @"D:\work\app";
        var backend = new FakeSessions(first, second);
        backend.DeleteOutcomes.Enqueue(new ApiService.SessionDeletionOutcome(false, false, "boom"));
        backend.DeleteOutcomes.Enqueue(new ApiService.SessionDeletionOutcome(true, false, null));
        var viewModel = NewViewModel(backend);
        viewModel.SetAppRoot(null);
        viewModel.SetRefreshActive(true);
        Assert.True(await viewModel.RefreshLatestAsync());

        var plan = await viewModel.PlanWorkspaceDeletionAsync(SidebarSessionOrganization.PathKey(@"D:\work\app"));
        var result = await viewModel.DeleteWorkspaceSessionsAsync(plan!);

        Assert.Equal(1, result.Deleted);
        Assert.Equal(1, result.Failed);
        Assert.Equal(["a", "b"], backend.Deleted);
    }

    private SessionSidebarViewModel NewViewModel(FakeSessions backend) =>
        new(backend,
            action => action(),
            new SidebarOrganizationStore(Path.Combine(_root, "organization.json")),
            new WorkspaceGroupPreferenceStore(Path.Combine(_root, "groups.json")),
            new WorkspacePinStore(Path.Combine(_root, "pins.json")),
            new SessionWorkspaceMapStore(Path.Combine(_root, "workspaces.json")))
        {
            DraftCleanupDelay = TimeSpan.Zero,
        };

    private static SessionInfo Session(string id, string title) => new()
    {
        Id = id,
        Title = title,
        MessageCount = 2,
        CreatedAt = "2026-10-20T00:00:00Z",
        UpdatedAt = "2026-10-20T00:00:00Z",
    };

    private sealed class FakeSessions(params SessionInfo[] rows) : ISessionListBackend
    {
        private int _created;

        public List<SessionInfo> Rows { get; } = rows.ToList();

        public List<string> Deleted { get; } = new();

        public ApiService.SessionDeletionOutcome DeleteOutcome { get; set; } = new(true, false, null);

        public TimeSpan DeleteDelay { get; set; }

        public Queue<ApiService.SessionDeletionOutcome> DeleteOutcomes { get; } = new();

        public Func<Task<SessionInfo?>>? CreateHook { get; set; }

        public int CreateCalls { get; private set; }

        public int CreatedCount => _created;

        public System.Collections.Concurrent.ConcurrentBag<string> CleanedUp { get; } = new();

        public Task CleanupEmptySessionAsync(string sessionId)
        {
            CleanedUp.Add(sessionId);
            return Task.CompletedTask;
        }

        public async Task WaitForCleanupAsync(string sessionId)
        {
            for (var attempt = 0; attempt < 200 && !CleanedUp.Contains(sessionId); attempt++) await Task.Delay(10);
            Assert.Contains(sessionId, CleanedUp);
        }

        public Action? OnList { get; set; }

        public Action<string>? OnDelete { get; set; }

        public Func<string?, string?, SessionListPageResponse?>? PageOverride { get; set; }

        public List<(string? Cursor, string? Query)> Requests { get; } = new();

        public void Remove(string id) => Rows.RemoveAll(row => row.Id == id);

        public Task<SessionListPageResponse?> GetSessionsPageAsync(
            string? cursor,
            string? query,
            CancellationToken cancellationToken)
        {
            OnList?.Invoke();
            Requests.Add((cursor, query));
            if (PageOverride?.Invoke(cursor, query) is { } page)
            {
                return Task.FromResult<SessionListPageResponse?>(page);
            }

            var matching = string.IsNullOrEmpty(query)
                ? Rows
                : Rows.Where(row => row.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            int start = cursor is null ? 0 : int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture);
            var selected = matching.Skip(start).Take(100);
            // Fresh objects each time, as the wire would deliver.
            var copy = selected.Select(row => new SessionInfo
            {
                Id = row.Id, Title = row.Title, MessageCount = row.MessageCount, CreatedAt = row.CreatedAt,
                UpdatedAt = row.UpdatedAt, ClientSource = row.ClientSource, WorkspacePath = row.WorkspacePath,
                WorkspaceId = row.WorkspaceId, WorkspaceLabel = row.WorkspaceLabel,
                WorkspaceKind = row.WorkspaceKind,
            }).ToList();
            int next = start + copy.Count;
            return Task.FromResult<SessionListPageResponse?>(new SessionListPageResponse
            {
                Status = "ok",
                Sessions = copy,
                NextCursor = next < matching.Count ? next.ToString(System.Globalization.CultureInfo.InvariantCulture) : null,
            });
        }

        public Task<SessionInfo?> CreateSessionAsync() =>
            Create();

        private Task<SessionInfo?> Create()
        {
            CreateCalls++;
            return CreateHook?.Invoke() ?? Task.FromResult<SessionInfo?>(new SessionInfo { Id = "draft" + ++_created });
        }

        public async Task<ApiService.SessionDeletionOutcome> DeleteSessionAsync(string sessionId)
        {
            OnDelete?.Invoke(sessionId);
            Deleted.Add(sessionId);
            if (DeleteDelay > TimeSpan.Zero) await Task.Delay(DeleteDelay);
            var outcome = DeleteOutcomes.Count > 0 ? DeleteOutcomes.Dequeue() : DeleteOutcome;
            if (outcome.Deleted || outcome.Partial) Remove(sessionId);
            return outcome;
        }
    }

    private sealed class FakePrompts : ISessionDeletionPrompts
    {
        public bool Confirm { get; set; } = true;

        public Queue<bool> RetryAnswers { get; set; } = new();

        public string? FailureMessage { get; private set; }

        public List<string?> RetryMessages { get; } = new();

        public bool ShowedUnconfirmed { get; private set; }

        public Task<bool> ConfirmDeleteAsync() => Task.FromResult(Confirm);

        public Task ShowDeleteFailedAsync(string? message)
        {
            FailureMessage = message;
            return Task.CompletedTask;
        }

        public Task<bool> OfferCleanupRetryAsync(string? message)
        {
            RetryMessages.Add(message);
            return Task.FromResult(RetryAnswers.Count > 0 && RetryAnswers.Dequeue());
        }

        public Task ShowCleanupUnconfirmedAsync()
        {
            ShowedUnconfirmed = true;
            return Task.CompletedTask;
        }
    }

}
