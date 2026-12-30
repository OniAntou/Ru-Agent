using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuApp.Tests;

public sealed class ChatComposerViewModelTests
{
    private static CreateRunProviderSelection Selection => new("models.dev:openai", "gpt-test");
    private readonly AgentRunPanelViewModel _runPanel = new();
    private readonly ComposerDraftStore _drafts = new();
    private readonly List<string> _replaced = new();
    private readonly ChatComposerViewModel _composer;

    public ChatComposerViewModelTests()
    {
        _composer = new ChatComposerViewModel(_runPanel, _drafts);
        _composer.TextReplaced += _replaced.Add;
    }

    private static readonly string OverLimit = new('x', ComposerDraftStore.MaxTextBytesPerSession + 1);

    [Fact]
    public void Restoring_a_draft_is_scoped_per_session()
    {
        var shot = Image("shot.png");
        Assert.True(_composer.TryAddAttachment("sess-a", "half a thought", shot));
        _composer.EditDraft("sess-a", "half a thought");
        Assert.True(_composer.RetainDraft("sess-a", "half a thought", checkOnly: false));

        _composer.RestoreDraft("sess-b");
        Assert.Equal(string.Empty, _replaced[^1]);
        Assert.Empty(_composer.Attachments);
        Assert.False(_composer.HasAttachments);

        _composer.RestoreDraft("sess-a");
        Assert.Equal("half a thought", _replaced[^1]);
        Assert.Equal("shot.png", Assert.Single(_composer.Attachments).FileName);
        Assert.True(_composer.HasAttachments);
    }

    [Fact]
    public void Restoring_does_not_write_a_draft_of_its_own()
    {
        _composer.RestoreDraft("sess-a");

        Assert.False(_drafts.HasDraft("sess-a"));
    }

    [Fact]
    public void Retaining_the_outgoing_draft_keeps_the_session_being_switched_to()
    {
        for (int index = 0; index < ComposerDraftStore.MaxRetainedSessions; index++)
            Assert.True(_drafts.Save("session-" + index, "draft-" + index));

        // session-0 is the oldest draft; the switch saves the outgoing composer under
        // a new session id and names session-0 as the destination.
        Assert.True(_composer.RetainDraft("session-out", "outgoing", checkOnly: true, destinationSessionId: "session-0"));
        Assert.True(_drafts.HasDraft("session-0"));
        Assert.True(_drafts.HasDraft("session-1"));

        Assert.True(_composer.RetainDraft("session-out", "outgoing", checkOnly: false, destinationSessionId: "session-0"));
        Assert.True(_drafts.HasDraft("session-0"));
        Assert.Equal("draft-0", _drafts.Restore("session-0"));
        Assert.True(_drafts.HasDraft("session-out"));
        Assert.False(_drafts.HasDraft("session-1"));
    }

    [Fact]
    public void Typing_keeps_the_draft_and_the_retention_limit_is_shown_then_withdrawn()
    {
        _composer.EditDraft("sess-a", "hello");
        Assert.Equal("hello", _drafts.Restore("sess-a"));

        _composer.EditDraft("sess-a", OverLimit);
        Assert.Equal(ComposerDraftStore.RetentionLimitStatus, _runPanel.StatusText);
        Assert.Equal("hello", _drafts.Restore("sess-a"));

        _composer.EditDraft("sess-a", "hello again");
        Assert.Equal(string.Empty, _runPanel.LocalStatus);
        Assert.Equal("hello again", _drafts.Restore("sess-a"));
    }

    [Fact]
    public void A_keystroke_does_not_withdraw_another_composer_message()
    {
        _runPanel.ShowLocalStatus(AgentComposerPresentation.QueuedStatus);

        _composer.EditDraft("sess-a", "next");

        Assert.Equal(AgentComposerPresentation.QueuedStatus, _runPanel.LocalStatus);
    }

    [Fact]
    public void Leaving_a_session_checks_before_it_keeps_and_refuses_an_oversized_draft()
    {
        Assert.True(_composer.RetainDraft("sess-a", "kept", checkOnly: true));
        Assert.False(_drafts.HasDraft("sess-a"));

        Assert.True(_composer.RetainDraft("sess-a", "kept", checkOnly: false));
        Assert.Equal("kept", _drafts.Restore("sess-a"));

        Assert.False(_composer.RetainDraft("sess-a", OverLimit, checkOnly: true));
        Assert.Equal(ComposerDraftStore.RetentionLimitStatus, _runPanel.LocalStatus);
        Assert.Equal("kept", _drafts.Restore("sess-a"));
    }

    [Fact]
    public void A_send_clears_the_composer_only_while_it_still_holds_what_was_sent()
    {
        _composer.EditDraft("sess-a", "  ship it  ");
        var snapshot = _composer.TakeSnapshot("  ship it  ");

        Assert.Equal("ship it", snapshot.Text);
        Assert.True(_composer.IsUnchangedSince(snapshot, "  ship it  "));
        // Typed while the send awaited the Host: the new text must survive.
        Assert.False(_composer.IsUnchangedSince(snapshot, "  ship it  and also"));
        Assert.True(_composer.TryAddAttachment("sess-a", "  ship it  ", Image("late.png")));
        Assert.False(_composer.IsUnchangedSince(snapshot, "  ship it  "));

        _composer.ClearAfterSend("sess-a");
        Assert.Equal(string.Empty, _replaced[^1]);
        Assert.Empty(_composer.Attachments);
        Assert.False(_drafts.HasDraft("sess-a"));
    }

    [Fact]
    public void A_send_whose_workspace_trust_is_declined_comes_back_to_the_composer()
    {
        // B7: the composer clears when the Host accepts the run, before the trust
        // prompt. Declining trust ended the run and the typed message was simply gone.
        var shot = Image("shot.png");
        _composer.TryAddAttachment("sess-a", "fix the login bug", shot);
        var snapshot = _composer.TakeSnapshot("fix the login bug");
        _composer.ClearAfterSend("sess-a", snapshot);
        Assert.Equal(string.Empty, _replaced[^1]);
        Assert.Empty(_composer.Attachments);

        Assert.True(_composer.RestoreDeclinedSend("sess-a", liveText: string.Empty));

        Assert.Equal("fix the login bug", _replaced[^1]);
        Assert.Equal("shot.png", Assert.Single(_composer.Attachments).FileName);
        Assert.Equal("fix the login bug", _drafts.Restore("sess-a"));
        // Restored once: a second decline for the same send has nothing to bring back.
        Assert.False(_composer.RestoreDeclinedSend("sess-a", liveText: string.Empty));
    }

    [Fact]
    public void A_declined_send_never_overwrites_text_typed_since()
    {
        var snapshot = _composer.TakeSnapshot("first message");
        _composer.ClearAfterSend("sess-a", snapshot);
        _replaced.Clear();

        Assert.True(_composer.RestoreDeclinedSend("sess-a", liveText: "something newer"));

        Assert.Equal("first message" + Environment.NewLine + "something newer", Assert.Single(_replaced));
        Assert.Equal("first message" + Environment.NewLine + "something newer", _drafts.Restore("sess-a"));
    }

    [Fact]
    public void A_declined_send_returns_ahead_of_content_added_while_the_trust_card_was_open()
    {
        // #4: the Host accepted the run and the composer cleared before the inline
        // trust card was answered. Content added while that card was up must not
        // make the restore drop the accepted message and its attachments.
        var sentImage = Image("shot.png");
        Assert.True(_composer.TryAddAttachment("sess-a", "fix the login bug", sentImage));
        var snapshot = _composer.TakeSnapshot("fix the login bug");
        _composer.ClearAfterSend("sess-a", snapshot);

        var newerImage = Image("newer.png");
        Assert.True(_composer.TryAddAttachment("sess-a", "and add tests", newerImage));

        Assert.True(_composer.RestoreDeclinedSend("sess-a", liveText: "and add tests"));

        Assert.Equal("fix the login bug" + Environment.NewLine + "and add tests", _replaced[^1]);
        Assert.Equal(new[] { "shot.png", "newer.png" }, _composer.Attachments.Select(item => item.FileName));
        Assert.Equal("fix the login bug" + Environment.NewLine + "and add tests", _drafts.Restore("sess-a"));
        Assert.Equal(new[] { "shot.png", "newer.png" }, _drafts.RestoreAttachments("sess-a").Select(item => item.FileName));
        Assert.False(_composer.RestoreDeclinedSend("sess-a", liveText: "and add tests"));
    }

    [Fact]
    public void A_declined_attachment_only_send_returns_without_a_leading_blank_line()
    {
        var sentImage = Image("shot.png");
        Assert.True(_composer.TryAddAttachment("sess-a", string.Empty, sentImage));
        var snapshot = _composer.TakeSnapshot(string.Empty);
        _composer.ClearAfterSend("sess-a", snapshot);
        _composer.EditDraft("sess-a", "please read this");

        Assert.True(_composer.RestoreDeclinedSend("sess-a", liveText: "please read this"));

        Assert.Equal("please read this", _replaced[^1]);
        Assert.Equal(new[] { "shot.png" }, _composer.Attachments.Select(item => item.FileName));
        Assert.Equal("please read this", _drafts.Restore("sess-a"));
        Assert.Equal(new[] { "shot.png" }, _drafts.RestoreAttachments("sess-a").Select(item => item.FileName));
    }

    [Fact]
    public void Only_the_session_the_send_belonged_to_gets_it_back_and_a_started_run_forgets_it()
    {
        var snapshot = _composer.TakeSnapshot("for session a");
        _composer.ClearAfterSend("sess-a", snapshot);

        Assert.False(_composer.RestoreDeclinedSend("sess-b", liveText: string.Empty));

        _composer.ForgetAcceptedSend("sess-a");
        Assert.False(_composer.RestoreDeclinedSend("sess-a", liveText: string.Empty));
    }

    [Fact]
    public void An_empty_composer_has_nothing_to_send_or_queue()
    {
        Assert.True(_composer.TakeSnapshot("   ").IsEmpty);
        Assert.False(_composer.QueueCurrent("sess-a", "   ", Selection));
        Assert.True(_composer.Queue.IsEmpty);
        Assert.Empty(_replaced);
    }

    [Fact]
    public void Queueing_moves_the_content_behind_the_run_and_says_so()
    {
        _composer.EditDraft("sess-a", "then this");

        Assert.True(_composer.QueueCurrent("sess-a", " then this ", Selection));

        var turn = Assert.Single(_composer.Queue.Items);
        Assert.Equal("then this", turn.Text);
        Assert.Equal(Selection, turn.ProviderSelection);
        Assert.Equal(string.Empty, _replaced[^1]);
        Assert.False(_drafts.HasDraft("sess-a"));
        Assert.Equal(AgentComposerPresentation.QueuedStatus, _runPanel.LocalStatus);
    }

    [Fact]
    public void A_full_queue_leaves_the_text_in_the_composer()
    {
        for (int i = 0; i < AgentTurnQueuePolicy.MaxTurns; i++)
        {
            Assert.True(_composer.QueueCurrent("sess-a", $"turn {i}", Selection));
        }

        _replaced.Clear();
        Assert.False(_composer.QueueCurrent("sess-a", "one too many", Selection));

        Assert.Equal(AgentTurnQueuePolicy.MaxTurns, _composer.Queue.Items.Count);
        Assert.Empty(_replaced);
        Assert.Equal(AgentComposerPresentation.QueueFullStatus, _runPanel.LocalStatus);
    }

    [Fact]
    public void The_queue_strip_counts_turns_and_offers_send_now_only_without_a_run_in_hand()
    {
        Assert.False(_composer.HasQueuedTurns);
        Assert.False(_composer.CanSendQueueNow);

        _composer.SetRunInHand(true);
        _composer.QueueCurrent("sess-a", "first", Selection);
        Assert.True(_composer.HasQueuedTurns);
        Assert.Equal("1 message queued", _composer.QueueHeaderText);
        Assert.False(_composer.CanSendQueueNow);

        _composer.QueueCurrent("sess-a", "second", Selection);
        Assert.Equal("2 messages queued", _composer.QueueHeaderText);

        _composer.SetRunInHand(false);
        Assert.True(_composer.CanSendQueueNow);

        _composer.Queue.Clear();
        Assert.False(_composer.HasQueuedTurns);
        Assert.False(_composer.CanSendQueueNow);
    }

    [Fact]
    public void Images_past_the_turn_cap_are_refused_with_the_cap_shown()
    {
        for (int i = 0; i < ChatAttachmentPolicy.MaxImageCount; i++)
        {
            Assert.True(_composer.TryAddAttachment("sess-a", string.Empty, Image($"{i}.png")));
        }

        Assert.False(_composer.TryAddAttachment("sess-a", string.Empty, Image("extra.png")));
        Assert.Equal(ChatAttachmentPolicy.MaxImageCount, _composer.ImageCount);
        Assert.Equal(ChatAttachmentPolicy.TooManyImagesStatus, _runPanel.LocalStatus);

        // A document is not an image and still fits.
        Assert.True(_composer.TryAddAttachment("sess-a", string.Empty, new ImageAttachmentItem { FileName = "notes.txt", IsImage = false }));
    }

    [Fact]
    public void An_attachment_that_would_overflow_the_draft_is_not_added()
    {
        Assert.False(_composer.TryAddAttachment("sess-a", OverLimit, Image("shot.png")));

        Assert.Empty(_composer.Attachments);
        Assert.Equal(ComposerDraftStore.RetentionLimitStatus, _runPanel.LocalStatus);
    }

    [Fact]
    public void An_attachment_is_kept_under_the_session_its_intake_started_for()
    {
        Assert.True(_composer.TryAddAttachment("sess-intake", "text", Image("shot.png")));

        Assert.Single(_drafts.RestoreAttachments("sess-intake"));
    }

    [Fact]
    public void Removing_an_attachment_updates_the_draft()
    {
        var first = Image("a.png");
        _composer.TryAddAttachment("sess-a", "text", first);
        _composer.TryAddAttachment("sess-a", "text", Image("b.png"));

        _composer.RemoveAttachment("sess-a", "text", first.Id);
        _composer.RemoveAttachment("sess-a", "text", "missing");

        Assert.Equal("b.png", Assert.Single(_composer.Attachments).FileName);
        Assert.Equal("b.png", Assert.Single(_drafts.RestoreAttachments("sess-a")).FileName);
    }

    [Fact]
    public void A_composed_prompt_over_the_host_bound_is_reported_before_sending()
    {
        var document = new ImageAttachmentItem
        {
            FileName = "big.txt",
            IsImage = false,
            TextContent = new string('x', RuAgent.Protocol.Harness.AgentRunLimits.MaxPromptChars),
        };

        var prompt = ChatComposerViewModel.BuildEffectivePrompt("go", [document]);
        var status = ChatComposerViewModel.PromptLimitStatus(prompt);

        Assert.NotNull(status);
        // Both bounds are named: the character bound is the outer UI bound and the UTF-8
        // byte bound is what the Host stores as the prompt payload.
        Assert.Contains(RuAgent.Protocol.Harness.AgentRunLimits.MaxPromptChars.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), status);
        Assert.Contains(RuAgent.Protocol.Harness.AgentRunLimits.MaxPromptBytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), status);
        Assert.Contains("Shorten the message or attach a smaller file.", status);
        Assert.Null(ChatComposerViewModel.PromptLimitStatus("short"));
    }

    [Fact]
    public void A_prompt_under_the_character_bound_but_over_the_utf8_byte_bound_is_refused()
    {
        const int characters = RuAgent.Protocol.Harness.AgentRunLimits.MaxPromptChars;
        const int bytes = RuAgent.Protocol.Harness.AgentRunLimits.MaxPromptBytes;
        // One million ASCII characters is the character bound exactly and only 1,000,000
        // bytes: the character bound alone used to accept it.
        Assert.Null(ChatComposerViewModel.PromptLimitStatus(new string('x', characters)));

        // 400,000 CJK characters is under the character bound but three bytes each, so the
        // Host would refuse the stored prompt with a storage error.
        var cjk = new string('\u4e2d', 400_000);
        var refused = ChatComposerViewModel.PromptLimitStatus(cjk);
        Assert.NotNull(refused);
        Assert.Contains("400,000", refused);
        Assert.Contains(bytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), refused);

        // Two bytes per character lands exactly at the byte bound while staying under the
        // character bound: that prompt still fits both.
        var exactlyAtByteBound = new string('\u00e9', bytes / 2);
        Assert.Equal(bytes, System.Text.Encoding.UTF8.GetByteCount(exactlyAtByteBound));
        Assert.Null(ChatComposerViewModel.PromptLimitStatus(exactlyAtByteBound));

        // One character past the byte bound is refused by the byte bound alone.
        Assert.NotNull(ChatComposerViewModel.PromptLimitStatus(exactlyAtByteBound + "\u00e9"));
    }

    [Fact]
    public void The_effective_prompt_inlines_documents_above_the_text_and_leaves_images_out()
    {
        var document = new ImageAttachmentItem { FileName = "Notes.MD", IsImage = false, TextContent = "# plan", ByteSize = 6 };
        var prompt = ChatComposerViewModel.BuildEffectivePrompt("summarize", [Image("shot.png"), document]);

        Assert.Equal(
            $"[Attached file: Notes.MD ({document.FormattedSize})]{Environment.NewLine}```md{Environment.NewLine}# plan{Environment.NewLine}```{Environment.NewLine}{Environment.NewLine}summarize",
            prompt);
        Assert.Equal("only text", ChatComposerViewModel.BuildEffectivePrompt("only text", [Image("shot.png")]));
    }

    [Fact]
    public void A_workspace_reference_is_not_inlined_into_the_prompt()
    {
        var reference = new ImageAttachmentItem
        {
            FileName = "Program.cs",
            IsImage = false,
            ByteSize = 12 * 1024,
            ReferencePath = "src/Program.cs",
        };

        var prompt = ChatComposerViewModel.BuildEffectivePrompt("review", [reference]);

        Assert.Contains("[Attached workspace file: src/Program.cs (12.0 KB)]", prompt);
        Assert.Contains("not inlined", prompt);
        Assert.DoesNotContain("```", prompt);
        Assert.Null(ChatComposerViewModel.PromptLimitStatus(prompt));
    }

    [Fact]
    public void A_sent_user_bubble_shows_the_typed_text_and_an_attachment_only_turn_shows_none()
    {
        Assert.Equal("typed", ChatComposerViewModel.UserMessageContent("typed", "composed envelope"));
        Assert.Equal(string.Empty, ChatComposerViewModel.UserMessageContent(string.Empty, "composed envelope"));
        Assert.Equal("composed envelope", ChatComposerViewModel.UserMessageContent(null, "composed envelope"));
    }

    [Fact]
    public void The_same_file_is_not_attached_twice()
    {
        var text = new ImageAttachmentItem
        {
            FileName = "notes.txt",
            FilePath = @"C:\work\notes.txt",
            IsImage = false,
            TextContent = "hello",
        };
        Assert.True(_composer.TryAddAttachment("sess-a", string.Empty, text));

        var again = new ImageAttachmentItem
        {
            FileName = "notes.txt",
            FilePath = @"c:\WORK\notes.txt",
            IsImage = false,
            TextContent = "hello",
        };

        Assert.False(_composer.TryAddAttachment("sess-a", string.Empty, again));
        Assert.Single(_composer.Attachments);
        Assert.Contains("already attached", _runPanel.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Image_payloads_are_data_urls_and_a_missing_image_is_refused_locally()
    {
        var image = new ImageAttachmentItem
        {
            FileName = "shot.png",
            IsImage = true,
            MimeType = "image/png",
            Base64Data = "AAAA",
        };
        var document = new ImageAttachmentItem { FileName = "notes.txt", IsImage = false, TextContent = "x" };

        Assert.True(ChatComposerViewModel.TryBuildImagePayloads([image, document], out var payloads));
        Assert.Equal("data:image/png;base64,AAAA", Assert.Single(payloads!));

        // An image without normalized bytes used to fall back to a raw file path, which
        // the Host rejects with invalid_image_mime; the turn is refused before create now.
        Assert.False(ChatComposerViewModel.TryBuildImagePayloads([image, Image("no-bytes.png")], out _));

        Assert.True(ChatComposerViewModel.TryBuildImagePayloads(null, out var none));
        Assert.Null(none);
    }

    [Fact]
    public void Files_of_a_steer_that_did_not_leave_come_back_ahead_of_files_attached_since()
    {
        var notes = new ImageAttachmentItem { FileName = "notes.md", TextContent = "# plan", FilePath = @"C:\w\notes.md" };
        var later = new ImageAttachmentItem { FileName = "later.md", TextContent = "x", FilePath = @"C:\w\later.md" };
        Assert.True(_composer.TryAddAttachment("sess-a", string.Empty, later));

        _composer.ReturnAttachments("sess-a", "typed since", new[] { notes, later });

        Assert.Equal(new[] { "notes.md", "later.md" }, _composer.Attachments.Select(item => item.FileName));
        Assert.Equal(2, _drafts.RestoreAttachments("sess-a").Count);
    }

    [Fact]
    public void A_steer_whose_chat_was_left_waits_in_that_chats_draft_only()
    {
        // The send cleared the composer; a switch happened before the POST answered, so the
        // live composer belongs to another session now.
        var shot = Image("shot.png");
        Assert.True(_composer.TryAddAttachment("sess-a", "review this", shot));
        var sent = _composer.TakeSnapshot("review this");
        _composer.ClearAfterSend("sess-a");
        _composer.EditDraft("sess-b", "b work");
        _replaced.Clear();

        Assert.True(_composer.ReturnToDraft("sess-a", sent.Text, sent.Attachments));

        // Nothing on screen moved, and the message waits with the session that sent it.
        Assert.Empty(_replaced);
        Assert.Empty(_composer.Attachments);
        Assert.Equal("b work", _drafts.Restore("sess-b"));
        Assert.Equal("review this", _drafts.Restore("sess-a"));
        Assert.Equal("shot.png", Assert.Single(_drafts.RestoreAttachments("sess-a")).FileName);
    }

    [Fact]
    public void A_steer_kept_for_a_left_chat_goes_ahead_of_text_typed_there_since()
    {
        var sent = _composer.TakeSnapshot("steer text");
        _composer.EditDraft("sess-a", "typed since");
        _replaced.Clear();

        Assert.True(_composer.ReturnToDraft("sess-a", sent.Text, sent.Attachments));

        Assert.Equal("steer text" + Environment.NewLine + "typed since", _drafts.Restore("sess-a"));
        Assert.Empty(_replaced);
    }

    private static InlineReferenceEdit InsertReference(string text, int caret, string id, string title) =>
        SessionReferenceSpans.InsertInline(text, caret, id, title);

    [Fact]
    public void Inline_title_links_live_in_the_draft_text_and_restore_with_the_session()
    {
        const string id = "11111111111111111111111111111111";
        const string title = "Kế hoạch ra mắt";
        var edit = InsertReference(string.Empty, 0, id, title);
        _composer.ApplyInlineEdit(string.Empty, edit);
        _composer.EditDraft("sess-a", edit.Text);

        Assert.Equal("Kế hoạch ra mắt ", edit.Text);
        Assert.True(_composer.HasReferences);
        var span = Assert.Single(_composer.References);
        Assert.Equal(new SessionReferenceSpan(id, title, 0, title.Length), span);
        Assert.DoesNotContain("@session:", _composer.References[0].Title, StringComparison.Ordinal);
        Assert.DoesNotContain(id, edit.Text, StringComparison.Ordinal);
        Assert.Empty(_replaced);

        _composer.RestoreDraft("sess-b");
        Assert.Empty(_composer.References);
        Assert.False(_composer.HasReferences);

        _composer.RestoreDraft("sess-a");
        Assert.Equal("Kế hoạch ra mắt ", _replaced[^1]);
        Assert.Equal(span, Assert.Single(_composer.References));
        Assert.DoesNotContain("@session:", _replaced[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Typing_before_a_title_moves_its_link_and_editing_the_title_detaches_only_its_id()
    {
        const string id = "22222222222222222222222222222222";
        const string title = "Kế hoạch ra mắt";
        var edit = InsertReference("So sánh nhé", "So sánh".Length, id, title);
        Assert.Equal("So sánh Kế hoạch ra mắt nhé", edit.Text);
        _composer.ApplyInlineEdit("So sánh nhé", edit);
        _composer.EditDraft("sess-a", edit.Text);
        Assert.Equal("So sánh ".Length, Assert.Single(_composer.References).Start);

        var prefixed = "Hãy " + edit.Text;
        Assert.True(_composer.AdjustReferences(edit.Text, prefixed));
        var shifted = Assert.Single(_composer.References);
        Assert.Equal(edit.Span.Start + "Hãy ".Length, shifted.Start);
        Assert.Equal(title, prefixed.Substring(shifted.Start, shifted.Length));

        var editedTitle = prefixed.Replace("Kế hoạch ra mắt", "Kế hoạc ra mắt");
        Assert.True(_composer.AdjustReferences(prefixed, editedTitle));
        Assert.Empty(_composer.References);
        Assert.False(_composer.HasReferences);
        Assert.Contains("Kế hoạc ra mắt", editedTitle, StringComparison.Ordinal);
    }

    [Fact]
    public void A_snapshot_keeps_the_inline_span_frozen_while_the_composer_can_detach_it()
    {
        const string id = "33333333333333333333333333333333";
        const string title = "Recent plan";
        var edit = InsertReference("same words", "same words".Length, id, title);
        _composer.ApplyInlineEdit("same words", edit);
        var linked = _composer.TakeSnapshot(edit.Text);
        Assert.True(_composer.IsUnchangedSince(linked, edit.Text));
        Assert.Equal(id, Assert.Single(linked.References).SessionId);

        var removal = SessionReferenceSpans.RemoveAtCaret(edit.Text, edit.CaretIndex, backspace: true, [edit.Span]);
        Assert.NotNull(removal);
        _composer.ApplyInlineRemoval(edit.Text, removal.Value);
        Assert.Empty(_composer.References);
        Assert.False(_composer.IsUnchangedSince(linked, removal.Value.Text));
        Assert.Equal(edit.Span, Assert.Single(linked.References));
    }

    [Fact]
    public void Removing_one_inline_link_leaves_the_other_and_sending_clears_everything()
    {
        const string keep = "44444444444444444444444444444444";
        const string drop = "55555555555555555555555555555555";
        var first = InsertReference(string.Empty, 0, keep, "Giữ lại");
        _composer.ApplyInlineEdit(string.Empty, first);
        var second = InsertReference(first.Text, first.Text.Length, drop, "Bỏ ra");
        _composer.ApplyInlineEdit(first.Text, second);
        _composer.EditDraft("sess-a", second.Text);
        Assert.Equal(2, _drafts.RestoreReferences("sess-a").Count);

        var removal = SessionReferenceSpans.RemoveAtCaret(second.Text, second.CaretIndex, backspace: true, _composer.References.ToList());
        Assert.NotNull(removal);
        _composer.ApplyInlineRemoval(second.Text, removal.Value);
        _composer.EditDraft("sess-a", removal.Value.Text);
        Assert.Equal("Giữ lại", removal.Value.Text);
        Assert.Equal(keep, Assert.Single(_composer.References).SessionId);
        Assert.Equal(keep, Assert.Single(_drafts.RestoreReferences("sess-a")).SessionId);

        var snapshot = _composer.TakeSnapshot(removal.Value.Text);
        _composer.ClearAfterSend("sess-a", snapshot);
        Assert.Empty(_composer.References);
        Assert.False(_composer.HasReferences);
        Assert.Empty(_drafts.RestoreReferences("sess-a"));
        Assert.False(_drafts.HasDraft("sess-a"));
        Assert.Equal(string.Empty, _replaced[^1]);
    }

    [Fact]
    public void A_declined_send_brings_back_the_message_with_its_inline_title_link()
    {
        const string id = "66666666666666666666666666666666";
        const string title = "Thiết kế hệ thống";
        var edit = InsertReference("kiểm tra giúp anh", "kiểm tra giúp anh".Length, id, title);
        _composer.ApplyInlineEdit("kiểm tra giúp anh", edit);
        _composer.EditDraft("sess-a", edit.Text);
        var snapshot = _composer.TakeSnapshot(edit.Text);
        _composer.ClearAfterSend("sess-a", snapshot);
        Assert.Empty(_composer.References);

        Assert.True(_composer.RestoreDeclinedSend("sess-a", liveText: string.Empty));

        var restoredText = _replaced[^1];
        Assert.Equal(edit.Text, restoredText);
        Assert.Contains(title, restoredText, StringComparison.Ordinal);
        Assert.DoesNotContain("@session:", restoredText, StringComparison.Ordinal);
        Assert.DoesNotContain(id, restoredText, StringComparison.Ordinal);
        Assert.Equal(edit.Span, Assert.Single(_composer.References));
        Assert.Equal(edit.Text, _drafts.Restore("sess-a"));
        Assert.Equal(edit.Span, Assert.Single(_drafts.RestoreReferences("sess-a")));
        Assert.False(_composer.RestoreDeclinedSend("sess-a", liveText: string.Empty));
    }

    [Fact]
    public void A_declined_send_merges_inline_links_from_the_message_and_from_text_typed_since()
    {
        const string sentId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string liveId = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var sentEdit = InsertReference("kiểm tra giúp anh", "kiểm tra giúp anh".Length, sentId, "Thiết kế hệ thống");
        _composer.ApplyInlineEdit("kiểm tra giúp anh", sentEdit);
        _composer.EditDraft("sess-a", sentEdit.Text);
        var snapshot = _composer.TakeSnapshot(sentEdit.Text);
        _composer.ClearAfterSend("sess-a", snapshot);

        // The user starts another linked request while the trust card is up.
        var liveEdit = InsertReference(string.Empty, 0, liveId, "Kế hoạch ra mắt");
        _composer.ApplyInlineEdit(string.Empty, liveEdit);
        _composer.EditDraft("sess-a", liveEdit.Text);
        _replaced.Clear();

        Assert.True(_composer.RestoreDeclinedSend("sess-a", liveText: liveEdit.Text));

        string merged = sentEdit.Text + Environment.NewLine + liveEdit.Text;
        Assert.Equal(merged, Assert.Single(_replaced));
        var references = _composer.References.OrderBy(span => span.Start).ToList();
        Assert.Equal(2, references.Count);
        Assert.Equal(new SessionReferenceSpan(sentId, "Thiết kế hệ thống", sentEdit.Span.Start, sentEdit.Span.Length), references[0]);
        int liveStart = sentEdit.Text.Length + Environment.NewLine.Length + liveEdit.Span.Start;
        Assert.Equal(new SessionReferenceSpan(liveId, "Kế hoạch ra mắt", liveStart, liveEdit.Span.Length), references[1]);
        Assert.Equal("Kế hoạch ra mắt", merged.Substring(liveStart, liveEdit.Span.Length));
        Assert.Equal(merged, _drafts.Restore("sess-a"));
        Assert.Equal(references, _drafts.RestoreReferences("sess-a"));
    }

    [Fact]
    public void A_queued_turn_puts_canonical_mentions_where_titles_were_and_keeps_titles_in_its_label()
    {
        const string first = "77777777777777777777777777777777";
        const string second = "88888888888888888888888888888888";
        var one = InsertReference("So sánh hai chat", "So sánh hai chat".Length, first, "Kế hoạch ra mắt");
        _composer.ApplyInlineEdit("So sánh hai chat", one);
        var two = InsertReference(one.Text, one.Text.Length, second, "Thiết kế hệ thống");
        _composer.ApplyInlineEdit(one.Text, two);
        _composer.EditDraft("sess-a", two.Text);
        Assert.True(_composer.AdjustReferences(two.Text, " " + two.Text));
        _composer.AdjustReferences(" " + two.Text, " " + two.Text + " ");

        Assert.True(_composer.QueueCurrent("sess-a", " " + two.Text + " ", Selection));

        var turn = Assert.Single(_composer.Queue.Items);
        Assert.Equal($"So sánh hai chat @session:{first} @session:{second}", turn.Text);
        Assert.Equal(two.Text.Trim(), turn.DisplayText);
        Assert.StartsWith("So sánh hai chat Kế hoạch ra mắt", turn.Label, StringComparison.Ordinal);
        Assert.Contains("Kế hoạch ra mắt", turn.Label, StringComparison.Ordinal);
        Assert.Contains("Thiết kế hệ thống", turn.DisplayText, StringComparison.Ordinal);
        Assert.DoesNotContain("@session:", turn.Label, StringComparison.Ordinal);
        Assert.DoesNotContain(first, turn.DisplayText, StringComparison.Ordinal);
        Assert.Empty(_composer.References);
        Assert.Empty(_drafts.RestoreReferences("sess-a"));
        Assert.False(_composer.HasReferences);
    }

    [Fact]
    public void A_message_with_inline_links_waiting_with_a_left_chat_keeps_its_text_and_spans_in_that_draft_only()
    {
        const string id = "99999999999999999999999999999999";
        const string title = "Kế hoạch ra mắt";
        var edit = InsertReference("việc còn dang dở", "việc còn dang dở".Length, id, title);
        _composer.ApplyInlineEdit("việc còn dang dở", edit);
        _composer.EditDraft("sess-a", edit.Text);
        var sent = _composer.TakeSnapshot(edit.Text);
        _composer.ClearAfterSend("sess-a");
        _replaced.Clear();
        _composer.EditDraft("sess-b", "b work");
        Assert.Empty(_replaced);

        Assert.True(_composer.ReturnToDraft("sess-a", sent.Text, sent.Attachments, sent.References));

        Assert.Empty(_composer.References);
        Assert.Equal("b work", _drafts.Restore("sess-b"));
        Assert.Equal(sent.Text, _drafts.Restore("sess-a"));
        Assert.Equal(sent.Text, edit.Text.TrimEnd());
        Assert.Equal(edit.Span, Assert.Single(_drafts.RestoreReferences("sess-a")));
    }


    private static ImageAttachmentItem Image(string name) => new() { FileName = name, IsImage = true };
}

public sealed class SteerAttachmentWiringTests
{
    [Fact]
    public void Enter_steers_with_files_and_images_and_queues_commands()
    {
        // Behavior: ChatComposerViewModelTests.Files_of_a_steer_that_did_not_leave_come_back_ahead_of_files_attached_since.
        string code = GuiSource.ViewText("ChatView");
        string steer = GuiSource.MethodBody(code, "SteerOrQueueCurrentComposerTurnAsync");
        Assert.Contains("if (text.StartsWith('/'))", steer, StringComparison.Ordinal);
        Assert.DoesNotContain("sent.ImageCount > 0", steer, StringComparison.Ordinal);
        Assert.Contains("ChatComposerViewModel.TryBuildImagePayloads(sent.Attachments, out var imagePayloads)", steer, StringComparison.Ordinal);
        // No attachments answers true with a null payload list, so a null-forgiving dereference
        // made Enter throw and do nothing for a plain message. Every use must accept null.
        Assert.DoesNotContain("imagePayloads!", steer, StringComparison.Ordinal);
        Assert.Contains("imagePayloads is { Count: > AgentSteerLimits.MaxImages }", steer, StringComparison.Ordinal);
        Assert.Contains("imagePayloads is not { Count: > 0 }", steer, StringComparison.Ordinal);
        Assert.Contains("ChatComposerViewModel.BuildEffectivePrompt(text, sent.Attachments)", steer, StringComparison.Ordinal);
        Assert.Contains("controller.SteerAsync(steerText, imagePayloads", steer, StringComparison.Ordinal);
        Assert.Contains("RestoreUnsentSteer(sessionId, sent)", steer, StringComparison.Ordinal);
        Assert.Contains("var waiting = SteerMessage(text, attachments);", GuiSource.MethodBody(code, "ShowWaitingSteer"), StringComparison.Ordinal);
        Assert.Contains("AttachedPromptDisplay.Apply(message);", code, StringComparison.Ordinal);
        Assert.Contains("AgentSteerText.Split(text)", code, StringComparison.Ordinal);
        // A message the run did not read is retained by the session: this window keeps its copy
        // on screen and sends nothing again, so no resend path may come back.
        Assert.DoesNotContain("SendReturnedSteersAsync", code, StringComparison.Ordinal);
        Assert.Contains("RestoreWaitingSteerCopies();", code, StringComparison.Ordinal);
        Assert.Contains("ShowRetainedSteerNotice();", code, StringComparison.Ordinal);
        Assert.Contains("Ru did not read your message", GuiSource.MethodBody(code, "ShowRetainedSteerNotice"), StringComparison.Ordinal);
        // A reopened chat asks the session for messages no run has read, so they survive a
        // closed app or a switched chat.
        Assert.Contains("RestoreRetainedSteersAsync(sessionId, generation, openToken);", code, StringComparison.Ordinal);
        Assert.Contains("ListSessionReturnedSteersAsync", GuiSource.MethodBody(code, "RestoreRetainedSteersAsync"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_message_with_referenced_chats_queues_as_the_next_turn_instead_of_steering()
    {
        // The Host resolves @session mentions only when a run is created, never on a steer.
        string code = GuiSource.ViewText("ChatView");
        string steer = GuiSource.MethodBody(code, "SteerOrQueueCurrentComposerTurnAsync");
        int references = steer.IndexOf("if (sent.HasReferences)", StringComparison.Ordinal);
        int images = steer.IndexOf("ChatComposerViewModel.TryBuildImagePayloads(sent.Attachments", StringComparison.Ordinal);
        int clear = steer.IndexOf("Composer.ClearAfterSend(", StringComparison.Ordinal);
        Assert.True(references >= 0, "a steer carrying a referenced chat must take the queue path");
        Assert.True(references < images && references < clear, "references must be routed before steering or clearing");
        Assert.Contains("if (QueueCurrentComposerTurn()) ShowAgentInlineStatus(SteerReferencesNeedTurnStatus);", steer, StringComparison.Ordinal);
        Assert.Contains("Referenced chats are added when a new turn starts", code, StringComparison.Ordinal);
    }
}

public sealed class DeclinedTrustWiringTests
{
    [Fact]
    public void The_trust_prompt_returns_a_declined_send_and_forgets_a_started_one()
    {
        // Behavior: ChatComposerViewModelTests.A_send_whose_workspace_trust_is_declined_comes_back_to_the_composer.
        string code = GuiSource.ViewText("ChatView");
        string prompt = GuiSource.MethodBody(code, "ShowWorkspaceTrustCardAsync");
        Assert.Contains("Composer.RestoreDeclinedSend(run.SessionId", prompt, StringComparison.Ordinal);
        // The composer returns true even when text or files were added while the card was
        // open, so this status is shown whenever the message came back.
        Assert.Contains("ShowAgentInlineStatus(DeclinedTrustStatus)", prompt, StringComparison.Ordinal);
        Assert.Contains("Composer.ForgetAcceptedSend(run.SessionId)", prompt, StringComparison.Ordinal);
        Assert.Contains("Composer.ClearAfterSend(submittedSessionId, snapshot)", GuiSource.MethodBody(code, "SendCurrentMessageAsync"), StringComparison.Ordinal);
    }
}
