using System.Text.RegularExpressions;
using System.Text.Json;
using RuBackend.Business;
using RuBackend.Business.Sessions;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed class SessionStoreTests
{
    private const string ReferencedSessionId = "0123456789abcdef0123456789abcdef";

    [Fact]
    public async Task Client_source_survives_append_and_reopening_without_reclassifying_legacy_sessions()
    {
        var (store, paths) = CreateStore();
        foreach (var source in new string?[] { null, "gui", "cli" })
        {
            var id = (await store.CreateForClientAsync(source, CancellationToken.None))!;
            Assert.True(await store.AppendAsync(id, [new("user", "Hello")], CancellationToken.None));
            var reopened = new SessionStore(paths);
            Assert.Equal(source, (await reopened.GetAsync(id, CancellationToken.None))!.ClientSource);
            Assert.Equal(source, (await reopened.ListAsync(CancellationToken.None)).Single(row => row.Id == id).ClientSource);
        }
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateForClientAsync("invalid", CancellationToken.None));
    }

    [Fact]
    public async Task Create_writes_a_valid_default_session_document()
    {
        var (store, _) = CreateStore();

        var sessionId = await store.CreateAsync(CancellationToken.None);
        var session = await store.GetAsync(sessionId!, CancellationToken.None);

        Assert.Matches(new Regex("^[a-f0-9]{32}$"), sessionId!);
        Assert.NotNull(session);
        Assert.Equal(sessionId, session!.Id);
        Assert.Equal("Cuộc trò chuyện mới", session.Title);
        Assert.Equal(TimeSpan.Zero, session.CreatedAt.Offset);
        Assert.Equal(TimeSpan.Zero, session.UpdatedAt.Offset);
        Assert.Empty(session.Messages);
    }

    [Theory]
    [InlineData("[Attached file: Untitled1.cpp (632 B)]\r\n```cpp\r\n#include <iostream>\r\n```\r\n\r\nem đọc được file này không?", "em đọc được file này không?")]
    [InlineData("[Attached file: Untitled1.cpp (19 B)]\n```cpp\n#include <iostream>\n```", "Untitled1.cpp")]
    public async Task Title_of_an_attachment_prompt_uses_the_typed_text_or_file_name(string prompt, string title)
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        Assert.True(await store.AppendAsync(sessionId, [new("user", prompt)], CancellationToken.None));

        Assert.Equal(title, (await store.GetAsync(sessionId, CancellationToken.None))!.Title);
    }

    [Theory]
    [InlineData("So sánh giúp anh\n\n@session:" + ReferencedSessionId, "So sánh giúp anh")]
    [InlineData("Nhờ @session:" + ReferencedSessionId + " xem giúp", "Nhờ xem giúp")]
    [InlineData("@session:" + ReferencedSessionId + "\n\nKiểm tra giúp anh", "Kiểm tra giúp anh")]
    public async Task Title_of_a_prompt_with_session_mentions_is_the_typed_question_not_an_id(string prompt, string title)
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        Assert.True(await store.AppendAsync(sessionId, [new("user", prompt)], CancellationToken.None));

        Assert.Equal(title, (await store.GetAsync(sessionId, CancellationToken.None))!.Title);
        Assert.DoesNotContain("@session:", (await store.GetAsync(sessionId, CancellationToken.None))!.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_prompt_holding_only_a_session_mention_keeps_the_default_title()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        Assert.True(await store.AppendAsync(sessionId, [new("user", "@session:" + ReferencedSessionId)], CancellationToken.None));

        Assert.Equal("Cuộc trò chuyện mới", (await store.GetAsync(sessionId, CancellationToken.None))!.Title);
    }

    [Fact]
    public async Task Get_returns_a_200_message_window_while_history_remains_durable()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var messages = new List<SessionMessage>
        {
            new("user", "   "),
            new("user", "  " + new string('a', 60) + "  "),
            new("ai", "first answer"),
        };
        messages.AddRange(Enumerable.Range(0, 205)
            .Select(index => new SessionMessage(index % 2 == 0 ? "user" : "ai", $"message-{index}")));

        Assert.True(await store.AppendAsync(sessionId, messages, CancellationToken.None));
        var session = await store.GetAsync(sessionId, CancellationToken.None);

        Assert.NotNull(session);
        Assert.Equal(new string('a', 50), session!.Title);
        Assert.Equal(208, session.TotalMessageCount);
        Assert.Equal(8, session.MessageOffset);
        Assert.Equal(200, session.Messages.Count);
        Assert.Equal("message-5", session.Messages[0].Content);
        Assert.Equal("message-204", session.Messages[^1].Content);
    }

    [Fact]
    public async Task List_orders_sessions_by_updated_time_descending()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 8, 11, 0, 0, 0, TimeSpan.Zero));
        var (store, _) = CreateStore(clock);
        var first = (await store.CreateAsync(CancellationToken.None))!;
        clock.Advance(TimeSpan.FromMinutes(1));
        var second = (await store.CreateAsync(CancellationToken.None))!;
        clock.Advance(TimeSpan.FromMinutes(1));
        await store.AppendAsync(first, [new SessionMessage("user", "newest")], CancellationToken.None);

        var sessions = await store.ListAsync(CancellationToken.None);

        Assert.Equal([first, second], sessions.Select(session => session.Id).ToArray());
    }

    [Fact]
    public async Task List_honors_cancellation_even_when_the_session_directory_is_missing()
    {
        var (store, _) = CreateStore();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.ListAsync(cancellation.Token));
    }

    [Fact]
    public async Task List_updates_indexed_summaries_after_append_and_delete()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        Assert.Single(await store.ListAsync(CancellationToken.None));

        Assert.True(await store.AppendAsync(
            sessionId,
            [new SessionMessage("user", "A searchable conversation")],
            CancellationToken.None));
        var updated = Assert.Single(await store.ListAsync(CancellationToken.None));

        Assert.Equal("A searchable conversation", updated.Title);
        Assert.Equal(1, updated.MessageCount);
        Assert.True(await store.DeleteAsync(sessionId, CancellationToken.None));
        Assert.Empty(await store.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task List_selects_the_newest_500_sessions_by_update_time()
    {
        var (store, paths) = CreateStore();
        await BusinessSqliteTestData.SeedSessionsAsync(paths, Enumerable.Range(0, 2005)
            .Select(index => new SessionDocument(index.ToString("x32"), $"session-{index}",
                DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(index), []))
            .ToArray());

        var listing = await store.ListWithMetadataAsync(CancellationToken.None);

        Assert.Equal(500, listing.Sessions.Count);
        Assert.Equal(2004.ToString("x32"), listing.Sessions[0].Id);
        Assert.True(listing.IsTruncated);
    }

    [Fact]
    public async Task List_preserves_caller_cancellation_when_internal_work_is_bounded()
    {
        var (store, _) = CreateStore();
        Assert.NotNull(await store.CreateAsync(CancellationToken.None));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.ListWithMetadataAsync(cancellation.Token));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("..\\evil")]
    [InlineData("")]
    [InlineData("has space")]
    public async Task Invalid_session_ids_never_escape_the_session_directory(string sessionId)
    {
        var (store, _) = CreateStore();

        Assert.Null(await store.GetAsync(sessionId, CancellationToken.None));
        Assert.False(await store.DeleteAsync(sessionId, CancellationToken.None));
        Assert.False(await store.AppendAsync(
            sessionId,
            [new SessionMessage("user", "blocked")],
            CancellationToken.None));
    }

    [Fact]
    public async Task GetContextTurns_returns_only_the_last_eight_complete_pairs()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var messages = Enumerable.Range(0, 10)
            .SelectMany(index => new[]
            {
                new SessionMessage("user", $"prompt-{index}"),
                new SessionMessage("ai", $"response-{index}"),
            })
            .Append(new SessionMessage("user", "incomplete"))
            .ToArray();
        await store.AppendAsync(sessionId, messages, CancellationToken.None);

        var turns = await store.GetContextTurnsAsync(sessionId, 8, CancellationToken.None);

        Assert.Equal(8, turns.Count);
        Assert.Equal("prompt-2", turns[0].Prompt);
        Assert.Equal("response-9", turns[^1].Response);
        Assert.DoesNotContain(turns, turn => turn.Prompt == "incomplete");
    }

    [Fact]
    public async Task Concurrent_appends_are_serialized_without_losing_messages()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        await Task.WhenAll(
            store.AppendAsync(sessionId, [new SessionMessage("user", "one")], CancellationToken.None),
            store.AppendAsync(sessionId, [new SessionMessage("ai", "two")], CancellationToken.None));

        var session = await store.GetAsync(sessionId, CancellationToken.None);
        Assert.Equal(2, session!.Messages.Count);
        Assert.Contains(session.Messages, message => message.Content == "one");
        Assert.Contains(session.Messages, message => message.Content == "two");
    }

    [Fact]
    public async Task Delete_returns_false_for_missing_and_true_after_removal()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        Assert.True(await store.DeleteAsync(sessionId, CancellationToken.None));
        Assert.False(await store.DeleteAsync(sessionId, CancellationToken.None));
        Assert.Null(await store.GetAsync(sessionId, CancellationToken.None));
        Assert.Equal(SessionDeleteOutcome.NotFound, await store.DeleteWithOutcomeAsync(sessionId, default));
        var another = (await store.CreateAsync(default))!;
        Assert.Equal(SessionDeleteOutcome.Deleted, await store.DeleteWithOutcomeAsync(another, default));
        Assert.Null(await store.GetAsync(another, default));
    }

    [Fact]
    public async Task Unavailable_session_database_is_a_delete_failure_not_proof_of_absence()
    {
        var (store, paths) = CreateStore();
        Directory.CreateDirectory(paths.AgentHarnessDatabase);
        try
        {
            Assert.Equal(SessionDeleteOutcome.Failed, await store.DeleteWithOutcomeAsync(new string('a', 32), default));
            Assert.False(await store.DeleteAsync(new string('a', 32), default));
        }
        finally { Directory.Delete(paths.BusinessDataRoot, recursive: true); }
    }

    [Fact]
    public async Task A_sidebar_listing_never_costs_a_chat_turn()
    {
        // ListAsync deliberately runs without the store gate on a three second
        // poll, and a write replaces the session file with File.Move(overwrite).
        // On Windows the replace fails while any handle is open, so the poll and
        // a send used to collide: the append lost and reported a bare false, and
        // the user's turn was dropped with nothing to show for it. Reads and the
        // replace are serialized per file operation now, so every append lands.
        var (store, _) = CreateStore();
        var sessionIds = new List<string>();
        for (var index = 0; index < 12; index++)
        {
            sessionIds.Add((await store.CreateAsync(CancellationToken.None))!);
        }

        const int rounds = 5;
        const int perRound = 6;
        for (var round = 0; round < rounds; round++)
        {
            var listing = store.ListAsync(CancellationToken.None);
            var sends = sessionIds
                .Select((sessionId, index) => store.AppendAsync(
                    sessionId,
                    [new SessionMessage("user", $"turn-{round}-{index}")],
                    CancellationToken.None))
                .Take(perRound)
                .ToArray();

            var outcomes = await Task.WhenAll(sends);
            await listing;

            Assert.All(outcomes, appended => Assert.True(
                appended,
                "a turn was dropped because the sidebar was listing at the same time"));
        }

        for (var index = 0; index < perRound; index++)
        {
            var session = await store.GetAsync(sessionIds[index], CancellationToken.None);
            Assert.Equal(
                rounds,
                session!.Messages.Count(message => message.Content.StartsWith("turn-", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task AppendIfAbsent_is_idempotent_by_stable_source_message_id()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var message = new SessionMessage(
            "user",
            "agent prompt",
            SourceMessageId: "evt_11111111111111111111111111111111",
            SourceRunId: "run_11111111111111111111111111111111");

        var appended = await store.AppendIfAbsentAsync(
            sessionId,
            message,
            CancellationToken.None);
        var replayed = await store.AppendIfAbsentAsync(
            sessionId,
            message,
            CancellationToken.None);
        var loaded = await store.GetAsync(sessionId, CancellationToken.None);

        Assert.Equal(SessionAppendOutcome.Appended, appended);
        Assert.Equal(SessionAppendOutcome.AlreadyPresent, replayed);
        Assert.Single(loaded!.Messages);
        Assert.Equal(message, loaded.Messages[0]);
    }

    [Fact]
    public async Task AppendIfAbsent_rejects_conflicting_content_for_the_same_source_id()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var original = new SessionMessage(
            "ai",
            "first",
            "evt_22222222222222222222222222222222",
            "run_22222222222222222222222222222222");
        var conflict = original with { Content = "different" };
        await store.AppendIfAbsentAsync(sessionId, original, CancellationToken.None);

        var result = await store.AppendIfAbsentAsync(
            sessionId,
            conflict,
            CancellationToken.None);

        Assert.Equal(SessionAppendOutcome.InvalidMessage, result);
        Assert.Single((await store.GetAsync(sessionId, CancellationToken.None))!.Messages);
    }

    [Fact]
    public async Task AppendIfAbsent_rejects_oversized_message_content()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var message = new SessionMessage(
            "user",
            new string('x', 1024 * 1024 + 1),
            "evt_oversized_message",
            "run_oversized_message");

        var result = await store.AppendIfAbsentAsync(sessionId, message, CancellationToken.None);

        Assert.Equal(SessionAppendOutcome.InvalidMessage, result);
        Assert.Empty((await store.GetAsync(sessionId, CancellationToken.None))!.Messages);
    }

    [Fact]
    public async Task Append_keeps_all_durable_messages_without_an_aggregate_file_cap()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var messages = Enumerable.Range(0, 17)
            .Select(index => new SessionMessage("user", new string((char)('a' + index % 26), 1024 * 1024)))
            .ToArray();

        Assert.True(await store.AppendAsync(sessionId, messages, CancellationToken.None));
        var loaded = await store.GetAsync(sessionId, CancellationToken.None);
        Assert.Equal(17, loaded!.TotalMessageCount);
        Assert.True(loaded.Messages.Count is > 0 and < 17);
        Assert.Equal(17, loaded.MessageOffset + loaded.Messages.Count);
    }

    [Fact]
    public async Task Append_rejects_deterministically_invalid_messages_without_partial_writes()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        var appended = await store.AppendAsync(sessionId,
        [
            new SessionMessage("user", "valid"),
            new SessionMessage("system", "invalid role"),
        ], CancellationToken.None);

        Assert.False(appended);
        Assert.Equal(0, (await store.GetAsync(sessionId, CancellationToken.None))!.TotalMessageCount);
    }

    [Fact]
    public async Task Ordinary_append_cannot_overwrite_the_idempotency_ledger()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var original = new SessionMessage(
            "ai",
            "first",
            "evt_ledger_owner",
            "run_ledger_owner");
        await store.AppendIfAbsentAsync(sessionId, original, CancellationToken.None);

        var appended = await store.AppendAsync(
            sessionId,
            [original with { Content = "conflicting ordinary append" }],
            CancellationToken.None);
        var replayed = await store.AppendIfAbsentAsync(
            sessionId,
            original,
            CancellationToken.None);
        var loaded = await store.GetAsync(sessionId, CancellationToken.None);

        Assert.False(appended);
        Assert.Equal(SessionAppendOutcome.AlreadyPresent, replayed);
        Assert.Equal([original], loaded!.Messages);
    }

    [Fact]
    public async Task Stable_source_dedupe_survives_the_bounded_compatibility_window()
    {
        var (store, _) = CreateStore();
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;
        var original = new SessionMessage(
            "user",
            "old agent prompt",
            "evt_33333333333333333333333333333333",
            "run_33333333333333333333333333333333");
        await store.AppendIfAbsentAsync(sessionId, original, CancellationToken.None);
        await store.AppendAsync(
            sessionId,
            Enumerable.Range(0, 201)
                .Select(index => new SessionMessage("user", $"ordinary-{index}"))
                .ToArray(),
            CancellationToken.None);

        var replayed = await store.AppendIfAbsentAsync(
            sessionId,
            original,
            CancellationToken.None);
        var conflict = await store.AppendIfAbsentAsync(
            sessionId,
            original with { Content = "changed" },
            CancellationToken.None);
        var loaded = await store.GetAsync(sessionId, CancellationToken.None);

        Assert.Equal(SessionAppendOutcome.AlreadyPresent, replayed);
        Assert.Equal(SessionAppendOutcome.InvalidMessage, conflict);
        Assert.Equal(202, loaded!.TotalMessageCount);
        Assert.Equal(200, loaded.Messages.Count);
        Assert.Equal(2, loaded.MessageOffset);
        Assert.DoesNotContain(loaded.Messages, message => message == original);
    }

    [Fact]
    public async Task Append_stamps_agent_activity_only_for_ai_messages()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 9, 17, 12, 0, 0, TimeSpan.Zero));
        var (store, _) = CreateStore(clock);
        var sessionId = (await store.CreateAsync(CancellationToken.None))!;

        await store.AppendAsync(sessionId, [new SessionMessage("user", "hello")], CancellationToken.None);
        var afterUser = await store.GetAsync(sessionId, CancellationToken.None);
        Assert.NotNull(afterUser);
        Assert.Null(afterUser!.LastAgentActivityAt);

        clock.Advance(TimeSpan.FromMinutes(5));
        await store.AppendAsync(sessionId, [new SessionMessage("ai", "hi")], CancellationToken.None);
        var afterAi = await store.GetAsync(sessionId, CancellationToken.None);
        Assert.NotNull(afterAi);
        Assert.Equal(clock.GetUtcNow(), afterAi!.LastAgentActivityAt);

        var summaries = await store.ListAsync(CancellationToken.None);
        Assert.Equal(afterAi.LastAgentActivityAt, Assert.Single(summaries).LastAgentActivityAt);
    }

    private static (SessionStore Store, DataPaths Paths) CreateStore(TimeProvider? clock = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-session-tests", Guid.NewGuid().ToString("N"));
        var paths = new DataPaths(Path.Combine(root, "settings.json"),
            Path.Combine(root, "sessions"),
            Path.Combine(root, "activity.jsonl"));
        return (new SessionStore(paths, clock), paths);
    }

    private sealed class MutableTimeProvider(DateTimeOffset current) : TimeProvider
    {
        private DateTimeOffset _current = current;

        public override DateTimeOffset GetUtcNow() => _current;

        public void Advance(TimeSpan duration) => _current += duration;
    }
}
