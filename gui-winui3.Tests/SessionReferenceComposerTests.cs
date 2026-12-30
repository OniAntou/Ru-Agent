using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class SessionReferenceComposerTests
{
    private static readonly string Current = new('f', 32);
    private static readonly string PlanA = new('1', 32);
    private static readonly string PlanB = new('2', 32);
    private static readonly string PlanC = new('3', 32);
    private static readonly string PlanD = new('4', 32);
    private static readonly string PlanE = new('5', 32);
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 3, 30, 0, TimeSpan.FromHours(7));

    private static SessionInfo Session(string id, string title, string workspacePath, string updatedAt,
        int messageCount = 4, string? workspaceLabel = null, bool running = false, string? workspaceKind = null) =>
        new()
        {
            Id = id,
            Title = title,
            WorkspacePath = workspacePath,
            WorkspaceLabel = workspaceLabel,
            WorkspaceKind = workspaceKind,
            UpdatedAt = updatedAt,
            MessageCount = messageCount,
            IsAgentRunning = running,
        };

    private static SessionInfo[] WorkspaceSessions() =>
    [
        Session(Current, "The chat being typed in", @"D:\work\alpha", "2026-12-24T03:20:00+07:00"),
        Session(PlanA, "Recent plan", @"D:\work\alpha", "2026-12-24T02:00:00+07:00"),
        Session(PlanB, "Kế hoạch ra mắt", @"D:\work\alpha", "2026-12-23T10:00:00+07:00"),
        Session(PlanC, "Fix login bug", @"D:\work\beta", "2026-12-24T02:30:00+07:00", workspaceLabel: "beta-service"),
        Session(PlanD, "  ", @"D:\work\my-app", "2026-12-22T08:00:00+07:00"),
        Session(PlanE, "Draft with no turns", @"D:\work\alpha", "2026-12-24T03:00:00+07:00", messageCount: 0),
        Session("a" + new string('0', 31), "Waiting for its first reply", @"D:\work\alpha", "2026-12-24T03:00:00+07:00", messageCount: 1),
    ];

    [Fact]
    public void Recent_chats_from_this_workspace_lead_and_drafts_without_an_exchange_are_left_out()
    {
        var result = SessionReferenceComposer.Suggest(WorkspaceSessions(), Current, @"D:\work\alpha\", null, [], Now);

        Assert.Equal([PlanA, PlanB, PlanC, PlanD], result.Select(row => row.SessionId));
        var recent = result[0];
        Assert.Equal("Recent plan", recent.Title);
        Assert.StartsWith("alpha · ", recent.ContextLine);
        Assert.True(recent.CanAdd);
        Assert.False(recent.AlreadyReferenced);
        Assert.Contains("Recent plan", recent.AutomationName);
    }

    [Fact]
    public void A_query_matches_title_or_workspace_ignores_case_and_vietnamese_diacritics()
    {
        var sessions = WorkspaceSessions();

        Assert.Equal([PlanB], Ids(SessionReferenceComposer.Suggest(sessions, Current, null, "ke hoach", [], Now)));
        Assert.Equal([PlanB], Ids(SessionReferenceComposer.Suggest(sessions, Current, null, "KẾ HOẠCH", [], Now)));
        Assert.Equal([PlanC], Ids(SessionReferenceComposer.Suggest(sessions, Current, null, "beta", [], Now)));
        Assert.Equal([PlanC], Ids(SessionReferenceComposer.Suggest(sessions, Current, null, "login beta", [], Now)));
        Assert.Empty(SessionReferenceComposer.Suggest(sessions, Current, null, "nothing like this", [], Now));
    }

    [Fact]
    public void Title_prefix_word_matches_and_workspace_matches_rank_in_that_order()
    {
        var sessions = new[]
        {
            Session(PlanA, "Plan alpha", @"D:\work\one", "2026-12-23T09:00:00+07:00"),
            Session(PlanB, "Deploy plan", @"D:\work\two", "2026-12-24T09:00:00+07:00"),
            Session(PlanC, "Review", @"D:\work\plan-workspace", "2026-12-24T10:00:00+07:00"),
        };

        var result = SessionReferenceComposer.Suggest(sessions, Current, null, "plan", [], Now);

        Assert.Equal([PlanA, PlanB, PlanC], Ids(result));
    }

    [Fact]
    public void A_running_chat_says_so_and_a_title_or_workspace_falls_back_when_missing()
    {
        var sessions = WorkspaceSessions();
        sessions[0].SetAgentState(true, null);
        sessions[2].SetAgentState(true, null);

        var result = SessionReferenceComposer.Suggest(sessions, Current, null, null, [], Now);

        var running = result.Single(row => row.SessionId == PlanB);
        Assert.True(running.IsRunning);
        Assert.Contains("Running", running.ContextLine);
        Assert.Contains("alpha", running.ContextLine);
        var untitled = result.Single(row => row.SessionId == PlanD);
        Assert.Equal("Untitled chat", untitled.Title);
        Assert.StartsWith("my-app · ", untitled.ContextLine);
    }

    [Fact]
    public void A_referenced_row_is_marked_and_the_ninth_chat_cannot_be_added()
    {
        var sessions = WorkspaceSessions();
        var one = SessionReferenceComposer.Suggest(sessions, Current, null, null, [PlanB], Now);
        var already = one.Single(row => row.SessionId == PlanB);
        Assert.True(already.AlreadyReferenced);
        Assert.False(already.CanAdd);
        Assert.Contains("already referenced", already.AutomationName);

        var fullIds = new[] { PlanA, PlanB, PlanD }
            .Concat(Enumerable.Range(0, SessionReferenceText.MaximumReferences - 3)
                .Select(index => new string((char)('a' + index), 32)))
            .ToArray();
        Assert.Equal(SessionReferenceText.MaximumReferences, fullIds.Length);
        var full = SessionReferenceComposer.Suggest(sessions, Current, null, null, fullIds, Now);
        var next = full.Single(row => row.SessionId == PlanC);
        Assert.False(next.AlreadyReferenced);
        Assert.False(next.CanAdd);
        Assert.Contains("reference limit reached", next.AutomationName);
        var alreadyInFull = full.Single(row => row.SessionId == PlanA);
        Assert.True(alreadyInFull.AlreadyReferenced);
        Assert.DoesNotContain("limit reached", alreadyInFull.AutomationName);
    }

    [Fact]
    public void A_call_can_bound_how_many_rows_the_picker_shows()
    {
        var result = SessionReferenceComposer.Suggest(WorkspaceSessions(), Current, @"D:\work\alpha", null, [], Now, maximum: 2);
        Assert.Equal([PlanA, PlanB], Ids(result));
    }

    private const string PlanTitle = "Kế hoạch ra mắt";

    private static SessionReferenceSpan Span(string title, string id, int start = 0, bool resolved = true) =>
        new(id, title, start, title.Length, resolved);

    [Fact]
    public void A_known_inline_title_is_a_link_whose_tooltip_never_shows_a_session_id()
    {
        const string text = "So sánh Kế hoạch ra mắt giúp anh";
        var start = text.IndexOf(PlanTitle, StringComparison.Ordinal);

        var view = Assert.Single(SessionReferenceComposer.InlineViews([Span(PlanTitle, PlanB, start)], Current, WorkspaceSessions(), loading: false));

        Assert.True(view.CanOpen);
        Assert.False(view.HasWarning);
        Assert.Equal("Kế hoạch ra mắt", view.Title);
        Assert.Contains("alpha", view.Tooltip, StringComparison.Ordinal);
        Assert.DoesNotContain("@session:", view.Tooltip, StringComparison.Ordinal);
        Assert.DoesNotContain(PlanB, view.Tooltip, StringComparison.Ordinal);
        Assert.Equal("Open referenced chat: Kế hoạch ra mắt", view.OpenAutomationName);
    }

    [Fact]
    public void A_self_reference_or_a_ninth_distinct_chat_is_an_inline_warning_not_a_link()
    {
        var sessions = WorkspaceSessions();
        var self = Assert.Single(SessionReferenceComposer.InlineViews([Span("The chat being typed in", Current)], Current, sessions, loading: false));
        Assert.True(self.HasWarning);
        Assert.False(self.CanOpen);
        Assert.Equal("Can't reference this chat", self.Title);

        var ids = Enumerable.Range(1, SessionReferenceText.MaximumReferences + 1)
            .Select(index => index.ToString("x32")).ToArray();
        var titles = Enumerable.Range(1, ids.Length).Select(index => $"Chat {index}").ToArray();
        var manySessions = ids.Select((id, index) =>
            Session(id, titles[index], @"D:\work\alpha", "2026-12-24T02:00:00+07:00")).ToArray();
        var cursor = 0;
        var spans = titles.Select((title, index) => { var span = Span(title, ids[index], cursor); cursor += title.Length + 1; return span; }).ToArray();
        var views = SessionReferenceComposer.InlineViews(spans, Current, manySessions, loading: false);

        Assert.Equal(SessionReferenceText.MaximumReferences + 1, views.Count);
        Assert.All(views.Take(SessionReferenceText.MaximumReferences), view =>
        {
            Assert.True(view.CanOpen);
            Assert.False(view.HasWarning);
        });
        Assert.True(views[^1].HasWarning);
        Assert.False(views[^1].CanOpen);
        Assert.Equal("Over the 8-chat limit", views[^1].Title);
        Assert.Contains("at most 8", views[^1].Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unresolved_title_is_checked_while_loading_and_becomes_an_unavailable_warning()
    {
        var unknown = new string('9', 32);
        var span = Span(SessionReferenceSpans.FallbackTitle, unknown, 0, resolved: false);

        var checking = Assert.Single(SessionReferenceComposer.InlineViews([span], Current, WorkspaceSessions(), loading: true));
        Assert.False(checking.HasWarning);
        Assert.False(checking.CanOpen);
        Assert.Equal("Checking chat…", checking.Title);
        Assert.DoesNotContain(unknown, checking.Tooltip, StringComparison.Ordinal);

        var missing = Assert.Single(SessionReferenceComposer.InlineViews([span], Current, WorkspaceSessions(), loading: false));
        Assert.True(missing.HasWarning);
        Assert.False(missing.CanOpen);
        Assert.Equal("Chat unavailable", missing.Title);
        Assert.Contains("not available", missing.Tooltip, StringComparison.Ordinal);
        Assert.DoesNotContain(unknown, missing.Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void A_draft_saved_title_stays_clickable_while_its_listing_is_still_loading()
    {
        var unknown = new string('9', 32);
        var span = Span("Kế hoạch cũ", unknown, 0, resolved: true);

        var view = Assert.Single(SessionReferenceComposer.InlineViews([span], Current, sessions: null, loading: true));
        Assert.True(view.CanOpen);
        Assert.False(view.HasWarning);
        Assert.Equal("Kế hoạch cũ", view.Title);
    }

    [Fact]
    public void The_host_prompt_replaces_each_title_in_place_so_the_question_keeps_its_word_order()
    {
        const string text = "So sánh Kế hoạch ra mắt với Recent plan giúp anh.";
        var firstStart = text.IndexOf(PlanTitle, StringComparison.Ordinal);
        var secondStart = text.IndexOf("Recent plan", StringComparison.Ordinal);
        var spans = new[] { Span(PlanTitle, PlanB, firstStart), Span("Recent plan", PlanA, secondStart) };

        var prompt = SessionReferenceComposer.ComposeHostPrompt(text, spans);

        Assert.Equal($"So sánh @session:{PlanB} với @session:{PlanA} giúp anh.", prompt);
        Assert.DoesNotContain(PlanTitle, prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Recent plan", prompt, StringComparison.Ordinal);
        Assert.Equal("plain text", SessionReferenceComposer.ComposeHostPrompt("plain text", []));
    }

    [Fact]
    public void Repeating_one_chat_inline_becomes_one_canonical_mention_each_time()
    {
        const string text = "Kế hoạch ra mắt và Kế hoạch ra mắt nữa";
        var secondStart = text.LastIndexOf(PlanTitle, StringComparison.Ordinal);
        var spans = new[] { Span(PlanTitle, PlanB, 0), Span(PlanTitle, PlanB, secondStart) };

        Assert.Equal($"@session:{PlanB} và @session:{PlanB} nữa", SessionReferenceComposer.ComposeHostPrompt(text, spans));
    }

    [Fact]
    public void A_skill_command_with_an_inline_title_still_starts_with_the_command()
    {
        const string text = "/skill code-review Kế hoạch ra mắt kỹ nhé";
        var start = text.IndexOf(PlanTitle, StringComparison.Ordinal);

        var prompt = SessionReferenceComposer.ComposeHostPrompt(text, [Span(PlanTitle, PlanA, start)]);

        Assert.Equal($"/skill code-review @session:{PlanA} kỹ nhé", prompt);
        Assert.StartsWith("/skill code-review ", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void A_span_whose_visible_words_no_longer_match_is_sent_as_plain_text()
    {
        const string text = "So sánh Kế hoạch ra mắt giúp anh";

        Assert.Equal(text, SessionReferenceComposer.ComposeHostPrompt(text, [Span("Recent plan", PlanA, 0)]));
        Assert.Equal(text, SessionReferenceComposer.ComposeHostPrompt(text, [Span(PlanTitle, "not-an-id", 8)]));
        Assert.Equal(text, SessionReferenceComposer.ComposeHostPrompt(text, [Span(PlanTitle, PlanB, 999)]));
    }

    [Fact]
    public void No_inline_references_produces_no_views()
    {
        Assert.Empty(SessionReferenceComposer.InlineViews([], Current, WorkspaceSessions(), loading: false));
        Assert.Empty(SessionReferenceComposer.InlineViews(null, Current, WorkspaceSessions(), loading: false));
    }

    [Fact]
    public void Display_placeholders_do_not_make_every_folderless_chat_match_a_query()
    {
        var sessions = new[]
        {
            Session(PlanA, "Kế hoạch ra mắt", "", "2026-12-24T02:00:00+07:00"),
            Session(PlanB, "Đang nháp dở", "", "2026-12-24T02:00:00+07:00"),
        };

        var result = SessionReferenceComposer.Suggest(sessions, Current, null, "k", [], Now);

        Assert.Equal([PlanA], Ids(result));
        Assert.StartsWith("No workspace · ", result[0].ContextLine);
    }

    private static string[] Ids(IReadOnlyList<SessionReferenceCandidate> rows) => rows.Select(row => row.SessionId).ToArray();
}
