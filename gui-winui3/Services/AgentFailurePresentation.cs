using RuAgent.Client;

namespace RuApp.Services;

internal static class AgentFailurePresentation
{
    /// <summary>
    /// Label on the button that opens the provider settings from a failure message.
    /// </summary>
    internal const string OpenProviderSettingsLabel = "Open provider settings";

    /// <summary>
    /// Action identifier carried by that button. Data rather than a method reference,
    /// so a message can describe what it offers without holding a view.
    /// </summary>
    internal const string OpenProviderSettingsAction = "open_provider_settings";

    /// <summary>
    /// Copy for codes whose desktop wording is pinned by tests and product copy.
    /// Everything else resolves from <see cref="AgentFailureCopy.Table"/> and is
    /// composed into one line. These stay outside the shared table only because
    /// the desktop sentence differs from the shared terminal wording; the code
    /// set itself is checked against the table by the parity test.
    /// </summary>
    private static readonly Dictionary<string, string> DesktopOverrides = new(StringComparer.Ordinal)
    {
        ["provider_rate_limited"] = "Model is rate-limited. Please select another model and try again.",
        ["workspace_busy"] = "Coding Agent is already running. Please complete or stop the current turn first.",
        ["repeated_tool_call"] = "Ru repeated the same action instead of answering, so the run was stopped. Please rephrase your request and send it again.",
        ["invalid_selection"] = "Ru produced an action the host could not run, so the run was stopped. Please rephrase your request and send it again.",
        // The runner rejected the assembled request before the provider was
        // called (a malformed history or a bad image payload), so the model
        // never saw the turn: retrying the same turn can repeat it.
        ["invalid_request"] = "Ru could not assemble the model request, so the run was stopped. Please send the request again — if it keeps happening, start a new chat.",
        ["empty_model_reply"] = "The model returned an empty reply. Please try again, or select another model.",
        // Historical code: the model worker used to be its own process, and the
        // run could not reach it. Nothing about the request was wrong, so the copy
        // asks for a retry instead of a rephrase — and it says the code out loud,
        // because the raw token used to reach the reader unchanged and read like a
        // bug in whatever they had just done.
        ["worker_unavailable"] = "Ru could not reach the model backend, so the turn did not start (worker_unavailable). Send the message again — if it keeps happening, restart Ru.",
    };

    /// <summary>The codes the desktop surface renders with copy of its own; kept for the parity test.</summary>
    internal static IReadOnlyCollection<string> OverrideCodes => DesktopOverrides.Keys;

    internal static bool ShouldKeepVisible(string? runStatus, string? safeStatus) =>
        string.Equals(runStatus, "failed", StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(Render(safeStatus));

    /// <summary>
    /// Keeps terminal failure visible above the composer. The transcript does
    /// not render a terminal summary card, and completed thinking rows alone
    /// cannot explain why no answer arrived.
    /// </summary>
    internal static string InlineFailureStatus(
        string? runStatus,
        string? failureReason,
        bool isRunning,
        bool hasRenderedReply,
        string? failureSite = null)
        => WithFailureSite(Render(failureReason), failureSite);

    /// <summary>
    /// The run's terminal state carries the throwing type and method, so a failure the
    /// copy can only describe by code still says where it happened. The mapped sentence
    /// stays first; the site is a bounded suffix.
    /// </summary>
    internal static string WithFailureSite(string copy, string? failureSite)
    {
        if (string.IsNullOrWhiteSpace(copy) || string.IsNullOrWhiteSpace(failureSite))
        {
            return copy;
        }

        string site = failureSite.Trim();
        if (site.Length > 96)
        {
            site = site[..96] + "…";
        }

        return $"{copy} (at {site})";
    }

    internal static string Render(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)
            || string.Equals(status.Trim(), "Run ended.", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        string trimmed = status.Trim();
        if (DesktopOverrides.TryGetValue(trimmed, out var pinned))
        {
            return pinned;
        }

        if (AgentFailureCopy.TryGet(trimmed, out var copy))
        {
            return ComposeSingleLine(copy);
        }

        if (trimmed.StartsWith("Error", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Exception", StringComparison.OrdinalIgnoreCase))
        {
            return "Coding Agent encountered an error. Open Tools → Activity Log to check status.";
        }

        return Bound(trimmed.Replace('\r', ' ').Replace('\n', ' ').Trim());
    }

    /// <summary>
    /// Renders the shared title/cause/fix copy as the desktop one-liner: the
    /// failure title followed by the actionable fix. The cause line stays in the
    /// terminal card, where the three-line shape has room for it.
    /// </summary>
    private static string ComposeSingleLine(FailureCopy copy)
    {
        string title = copy.Title.Trim();
        string fix = copy.Fix.Trim();
        string sentence = fix.Length == 0
            ? title
            : char.IsLetter(fix[0])
                ? char.ToUpperInvariant(fix[0]) + fix[1..]
                : fix;

        string composed = title.Length == 0 ? sentence : $"{title}. {sentence}";
        composed = composed.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (composed.Length > 0
            && !composed.EndsWith('.')
            && !composed.EndsWith('!')
            && !composed.EndsWith('?'))
        {
            composed += ".";
        }

        return Bound(composed);
    }

    private static string Bound(string text) =>
        text.Length <= 256 ? text : text[..256] + "…";

    /// <summary>
    /// Copy for a failure that stopped the turn before a run existed: the host
    /// rejected the request, so there is no durable run error code to render and the
    /// API error is all the user has.
    ///
    /// The table lives here with the rest of the code-to-copy mapping instead of
    /// inline in the view, so every branch is asserted rather than read.
    /// </summary>
    internal static string RenderStartFailure(string? errorCode, string? message, string? blockingRunId = null, string? blockingStatus = null)
    {
        // The API client carries a failed response body as the exception message,
        // so a JSON envelope must never reach the status line: read its message, or
        // drop it.
        string code = ReadableMessage(errorCode) ?? string.Empty;
        string? detail = ReadableMessage(message);
        if (code.Length == 0)
        {
            return "Coding Agent could not start. Open Tools → Activity Log to check.";
        }

        if (string.Equals(code, "workspace_busy", StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(blockingRunId))
        {
            var status = string.IsNullOrWhiteSpace(blockingStatus) ? "active" : blockingStatus.Trim();
            string runId = blockingRunId.Trim();
            return $"Run {runId} ({status}) still owns this session. Answer its pending prompt, or cancel it and try again.";
        }

        switch (code)
        {
            case "invalid_workspace":
                return "Invalid or non-existent workspace folder.";
            case "workspace_busy":
                return "This session already has an active Agent run. Wait for it to finish, or cancel it and try again.";
            case "preset_mismatch":
            case "preset_version_conflict":
                return "Permission preset has changed. Please select a preset and try again.";
            case "session_create_failed":
                return "Failed to create a session for Coding Agent. Check backend and try again.";
            case "session_not_found":
            case "invalid_session_id":
                return "Chat session is no longer valid. Send a message to create a new session.";
            case "unauthorized":
                return "Agent session credentials are no longer valid. Please restart backend.";
            case "agent_store_unavailable":
            case "harness_store_unavailable":
                return "Agent database is temporarily unavailable. Check permissions or restart.";
            case "scratch_workspace_unavailable":
                // The Host names the cause in bounded copy (a link, a lost marker,
                // permissions), which is the part a user can act on.
                return detail
                    ?? "Ru could not prepare a workspace for this chat. Send the message again; if it repeats, restart Ru and check the logs.";
        }

        // An unmapped code still names itself: it is the only handle support has.
        // The server message is only repeated when it adds something the code does
        // not already say.
        bool messageAddsDetail = !string.IsNullOrWhiteSpace(detail)
            && !string.Equals(detail, code, StringComparison.OrdinalIgnoreCase);

        return messageAddsDetail
            ? $"Coding Agent could not start ({code}: {detail}). Open Tools → Activity Log to check."
            : $"Coding Agent could not start ({code}). Open Tools → Activity Log to check.";
    }

    /// <summary>
    /// Status while a create's outcome is unknown. The last response the Host named
    /// is the only handle a report has, so it survives into a later reconciliation
    /// failure instead of being dropped there.
    /// </summary>
    internal static string RenderCreateOutcomeUnknownStatus(string? lastResponse, string next = "cancel the unknown turn")
    {
        string? code = ReadableMessage(lastResponse);
        bool namesItself = code is not null
            && !string.Equals(code, "agent_create_outcome_unknown", StringComparison.Ordinal);

        return namesItself
            ? $"Create outcome unknown: agent_create_outcome_unknown (last response: {code}). Use Stop to {next}."
            : $"Create outcome unknown: agent_create_outcome_unknown. Use Stop to {next}.";
    }

    /// <summary>
    /// The exception message is often a raw response body. JSON is not copy: this
    /// keeps a plain message as-is, extracts the envelope's own message, and drops
    /// a body that has nothing readable in it.
    /// </summary>
    private static string? ReadableMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        string trimmed = message.Trim();
        if (trimmed[0] != '{')
        {
            return trimmed;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(trimmed);
            if (document.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && document.RootElement.TryGetProperty("message", out var inner)
                && inner.ValueKind == System.Text.Json.JsonValueKind.String
                && inner.GetString() is { Length: > 0 } text
                && text.Trim().Length > 0)
            {
                return text.Trim();
            }
        }
        catch (System.Text.Json.JsonException)
        {
        }

        return null;
    }
}
