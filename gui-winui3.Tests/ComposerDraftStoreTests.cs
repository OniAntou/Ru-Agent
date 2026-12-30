using RuApp.Services;
using RuApp.Models;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Half-typed messages per conversation: what survives switching sessions, and what
/// a blank box means.
/// </summary>
public sealed class ComposerDraftStoreTests
{
    [Fact]
    public void A_session_without_a_draft_restores_empty()
    {
        var store = new ComposerDraftStore();

        Assert.Equal(string.Empty, store.Restore("session-a"));
        Assert.False(store.HasDraft("session-a"));
    }

    [Fact]
    public void Typing_then_leaving_then_returning_brings_the_text_back()
    {
        // The case the store exists for: the user half-writes a message, switches to
        // another conversation, and comes back.
        var store = new ComposerDraftStore();

        store.Save("session-a", "half a mes");
        store.Save("session-b", "something else");

        Assert.Equal("half a mes", store.Restore("session-a"));
        Assert.Equal("something else", store.Restore("session-b"));
    }

    [Fact]
    public void Drafts_are_kept_per_session_and_do_not_bleed()
    {
        var store = new ComposerDraftStore();

        store.Save("session-a", "first");
        store.Save("session-b", "second");

        Assert.Equal("first", store.Restore("session-a"));
        Assert.Equal("second", store.Restore("session-b"));
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void Emptying_the_box_drops_the_draft()
    {
        // An empty box is the absence of a draft; storing "" would make HasDraft lie.
        var store = new ComposerDraftStore();

        store.Save("session-a", "typed");
        Assert.True(store.HasDraft("session-a"));

        store.Save("session-a", string.Empty);

        Assert.False(store.HasDraft("session-a"));
        Assert.Equal(string.Empty, store.Restore("session-a"));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void A_whitespace_only_draft_is_still_kept()
    {
        // Spaces are something the user typed deliberately while composing; dropping
        // them would silently eat the start of their next line.
        var store = new ComposerDraftStore();

        store.Save("session-a", "   ");

        Assert.Equal("   ", store.Restore("session-a"));
    }

    [Fact]
    public void Clearing_after_send_removes_only_that_session()
    {
        var store = new ComposerDraftStore();
        store.Save("session-a", "sent this");
        store.Save("session-b", "still typing");

        store.Clear("session-a");

        Assert.False(store.HasDraft("session-a"));
        Assert.Equal("still typing", store.Restore("session-b"));
    }

    [Fact]
    public void A_null_or_blank_session_id_is_ignored_rather_than_keyed()
    {
        var store = new ComposerDraftStore();

        store.Save(null, "text");
        store.Save(string.Empty, "text");
        store.Save("   ", "text");

        Assert.Equal(0, store.Count);
        Assert.Equal(string.Empty, store.Restore(null));
    }

    [Fact]
    public void A_replaced_session_carries_the_draft_to_the_new_id()
    {
        // The backend can replace a stale session underneath the user; the text on
        // screen belongs to whichever id the view is bound to now.
        var store = new ComposerDraftStore();
        store.Save("stale-session", "in progress");

        store.Move("stale-session", "fresh-session");

        Assert.False(store.HasDraft("stale-session"));
        Assert.Equal("in progress", store.Restore("fresh-session"));
    }

    [Fact]
    public void Moving_to_the_same_id_or_without_a_draft_changes_nothing()
    {
        var store = new ComposerDraftStore();
        store.Save("session-a", "keep me");

        store.Move("session-a", "session-a");
        store.Move("session-b", "session-c");
        store.Move(null, "session-d");

        Assert.Equal("keep me", store.Restore("session-a"));
        Assert.False(store.HasDraft("session-c"));
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Attachments_are_saved_per_session_and_cleared_with_the_accepted_draft()
    {
        var store = new ComposerDraftStore();
        var attachment = new ImageAttachmentItem { FileName = "diagram.png", IsImage = true };

        Assert.True(store.TrySave("session-a", string.Empty, new[] { attachment }));
        Assert.True(store.TrySave("session-b", string.Empty, Array.Empty<ImageAttachmentItem>()));

        Assert.True(store.HasDraft("session-a"));
        Assert.Equal(1, store.Count);
        var restored = Assert.Single(store.RestoreAttachments("session-a"));
        Assert.NotSame(attachment, restored);
        Assert.Equal(attachment.Id, restored.Id);
        Assert.Equal(attachment.FileName, restored.FileName);
        Assert.Null(restored.PreviewImage);
        Assert.Empty(store.RestoreAttachments("session-b"));
        store.Clear("session-a");
        Assert.Empty(store.RestoreAttachments("session-a"));
    }

    [Fact]
    public void A_restored_draft_keeps_the_staged_copy_flag_so_removing_the_chip_cleans_it_up()
    {
        // Removing a chip deletes the copy staged in .ru\attachments only while the
        // attachment still says it is one; a draft restored from the store must say so.
        var store = new ComposerDraftStore();
        var attachment = new ImageAttachmentItem
        {
            FileName = "notes.txt",
            FilePath = @"C:\elsewhere\notes.txt",
            ReferencePath = ".ru/attachments/notes.txt",
            IsStagedCopy = true,
            IsImage = false,
        };

        Assert.True(store.TrySave("session-a", string.Empty, new[] { attachment }));

        var restored = Assert.Single(store.RestoreAttachments("session-a"));
        Assert.True(restored.IsStagedCopy);
        Assert.Equal(attachment.ReferencePath, restored.ReferencePath);
    }

    [Fact]
    public void Oversized_draft_is_rejected_without_replacing_the_retained_draft()
    {
        var store = new ComposerDraftStore();
        Assert.True(store.Save("session-a", "saved draft"));

        bool saved = store.Save("session-a", new string('x', ComposerDraftStore.MaxTextBytesPerSession + 1));

        Assert.False(saved);
        Assert.Equal("saved draft", store.Restore("session-a"));
    }

    [Fact]
    public void Raised_defaults_retain_more_sessions_and_larger_text()
    {
        Assert.Equal(32, ComposerDraftStore.MaxRetainedSessions);
        Assert.Equal(4 * 1024 * 1024, ComposerDraftStore.MaxTextBytesPerSession);
        Assert.Equal(256 * 1024 * 1024, ComposerDraftStore.MaxRetainedBytes);
        // Per-session attachment caps are unchanged for now: a full turn plus eight files.
        Assert.Equal(18, ComposerDraftStore.MaxAttachmentsPerSession);
        Assert.Equal(32 * 1024 * 1024, ComposerDraftStore.MaxAttachmentBytesPerSession);

        // The old store refused the 9th draft and any text over 1 MiB; both now fit.
        var store = new ComposerDraftStore();
        Assert.True(store.Save("session-0", new string('x', 1024 * 1024 + 1)));
        for (int index = 1; index < 12; index++)
        {
            Assert.True(store.Save("session-" + index, "draft-" + index));
        }

        Assert.Equal(12, store.Count);
        Assert.True(store.HasDraft("session-0"));
        Assert.Equal(1024 * 1024 + 1, store.Restore("session-0").Length);
        // Exactly the raised text limit fits; one ASCII byte more does not.
        Assert.True(store.Save("session-large", new string('y', ComposerDraftStore.MaxTextBytesPerSession)));
        Assert.True(store.HasDraft("session-large"));
        Assert.False(store.Save("session-too-large", new string('y', ComposerDraftStore.MaxTextBytesPerSession + 1)));
        Assert.False(store.HasDraft("session-too-large"));
    }

    [Fact]
    public void Retained_session_limit_evicts_the_least_recently_used_other_draft()
    {
        var store = new ComposerDraftStore();
        for (int index = 0; index < ComposerDraftStore.MaxRetainedSessions; index++)
        {
            Assert.True(store.Save("session-" + index, "draft-" + index));
        }

        // A new session past the count makes room from the oldest draft instead of
        // refusing the save: other sessions' drafts never block switching.
        Assert.True(store.CanSave("session-new", "draft-new", Array.Empty<ImageAttachmentItem>()));
        Assert.True(store.Save("session-new", "draft-new"));

        Assert.Equal(ComposerDraftStore.MaxRetainedSessions, store.Count);
        Assert.False(store.HasDraft("session-0"));
        Assert.True(store.HasDraft("session-1"));
        Assert.Equal("draft-1", store.Restore("session-1"));
        Assert.Equal("draft-new", store.Restore("session-new"));
    }

    [Fact]
    public void Restoring_a_draft_marks_it_recent_so_it_outlives_older_drafts()
    {
        var store = new ComposerDraftStore();
        for (int index = 0; index < ComposerDraftStore.MaxRetainedSessions; index++)
        {
            Assert.True(store.Save("session-" + index, "draft-" + index));
        }

        // Returning to the oldest draft makes it the most recently used; the next
        // save evicts the next oldest instead.
        Assert.Equal("draft-0", store.Restore("session-0"));

        Assert.True(store.Save("session-new", "draft-new"));

        Assert.True(store.HasDraft("session-0"));
        Assert.False(store.HasDraft("session-1"));
        Assert.Equal("draft-0", store.Restore("session-0"));
    }

    [Fact]
    public void Switching_to_a_session_keeps_its_draft_even_when_it_is_the_least_recently_used()
    {
        var store = new ComposerDraftStore();
        for (int index = 0; index < ComposerDraftStore.MaxRetainedSessions; index++)
        {
            Assert.True(store.Save("session-" + index, "draft-" + index));
        }

        // session-0 is the oldest draft. Saving the outgoing draft for the switch
        // names session-0 as the destination, so the evicted draft is session-1.
        Assert.True(store.CanSave("session-out", "outgoing", Array.Empty<ImageAttachmentItem>(), null, "session-0"));
        // A check-only save never evicts anything.
        Assert.True(store.HasDraft("session-0"));
        Assert.True(store.HasDraft("session-1"));
        Assert.True(store.TrySave("session-out", "outgoing", Array.Empty<ImageAttachmentItem>(), null, "session-0"));

        Assert.True(store.HasDraft("session-0"));
        Assert.Equal("draft-0", store.Restore("session-0"));
        Assert.True(store.HasDraft("session-out"));
        Assert.Equal("outgoing", store.Restore("session-out"));
        Assert.False(store.HasDraft("session-1"));
        Assert.Equal(ComposerDraftStore.MaxRetainedSessions, store.Count);
    }

    [Fact]
    public void The_shared_byte_budget_evicts_old_other_drafts_instead_of_refusing()
    {
        // A small budget exercises the same rule as the shipped 256 MiB one without
        // allocating a quarter of a gigabyte in the test process.
        var store = new ComposerDraftStore(maxRetainedSessions: 8, maxRetainedBytes: 100);
        Assert.True(store.Save("session-a", new string('a', 60)));
        Assert.True(store.Save("session-b", new string('b', 30)));

        // 60 + 30 + 40 = 130 > 100: session-c fits its own caps, so session-a (oldest)
        // is evicted to make room instead of the save being refused.
        Assert.True(store.CanSave("session-c", new string('c', 40), Array.Empty<ImageAttachmentItem>()));
        Assert.True(store.TrySave("session-c", new string('c', 40), Array.Empty<ImageAttachmentItem>()));

        Assert.False(store.HasDraft("session-a"));
        Assert.True(store.HasDraft("session-b"));
        Assert.True(store.HasDraft("session-c"));
        Assert.Equal(new string('b', 30), store.Restore("session-b"));
        Assert.Equal(new string('c', 40), store.Restore("session-c"));
    }

    [Fact]
    public void The_shared_byte_budget_never_evicts_the_destination()
    {
        var store = new ComposerDraftStore(maxRetainedSessions: 8, maxRetainedBytes: 100);
        Assert.True(store.Save("destination", new string('d', 60)));
        Assert.True(store.Save("other", new string('o', 30)));

        // 60 + 30 + 40 = 130 > 100; the destination's 60 bytes stay, so the other
        // draft is the one evicted for the outgoing draft.
        Assert.True(store.TrySave("outgoing", new string('x', 40), Array.Empty<ImageAttachmentItem>(), null, "destination"));

        Assert.True(store.HasDraft("destination"));
        Assert.Equal(new string('d', 60), store.Restore("destination"));
        Assert.True(store.HasDraft("outgoing"));
        Assert.False(store.HasDraft("other"));
    }

    [Fact]
    public void Per_session_attachment_limit_refuses_without_replacing_retained_content()
    {
        var store = new ComposerDraftStore();
        Assert.True(store.TrySave("session-a", "kept", Array.Empty<ImageAttachmentItem>()));
        var attachments = Enumerable.Range(0, ComposerDraftStore.MaxAttachmentsPerSession + 1)
            .Select(index => new ImageAttachmentItem { FileName = $"file-{index}.txt" })
            .ToArray();

        Assert.False(store.TrySave("session-a", "replacement", attachments));

        Assert.Equal("kept", store.Restore("session-a"));
        Assert.Empty(store.RestoreAttachments("session-a"));
    }
}
