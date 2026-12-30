using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The composer's fixed vocabulary. The markup and the code-behind both read these,
/// so a change here is the only way either face can change.
/// </summary>
public sealed class AgentComposerPresentationTests
{
    [Fact]
    public void The_two_send_faces_never_share_a_glyph()
    {
        // A send arrow that still points the same way while the button means Stop is
        // how the control stops reading as its action.
        Assert.NotEqual(AgentComposerPresentation.SendGlyph, AgentComposerPresentation.StopGlyph);
    }

    [Fact]
    public void The_two_send_faces_never_share_an_announced_name()
    {
        // A screen reader must be able to tell "send" from "stop"; the same name on
        // both faces makes the control unusable without sight.
        Assert.NotEqual(AgentComposerPresentation.SendName, AgentComposerPresentation.StopName);
    }

    [Fact]
    public void Every_announced_name_is_usable_as_an_accessible_name()
    {
        // An empty or whitespace name is announced as nothing.
        foreach (var name in new[]
                 {
                     AgentComposerPresentation.SendName,
                     AgentComposerPresentation.StopName,
                 })
        {
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.Equal(name, name.Trim());
        }
    }

    [Fact]
    public void Every_glyph_is_a_single_segoe_asset_codepoint()
    {
        // The Segoe Fluent glyphs are one character in the private use area; a longer
        // string renders as text instead of an icon.
        foreach (var glyph in new[]
                 {
                     AgentComposerPresentation.SendGlyph,
                     AgentComposerPresentation.StopGlyph,
                 })
        {
            Assert.Single(glyph);
            Assert.InRange(glyph[0], '\uE000', '\uF8FF');
        }
    }

    [Fact]
    public void The_queue_full_status_names_the_raised_turn_limit()
    {
        Assert.Equal(16, AgentTurnQueuePolicy.MaxTurns);
        Assert.Equal(
            "Queue is full (16). Wait for this turn or remove one.",
            AgentComposerPresentation.QueueFullStatus);
    }
}
