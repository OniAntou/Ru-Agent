using RuApp.Services;
using RuAgent.Protocol.Harness;
using Xunit;

namespace RuApp.Tests;

public sealed class ChatSubmissionPresenterTests
{
    [Fact]
    public async Task Run_selection_is_captured_before_delayed_session_admission()
    {
        var selection = new CreateRunProviderSelection("models.dev:openai", "model-a");
        var ensureSession = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? session = null;
        var submission = ChatSubmissionPresenter.CaptureRunSubmissionAsync(
            () => selection,
            () => ensureSession.Task,
            () => session!);

        selection = new CreateRunProviderSelection("models.dev:anthropic", "model-b");
        session = "session-created";
        ensureSession.SetResult();
        var captured = await submission;

        Assert.NotNull(captured);
        Assert.Equal("session-created", captured.SessionId);
        Assert.Equal(new CreateRunProviderSelection("models.dev:openai", "model-a"), captured.ProviderSelection);
    }

    [Fact]
    public async Task Missing_run_selection_does_not_start_session_admission()
    {
        bool ensured = false;

        var submission = await ChatSubmissionPresenter.CaptureRunSubmissionAsync(
            () => null,
            () => { ensured = true; return Task.CompletedTask; },
            () => "session");

        Assert.Null(submission);
        Assert.False(ensured);
    }

    [Fact]
    public async Task Draft_clears_when_the_Host_accepts_the_run_not_when_the_run_ends()
    {
        // B6: the send completes only when the run ends or parks. Clearing then left the
        // sent text in the box for the whole run, and Enter queued it again.
        var clears = 0;
        var runEnds = new TaskCompletionSource<bool>();
        Action? accept = null;

        var send = ChatSubmissionPresenter.SubmitAsync(
            onAccepted =>
            {
                accept = onAccepted;
                return runEnds.Task;
            },
            () => true,
            () => clears++);

        Assert.Equal(0, clears);
        Assert.NotNull(accept);
        accept();
        Assert.Equal(1, clears);
        Assert.False(send.IsCompleted);

        runEnds.SetResult(true);
        Assert.True(await send);
        Assert.Equal(1, clears);
    }

    [Fact]
    public async Task A_send_the_Host_never_accepts_keeps_the_draft()
    {
        // Declined Full Access, a run already in hand or a failed create never reach
        // acceptance, so the text stays where the user can send it again.
        var clears = 0;

        bool accepted = await ChatSubmissionPresenter.SubmitAsync(
            _ => Task.FromResult(false),
            () => true,
            () => clears++);

        Assert.False(accepted);
        Assert.Equal(0, clears);

        await Assert.ThrowsAsync<InvalidOperationException>(() => ChatSubmissionPresenter.SubmitAsync(
            _ => throw new InvalidOperationException("create failed"),
            () => true,
            () => clears++));
        Assert.Equal(0, clears);
    }

    [Fact]
    public async Task Text_typed_before_acceptance_survives_it()
    {
        var clears = 0;
        bool composerStillHoldsWhatWasSent = true;

        bool accepted = await ChatSubmissionPresenter.SubmitAsync(
            onAccepted =>
            {
                composerStillHoldsWhatWasSent = false;
                onAccepted();
                return Task.FromResult(true);
            },
            () => composerStillHoldsWhatWasSent,
            () => clears++);

        Assert.True(accepted);
        Assert.Equal(0, clears);
    }

    [Fact]
    public async Task A_recovery_retry_that_accepts_again_clears_only_once()
    {
        var clears = 0;

        await ChatSubmissionPresenter.SubmitAsync(
            onAccepted =>
            {
                onAccepted();
                onAccepted();
                return Task.FromResult(true);
            },
            () => true,
            () => clears++);

        Assert.Equal(1, clears);
    }

    [Fact]
    public async Task Session_identity_is_captured_after_a_fresh_session_is_ensured()
    {
        string session = "before";

        var captured = await ChatSubmissionPresenter.CaptureRunSubmissionAsync(
            () => new CreateRunProviderSelection("models.dev:openai", "gpt-test"),
            () => { session = "created"; return Task.CompletedTask; },
            () => session);

        Assert.Equal("created", captured?.SessionId);
        Assert.Equal(new CreateRunProviderSelection("models.dev:openai", "gpt-test"), captured?.ProviderSelection);
    }

    [Fact]
    public async Task Stop_cancellation_after_delayed_session_admission_prevents_a_submission_snapshot()
    {
        using var cancellation = new CancellationTokenSource();
        var admission = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var submission = ChatSubmissionPresenter.CaptureRunSubmissionAsync(
            () => new CreateRunProviderSelection("models.dev:openai", "gpt-test"),
            () => admission.Task,
            () => "created-session",
            cancellationToken: cancellation.Token);

        cancellation.Cancel();
        admission.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => submission);
    }

    [Fact]
    public async Task Late_session_creation_cannot_own_a_newer_session_open_generation()
    {
        string session = "created-session";
        long generation = 4;
        var captured = await ChatSubmissionPresenter.CaptureRunSubmissionAsync(
            () => new CreateRunProviderSelection("models.dev:openai", "gpt-test"),
            () => Task.CompletedTask,
            () => session,
            () => generation);

        generation++;
        Assert.False(ChatSubmissionPresenter.OwnsAdmission(captured!, () => session, () => generation));

        generation--;
        session = "opened-session";
        generation++;

        Assert.NotNull(captured);
        Assert.False(ChatSubmissionPresenter.OwnsAdmission(captured, () => session, () => generation));
    }

    [Fact]
    public void A_recovery_rebinds_the_accepted_draft_to_the_recovered_session()
    {
        // ChatView is a WinUI view the test host cannot construct. The stale-session
        // defect lived in the closure the send path built: submittedSessionId stayed on
        // the replaced session while recovery activated a new one, so the acceptance
        // guard denied the clear. Pin the rebinding hand-off and leave the guard's
        // behavior to the SubmissionDraft tests.
        string code = GuiSource.ViewText("ChatView");
        string send = GuiSource.MethodBody(code, "SendCurrentMessageAsync");
        string turn = GuiSource.MethodBody(code, "SendAgentTurnAsync");

        Assert.Contains("new ChatSubmissionPresenter.SubmissionDraft(", send, StringComparison.Ordinal);
        Assert.Contains("onSessionRecovered:", send, StringComparison.Ordinal);
        Assert.Contains("draft.RebindSession", send, StringComparison.Ordinal);
        Assert.Contains("onSessionRecovered?.Invoke(recoveredSessionId)", turn, StringComparison.Ordinal);
        Assert.Contains("Composer.ClearAfterSend(submittedSessionId, snapshot)", send, StringComparison.Ordinal);
    }

    [Fact]
    public void Recovered_session_acceptance_clears_the_draft_bound_to_the_recovered_session()
    {
        string active = "stale-session";
        string submitted = "stale-session";
        string? cleared = null;
        var draft = new ChatSubmissionPresenter.SubmissionDraft(
            submitted,
            () => true,
            () => active,
            () => true,
            sessionId => cleared = submitted,
            sessionId => submitted = sessionId);

        // Recovery activates the replacement session before the retried create accepts.
        active = "recovered-session";
        draft.RebindSession(active);

        Assert.Equal("recovered-session", draft.SessionId);
        Assert.Equal("recovered-session", submitted);
        Assert.True(draft.TryAccept());
        Assert.Equal("recovered-session", cleared);
        Assert.False(draft.TryAccept());
    }

    [Fact]
    public void Acceptance_refuses_the_clear_when_the_view_moved_off_the_recovered_session()
    {
        string active = "stale-session";
        int clears = 0;
        var draft = new ChatSubmissionPresenter.SubmissionDraft(
            "stale-session",
            () => true,
            () => active,
            () => true,
            _ => clears++);

        active = "recovered-session";
        draft.RebindSession(active);
        active = "other-session";

        Assert.False(draft.TryAccept());
        Assert.Equal(0, clears);
    }

    [Fact]
    public void Acceptance_refuses_the_clear_for_changed_content_or_a_stale_turn()
    {
        string active = "stale-session";
        bool turnCurrent = true;
        bool composerUnchanged = true;
        int clears = 0;
        var draft = new ChatSubmissionPresenter.SubmissionDraft(
            active,
            () => turnCurrent,
            () => active,
            () => composerUnchanged,
            _ => clears++);

        composerUnchanged = false;
        Assert.False(draft.TryAccept());
        Assert.Equal(0, clears);

        var staleTurn = new ChatSubmissionPresenter.SubmissionDraft(
            active,
            () => turnCurrent,
            () => active,
            () => true,
            _ => clears++);
        turnCurrent = false;
        Assert.False(staleTurn.TryAccept());
        Assert.Equal(0, clears);
    }

    [Fact]
    public async Task Acceptance_runs_at_most_once_and_rebinds_do_not_move_an_accepted_draft()
    {
        string active = "stale-session";
        string? cleared = null;
        int rebounds = 0;
        var draft = new ChatSubmissionPresenter.SubmissionDraft(
            active,
            () => true,
            () => active,
            () => true,
            sessionId => cleared = sessionId,
            _ => rebounds++);

        active = "recovered-session";
        draft.RebindSession(active);
        Assert.True(draft.TryAccept());
        Assert.Equal("recovered-session", cleared);

        draft.RebindSession("other-session");
        Assert.Equal("recovered-session", draft.SessionId);
        Assert.Equal(1, rebounds);
        Assert.False(draft.TryAccept());

        int acceptCalls = 0;
        bool accepted = await RunSubmissionAsync(
            onAccepted => { onAccepted(); onAccepted(); return Task.FromResult(true); },
            () => { acceptCalls++; return true; });
        Assert.True(accepted);
        Assert.Equal(1, acceptCalls);
    }

    private static Task<bool> RunSubmissionAsync(Func<Action, Task<bool>> submit, Func<bool> accept) =>
        ChatSubmissionPresenter.SubmitAsync(submit, accept);
}
