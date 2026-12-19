using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using Xunit;

namespace RuApp.Tests;

public sealed class ChatNoticesTests
{
    private static ChatMessageItem Row(string role, string content) => new() { Role = role, Content = content };

    [Fact]
    public void Post_AppendsANoticeRowAfterTheTranscript()
    {
        var rows = new List<ChatMessageItem> { Row("user", "hi"), Row("assistant", "hello") };
        var notices = new ChatNotices();

        var posted = notices.Post(rows, "'a.png' is already attached.");

        Assert.NotNull(posted);
        Assert.Same(posted, rows[^1]);
        Assert.Equal(ChatNotices.Role, posted!.Role);
        Assert.False(posted.IsError);
        Assert.Equal("Notice", posted.RoleLabel);
    }

    [Fact]
    public void Post_SkipsBlankTextAndARepeatOfTheLastNotice()
    {
        var rows = new List<ChatMessageItem> { Row("user", "hi") };
        var notices = new ChatNotices();

        Assert.Null(notices.Post(rows, "  "));
        Assert.NotNull(notices.Post(rows, "Queued."));
        Assert.Null(notices.Post(rows, "Queued."));
        Assert.NotNull(notices.Post(rows, "Queued.", isError: true));
        Assert.Equal(3, rows.Count);
    }

    [Fact]
    public void Restore_PutsNoticesBackAfterTheRowsTheyFollowed()
    {
        var rows = new List<ChatMessageItem> { Row("user", "one") };
        var notices = new ChatNotices();
        var early = notices.Post(rows, "early")!;
        rows.Add(Row("assistant", "two"));
        var late = notices.Post(rows, "late", isError: true)!;

        // A reload takes notices out, merges persisted rows by position, then restores.
        ChatNotices.Detach(rows);
        Assert.DoesNotContain(rows, ChatNotices.IsNotice);
        rows[1] = Row("assistant", "two, reloaded");
        rows.Add(Row("user", "three"));
        notices.Restore(rows);

        Assert.Equal(["one", "early", "two, reloaded", "late", "three"], rows.Select(row => row.Content));
        Assert.Same(early, rows[1]);
        Assert.Same(late, rows[3]);
    }

    [Fact]
    public void Restore_DropsNoticesWhoseRowsAreGoneAndNeverDuplicates()
    {
        var rows = new List<ChatMessageItem> { Row("user", "one"), Row("assistant", "two") };
        var notices = new ChatNotices();
        notices.Post(rows, "after two");

        notices.Restore(rows);
        notices.Restore(rows);
        Assert.Single(rows, ChatNotices.IsNotice);

        // A rewind back to the first row removes what the notice followed.
        rows.Clear();
        rows.Add(Row("user", "one"));
        notices.Restore(rows);

        Assert.Single(rows);
        Assert.Equal(0, notices.Count);
    }

    [Fact]
    public void PostLocal_ReplacesTheLastComposerMessageAndClearLocalTakesItBack()
    {
        var rows = new List<ChatMessageItem> { Row("user", "hi") };
        var notices = new ChatNotices();

        var first = notices.PostLocal(rows, "Queued.")!;
        Assert.Same(first, notices.PostLocal(rows, "The queue is full."));
        Assert.Equal(2, rows.Count);
        Assert.Equal("The queue is full.", first.Content);

        notices.ClearLocal(rows);
        Assert.Single(rows);
        Assert.Equal(0, notices.Count);
    }

    [Fact]
    public void PostLocal_KeepsAnEarlierMessageOnceTheConversationMovedOn()
    {
        var rows = new List<ChatMessageItem> { Row("user", "hi") };
        var notices = new ChatNotices();
        var early = notices.PostLocal(rows, "'a.png' is already attached.")!;
        rows.Add(Row("user", "next"));

        var later = notices.PostLocal(rows, "Queued.");
        notices.ClearLocal(rows);
        notices.ClearLocal(rows);

        Assert.NotSame(early, later);
        Assert.Contains(early, rows);
        Assert.DoesNotContain(later!, rows);
    }

    [Fact]
    public void Restore_FollowsItsRowWhenEarlierHistoryIsPrepended()
    {
        var reply = new ChatMessageItem { Role = "assistant", Content = "two", SourceMessageIndex = 11 };
        var rows = new List<ChatMessageItem> { new() { Role = "user", Content = "one", SourceMessageIndex = 10 }, reply };
        var notices = new ChatNotices();
        var notice = notices.Post(rows, "after two")!;

        // Earlier pages arrive at the top, then a reload rebuilds every row.
        rows.Insert(0, new ChatMessageItem { Role = "user", Content = "zero", SourceMessageIndex = 9 });
        ChatNotices.Detach(rows);
        var rebuilt = rows.Select(row => new ChatMessageItem
        {
            Role = row.Role, Content = row.Content, SourceMessageIndex = row.SourceMessageIndex,
        }).ToList();
        notices.Restore(rebuilt);

        Assert.Equal(["zero", "one", "two", "after two"], rebuilt.Select(row => row.Content));
        Assert.Same(notice, rebuilt[^1]);
    }

    [Fact]
    public void Restore_DropsANoticeWhoseHistoryRowWasRewoundAway()
    {
        var rows = new List<ChatMessageItem>
        {
            new() { Role = "user", Content = "one", SourceMessageIndex = 0 },
            new() { Role = "assistant", Content = "two", SourceMessageIndex = 1 },
            new() { Role = "user", Content = "three", SourceMessageIndex = 2 },
        };
        var notices = new ChatNotices();
        notices.Post(rows, "after three");

        ChatNotices.Detach(rows);
        var rewound = new List<ChatMessageItem>
        {
            new() { Role = "user", Content = "one", SourceMessageIndex = 0 },
            new() { Role = "assistant", Content = "two", SourceMessageIndex = 1 },
            new() { Role = "user", Content = "three, edited", SourceMessageIndex = 5 },
        };
        notices.Restore(rewound);

        Assert.DoesNotContain(rewound, ChatNotices.IsNotice);
    }

    [Fact]
    public void HasConversationRows_IgnoresNotices()
    {
        Assert.False(ChatNotices.HasConversationRows([]));
        Assert.False(ChatNotices.HasConversationRows([Row(ChatNotices.Role, "hint")]));
        Assert.True(ChatNotices.HasConversationRows([Row(ChatNotices.Role, "hint"), Row("user", "hi")]));
    }

    [Fact]
    public void RunPanel_RaisesEveryComposerMessageForTheTranscript()
    {
        var panel = new AgentRunPanelViewModel();
        var shown = new List<string>();
        panel.LocalStatusShown += shown.Add;

        var cleared = 0;
        panel.LocalStatusCleared += () => cleared++;

        panel.ShowLocalStatus("The pasted image exceeds the attachment limit.");
        panel.ShowLocalStatus(string.Empty);
        panel.ClearLocalStatus();
        panel.ClearLocalStatus();

        Assert.Equal(["The pasted image exceeds the attachment limit."], shown);
        Assert.Equal(0, cleared);
        panel.ShowLocalStatus("Queued.");
        panel.ClearLocalStatus();
        Assert.Equal(1, cleared);
    }
}
