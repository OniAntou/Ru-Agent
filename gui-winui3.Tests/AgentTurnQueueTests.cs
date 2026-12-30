using RuApp.Models;
using RuApp.Services;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentTurnQueueTests
{
    private static CreateRunProviderSelection Selection => new("models.dev:openai", "gpt-test");

    [Fact]
    public void Queued_turns_keep_the_order_they_were_typed()
    {
        var queue = new AgentTurnQueue();

        Assert.True(queue.TryEnqueue("first", "first", null, Selection));
        Assert.True(queue.TryEnqueue("second", "second", null, Selection));

        Assert.Equal(2, queue.Items.Count);
        Assert.Equal("first", queue.TakeFirst()!.Text);
        Assert.Equal("second", queue.TakeFirst()!.Text);
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void Queued_turn_keeps_the_provider_model_selected_at_enqueue_time()
    {
        var queue = new AgentTurnQueue();
        var selectedAtEnqueue = new CreateRunProviderSelection("models.dev:openai", "model-a");

        Assert.True(queue.TryEnqueue("follow-up", "follow-up", null, selectedAtEnqueue));
        selectedAtEnqueue = new CreateRunProviderSelection("models.dev:anthropic", "model-b");

        Assert.Equal(new CreateRunProviderSelection("models.dev:openai", "model-a"), queue.Items[0].ProviderSelection);
    }

    [Fact]
    public void Enqueue_refuses_a_turn_past_the_limit()
    {
        var queue = new AgentTurnQueue();
        Assert.Equal(16, AgentTurnQueuePolicy.MaxTurns);
        for (int index = 0; index < AgentTurnQueuePolicy.MaxTurns; index++)
        {
            Assert.True(queue.TryEnqueue($"turn {index}", $"turn {index}", null, Selection));
        }

        Assert.False(queue.TryEnqueue("one too many", "one too many", null, Selection));
        Assert.Equal(AgentTurnQueuePolicy.MaxTurns, queue.Items.Count);
    }

    [Fact]
    public void Enqueue_refuses_a_turn_with_neither_text_nor_attachment()
    {
        var queue = new AgentTurnQueue();

        Assert.False(queue.TryEnqueue(string.Empty, string.Empty, null, Selection));
        Assert.False(queue.TryEnqueue("   ", string.Empty, null, Selection));
        Assert.True(queue.IsEmpty);
    }

    [Fact]
    public void The_stop_hold_suppresses_exactly_one_drain()
    {
        var queue = new AgentTurnQueue();
        queue.TryEnqueue("next", "next", null, Selection);
        queue.HoldAfterStop();

        // The completion the user caused: the queued turn must not start itself.
        Assert.False(queue.TryBeginAutoDrain());
        Assert.False(queue.IsHeldAfterStop);
        Assert.Single(queue.Items);

        // A later completion drains normally.
        Assert.True(queue.TryBeginAutoDrain());
        Assert.Single(queue.Items);
    }

    [Fact]
    public void An_empty_queue_never_drains()
    {
        var queue = new AgentTurnQueue();

        Assert.False(queue.TryBeginAutoDrain());
        Assert.Empty(queue.Items);
    }

    [Fact]
    public void Requeue_puts_a_taken_turn_back_at_the_head()
    {
        var queue = new AgentTurnQueue();
        queue.TryEnqueue("first", "first", null, Selection);
        queue.TryEnqueue("second", "second", null, Selection);

        var taken = queue.TakeFirst()!;
        queue.RequeueFirst(taken);

        Assert.Equal(2, queue.Items.Count);
        Assert.Same(taken, queue.Items[0]);
        Assert.Equal("second", queue.Items[1].Text);
    }

    [Fact]
    public void Remove_drops_the_exact_turn_even_when_two_are_identical()
    {
        var queue = new AgentTurnQueue();
        queue.TryEnqueue("same", "same", null, Selection);
        queue.TryEnqueue("same", "same", null, Selection);
        var first = queue.Items[0];
        var second = queue.Items[1];

        Assert.True(queue.Remove(second));
        Assert.Single(queue.Items);
        Assert.Same(first, queue.Items[0]);
    }

    [Fact]
    public void Clear_drops_turns_and_the_stop_hold()
    {
        var queue = new AgentTurnQueue();
        queue.TryEnqueue("next", "next", null, Selection);
        queue.HoldAfterStop();

        queue.Clear();

        Assert.True(queue.IsEmpty);
        Assert.False(queue.IsHeldAfterStop);
        Assert.False(queue.TryBeginAutoDrain());
    }

    [Fact]
    public void A_turn_carries_its_attachments_and_says_so()
    {
        var queue = new AgentTurnQueue();
        var attachment = new ImageAttachmentItem { FileName = "shot.png" };

        Assert.True(queue.TryEnqueue("look", "look", new[] { attachment }, Selection));

        var queued = queue.Items[0];
        Assert.True(queued.HasAttachments);
        Assert.Same(attachment, queued.Attachments[0]);
        Assert.Equal(Selection, queued.ProviderSelection);
    }

    [Fact]
    public void Preview_flattens_a_multiline_turn_to_one_line()
    {
        Assert.Equal(
            "fix the parser then run tests",
            AgentTurnQueuePolicy.PreviewLabel("fix the parser\nthen run tests"));
    }

    [Fact]
    public void Preview_trims_a_long_turn_with_an_ellipsis()
    {
        string long_ = new string('a', AgentTurnQueuePolicy.MaxLabelLength + 20);

        string label = AgentTurnQueuePolicy.PreviewLabel(long_);

        Assert.Equal(AgentTurnQueuePolicy.MaxLabelLength, label.Length);
        Assert.EndsWith("…", label, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_does_not_split_an_astral_character_at_the_cut()
    {
        // 46 'a' + one surrogate pair + 'b' is 49 units; the 47-unit cut must step back
        // to the pair's start rather than keep half of it.
        string display = new string('a', 46) + "\U0001F600" + "b";

        string label = AgentTurnQueuePolicy.PreviewLabel(display);

        Assert.Equal(new string('a', 46) + "…", label);
    }

    [Fact]
    public void Preview_falls_back_to_the_prompt_and_then_to_the_attachment_wording()
    {
        Assert.Equal("the prompt", AgentTurnQueuePolicy.PreviewLabel(null, "the prompt"));
        Assert.Equal("Attachment", AgentTurnQueuePolicy.PreviewLabel("   ", "   "));
    }
}
