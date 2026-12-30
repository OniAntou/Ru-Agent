using RuApp.Views;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// The desktop Full Access confirmation is per open session: the first send asks,
/// later sends in the same open session do not, and switching sessions, reopening
/// or starting a new chat supplies a new session id or generation that asks again.
/// A declined confirmation clears the marker and cannot leak to another session.
/// </summary>
public sealed class FullAccessConfirmationTests
{
    [Fact]
    public void The_first_send_in_an_open_session_is_not_yet_confirmed()
    {
        var confirmation = new FullAccessConfirmation();

        Assert.False(confirmation.IsConfirmed("sess-a", 1));
    }

    [Fact]
    public void Once_confirmed_the_same_session_and_open_generation_is_not_asked_again()
    {
        var confirmation = new FullAccessConfirmation();

        confirmation.Confirm("sess-a", 1);

        Assert.True(confirmation.IsConfirmed("sess-a", 1));
    }

    [Fact]
    public void Switching_sessions_reopening_or_a_new_generation_asks_again()
    {
        var confirmation = new FullAccessConfirmation();
        confirmation.Confirm("sess-a", 1);

        // Another session, the same session reopened (a new open generation),
        // and a new chat (new session id) are all distinct keys.
        Assert.False(confirmation.IsConfirmed("sess-b", 1));
        Assert.False(confirmation.IsConfirmed("sess-a", 2));
        Assert.False(confirmation.IsConfirmed("sess-new", 2));
    }

    [Fact]
    public void A_declined_confirmation_is_cleared_and_the_next_send_asks_again()
    {
        var confirmation = new FullAccessConfirmation();
        confirmation.Confirm("sess-a", 1);

        confirmation.Clear();

        Assert.False(confirmation.IsConfirmed("sess-a", 1));
    }

    [Fact]
    public void A_confirmation_cannot_leak_to_another_session_or_an_empty_id()
    {
        var confirmation = new FullAccessConfirmation();
        confirmation.Confirm("sess-a", 1);

        Assert.False(confirmation.IsConfirmed(null, 1));
        Assert.False(confirmation.IsConfirmed(string.Empty, 1));
        Assert.False(confirmation.IsConfirmed("sess-A", 1));
    }

    [Fact]
    public void Confirming_a_new_open_replaces_the_previous_key()
    {
        var confirmation = new FullAccessConfirmation();
        confirmation.Confirm("sess-a", 1);
        confirmation.Confirm("sess-b", 2);

        Assert.False(confirmation.IsConfirmed("sess-a", 1));
        Assert.True(confirmation.IsConfirmed("sess-b", 2));
    }
}
