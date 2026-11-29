using RuAgent.Client;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class AgentFailurePresentationTests
{
    [Fact]
    public void Provider_rate_limit_remains_visible_with_actionable_copy()
    {
        Assert.True(AgentFailurePresentation.ShouldKeepVisible(
            "failed",
            "provider_rate_limited"));
        Assert.Equal(
            "Model is rate-limited. Please select another model and try again.",
            AgentFailurePresentation.Render("provider_rate_limited"));
    }

    [Fact]
    public void Successful_terminal_run_does_not_keep_the_status_panel_visible()
    {
        Assert.False(AgentFailurePresentation.ShouldKeepVisible("completed", string.Empty));
    }

    [Fact]
    public void Repeated_tool_call_stays_visible_with_guidance_copy()
    {
        Assert.True(AgentFailurePresentation.ShouldKeepVisible(
            "failed",
            "repeated_tool_call"));
        Assert.Equal(
            "Ru repeated the same action instead of answering, so the run was stopped. Please rephrase your request and send it again.",
            AgentFailurePresentation.Render("repeated_tool_call"));
    }

    [Fact]
    public void Empty_model_reply_stays_visible_with_guidance_copy()
    {
        Assert.True(AgentFailurePresentation.ShouldKeepVisible(
            "failed",
            "empty_model_reply"));
        Assert.Equal(
            "The model returned an empty reply. Please try again, or select another model.",
            AgentFailurePresentation.Render("empty_model_reply"));
    }

    [Fact]
    public void Invalid_selection_stays_visible_with_guidance_copy()
    {
        Assert.True(AgentFailurePresentation.ShouldKeepVisible(
            "failed",
            "invalid_selection"));
        Assert.Equal(
            "Ru produced an action the host could not run, so the run was stopped. Please rephrase your request and send it again.",
            AgentFailurePresentation.Render("invalid_selection"));
    }

    [Fact]
    public void Invalid_request_stays_visible_with_guidance_copy()
    {
        // The runner rejected the assembled request before dispatch; the raw code
        // must not reach the reader, and the copy must say the turn can be retried.
        Assert.True(AgentFailurePresentation.ShouldKeepVisible(
            "failed",
            "invalid_request"));
        Assert.Equal(
            "Ru could not assemble the model request, so the run was stopped. Please send the request again — if it keeps happening, start a new chat.",
            AgentFailurePresentation.Render("invalid_request"));
    }

    [Fact]
    public void Reconciliation_required_renders_recovery_copy_instead_of_the_raw_code()
    {
        // The status bar must explain why the agent stopped and what the user can
        // do, not leak the internal wire token.
        string rendered = AgentFailurePresentation.Render("reconciliation_required");

        Assert.NotEqual("reconciliation_required", rendered);
        Assert.Contains("Send a new message", rendered, StringComparison.Ordinal);
        Assert.Equal(
            rendered,
            AgentFailurePresentation.InlineFailureStatus(
                "reconciliation_required",
                "reconciliation_required",
                isRunning: true,
                hasRenderedReply: false));
    }

    [Fact]
    public void Worker_unavailable_explains_the_worker_instead_of_leaking_the_code_alone()
    {
        // Historical code: the model worker used to be its own process and could be missing
        // before any step runs. The copy still names the piece that was unreachable and that
        // a retry is the move, and it keeps the code in the sentence because the raw token
        // used to reach the reader and read like a fault in whatever they had just done.
        string rendered = AgentFailurePresentation.Render("worker_unavailable");

        Assert.NotEqual("worker_unavailable", rendered);
        Assert.Contains("worker_unavailable", rendered, StringComparison.Ordinal);
        Assert.Contains("again", rendered, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("process_timed_out", "Command timed out. Raise the timeout or split the command, then retry.")]
    [InlineData("policy_denied", "Blocked by policy. Switch preset or rephrase the request, then retry.")]
    [InlineData("context_limit_reached", "Context limit reached. Send a new message: the next run starts from a compact handoff of this one.")]
    [InlineData("workspace_changed", "Workspace changed. Re-read the file and retry the change.")]
    public void Newly_copied_codes_render_the_shared_copy_instead_of_the_raw_token(string code, string expected)
    {
        Assert.Equal(expected, AgentFailurePresentation.Render(code));
    }

    [Fact]
    public void Every_desktop_override_code_is_in_the_shared_table()
    {
        // Parity: the only codes the desktop still renders with copy of its own
        // must be the ones the shared table also knows, so neither surface can
        // drift into a code the other one would show raw.
        Assert.NotEmpty(AgentFailurePresentation.OverrideCodes);
        foreach (string code in AgentFailurePresentation.OverrideCodes)
        {
            Assert.True(AgentFailureCopy.TryGet(code, out _), code);
        }
    }

    [Fact]
    public void An_unknown_code_still_reaches_the_reader_unchanged()
    {
        Assert.Equal("some_future_code", AgentFailurePresentation.Render("some_future_code"));
    }

    [Fact]
    public void Failed_run_with_a_rendered_reply_keeps_the_inline_failure_copy()
    {
        Assert.Equal(
            AgentFailurePresentation.Render("repeated_tool_call"),
            AgentFailurePresentation.InlineFailureStatus(
                "failed",
                "repeated_tool_call",
                isRunning: false,
                hasRenderedReply: true));
    }

    [Fact]
    public void Failed_run_without_a_rendered_reply_keeps_the_failure_visible()
    {
        Assert.Equal(
            AgentFailurePresentation.Render("repeated_tool_call"),
            AgentFailurePresentation.InlineFailureStatus(
                "failed",
                "repeated_tool_call",
                isRunning: false,
                hasRenderedReply: false));
    }

    [Fact]
    public void Running_failure_status_stays_visible_before_the_run_terminates()
    {
        Assert.Equal(
            AgentFailurePresentation.Render("repeated_tool_call"),
            AgentFailurePresentation.InlineFailureStatus(
                "failed",
                "repeated_tool_call",
                isRunning: true,
                hasRenderedReply: false));
    }

    [Fact]
    public void Successful_run_renders_no_inline_failure_copy()
    {
        Assert.Equal(
            string.Empty,
            AgentFailurePresentation.InlineFailureStatus(
                "completed",
                "Run ended.",
                isRunning: false,
                hasRenderedReply: true));
    }

    [Theory]
    [InlineData("invalid_workspace", "Invalid or non-existent workspace folder.")]
    [InlineData("workspace_busy", "This session already has an active Agent run. Wait for it to finish, or cancel it and try again.")]
    [InlineData("preset_mismatch", "Permission preset has changed. Please select a preset and try again.")]
    [InlineData("preset_version_conflict", "Permission preset has changed. Please select a preset and try again.")]
    [InlineData("session_create_failed", "Failed to create a session for Coding Agent. Check backend and try again.")]
    [InlineData("session_not_found", "Chat session is no longer valid. Send a message to create a new session.")]
    [InlineData("invalid_session_id", "Chat session is no longer valid. Send a message to create a new session.")]
    [InlineData("unauthorized", "Agent session credentials are no longer valid. Please restart backend.")]
    [InlineData("agent_store_unavailable", "Agent database is temporarily unavailable. Check permissions or restart.")]
    [InlineData("harness_store_unavailable", "Agent database is temporarily unavailable. Check permissions or restart.")]
    public void Every_known_start_failure_has_its_own_sentence(string code, string expected)
    {
        Assert.Equal(expected, AgentFailurePresentation.RenderStartFailure(code, message: null));
    }

    [Fact]
    public void A_busy_session_names_the_blocking_run_when_the_server_sends_it()
    {
        string rendered = AgentFailurePresentation.RenderStartFailure(
            "workspace_busy", message: "Workspace busy.", blockingRunId: "run_abc", blockingStatus: "waiting_approval");

        Assert.Contains("run_abc", rendered, StringComparison.Ordinal);
        Assert.Contains("waiting_approval", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void A_busy_session_waiting_user_points_at_its_prompt()
    {
        string rendered = AgentFailurePresentation.RenderStartFailure(
            "workspace_busy",
            message: null,
            blockingRunId: "run_abc",
            blockingStatus: "waiting_user");

        Assert.Equal(
            "Run run_abc (waiting_user) still owns this session. Answer its pending prompt, or cancel it and try again.",
            rendered);
    }

    [Fact]
    public void A_busy_session_without_a_run_id_keeps_the_generic_sentence()
    {
        string rendered = AgentFailurePresentation.RenderStartFailure("workspace_busy", message: null);

        Assert.Equal("This session already has an active Agent run. Wait for it to finish, or cancel it and try again.", rendered);
    }

    [Fact]
    public void An_unknown_start_failure_still_names_its_code()
    {
        // The code is the only handle support has; it must survive into the copy.
        string rendered = AgentFailurePresentation.RenderStartFailure("some_new_code", message: null);

        Assert.Contains("some_new_code", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void A_server_message_is_repeated_only_when_it_adds_something()
    {
        // Repeating the code as the message would read as a stutter.
        string stuttered = AgentFailurePresentation.RenderStartFailure(
            "some_new_code",
            message: "some_new_code");
        Assert.DoesNotContain("some_new_code: some_new_code", stuttered, StringComparison.Ordinal);

        string detailed = AgentFailurePresentation.RenderStartFailure(
            "some_new_code",
            message: "the disk is full");
        Assert.Contains("the disk is full", detailed, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scratch_workspace_failure_shows_the_hosts_actionable_sentence()
    {
        string copy = "Ru can no longer confirm that this chat owns its workspace folder, because its .ru-scratch.json marker was changed outside Ru. Rename or delete that folder and send again.";

        string rendered = AgentFailurePresentation.RenderStartFailure("scratch_workspace_unavailable", copy);

        Assert.Equal(copy, rendered);
    }

    [Fact]
    public void A_scratch_workspace_failure_without_a_message_still_says_what_to_do()
    {
        string rendered = AgentFailurePresentation.RenderStartFailure("scratch_workspace_unavailable", message: null);

        Assert.Contains("send the message again", rendered, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_json_response_body_never_reaches_the_status_line()
    {
        // The API client carries the failed response body as the exception message;
        // the raw envelope reported in the field was exactly this shape.
        const string body = "{\"error_code\":\"scratch_workspace_unavailable\",\"message\":\"Ru could not prepare a workspace for this chat.\"}";

        string rendered = AgentFailurePresentation.RenderStartFailure("scratch_workspace_unavailable", body);

        Assert.Equal("Ru could not prepare a workspace for this chat.", rendered);
        Assert.DoesNotContain("{", rendered, StringComparison.Ordinal);

        // A body with nothing readable in it adds nothing instead of leaking JSON.
        string opaque = AgentFailurePresentation.RenderStartFailure(
            "some_new_code", "{\"error_code\":\"some_new_code\"}");
        Assert.DoesNotContain("{", opaque, StringComparison.Ordinal);
        Assert.Contains("some_new_code", opaque, StringComparison.Ordinal);
    }

    [Fact]
    public void A_create_with_unknown_outcome_keeps_the_last_named_response()
    {
        // The tester's session reported only "agent_create_outcome_unknown": the
        // code of the response that refused the create had been dropped by the
        // time the cancellation failed.
        string status = AgentFailurePresentation.RenderCreateOutcomeUnknownStatus(
            "scratch_workspace_unavailable", "retry the cancellation");

        Assert.Contains("scratch_workspace_unavailable", status, StringComparison.Ordinal);
        Assert.Contains("retry the cancellation", status, StringComparison.Ordinal);
        Assert.DoesNotContain("(last response: agent_create_outcome_unknown)", status, StringComparison.Ordinal);
    }

    [Fact]
    public void A_create_with_no_named_response_still_says_what_to_do()
    {
        string status = AgentFailurePresentation.RenderCreateOutcomeUnknownStatus(null);

        Assert.Contains("Use Stop to cancel the unknown turn.", status, StringComparison.Ordinal);
        Assert.DoesNotContain("last response", status, StringComparison.Ordinal);
        Assert.DoesNotContain("Reconcile", status, StringComparison.Ordinal);

        // The synthetic wrapper code adds nothing a user can act on.
        string wrapped = AgentFailurePresentation.RenderCreateOutcomeUnknownStatus("agent_create_outcome_unknown");
        Assert.DoesNotContain("last response", wrapped, StringComparison.Ordinal);
    }

    [Fact]
    public void A_start_failure_without_a_code_still_says_something_actionable()
    {
        string rendered = AgentFailurePresentation.RenderStartFailure(errorCode: null, message: null);

        Assert.False(string.IsNullOrWhiteSpace(rendered));
        Assert.Contains("Activity Log", rendered, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "  ")]
    public void A_blank_start_failure_never_renders_an_empty_status(string? code, string? message)
    {
        Assert.False(string.IsNullOrWhiteSpace(AgentFailurePresentation.RenderStartFailure(code, message)));
    }
}
