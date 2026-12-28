using System.Text.Json;
using RuAgent.Harness.Core.Persistence;
using RuAgent.Protocol.Harness;

namespace RuAgent.Harness.Core;

/// <summary>
/// Converts private model/tool lifecycle data into a deliberately small activity shape.
/// Only allowlisted scalar metadata can cross the sink boundary.
/// </summary>
public static class AgentActivityProjector
{
    private const int MaximumLine = 1_000_000;
    private const int MaximumCount = 1_000_000;
    private const int MaximumDurationMilliseconds = 86_400_000;
    private const int MaximumLeafLength = 128;
    private const int MaximumRelativePathLength = AgentActivityWireValidator.MaximumRelativePathLength;
    private const int MaximumRelativePathSegments = AgentActivityWireValidator.MaximumRelativePathSegments;
    private const int MaximumSymbolLength = 128;
    public const int MaximumDetailLength = 4_000;

    /// <param name="reasoningPayloadId">
    /// The step's stored reasoning. The row's detail is an excerpt bounded by the activity
    /// contract; when the excerpt had to be cut it ends with "…" and names this payload, so a
    /// client can read the whole reasoning on demand.
    /// </param>
    public static AgentActivity ProjectModelStep(
        ModelStepId modelStepId,
        AgentActivityState state,
        int? durationMs = null,
        string? safeCode = null,
        string? detail = null,
        PayloadId? reasoningPayloadId = null)
    {
        var excerpt = ThinkingExcerpt(detail, out var cut);
        return new(
            ActivityId(modelStepId.Value),
            AgentActivityKind.Thinking,
            state,
            DurationMs: ClampDuration(durationMs),
            SafeCode: SafeCodeFor(state, safeCode),
            ToolDisplay: null,
            Detail: excerpt,
            ReasoningPayloadId: cut ? reasoningPayloadId?.Value : null);
    }

    /// <summary>The thinking row's excerpt; a cut one ends with "…" instead of stopping mid-word silently.</summary>
    private static string? ThinkingExcerpt(string? detail, out bool cut)
    {
        cut = false;
        if (string.IsNullOrWhiteSpace(detail)) return null;
        var trimmed = detail.Trim();
        if (trimmed.Contains('\0')) return null;
        if (trimmed.Length <= MaximumDetailLength) return trimmed;
        cut = true;
        var length = MaximumDetailLength - 1;
        if (char.IsHighSurrogate(trimmed[length - 1])) length--;
        return trimmed[..length].TrimEnd() + "…";
    }

    /// <summary>
    /// What the model says while it works, as a row of its own.
    /// </summary>
    /// <remarks>
    /// Narration is speech, not deliberation, so it does not share the thinking row it
    /// arrives beside: the thinking block is private reasoning the reader may never open,
    /// while this is the sentence they were meant to read. The row's own text is the
    /// sentence, so it carries no tool metadata and no duration.
    /// </remarks>
    public static AgentActivity ProjectNarration(ModelStepId modelStepId, string text) =>
        new(
            AgentActivityIdentity.NarrationForStep(modelStepId.Value),
            AgentActivityKind.Narration,
            AgentActivityState.Completed,
            ToolDisplay: null,
            Detail: ClampDetail(text));

    /// <summary>
    /// A steer the user sent into the run, at the point the model received it. The row's
    /// text is the user's whole message as delivered, with its image note, so a client can
    /// split its files and images back out; it has the steer's own bound, not the 4,000
    /// characters of other rows. <paramref name="deliveredAt"/> is the instant the run read
    /// it, which divides the run's work into the reply before and the reply after.
    /// </summary>
    public static AgentActivity ProjectSteer(string steerId, string text, DateTimeOffset? deliveredAt = null) =>
        new(
            ActivityId(steerId) + "_steer",
            AgentActivityKind.Steer,
            AgentActivityState.Completed,
            ToolDisplay: null,
            Detail: ClampDetail(text, RuAgent.Protocol.Harness.AgentSteerLimits.MaxDeliveredCharacters),
            DeliveredAt: deliveredAt);

    /// <param name="imagePayloadId">
    /// The stored tool image a completed result carried. Live projection derives it from the
    /// receipt (ADR 0026 derives the image payload id from the result payload id); replay,
    /// whose receipt carries no bytes, passes the id it verified against the store. Null when
    /// the result carried no image, so a client does not fetch one that does not exist.
    /// </param>
    public static AgentActivity ProjectTool(
        ToolProposal proposal,
        AgentActivityState state,
        ToolExecutionReceipt? receipt = null,
        int? durationMs = null,
        string? safeCode = null,
        PayloadId? imagePayloadId = null)
    {
        ArgumentNullException.ThrowIfNull(proposal);

        try
        {
            if (RuAgent.Protocol.CodingToolArguments.AdapterToolId(proposal.ToolId) is { } adapterId)
            {
                var arguments = RuAgent.Protocol.CodingToolArguments.ToAdapterArguments(proposal.ToolId,
                    System.Text.Json.Nodes.JsonNode.Parse(proposal.Arguments.GetRawText())!.AsObject());
                proposal = new ToolProposal(proposal.RunId, proposal.ModelStepId, proposal.ToolCallId, proposal.ProviderCallId,
                    proposal.ModelOrder, adapterId, proposal.ToolVersion, System.Text.Json.JsonSerializer.SerializeToElement(arguments));
            }
        }
        catch (ArgumentException) { /* Invalid arguments still need a visible failed activity. */ }

        var op = ReadOp(proposal);
        var metadata = ToolActivityMetadataExtractor.Extract(proposal, receipt);
        var kind = (proposal.ToolId, op) switch
        {
            ("read", "list") or ("list", _) or ("glob", _) => AgentActivityKind.Explore,
            ("grep", _) => AgentActivityKind.Search,
            // The catalog advertises read, read_file, list and help as tools of their own,
            // and none of them carries an `op`: the adapter maps read_file onto the `read`
            // policy family but leaves its arguments untouched. Keying only on the op left
            // every ordinary file read on the Status arm below, so the feed printed
            // "status: in progress" and the settled row had no tool left to name.
            ("read", _) or ("help", _) => AgentActivityKind.Analyze,
            // Each of these used to fall to Status, which strips the row to a bare code.
            ("web_search", _) or ("web_fetch", _) => AgentActivityKind.Web,
            // The browser is web work the user can follow; as a status row it read
            // "Status: succeeded" and named neither the page nor the action.
            ("browser", _) => AgentActivityKind.Web,
            ("mcp", _) => AgentActivityKind.Mcp,
            ("computer", _) => AgentActivityKind.Computer,
            ("skill", _) => AgentActivityKind.Skill,
            ("run_code", _) => AgentActivityKind.Program,
            ("advisor", _) => AgentActivityKind.Advisor,
            ("write", _) or ("edit", _) or ("apply_patch", _) => AgentActivityKind.Edit,
            ("bash", _) => AgentActivityKind.Terminal,
            // Without this the tool fell to the default below and was reported as a bare
            // status line with its metadata deliberately stripped, so the one row that
            // explains the plan said nothing about it.
            ("todo_write", _) => AgentActivityKind.Todo,
            ("present", _) => AgentActivityKind.Deliverable,
            _ => AgentActivityKind.Status,
        };

        if (kind == AgentActivityKind.Status)
        {
            // How many subagents a wait covers is the one number its row can state.
            metadata = proposal.ToolId == "agent_wait"
                ? ToolActivityMetadata.Empty with { Count = ClampCount(CountArray(proposal.Arguments, "agent_ids")) }
                : ToolActivityMetadata.Empty;
        }

        var toolDisplay = ToolDisplayFor(proposal);

        // A terminal command stays with its row for the row's whole life: while it waits,
        // while it runs, and after it settles. Dropping it on completion left "Completed
        // Terminal task" rows that named no command, so two commands in a row read as one
        // row printed twice — the command is the only thing telling them apart.
        var detail = kind == AgentActivityKind.Terminal
            ? ExtractTerminalCommand(proposal)
            : proposal.ToolId == "web_search"
                ? WithSearchFallbackNotice(ExtractWebTarget(proposal), state, receipt)
            : proposal.ToolId == "web_fetch"
                ? ExtractWebTarget(proposal)
            : proposal.ToolId == "browser"
                ? ExtractBrowserTarget(proposal)
            : proposal.ToolId == "grep"
                ? ToolActivityMetadataExtractor.ReadSafeScope(proposal.Arguments, "path")
            : proposal.ToolId == "glob"
                ? ExtractGlobPattern(proposal)
            : proposal.ToolId == "mcp"
                ? ExtractMcpTarget(proposal)
            : proposal.ToolId == "computer"
                ? ExtractComputerTarget(proposal)
            : proposal.ToolId == "skill"
                ? ExtractSkillTarget(proposal)
            : proposal.ToolId == "goal"
                ? ExtractGoalTarget(proposal)
            : kind == AgentActivityKind.Deliverable
                ? ExtractPresentDescription(proposal)
            : kind == AgentActivityKind.Advisor
                ? ExtractAdvisorTarget(proposal)
            : proposal.ToolId == "ask_user"
                ? ExtractQuestionAndAnswer(proposal, state, receipt)
            : state == AgentActivityState.Started && kind == AgentActivityKind.Edit
                ? ExtractEditPreview(proposal)
                : null;

        // An image only exists on a successful result, so a running or failed row never
        // names one; the client treats the field as "this row has a stored picture".
        var imagePayload = state == AgentActivityState.Completed
            ? imagePayloadId
                ?? (receipt?.Image is not null && receipt.ResultPayloadId is { } resultPayload
                    ? ToolImagePayloadId.For(resultPayload)
                    : null)
            : null;

        return new AgentActivity(
            ActivityId(proposal.ToolCallId.Value),
            kind,
            state,
            metadata.FileName,
            metadata.LineStart,
            metadata.LineEnd,
            metadata.Symbol,
            metadata.Count,
            metadata.Added,
            metadata.Removed,
            ClampDuration(durationMs),
            SafeCodeFor(state, safeCode ?? receipt?.Code
                ?? (proposal.ToolId == "agent_wait" && state == AgentActivityState.Started ? SubagentWaitingCode : null)),
            ToolDisplay: toolDisplay,
            Detail: detail,
            ExitCode: kind == AgentActivityKind.Terminal ? ToolActivityMetadataExtractor.ReadExitCode(receipt) : null,
            RelativePath: kind is AgentActivityKind.Edit or AgentActivityKind.Deliverable
                ? ToolActivityMetadataExtractor.ReadSafeRelativePath(proposal.Arguments, "path", metadata.FileName)
                : null,
            ImagePayloadId: imagePayload?.Value);
    }

    /// <summary>
    /// The question a finished <c>ask_user</c> row asked and, when answered, the user's
    /// answer. The conversation keeps only each run's prompt and final reply, so without
    /// this the reply that followed answered nothing visible. While the question is open
    /// the question panel shows it, so the row carries nothing.
    /// </summary>
    private static string? ExtractQuestionAndAnswer(
        ToolProposal proposal,
        AgentActivityState state,
        ToolExecutionReceipt? receipt)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty("question", out var questionValue)
            || questionValue.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        if (state is AgentActivityState.Started or AgentActivityState.Waiting) return null;
        // One line, so the answer is always the second line of the detail.
        var question = string.Join(' ', questionValue.GetString()!
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (question.Length == 0 || question.Contains('\0')) return null;
        if (state != AgentActivityState.Completed
            || receipt is null
            || receipt.Outcome != ToolExecutionOutcome.Succeeded
            || receipt.ContentEncoding != HarnessPayloadEncoding.Utf8Text
            || receipt.ModelContent.IsEmpty)
        {
            return question;
        }

        string answer;
        try
        {
            answer = new System.Text.UTF8Encoding(false, true).GetString(receipt.ModelContent.Span).Trim();
        }
        catch (System.Text.DecoderFallbackException)
        {
            return question;
        }

        if (answer.Length == 0 || answer.Contains('\0')) return question;
        var detail = question + "\n" + AnswerPrefix + answer;
        if (detail.Length <= MaximumDetailLength) return detail;
        // A long answer is cut, never the whole row: the protocol rejects an oversized detail.
        var length = MaximumDetailLength - 1;
        if (char.IsHighSurrogate(detail[length - 1])) length--;
        return detail[..length].TrimEnd() + "…";
    }

    /// <summary>Marks the user's answer under the question on an <c>ask_user</c> row.</summary>
    public const string AnswerPrefix = AgentQuestionActivity.AnswerPrefix;

    /// <summary>
    /// The skill a row loaded, or "search: query" for a catalog search. Names are
    /// bounded slugs; a query is cut rather than allowed to run on.
    /// </summary>
    /// <summary>A presented file's description (ADR 0070), on one bounded line.</summary>
    private static string? ExtractPresentDescription(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty("description", out var description)
            || description.ValueKind != JsonValueKind.String) return null;
        // Control characters become spaces, then runs of white space collapse to one.
        var line = string.Join(' ', new string(description.GetString()!.Select(c => char.IsControl(c) ? ' ' : c).ToArray())
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 ? null : line.Length <= 200 ? line : line[..200];
    }

    /// <summary>What a goal call does (ADR 0069): the new goal's head, or that it was completed or cleared.</summary>
    private static string? ExtractGoalTarget(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty("action", out var action) || action.ValueKind != JsonValueKind.String) return null;
        return action.GetString() switch
        {
            "set" when proposal.Arguments.TryGetProperty("objective", out var objective) && objective.ValueKind == JsonValueKind.String
                => "set: " + new string(objective.GetString()!.Where(c => !char.IsControl(c)).Take(120).ToArray()).Trim(),
            "complete" => "completed",
            "clear" => "cleared",
            _ => null,
        };
    }

    private static string? ExtractSkillTarget(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => proposal.Arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? new string(value.GetString()!.Where(c => !char.IsControl(c)).Take(80).ToArray()).Trim()
            : null;
        if (Text("name") is { Length: > 0 } name) return name;
        return Text("query") is { Length: > 0 } query ? "search: " + query : null;
    }

    /// <summary>
    /// The model a consultation asked for, when the user's request named one; with no
    /// arguments the row names no subject. The value is a bounded model id or effort.
    /// </summary>
    private static string? ExtractAdvisorTarget(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => proposal.Arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? new string(value.GetString()!.Where(c => !char.IsControl(c)).Take(80).ToArray()).Trim()
            : null;
        var model = Text("model") is { Length: > 0 } named ? named : null;
        var effort = Text("effort") is { Length: > 0 } level ? level : null;
        return (model, effort) switch
        {
            (null, null) => null,
            (_, null) => model,
            (null, _) => effort + " effort",
            _ => $"{model} · {effort} effort",
        };
    }

    /// <summary>
    /// The computer action for its row: the apps of an access request, the key chord,
    /// or how much text was typed. Typed text itself never enters the row.
    /// </summary>
    private static string? ExtractComputerTarget(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty("action", out var actionValue)
            || actionValue.ValueKind != JsonValueKind.String) return null;
        var action = actionValue.GetString();
        string? Text(string name) => proposal.Arguments.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var detail = action switch
        {
            "request_access" when proposal.Arguments.TryGetProperty("apps", out var apps) && apps.ValueKind == JsonValueKind.Array =>
                (proposal.Arguments.TryGetProperty("launch", out var launch) && launch.ValueKind == JsonValueKind.True
                    ? "request_access and start "
                    : "request_access ") + string.Join(", ", apps.EnumerateArray()
                    .Where(app => app.ValueKind == JsonValueKind.String).Select(app => app.GetString()).Take(8)),
            "key" => "key " + Text("keys"),
            "focus" => "focus " + Text("app"),
            "type" => $"type ({Text("text")?.Length ?? 0} characters)",
            "set_value" => $"set_value ({Text("text")?.Length ?? 0} characters)",
            "perform" => $"perform {Text("operation")} on {Text("element")}",
            _ => action,
        };
        return detail is { Length: > 160 } ? detail[..160] : detail;
    }

    /// <summary>
    /// The browser action and what it acted on, as "action subject": the host of a page
    /// it opened, the element ref it clicked, the key it pressed, how many characters it
    /// typed. Typed text, script source, queries and the path or query of a URL never
    /// enter the row.
    /// </summary>
    private static string? ExtractBrowserTarget(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty("action", out var actionValue)
            || actionValue.ValueKind != JsonValueKind.String) return null;
        var action = actionValue.GetString() ?? "";
        if (action.Length is < 1 or > 24 || !action.All(c => c is (>= 'a' and <= 'z') or '_')) return null;
        string? Text(string name) => proposal.Arguments.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        string? Host() => Text("url") is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http" ? uri.IdnHost : null;
        string? Ref() => Text("ref") is { Length: > 0 and <= 16 } element && element.All(char.IsAsciiLetterOrDigit) ? element : null;
        string? Subject() => action switch
        {
            "open" or "navigate" => Host(),
            "click" or "hover" or "select" or "upload" => Ref(),
            "type" or "fill" => (Text("text") ?? Text("value")) is { } typed ? $"{typed.Length} characters" : null,
            "press" => Text("key") is { Length: > 0 and <= 24 } key && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '_') ? key : null,
            "batch" => proposal.Arguments.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array
                ? $"{steps.GetArrayLength()} steps" : null,
            _ => null,
        };
        return Subject() is { Length: > 0 } subject ? $"{action} {subject}" : action;
    }

    /// <summary>The glob a file search used, when it is plain path-pattern text.</summary>
    private static string? ExtractGlobPattern(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty("pattern", out var value)
            || value.ValueKind != JsonValueKind.String) return null;
        var pattern = value.GetString() ?? "";
        return pattern.Length is >= 1 and <= 80
            && pattern.All(c => char.IsAsciiLetterOrDigit(c) || c is '*' or '?' or '.' or '/' or '\\' or '-' or '_' or '{' or '}' or ',' or '[' or ']' or '!')
            ? pattern.Replace('\\', '/')
            : null;
    }

    private static int? CountArray(JsonElement arguments, string name) =>
        arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() : null;

    /// <summary>"server › tool" for an MCP row; arguments stay out of the row.</summary>
    private static string? ExtractMcpTarget(ToolProposal proposal)
    {
        if (proposal.Arguments.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => proposal.Arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? new string(value.GetString()!.Where(c => !char.IsControl(c)).Take(64).ToArray())
            : null;
        return Text("op") switch
        {
            "list_servers" => "list servers",
            "list_tools" when Text("server") is { Length: > 0 } server => server + " › list tools",
            "call" when Text("server") is { Length: > 0 } server && Text("tool") is { Length: > 0 } tool => server + " › " + tool,
            _ => null,
        };
    }

    /// <summary>
    /// Adds the notice a search carries when the user's own search provider could not
    /// answer and the free engines did, so the row tells the user, not only the model.
    /// The notice is the Broker's fixed sentence, never page or model text.
    /// </summary>
    private static string? WithSearchFallbackNotice(string? query, AgentActivityState state, ToolExecutionReceipt? receipt)
    {
        if (query is null || state != AgentActivityState.Completed || receipt is null
            || receipt.Outcome != ToolExecutionOutcome.Succeeded || receipt.ModelContent.IsEmpty) return query;
        try
        {
            using var document = JsonDocument.Parse(receipt.ModelContent);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("fallback", out var fallback)
                || fallback.ValueKind != JsonValueKind.Object
                || !fallback.TryGetProperty("notice", out var notice)
                || notice.ValueKind != JsonValueKind.String) return query;
            var text = notice.GetString()!.Trim();
            if (text.Length is 0 or > 200 || text.Any(char.IsControl)) return query;
            return query + "\n" + WebSearchFallbackActivity.NoticePrefix + text;
        }
        catch (JsonException)
        {
            return query;
        }
    }

    private static string? ExtractWebTarget(ToolProposal proposal)
    {
        var property = proposal.ToolId == "web_search" ? "query" : "url";
        if (proposal.Arguments.ValueKind != JsonValueKind.Object
            || !proposal.Arguments.TryGetProperty(property, out var value)
            || value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (proposal.ToolId == "web_fetch")
            return Uri.TryCreate(text, UriKind.Absolute, out var uri)
                && uri.Scheme is "https" or "http" ? uri.IdnHost : null;
        // Detail is redacted by AgentActivityLivePublisher before crossing the sink.
        // Reject an oversized query rather than cutting a possible credential in
        // half before the publisher's exact secret matcher can redact it.
        if (text.Length > 160) return null;
        var clean = new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return clean.Length > 0 ? clean : null;
    }

    private static string? ExtractTerminalCommand(ToolProposal proposal)
    {
        if (!string.Equals(proposal.ToolId, "bash", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var arguments = proposal.Arguments;
            if (arguments.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (arguments.TryGetProperty("script", out var script) && script.ValueKind == JsonValueKind.String)
            {
                return CleanCommand(script.GetString());
            }

            if (arguments.TryGetProperty("executable", out var exe) && exe.ValueKind == JsonValueKind.String)
            {
                var executable = exe.GetString();
                if (string.IsNullOrWhiteSpace(executable))
                {
                    return null;
                }

                var parts = new List<string> { executable.Trim() };
                if (arguments.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in args.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && item.GetString() is { } arg)
                        {
                            parts.Add(arg);
                        }
                    }
                }

                return CleanCommand(string.Join(' ', parts));
            }

            if (arguments.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.String)
            {
                return CleanCommand(cmd.GetString());
            }
        }
        catch
        {
        }

        return null;
    }

    private static string? CleanCommand(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw.Replace('\0', ' ').Trim();
        return cleaned.Length <= MaximumDetailLength ? cleaned : cleaned[..MaximumDetailLength];
    }

    /// <summary>
    /// Live two-pane preview for the Started frame: the exact old/new
    /// strings from the proposal, bounded and control-char safe. Lines stay
    /// escaped so the wire keeps its single-line detail shape; the client
    /// splits them back into two panes. Receipts carry only counts, so this
    /// is the only frame that can show the change itself.
    /// Write carries no old string, so its before pane stays empty and the
    /// after pane shows the written content.
    /// </summary>
    private static string? ExtractEditPreview(ToolProposal proposal)
    {
        try
        {
            var arguments = proposal.Arguments;
            if (arguments.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (string.Equals(proposal.ToolId, "write", StringComparison.Ordinal))
            {
                if (!string.Equals(ReadOp(proposal), "write", StringComparison.Ordinal)
                    && ReadOp(proposal) is not null)
                {
                    return null;
                }

                if (!arguments.TryGetProperty("content", out var contentNode)
                    || contentNode.ValueKind != JsonValueKind.String)
                {
                    return null;
                }

                var content = contentNode.GetString() ?? string.Empty;
                if (content.Length == 0)
                {
                    return null;
                }

                return RuAgent.Protocol.Harness.AgentEditPreviewCodec.Encode(string.Empty, content);
            }

            if (!string.Equals(proposal.ToolId, "edit", StringComparison.Ordinal))
            {
                return null;
            }

            // edit_file (and the adapter's edit family) may carry either one old/new
            // pair or an `edits` array of them. Only the single-pair form was read, so
            // every modern edit_file row had no preview and the Changes tab had nothing
            // to open. Each pair is bounded by the codec; the joins give the reader the
            // replaced spans in order rather than dropping the row's evidence.
            if (arguments.TryGetProperty("edits", out var editsNode)
                && editsNode.ValueKind == JsonValueKind.Array)
            {
                var oldParts = new List<string>();
                var newParts = new List<string>();
                foreach (var entry in editsNode.EnumerateArray())
                {
                    if (oldParts.Count >= 64
                        || entry.ValueKind != JsonValueKind.Object
                        || !entry.TryGetProperty("old_string", out var oldValue)
                        || oldValue.ValueKind != JsonValueKind.String
                        || !entry.TryGetProperty("new_string", out var newValue)
                        || newValue.ValueKind != JsonValueKind.String)
                    {
                        return null;
                    }

                    oldParts.Add(oldValue.GetString() ?? string.Empty);
                    newParts.Add(newValue.GetString() ?? string.Empty);
                }

                if (oldParts.Count == 0 || (oldParts.All(string.IsNullOrEmpty) && newParts.All(string.IsNullOrEmpty)))
                {
                    return null;
                }

                return RuAgent.Protocol.Harness.AgentEditPreviewCodec.Encode(
                    string.Join("\n", oldParts),
                    string.Join("\n", newParts));
            }

            if (!arguments.TryGetProperty("old_string", out var oldNode)
                || oldNode.ValueKind != JsonValueKind.String
                || !arguments.TryGetProperty("new_string", out var newNode)
                || newNode.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var oldString = oldNode.GetString() ?? string.Empty;
            var newString = newNode.GetString() ?? string.Empty;
            if (oldString.Length == 0 && newString.Length == 0)
            {
                return null;
            }

            return RuAgent.Protocol.Harness.AgentEditPreviewCodec.Encode(oldString, newString);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Projects completed context compaction. Only the bounded number of covered context
    /// entries and the elapsed time cross the sink boundary; summary text never does.
    /// </summary>
    public static AgentActivity ProjectCompaction(
        string runId,
        long sequence,
        AgentActivityState state,
        int? coveredEntries = null,
        int? durationMs = null,
        string? safeCode = null) =>
        new(
            CompactionActivityId(runId, sequence),
            AgentActivityKind.Compaction,
            state,
            Count: ClampCount(coveredEntries),
            DurationMs: ClampDuration(durationMs),
            SafeCode: SafeCodeFor(state, safeCode),
            ToolDisplay: null);

    /// <summary>
    /// The compaction activity identity shared by the live sink, durable replay, and the
    /// client event synthesis, so one compaction cannot render twice.
    /// </summary>
    public static string CompactionActivityId(string runId, long sequence) =>
        $"act_compaction_{runId}_{sequence}";

    /// <summary>
    /// Projects a tool retry attempt. The activity carries the same bounded metadata as
    /// the tool it belongs to, plus the attempt number, and never the failure text.
    /// </summary>
    public static AgentActivity ProjectRetry(
        ToolProposal proposal,
        int attempt,
        string causeSafeCode = "retrying",
        AgentActivityState state = AgentActivityState.Completed,
        int? durationMs = null)
    {
        ArgumentNullException.ThrowIfNull(proposal);

        var metadata = ToolActivityMetadataExtractor.Extract(proposal, receipt: null);
        return new AgentActivity(
            ActivityId(proposal.ToolCallId.Value) + "_retry",
            AgentActivityKind.Retry,
            state,
            metadata.FileName,
            metadata.LineStart,
            metadata.LineEnd,
            metadata.Symbol,
            ClampCount(attempt),
            metadata.Added,
            metadata.Removed,
            ClampDuration(durationMs),
            SafeCodeFor(state, causeSafeCode),
            ToolDisplay: ToolDisplayFor(proposal));
    }

    /// <summary>
    /// Projects a model-step retry: the run is stepping again after a bounded
    /// recovery note, so unlike the tool-proposal overload there is no tool to
    /// describe. The row keeps the same retry kind, count and the cause code the
    /// caller names, so the reader can tell why the step is running again.
    /// </summary>
    public static AgentActivity ProjectRetry(
        ModelStepId modelStepId,
        int attempt,
        string causeSafeCode = "retrying",
        AgentActivityState state = AgentActivityState.Completed,
        int? durationMs = null) =>
        new(
            ActivityId(modelStepId.Value) + "_retry",
            AgentActivityKind.Retry,
            state,
            Count: ClampCount(attempt),
            DurationMs: ClampDuration(durationMs),
            SafeCode: SafeCodeFor(state, causeSafeCode));

    /// <summary>Safe code of an <c>agent_wait</c> row while the root is parked on its children.</summary>
    public const string SubagentWaitingCode = "waiting_subagents";

    /// <summary>
    /// Settles the row an <c>agent_wait</c> call opened. The wait completes outside the
    /// tool pipeline (the wait coordinator wakes the parked root), so nothing else ever
    /// published its end and every wait row kept its live state until the run finished.
    /// The id matches <see cref="ProjectTool"/>'s, so the existing row settles in place.
    /// </summary>
    public static AgentActivity ProjectSubagentWaitSettled(ToolCallId toolCallId, bool timedOut) =>
        ProjectStatus(
            ActivityId(toolCallId.Value),
            AgentActivityState.Completed,
            timedOut ? "subagent_wait_timeout" : "subagent_wait_completed");

    public static AgentActivity ProjectStatus(
        string activityId,
        AgentActivityState state,
        string? safeCode = null,
        string? detail = null) =>
        new(
            activityId,
            AgentActivityKind.Status,
            state,
            SafeCode: SafeCodeFor(state, safeCode),
            ToolDisplay: null,
            Detail: ClampDetail(detail));

    /// <summary>
    /// Projects the agent's task list after a write.
    /// </summary>
    /// <remarks>
    /// The whole list travels, never a delta. The model replaces the list wholesale, so
    /// the view's state is always exactly what the last write said, and a viewer that
    /// missed an earlier activity still draws the truth.
    /// </remarks>
    public static AgentActivity ProjectTodos(
        string activityId,
        IReadOnlyList<AgentTodoRow> todos)
    {
        ArgumentNullException.ThrowIfNull(activityId);
        ArgumentNullException.ThrowIfNull(todos);

        return new(
            activityId,
            AgentActivityKind.Todo,
            AgentActivityState.Completed,
            Count: todos.Count,
            SafeCode: "succeeded",
            ToolDisplay: null,
            Detail: null,
            Todos: todos.ToArray());
    }

    public static AgentActivity ProjectDropped(
        ModelStepId modelStepId,
        bool toolFrames,
        int droppedCount)
    {
        var boundedCount = droppedCount is > 0
            ? Math.Min(droppedCount, MaximumCount)
            : 1;
        var phase = toolFrames ? "tool" : "assistant";
        return new AgentActivity(
            $"{ActivityId(modelStepId.Value)}_{phase}_dropped",
            AgentActivityKind.Status,
            AgentActivityState.Completed,
            Count: boundedCount,
            SafeCode: "frames_dropped",
            ToolDisplay: null);
    }

    /// <summary>
    /// A transient sink is optional and must never be allowed to change run semantics.
    /// </summary>
    public static void PublishSafe(
        IAgentActivitySink? sink,
        RunId runId,
        AgentActivity activity)
    {
        if (sink is null)
        {
            return;
        }

        try
        {
            sink.Publish(runId, activity);
        }
        catch
        {
            // Activity is observational only. A disconnected or invalid live sink must
            // never fail a model/tool step or alter durable harness state. Count the
            // loss so a silent sink cannot hide forever (see DroppedPublishCount).
            Interlocked.Increment(ref _droppedPublishCount);
        }
    }

    /// <summary>
    /// Number of activity frames lost to sink failures via <see cref="PublishSafe"/>.
    /// Core stays dependency-free, so observability is a counter, not a log call.
    /// </summary>
    public static long DroppedPublishCount => Volatile.Read(ref _droppedPublishCount);

    private static long _droppedPublishCount;

    private static string? ToolDisplayFor(ToolProposal proposal) =>
        (proposal.ToolId, ReadOp(proposal)) switch
        {
            ("read", "list") => "List",
            ("glob", _) => "Glob",
            // files/count results are one per file, so the row's count is a number of files.
            ("grep", _) when ReadsFilesPerResult(proposal) => "Search files",
            ("grep", _) => "Search",
            ("web_search", _) => "Web search",
            ("read", "read") => "View",
            ("write", "write") => "Write",
            ("edit", _) => "Edit",
            ("apply_patch", _) => "Patch",
            ("write", "delete") => "Delete",
            ("write", "restore") => "Restore",
            ("write", _) => "Write",
            ("bash", _) => ReadMode(proposal) switch
            {
                "read_output" => "Output",
                "kill" => "Stop",
                _ => "Terminal",
            },
            ("web_fetch", _) => "Fetch",
            ("read", "help") => "Docs",
            // Same reason as the kind map: the advertised ids carry no `op`.
            ("read", _) => "View",
            ("list", _) => "List",
            ("help", _) => "Docs",
            ("todo_write", _) => "Plan",
            // The subagent tools keep the Status kind, but a display name is what lets a
            // surface draw a named row instead of a bare "status: in progress" code and a
            // nameless "Tool ... outcome unavailable" settle.
            ("agent_spawn", _) => "Spawn subagent",
            ("agent_send", _) => "Message subagent",
            ("agent_wait", _) => "Wait for subagent",
            ("agent_cancel", _) => "Cancel subagent",
            ("agent_apply", _) => "Apply subagent",
            ("agent_list", _) => "List subagents",
            // Shared task-board metadata tools (ADR 0075): named rows instead of bare status codes.
            ("team_task_create", _) => "Create task",
            ("team_task_list", _) => "List tasks",
            ("team_task_get", _) => "Read task",
            ("team_task_update", _) => "Update task",
            ("mcp", _) => "MCP",
            ("computer", _) => "Computer",
            ("skill", _) => "Skill",
            ("run_code", _) => "Program",
            ("advisor", _) => "Advisor",
            ("browser", _) => "Browser",
            ("goal", _) => "Goal",
            ("present", _) => "Present",
            // Host-intercepted, but its proposal is durable and replays as a row.
            ("ask_user", _) => AgentQuestionActivity.ToolDisplay,
            _ => null,
        };

    private static string? ReadMode(ToolProposal proposal) =>
        proposal.Arguments.ValueKind == JsonValueKind.Object
        && proposal.Arguments.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String
            ? mode.GetString()
            : null;

    private static bool ReadsFilesPerResult(ToolProposal proposal)
    {
        try
        {
            return proposal.Arguments.TryGetProperty("output_mode", out var mode)
                && mode.ValueKind == System.Text.Json.JsonValueKind.String
                && mode.GetString() is "files" or "count";
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadOp(ToolProposal proposal)
    {
        try
        {
            if (proposal.Arguments.TryGetProperty("op", out var op)
                && op.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return op.GetString();
            }
        }
        catch
        {
        }

        return null;
    }

    /// <summary>
    /// The activity-row identity a model step's thinking row carries. Transient frames
    /// that target that row use it instead of re-deriving the <c>act_</c> convention.
    /// </summary>
    public static string ModelStepActivityId(ModelStepId modelStepId) => ActivityId(modelStepId.Value);

    internal static string ActivityId(string sourceId) => AgentActivityIdentity.FromSource(sourceId);

    private static string SafeCodeFor(AgentActivityState state, string? code) =>
        HarnessIdentifier.IsSafeCode(code)
            ? code!
            : state switch
            {
                AgentActivityState.Started => "in_progress",
                AgentActivityState.Waiting => "waiting",
                AgentActivityState.Failed => "failed",
                _ => "succeeded",
            };

    private static int? ClampDuration(int? durationMs) =>
        durationMs is >= 0 and <= MaximumDurationMilliseconds ? durationMs : null;

    private static string? ClampDetail(string? detail, int maximumLength = MaximumDetailLength)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        var trimmed = detail.Trim();
        if (trimmed.Contains('\0'))
        {
            return null;
        }

        return trimmed.Length <= maximumLength ? trimmed : trimmed[..maximumLength];
    }    private static int? ClampCount(int? value) =>
        value is >= 0 and <= MaximumCount ? value : null;

    private sealed record ToolActivityMetadata(
        string? FileName,
        int? LineStart,
        int? LineEnd,
        string? Symbol,
        int? Count,
        int? Added,
        int? Removed)
    {
        public static ToolActivityMetadata Empty { get; } = new(null, null, null, null, null, null, null);
    }

    private static class ToolActivityMetadataExtractor
    {
        public static ToolActivityMetadata Extract(
            ToolProposal proposal,
            ToolExecutionReceipt? receipt)
        {
            try
            {
                var arguments = proposal.Arguments;
                var op = ReadOp(proposal);
                // Bounded leaf name for file AND folder targets (list/glob show
                // the listed folder instead of a bare verb). Same safety rules.
                var fileName = proposal.ToolId is "read" or "write" or "edit" or "glob" or "present"
                    ? ReadSafeFileName(arguments, "path")
                    : null;
                var (lineStart, lineEnd) = ReadLineRange(arguments);
                var symbol = (proposal.ToolId, op) is ("grep", _)
                    ? ReadSafeSymbol(arguments, "query")
                    : null;
                var count = ReadReceiptInt(receipt, "count");
                var added = ReadReceiptInt(receipt, "added");
                var removed = ReadReceiptInt(receipt, "removed");

                if (proposal.ToolId is "write" or "edit")
                {
                    added ??= ReadLineCount(arguments, "new_string")
                        ?? ReadEditsLineCount(arguments, "new_string")
                        ?? ReadLineCount(arguments, "content");
                    removed ??= ReadLineCount(arguments, "old_string")
                        ?? ReadEditsLineCount(arguments, "old_string");
                }

                if (proposal.ToolId is "read" or "edit" or "write")
                {
                    (lineStart, lineEnd) = PreferReceiptLineRange(receipt, lineStart, lineEnd);
                }

                return new ToolActivityMetadata(
                    fileName,
                    lineStart,
                    lineEnd,
                    symbol,
                    ClampCount(count),
                    ClampCount(added),
                    ClampCount(removed));
            }
            catch
            {
                return ToolActivityMetadata.Empty;
            }
        }

        private static (int? Start, int? End) PreferReceiptLineRange(
            ToolExecutionReceipt? receipt,
            int? start,
            int? end)
        {
            if (start.HasValue && end.HasValue)
            {
                return (start, end);
            }

            var receiptStart = ReadReceiptInt(receipt, "line_start");
            var receiptEnd = ReadReceiptInt(receipt, "line_end");
            if (IsLineRange(receiptStart, receiptEnd))
            {
                return (receiptStart, receiptEnd);
            }

            // Line-addressed read_file pages report the returned page as start_line +
            // line_count rather than line_start/line_end. Derive the actual inclusive
            // range; a zero-line page (empty file or start past EOF) has none.
            return ReadReturnedLineRange(receipt);
        }

        private static (int? Start, int? End) ReadReturnedLineRange(ToolExecutionReceipt? receipt)
        {
            var start = ReadReceiptInt(receipt, "start_line");
            var count = ReadReceiptInt(receipt, "line_count");
            if (start is not { } first || first < 1 || first > MaximumLine
                || count is not { } lines || lines <= 0)
            {
                return (null, null);
            }

            var last = (long)first + lines - 1;
            return last <= MaximumLine ? (first, (int)last) : (null, null);
        }

        private static string? ReadSafeFileName(JsonElement arguments, string propertyName)
        {
            if (!TryGetString(arguments, propertyName, out var path)
                || string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var normalized = path.Replace('\\', '/');
            var slash = normalized.LastIndexOf('/');
            var candidate = slash >= 0 ? normalized[(slash + 1)..] : normalized;
            return IsSafeLeaf(candidate) ? candidate : null;
        }

        /// <summary>
        /// The workspace-relative path of an edit, only when the model passed a relative
        /// path whose every segment is a safe leaf and whose last segment is the file
        /// name. Rooted, drive, UNC and parent-traversing paths give null: the projector
        /// has no workspace root, so it never guesses where an absolute path lands.
        /// </summary>
        /// <summary>
        /// The workspace-relative folder or file a search was limited to, by the same
        /// rules as <see cref="ReadSafeRelativePath"/>: rooted, drive, UNC and
        /// parent-traversing paths give null rather than a guess.
        /// </summary>
        internal static string? ReadSafeScope(JsonElement arguments, string propertyName)
        {
            if (arguments.ValueKind != JsonValueKind.Object
                || !TryGetString(arguments, propertyName, out var path)
                || string.IsNullOrWhiteSpace(path)) return null;
            var normalized = path.Replace('\\', '/').TrimEnd('/');
            while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized[2..];
            if (normalized is "" or ".") return null;
            if (normalized.Length > MaximumRelativePathLength || normalized.StartsWith('/')
                || normalized.Contains(':', StringComparison.Ordinal)) return null;
            var segments = normalized.Split('/');
            return segments.Length <= MaximumRelativePathSegments && segments.All(IsSafeLeaf)
                ? string.Join('/', segments) : null;
        }

        internal static string? ReadSafeRelativePath(JsonElement arguments, string propertyName, string? fileName)
        {
            if (fileName is null
                || !TryGetString(arguments, propertyName, out var path)
                || string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var normalized = path.Replace('\\', '/');
            while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized[2..];
            if (normalized.Length is < 1 or > MaximumRelativePathLength
                || normalized.StartsWith('/')
                || normalized.Contains(':', StringComparison.Ordinal))
            {
                return null;
            }

            var segments = normalized.Split('/');
            if (segments.Length > MaximumRelativePathSegments
                || !segments.All(IsSafeLeaf)
                || !string.Equals(segments[^1], fileName, StringComparison.Ordinal))
            {
                return null;
            }

            return string.Join('/', segments);
        }

        private static bool IsSafeLeaf(string candidate)
        {
            if (candidate.Length is < 1 or > MaximumLeafLength
                || candidate is "." or ".."
                || candidate.EndsWith(".", StringComparison.Ordinal)
                || candidate.EndsWith(" ", StringComparison.Ordinal)
                || candidate.Any(char.IsControl)
                || candidate.Contains(':', StringComparison.Ordinal))
            {
                return false;
            }

            // Case-insensitive like the wire validator: Windows treats con.txt as CON.
            var deviceStem = candidate.Split('.', 2, StringSplitOptions.None)[0].ToUpperInvariant();
            return !(deviceStem is "CON" or "PRN" or "AUX" or "NUL"
                || (deviceStem.Length == 4
                    && (deviceStem.StartsWith("COM", StringComparison.Ordinal)
                        || deviceStem.StartsWith("LPT", StringComparison.Ordinal))
                    && deviceStem[3] is >= '1' and <= '9'));
        }

        private static string? ReadSafeSymbol(JsonElement arguments, string propertyName)
        {
            if (!TryGetString(arguments, propertyName, out var symbol)
                || symbol.Length is < 1 or > MaximumSymbolLength
                || !(symbol[0] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_'))
            {
                return null;
            }

            for (var index = 1; index < symbol.Length; index++)
            {
                var character = symbol[index];
                if (!(character is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z')
                    or (>= '0' and <= '9') or '_' or '.' or ':' or '-'))
                {
                    return null;
                }
            }

            return symbol;
        }

        private static (int? Start, int? End) ReadLineRange(JsonElement arguments)
        {
            var start = ReadInt(arguments, "line_start");
            var end = ReadInt(arguments, "line_end");
            return IsLineRange(start, end) ? (start, end) : (null, null);
        }

        private static bool IsLineRange(int? start, int? end) =>
            start is >= 1 and <= MaximumLine
            && end is >= 1 and <= MaximumLine
            && end >= start;

        /// <summary>
        /// Lines the text spans: a one-line replacement is one line, not zero, and a
        /// trailing newline does not start another line. Counting line breaks alone
        /// reported every single-line edit as +0 −0.
        /// </summary>
        private static int? ReadLineCount(JsonElement arguments, string propertyName)
        {
            if (!TryGetString(arguments, propertyName, out var value))
            {
                return null;
            }

            if (value.Length == 0) return 0;
            var count = value.Count(character => character == '\n') + (value.EndsWith('\n') ? 0 : 1);
            return count <= MaximumCount ? count : null;
        }

        /// <summary>
        /// The line count summed over an <c>edit_file</c> call's <c>edits</c> array, which
        /// reaches this projector under the <c>edit</c> family with no top-level strings.
        /// Without it every multi-edit row lost its line delta. Null when there is no
        /// array, an entry lacks the string, or the sum leaves the bounded range.
        /// </summary>
        private static int? ReadEditsLineCount(JsonElement arguments, string propertyName)
        {
            if (!arguments.TryGetProperty("edits", out var edits) || edits.ValueKind != JsonValueKind.Array
                || edits.GetArrayLength() == 0)
            {
                return null;
            }

            var total = 0;
            foreach (var edit in edits.EnumerateArray())
            {
                if (edit.ValueKind != JsonValueKind.Object || ReadLineCount(edit, propertyName) is not { } lines)
                {
                    return null;
                }

                total += lines;
                if (total > MaximumCount) return null;
            }

            return total;
        }

        /// <summary>The process exit code a terminal receipt reports, when it reports one.</summary>
        internal static int? ReadExitCode(ToolExecutionReceipt? receipt) => ReadReceiptInt(receipt, "exit_code");

        private static int? ReadReceiptInt(ToolExecutionReceipt? receipt, string propertyName)
        {
            if (receipt is null || receipt.ModelContent.IsEmpty)
            {
                return null;
            }

            try
            {
                using var document = JsonDocument.Parse(receipt.ModelContent.ToArray());
                return ReadInt(document.RootElement, propertyName);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static int? ReadInt(JsonElement element, string propertyName)
        {
            if (!element.TryGetProperty(propertyName, out var value)
                || value.ValueKind != JsonValueKind.Number
                || !value.TryGetInt32(out var number))
            {
                return null;
            }

            return number;
        }

        private static bool TryGetString(JsonElement element, string propertyName, out string value)
        {
            value = string.Empty;
            if (!element.TryGetProperty(propertyName, out var property)
                || property.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            value = property.GetString() ?? string.Empty;
            return true;
        }

        private static int? ClampCount(int? value) =>
            value is >= 0 and <= MaximumCount ? value : null;
    }
}
