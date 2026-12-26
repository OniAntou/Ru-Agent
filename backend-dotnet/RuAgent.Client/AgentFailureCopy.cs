using System.Diagnostics.CodeAnalysis;

namespace RuAgent.Client;

/// <summary>One cataloged failure: title, cause and fix for a bounded error-code family.</summary>
public sealed record FailureCopy(string Title, string Cause, string Fix);

/// <summary>
/// The single source of user-facing failure copy shared by every surface. Every
/// bounded error code the Host, the Broker or the RPC bridge can end a turn with
/// maps to a title, a cause and an actionable fix. Aliases (the same failure under
/// more than one wire code) map to the same copy. Codes outside the table still
/// name themselves on the surface that renders them instead of disappearing.
/// </summary>
public static class AgentFailureCopy
{
    /// <summary>
    /// Every cataloged code, keyed by its exact wire token. The table is
    /// dependency-free so both the terminal and the desktop client can resolve
    /// from it.
    /// </summary>
    public static IReadOnlyDictionary<string, FailureCopy> Table { get; } = BuildTable();

    /// <summary>Resolves a wire code to its cataloged copy; blank and unknown codes return false.</summary>
    public static bool TryGet(string? code, [NotNullWhen(true)] out FailureCopy? copy)
    {
        var key = (code ?? string.Empty).Trim();
        if (key.Length == 0)
        {
            copy = null;
            return false;
        }

        return Table.TryGetValue(key, out copy);
    }

    private static Dictionary<string, FailureCopy> BuildTable()
    {
        var table = new Dictionary<string, FailureCopy>(StringComparer.Ordinal);

        // Provider credentials and reachability.
        Add(table, ["provider_auth_failed", "auth_failed", "unauthorized"],
            "Provider rejected the credentials",
            "the provider refused the API key",
            "provider rejected the credentials · verify the API key with /key, then retry");
        Add(table, ["provider_not_active"],
            "No provider credential",
            "this provider has no API key saved",
            "provider has no credential · sign in with /key <provider>, then retry");
        Add(table, ["provider_configuration_changed"],
            "Provider credentials changed",
            "the saved credential no longer matches",
            "provider credentials changed · re-enter the key with /key <provider>, then retry");
        Add(table, ["provider_auth"],
            "Provider rejected the credentials",
            "the provider refused the API key (account or permission issue)",
            "re-enter the key with /key, then retry");
        Add(table, ["forbidden"],
            "Provider refused the request",
            "the model name or key may be wrong",
            "provider refused the request · check the model name and key, then retry");
        Add(table, ["provider_payment_required"],
            "Provider payment required",
            "the provider requires payment or account credit",
            "check provider billing and credit, then retry");
        Add(table, ["http_error"],
            "Provider rejected the request",
            "the provider answered 4xx: unknown model, no access, or bad parameters",
            "check the model with /model, verify the key with /key, then retry");
        Add(table, ["redirect_rejected"],
            "Provider endpoint redirected the request",
            "the configured endpoint returned a redirect, which Ru stopped to protect the request data",
            "check the provider base URL and retry");
        Add(table, ["provider_server_error"],
            "Provider server error",
            "the provider failed on its side",
            "retry in a moment or switch model with /model");
        Add(table, ["provider_transport_error"],
            "Provider unreachable",
            "the provider could not be reached over the network",
            "check the network, then retry");
        Add(table, ["provider_bootstrap_failed"],
            "Provider setup failed",
            "the model backend could not start the provider session",
            "check the API key and model, then retry");
        Add(table, ["provider_bootstrap_invalid"],
            "Provider setup invalid",
            "the provider session data was rejected",
            "check the API key and model, then retry");

        // The ChatGPT plan signs in through the browser and has no API key (ADR 0060).
        Add(table, ["chatgpt_sign_in_required"],
            "ChatGPT sign-in needed",
            "the ChatGPT plan is signed out, or OpenAI ended the sign-in",
            "sign in again with /provider chatgpt (or Settings › Providers), then retry");
        Add(table, ["chatgpt_token_unavailable"],
            "ChatGPT sign-in unreachable",
            "OpenAI's sign-in service did not answer the token refresh",
            "retry in a moment; the ChatGPT sign-in itself is kept");
        Add(table, ["chatgpt_client_invalid"],
            "ChatGPT refused Ru's registration",
            "OpenAI no longer accepts the client id Ru registered",
            "sign in again with /provider chatgpt; Ru registers anew");
        Add(table, ["chatgpt_sign_in_rejected"],
            "ChatGPT refused the sign-in",
            "OpenAI refused the saved ChatGPT sign-in with a named error",
            "sign in again with /provider chatgpt, then retry");
        Add(table, ["chatgpt_plan_not_granted"],
            "ChatGPT plan not available to apps",
            "OpenAI did not let Ru use this account's plan (a Free plan, for example)",
            "sign in with a Plus or Pro account via /provider chatgpt, or choose an API key provider");
        Add(table, ["chatgpt_session_too_large"],
            "ChatGPT sign-in too large",
            "the refresh token does not fit Windows Credential Manager",
            "sign in again with /provider chatgpt; if it repeats, use an API key provider");

        // Provider rate limits and transport.
        Add(table, ["provider_quota_exhausted", "quota_exhausted"],
            "Provider quota exhausted",
            "the provider reported exhausted credit, spend or usage limits",
            "restore the provider's credit or quota before continuing; stop the parked run to abandon it");
        Add(table, ["provider_rate_limited", "rate_limited"],
            "Rate limited",
            "the provider returned HTTP 429 for this turn",
            "provider returned HTTP 429 · retry in a moment or switch model with /model; free models also have a daily limit");
        // A 429 on the catalog read is about listing models, not about this turn,
        // so it points at the model list rather than at the request that just ran.
        Add(table, ["catalog_rate_limited"],
            "Model list rate limited",
            "the provider returned HTTP 429 while listing models",
            "the provider limited how often its model list may be read · retry in a moment");
        // The catalog read answers 401/403 both when the key is wrong and when the
        // provider declines that one request, and a failed read stays reported while
        // the retry throttle holds. So this code is not proof the key is bad, and
        // saying it is sends the user to replace a key that was never the problem.
        Add(table, ["catalog_unauthorized"],
            "Provider refused the model list",
            "the key is missing, or the provider declined this one request for the model list",
            "check the key with /key; if it is set, the provider refused a single model-list read · retry in a moment");
        Add(table, ["provider_timeout", "timeout", "catalog_timeout", "transport_error"],
            "Provider timed out",
            "the upstream server may be overloaded",
            "provider timed out · the upstream server may be overloaded");
        Add(table, ["server_error", "malformed_payload"],
            "Provider error",
            "the provider returned an error",
            "provider returned an error · retry in a moment or switch model with /model");

        // Model catalog reachability and shape.
        // Distinct from catalog_http_error: nothing was reached, so the network is the
        // suspect. Merging the two told users to check connectivity for a provider
        // that had answered, just not with a model list.
        Add(table, ["catalog_unavailable"],
            "Model catalog unavailable",
            "the provider's model list could not be reached",
            "check the network or the provider's base URL, then retry");
        Add(table, ["catalog_http_error"],
            "Model list failed",
            "the provider answered an error while listing models",
            "the provider failed to list its models · retry in a moment");
        Add(table, ["catalog_malformed", "catalog_too_large", "catalog_configuration_error"],
            "Model catalog misconfigured",
            "the provider settings need attention",
            "provider catalog misconfigured · check the provider settings, then retry");

        // Model steps and replies.
        Add(table, ["response_too_large"],
            "Response too large",
            "the provider reply exceeded the size bound",
            "provider response exceeded the size bound · shorten the prompt or attachments, then retry");
        Add(table, ["vision_unsupported"],
            "Model has no vision",
            "this model cannot read images",
            "model does not support images · switch to a vision model with /model");
        Add(table, ["provider_web_search_unavailable"],
            "Provider web search unavailable",
            "the provider refused its hosted web search for this model or account",
            "turn it on for the organization, pick another model, or set provider_web_search_enabled to false");
        Add(table, ["model_tools_unsupported"],
            "Model cannot use tools",
            "this model or its server does not accept tool calls, which Ru needs",
            "pick a model that supports tool calling, or enable tool calling on the server");
        // Split out of http_error: the provider's 400 named the parameter it refused,
        // so the fix can point at that setting instead of at the model and the key.
        Add(table, ["reasoning_effort_unsupported"],
            "Reasoning effort refused",
            "the provider refused the reasoning effort chosen for this model",
            "pick a lower effort (high or medium) with /reasoning or the effort menu, then retry");
        Add(table, ["output_limit_rejected"],
            "Output limit refused",
            "the provider refused the maximum output tokens Ru sent for this model",
            "switch model with /model; the provider serves this model with a smaller output limit");
        Add(table, ["provider_insecure_endpoint"],
            "Key not sent over plain HTTP",
            "the endpoint uses http:// to another computer, so the key would travel unencrypted",
            "use an https:// URL, run the server on this computer, or remove the key");
        // Key saves: the Host checks a key with the provider before storing it, and a
        // refusal always leaves the saved key in place.
        Add(table, ["provider_key_rejected"],
            "Key refused",
            "the provider refused this key",
            "check the key and paste it again · the saved key is unchanged");
        Add(table, ["provider_key_unverified"],
            "Key not checked",
            "the provider could not be reached to check the key",
            "retry in a moment · the saved key is unchanged");
        Add(table, ["provider_key_malformed"],
            "Key not saved",
            "the key contains a line break or another control character",
            "copy the key again without line breaks");
        Add(table, ["provider_key_too_long"],
            "Key not saved",
            "the key is longer than Windows Credential Manager holds",
            "check that only the key was pasted");
        Add(table, ["provider_search_paused"],
            "Web search did not finish",
            "the provider paused its search turn too many times",
            "retry, or ask for a narrower search");
        Add(table, ["image_limit_exceeded"],
            "Too many images",
            $"a turn can carry at most {RuAgent.Protocol.Harness.AgentRunLimits.MaxImages} images",
            "remove images (Backspace on an empty prompt in the terminal), then retry");
        Add(table, ["image_too_large"],
            "Image too large",
            "one image or the whole turn exceeded the size bound",
            "images cap at 4MB each and 16MB per turn · resize or remove some");
        Add(table, ["invalid_image_mime"],
            "Unsupported image type",
            "images must be png, jpeg or webp",
            "convert the image to png/jpeg/webp, then attach it again");
        Add(table, ["invalid_image_base64"],
            "Corrupt image payload",
            "the image data could not be decoded",
            "attach the image again; if it keeps failing, re-save it as png/jpeg");
        Add(table, ["empty_model_reply"],
            "Empty model reply",
            "the model returned no text",
            "the model returned an empty reply · retry the turn or switch model with /model");
        Add(table, ["model_reported_blocker"],
            "Model reported a blocker",
            "the model ended its reply with [BLOCKED] instead of a completed result",
            "read the report, fix what blocks it, then send the request again");
        Add(table, ["model_content_filtered"],
            "Model reply filtered",
            "the provider filtered the model reply before it finished",
            "rephrase the request, or switch model with /model");
        Add(table, ["model_reply_error"],
            "Model reply failed",
            "the provider ended the reply with an error finish reason",
            "retry the turn or switch model with /model");
        Add(table, ["model_failed"],
            "Model step failed",
            "the model step failed before producing a reply",
            "retry the turn · run /model or check the API settings with /key");
        Add(table, ["model_timeout"],
            "Model timed out",
            "the model did not answer in time",
            "retry the turn or switch model with /model");
        Add(table, ["prompt_too_large"],
            "Prompt too large",
            "the composed prompt exceeded the size bound",
            "shorten the prompt or attachments, or compact the session");
        Add(table, ["invalid_prompt"],
            "Prompt rejected",
            "the prompt was empty, malformed or over the host's size bound",
            "shorten the prompt or its attachments, then retry");
        Add(table, ["model_unavailable"],
            "Model unavailable",
            "the provider does not serve this model id",
            "the provider 404s this model · pick another with /model (a ':free' suffix only exists where the provider lists it)");
        // Historical codes: the model worker no longer runs as its own
        // process, so the copy names the backend instead of a worker.
        Add(table, ["worker_unavailable", "worker_failed"],
            "Model backend unreachable",
            "the model backend could not be reached; nothing about the request was wrong",
            "send the message again — if it keeps happening, restart Ru");
        Add(table, ["provider_failed", "generation_failed", "drive_failed"],
            "Provider execution failed",
            "the model request failed before producing a reply",
            "provider execution failed · run /model or check the API settings");
        // Historical code: the model step no longer crosses a worker
        // protocol, so the copy names the backend instead of a worker.
        Add(table, ["protocol_failure"],
            "Model protocol failure",
            "the model backend exchanged a malformed message",
            "retry the turn; if it repeats, restart Ru");
        Add(table, ["runtime_drive_failed"],
            "Run driver failed",
            "the agent loop stopped on an internal error",
            "send the request again; if it repeats, restart Ru and check the logs");

        // Tool and model-step contract failures.
        Add(table, ["capability_unavailable"],
            "Capability unavailable",
            "the requested tool capability is not advertised",
            "rephrase your request and send it again");
        Add(table, ["repeated_tool_call"],
            "Repeated tool call",
            "the model repeated the same action instead of answering",
            "rephrase your request and send it again");
        Add(table, ["invalid_selection"],
            "Unrunnable model action",
            "the model produced an action the host could not run",
            "rephrase your request and send it again");
        Add(table, ["model_tool_call_invalid"],
            "Invalid model tool call",
            "the model produced a tool call the host could not run",
            "rephrase and retry; if the same model repeats this, switch model with /model");
        Add(table, ["model_tool_call_unavailable"],
            "Unavailable model tool call",
            "the model tried a tool that is not available",
            "rephrase your request and send it again");
        Add(table, ["prompt_contract_invalid"],
            "Prompt contract invalid",
            "the composed prompt failed validation",
            "retry the turn; if it repeats, restart Ru");
        Add(table, ["model_history_too_large"],
            "Conversation too large",
            "the conversation, with the model's reasoning, is larger than one request may carry",
            "start a fresh session, or continue in a new chat");
        Add(table, ["provider_continuation_invalid", "provider_continuation_missing"],
            "Reasoning history unavailable",
            "the model's saved reasoning for an earlier step could not be replayed",
            "retry the turn; if it repeats, start a fresh session");
        Add(table, ["invalid_request"],
            "Request rejected",
            "the host could not assemble the model request from this turn",
            "send the request again; if it repeats, start a fresh session");
        Add(table, ["unverified_after_tool_failure"],
            "Tool result unverified",
            "a tool failed and the run stopped before its result could be verified",
            "check the workspace, then send the request again");

        // Run lifecycle.
        Add(table, ["run_not_runnable"],
            "Run not runnable",
            "the run is no longer in a runnable state",
            "send the request again to start a fresh run");

        Add(table, ["run_not_parked"],
            "Run is not paused",
            "the run is not parked, so there is nothing to release",
            "send a new message, or check the run state first");
        Add(table, ["run_failed"],
            "Run failed",
            "the turn ended in failure",
            "retry the turn; run /status for details");
        Add(table, ["workspace_busy", "session_busy"],
            "Session busy",
            "another Agent run still owns this session",
            "release the blocking run with 'ru agent cancel <run-id>'");
        Add(table, ["reconciliation_required"],
            "Run paused for inspection",
            "the last action was interrupted so its result is unverified",
            "send a new message; the next run checks the workspace before acting");
        Add(table, ["reconcile_stale"],
            "Reconciliation outdated",
            "the workspace changed since the snapshot was taken",
            "re-run the reconcile step to get a fresh snapshot hash");
        Add(table, ["reconcile_failed"],
            "Reconciliation failed",
            "the reconcile step returned an error without a code",
            "run /status, then retry with a fresh reconcile");

        // Approvals.
        Add(table, ["approval_denied"],
            "Approval denied",
            "you denied that tool call, so it did not run",
            "the agent continues without it; tell it what to do instead");
        Add(table, ["approval_expired"],
            "Approval expired",
            "the approval expired before it was answered",
            "send the request again");
        Add(table, ["approval_stale"],
            "Approval already answered",
            "the approval was already used or replaced",
            "send the request again if the action is still needed");
        Add(table, ["approval_authorization_failed"],
            "Approval not authorized",
            "the approval was recorded but the execution authority did not authorize it",
            "answer the new approval request if Ru asks again; if it repeats, restart the backend");
        Add(table, ["broker_gateway_unavailable"],
            "Execution authority unavailable",
            "the request needs Ru's execution authority, which is not available",
            "restart Ru, then try again");

        // Budgets and context.
        Add(table, ["policy_denied"],
            "Blocked by policy",
            "the permission preset denied this tool call",
            "switch preset or rephrase the request, then retry");
        Add(table, ["tool_policy_unconfigured"],
            "Tool registration incomplete",
            "Ru advertised this tool but the execution authority has no policy identity for it",
            "report this product defect; retrying the same tool cannot succeed");
        Add(table, ["model_step_budget_exhausted"],
            "Model step budget used up",
            "the run reached its 128 model steps for this budget window",
            "send a new message to keep going in a fresh run");
        Add(table, ["tool_call_budget_exhausted"],
            "Tool call budget used up",
            "the run reached its 256 tool calls for this budget window",
            "send a new message to keep going in a fresh run");
        Add(table, ["context_limit_reached"],
            "Context limit reached",
            "the conversation is over the model's context window even after compaction",
            "send a new message: the next run starts from a compact handoff of this one");
        Add(table, ["commit_conflict"],
            "Run changed during the step",
            "another writer changed the run before this step could commit",
            "retry the step; the run was left unchanged");
        Add(table, ["run_commit_conflict"],
            "Run changed during a step",
            "another writer advanced the run before a step could record its result, after work had already started",
            "send a new message to continue in a fresh run: the new run carries this session's handoff");

        // Workspace, tool execution and recovery.
        Add(table, ["workspace_changed"],
            "Workspace changed",
            "the file changed on disk since it was read, so the write was refused",
            "re-read the file and retry the change");
        Add(table, ["process_timed_out"],
            "Command timed out",
            "the command ran past its timeout and was stopped",
            "raise the timeout or split the command, then retry");
        Add(table, ["git_timed_out"],
            "Git timed out",
            "a git command ran past its timeout and was stopped",
            "retry the git action, or run git in the terminal yourself");
        Add(table, ["invalid_terminal_write_set"],
            "Invalid terminal write set",
            "the tool call's declared write_set was rejected by the host",
            "send the request again; if it repeats, switch model with /model");
        Add(table, ["permission_profile_changed"],
            "Permission profile changed",
            "the run's saved permission profile no longer matches the current one",
            "send the request again to start a run under the current preset");
        Add(table, ["recovery_pre_dispatch"],
            "Run interrupted before any tool ran",
            "the host stopped before dispatching a tool, so nothing was changed",
            "send the request again");
        Add(table, ["recovery_read_only_incomplete"],
            "Read-only check incomplete",
            "the host stopped during a read-only step, so its result is unknown",
            "send the request again; no workspace change was left behind");
        Add(table, ["recovery_model_step_incomplete"],
            "Model reply interrupted",
            "the app stopped while the model was replying, so its answer was never saved",
            "send the request again");

        // Web tools.
        Add(table, ["web_response_too_large"],
            "Web response too large",
            "the fetched page exceeded the size the host will read",
            "retry with a smaller page or a different source");
        Add(table, ["web_search_parse_failed"],
            "Search reply unreadable",
            "the search provider returned a body the host could not parse",
            "retry the search; if it repeats, check the search endpoint setting");
        Add(table, ["web_redirect_limit"],
            "Too many redirects",
            "the page redirected more times than the host will follow",
            "retry with the final URL or a different source");
        Add(table, ["web_redirect_invalid"],
            "Invalid redirect",
            "the page redirected to a URL the host will not follow",
            "retry with a direct URL");
        Add(table, ["web_content_type_not_supported"],
            "Page type not supported",
            "the URL returned a content type that is not readable text",
            "fetch an HTML or text page instead");
        Add(table, ["web_json_invalid"],
            "Search reply not JSON",
            "the search endpoint returned a body that is not valid JSON",
            "check the search endpoint setting, then retry");
        Add(table, ["web_encoding_invalid"],
            "Page encoding invalid",
            "the page bytes are not valid text in the declared encoding",
            "retry with a different source");
        Add(table, ["web_uri_not_allowed"],
            "URL not allowed",
            "the URL is outside the host's web policy",
            "use an allowed http or https URL, then retry");
        Add(table, ["web_private_host"],
            "Private host blocked",
            "the URL points at a private or local address, which the web policy blocks",
            "use a public host, then retry");
        Add(table, ["web_connect_failed"],
            "Web connection failed",
            "the host could not be reached",
            "check the network or the URL, then retry");
        Add(table, ["web_disabled"],
            "Web access disabled",
            "web search and fetch are disabled in the settings",
            "enable web access, then retry");
        Add(table, ["web_uri_invalid"],
            "Invalid URL",
            "the URL could not be parsed",
            "fix the URL, then retry");
        Add(table, ["web_search_endpoint_not_allowed"],
            "Search endpoint not allowed",
            "the configured search endpoint is not in the allowed list",
            "check the search endpoint setting, then retry");

        // Stores, sessions, presets and commands.
        Add(table, ["tool_failed"],
            "Tool failed",
            "a tool call returned a failure",
            "fetch the tool output with 'agent output <run-id> <payload-id>' and retry");
        Add(table, ["harness_store_unavailable", "agent_store_unavailable"],
            "Agent database unavailable",
            "the local database is locked or unavailable",
            "check permissions or restart Ru");
        Add(table, ["policy_snapshot_unavailable"],
            "Policy unavailable",
            "the permission snapshot could not be loaded",
            "policy snapshot unavailable · restart the backend, then retry");
        Add(table, ["workspace_membership_expired"],
            "Workspace lease expired",
            "the workspace lease expired mid-turn",
            "the workspace lease expired · retry the turn");
        Add(table, ["session_create_failed"],
            "Session creation failed",
            "the host could not create a chat session",
            "check the backend is running and try again");
        Add(table, ["session_not_found", "invalid_session_id"],
            "Session expired",
            "the chat session is no longer valid",
            "send a message to create a new session");
        Add(table, ["invalid_workspace"],
            "Invalid workspace",
            "the workspace folder is invalid or missing",
            "open a valid project folder and try again");
        Add(table, ["invalid_preset"],
            "Invalid preset",
            "the preset must be plan, standard, or full_access",
            "pick a valid preset, then retry");
        Add(table, ["preset_mismatch", "preset_version_conflict"],
            "Preset changed",
            "the permission preset changed mid-run",
            "select a preset and try again");
        Add(table, ["compact_failed"],
            "Compaction failed",
            "the context compaction step failed",
            "retry; if it repeats, start a fresh session");
        Add(table, ["command_invalid", "command_unknown"],
            "Unknown command",
            "that slash command was not recognized",
            "type /help for the command list");

        // Client/backend protocol and frame bounds.
        Add(table, ["trust_failed"],
            "Workspace trust failed",
            "the trust challenge was missing, already resolved, or did not match",
            "send the request again and answer the workspace trust prompt");
        Add(table, ["full_access_confirmation_required"],
            "Full access needs confirmation",
            "the full_access preset requires an explicit confirmation",
            "re-run with --confirm-full-access, or pick another preset");
        Add(table, ["output_frame_exceeds_limit"],
            "Output too large to stream",
            "the payload exceeded the 1 MiB RPC frame cap",
            "fetch the output with the CLI 'agent output' command");
        Add(table, ["unsupported_protocol"],
            "Protocol mismatch",
            "the client and backend speak different bridge protocol versions",
            "update Ru so both sides match, then retry");
        Add(table, ["unsupported_protocol_version"],
            "Protocol version unsupported",
            "the event stream uses a protocol version this build does not understand",
            "update Ru, then retry");

        // Context compaction and checkpoints.
        Add(table, ["checkpoint_incomplete"],
            "Context summary cut short",
            "the model's checkpoint hit its output limit while compacting the conversation",
            "retry the turn · if it repeats, start a fresh session or switch model with /model");
        Add(table, ["checkpoint_timeout", "checkpoint_provider_transient", "checkpoint_provider_failed"],
            "Context checkpoint failed",
            "the model could not summarize the conversation for compaction",
            "retry the turn · if it repeats, start a fresh session");
        Add(table, ["checkpoint_invalid", "checkpoint_input_invalid", "checkpoint_receipt_invalid"],
            "Context checkpoint invalid",
            "the compaction summary could not be validated",
            "retry the turn · if it repeats, start a fresh session and check the logs");
        Add(table, ["checkpoint_context_overflow", "checkpoint_input_too_large"],
            "Context checkpoint too large",
            "the conversation span could not fit the model's window for summarization",
            "retry the turn · if it repeats, start a fresh session or switch to a model with a larger window");
        Add(table, ["checkpoint_tool_rejected"],
            "Checkpoint requested a tool",
            "the summarizer tried to call a tool instead of returning a summary",
            "retry the turn · if it repeats, switch model with /model");
        Add(table, ["checkpoint_not_smaller"],
            "Context compaction had no effect",
            "the summary did not shrink the conversation",
            "retry the turn · if it repeats, start a fresh session");
        Add(table, ["retained_approval_recovery_failed", "retained_approval_resume_failed", "retained_input_resume_failed"],
            "Run could not resume",
            "the pending approval or question could not be reattached",
            "send a new message to start a fresh run");
        Add(table, ["subagent_cancel_incomplete", "subagent_result_capture_failed", "subagent_scope_invalid", "subagent_family_budget_exhausted"],
            "Subagent stopped",
            "a child agent could not finish cleanly",
            "retry the request · if it repeats, start a fresh session");
        Add(table, ["agent_create_outcome_unknown", "agent_create_failed"],
            "Run could not start",
            "the host did not confirm a new run",
            "run /status, then send the message again");
        Add(table, ["provider_selection_invalid", "provider_model_unavailable", "provider_snapshot_capacity"],
            "Provider selection invalid",
            "the run's pinned provider data could not be restored",
            "re-select the model with /model, then retry");
        Add(table, ["run_terminal", "invalid_run_transition"],
            "Run ended unexpectedly",
            "the host refused a run state change",
            "send a new message to start a fresh run");
        Add(table, ["model_tool_batch_too_large"],
            "Tool batch too large",
            "the model asked for more tool calls than one budget window allows",
            "the model was asked to split the batch · retry if it does not");
        return table;
    }

    private static void Add(
        Dictionary<string, FailureCopy> table,
        string[] codes,
        string title,
        string cause,
        string fix)
    {
        var copy = new FailureCopy(title, cause, fix);
        foreach (var code in codes)
        {
            table.Add(code, copy);
        }
    }
}
