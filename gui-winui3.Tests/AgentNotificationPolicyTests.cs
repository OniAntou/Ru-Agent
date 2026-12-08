using System.IO;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>Notifications fire on live transitions only: replays, adoptions and the user's own Stop stay silent.</summary>
public sealed class AgentNotificationPolicyTests
{
    [Fact]
    public void A_live_run_that_completes_notifies_once()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Null(policy.ObserveRun("s1", "Fix tests", "run_1", "running"));

        var finished = policy.ObserveRun("s1", "Fix tests", "run_1", "completed");

        Assert.Equal(AgentNotificationKind.Finished, finished!.Kind);
        Assert.Equal("Fix tests", finished.Body);
        Assert.Null(policy.ObserveRun("s1", "Fix tests", "run_1", "completed"));
    }

    [Fact]
    public void Adopting_an_already_finished_run_never_notifies()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Null(policy.ObserveRun("s1", "Old", "run_old", "completed"));
        policy.ObserveRun("s2", "New", "run_new", "running");
        // Switching back replays the finished run under its own id.
        Assert.Null(policy.ObserveRun("s1", "Old", "run_old", "completed"));
    }

    [Theory]
    [InlineData("failed", AgentNotificationKind.Stopped)]
    [InlineData("interrupted", AgentNotificationKind.Stopped)]
    public void A_run_that_stops_on_an_error_says_so(string status, AgentNotificationKind kind)
    {
        var policy = new AgentNotificationPolicy();
        policy.ObserveRun("s1", "T", "run_1", "running");
        Assert.Equal(kind, policy.ObserveRun("s1", "T", "run_1", status)!.Kind);
    }

    [Fact]
    public void A_run_the_user_cancelled_is_not_announced()
    {
        var policy = new AgentNotificationPolicy();
        policy.ObserveRun("s1", "T", "run_1", "running");
        Assert.Null(policy.ObserveRun("s1", "T", "run_1", "cancelled"));
    }

    [Fact]
    public void Each_approval_and_question_notifies_once_even_when_replayed()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Equal(AgentNotificationKind.NeedsApproval, policy.ObserveWait("s1", "T", "ap_1", null)!.Kind);
        Assert.Null(policy.ObserveWait("s1", "T", "ap_1", null));
        Assert.Equal(AgentNotificationKind.NeedsAnswer, policy.ObserveWait("s1", "T", null, "in_1")!.Kind);
        Assert.Null(policy.ObserveWait("s1", "T", null, "in_1"));
        Assert.Null(policy.ObserveWait("s1", "T", null, null));
    }

    [Fact]
    public void Waits_already_on_screen_when_a_session_opened_stay_silent()
    {
        var policy = new AgentNotificationPolicy();
        policy.MarkSeen("ap_open", "in_open");
        Assert.Null(policy.ObserveWait("s1", "T", "ap_open", null));
        Assert.Null(policy.ObserveWait("s1", "T", null, "in_open"));
    }

    [Fact]
    public void A_background_session_notifies_when_it_stops_running_but_not_on_first_sight()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Null(policy.ObserveBackgroundSession("s2", "Build", isRunning: false));
        Assert.Null(policy.ObserveBackgroundSession("s3", "Deploy", isRunning: true));

        Assert.Equal("Build", Assert.IsType<AgentNotification>(
            ObserveCycle(policy, "s2", "Build")).Body);
        Assert.NotNull(policy.ObserveBackgroundSession("s3", "Deploy", isRunning: false));
        Assert.Null(policy.ObserveBackgroundSession("s3", "Deploy", isRunning: false));
    }

    [Fact]
    public void A_background_run_that_pauses_on_the_user_asks_for_attention_instead_of_finishing()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Null(policy.ObserveBackgroundSession("s1", "Build", isRunning: true));

        var approval = policy.ObserveBackgroundSession("s1", "Build", isRunning: false, wait: "approval");
        Assert.Equal(AgentNotificationKind.NeedsApproval, approval!.Kind);
        Assert.Null(policy.ObserveBackgroundSession("s1", "Build", isRunning: false, wait: "approval"));

        // Answered: back to work, then a question, then a finish.
        Assert.Null(policy.ObserveBackgroundSession("s1", "Build", isRunning: true));
        Assert.Equal(AgentNotificationKind.NeedsAnswer,
            policy.ObserveBackgroundSession("s1", "Build", isRunning: false, wait: "question")!.Kind);
        Assert.Equal(AgentNotificationKind.Finished,
            policy.ObserveBackgroundSession("s1", "Build", isRunning: false)!.Kind);

        Assert.Equal(AgentNotificationKind.NeedsApproval, ObserveTrustWait(policy)!.Kind);
        Assert.Null(policy.ObserveBackgroundSession("s5", "Budget", isRunning: true));
        Assert.Equal("Ru is waiting for you",
            policy.ObserveBackgroundSession("s5", "Budget", isRunning: false, wait: "user")!.Title);
    }

    [Fact]
    public void A_wait_already_pending_when_the_list_first_reports_a_session_stays_silent()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Null(policy.ObserveBackgroundSession("s1", "Build", isRunning: false, wait: "approval"));
        Assert.Null(policy.ObserveBackgroundSession("s1", "Build", isRunning: false, wait: "approval"));
    }

    [Fact]
    public void Long_titles_are_shortened_and_missing_ones_read_as_session()
    {
        var policy = new AgentNotificationPolicy();
        Assert.Equal("Session", policy.ObserveWait("s1", null, "ap_x", null)!.Body);
        var body = policy.ObserveWait("s1", new string('a', 200), "ap_y", null)!.Body;
        Assert.Equal(60, body.Length);
        Assert.EndsWith("…", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Shortened_titles_do_not_split_an_astral_character_at_the_cut()
    {
        var policy = new AgentNotificationPolicy();
        string title = new string('a', 58) + "\U0001F600" + "b";

        var notification = policy.ObserveWait("s1", title, "ap_astral", null);

        Assert.Equal(new string('a', 58) + "…", notification!.Body);
    }

    [Fact]
    public void Preferences_default_to_flash_and_sound_without_windows_notifications()
    {
        var path = Path.Combine(Path.GetTempPath(), "ru-notify-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new NotificationPreferenceStore(path);
            var defaults = store.Load();
            Assert.True(defaults.OnFinished && defaults.OnNeedsAttention && defaults.FlashTaskbar && defaults.PlaySound);
            Assert.False(defaults.ShowToast);

            Assert.True(store.TrySave(defaults with { PlaySound = false, ShowToast = true }));
            var loaded = store.Load();
            Assert.False(loaded.PlaySound);
            Assert.True(loaded.ShowToast);

            File.WriteAllText(path, "{not json");
            Assert.Equal(NotificationPreferences.Default, store.Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("completed", AgentNotificationKind.Finished)]
    [InlineData(null, AgentNotificationKind.Finished)]
    [InlineData("failed", AgentNotificationKind.Stopped)]
    [InlineData("interrupted", AgentNotificationKind.Stopped)]
    [InlineData("cancelled", null)]
    public void A_background_session_is_reported_by_how_its_run_ended(string? outcome, AgentNotificationKind? expected)
    {
        var policy = new AgentNotificationPolicy();
        policy.ObserveBackgroundSession("s1", "Title", isRunning: true);

        var notification = policy.ObserveBackgroundSession("s1", "Title", isRunning: false, outcome: outcome);

        Assert.Equal(expected, notification?.Kind);
    }

    private static AgentNotification? ObserveCycle(AgentNotificationPolicy policy, string id, string title)
    {
        policy.ObserveBackgroundSession(id, title, isRunning: true);
        return policy.ObserveBackgroundSession(id, title, isRunning: false);
    }

    private static AgentNotification? ObserveTrustWait(AgentNotificationPolicy policy)
    {
        policy.ObserveBackgroundSession("s9", "Trust", isRunning: true);
        return policy.ObserveBackgroundSession("s9", "Trust", isRunning: false, wait: "workspace_trust");
    }
}
