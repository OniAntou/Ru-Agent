using System.Text;
using System.Text.Json;
using RuAgent.Harness.Core;
using Xunit;
using RuAgent.Protocol.Harness;

namespace RuAgent.Harness.Core.Tests;

public sealed partial class AgentActivityProjectorTests
{
    private static void AssertPreview(string? detail, string expectedBefore, string expectedAfter)
    {
        Assert.True(RuAgent.Protocol.Harness.AgentEditPreviewCodec.TryDecode(detail, out var before, out var after));
        Assert.Equal(expectedBefore, before);
        Assert.Equal(expectedAfter, after);
    }

    [Fact]
    public void WebActivitiesRetainReadableContextWithoutUrlCredentialsOrQuery()
    {
        var search = AgentActivityProjector.ProjectTool(
            Proposal("web_search", "{\"query\":\"giá vàng hôm nay\"}"), AgentActivityState.Started);
        Assert.Equal("giá vàng hôm nay", search.Detail);
        var fetch = AgentActivityProjector.ProjectTool(
            Proposal("web_fetch", "{\"url\":\"https://user:password@example.com/path?token=secret#fragment\"}"), AgentActivityState.Completed);
        Assert.Equal("example.com", fetch.Detail);
        Assert.Null(AgentActivityProjector.ProjectTool(
            Proposal("web_fetch", "{\"url\":\"file:///private\"}"), AgentActivityState.Started).Detail);
    }
    private static readonly RunId Run = new("run_11111111111111111111111111111111");
    private static readonly ModelStepId Step = new("step_22222222222222222222222222222222");

    [Fact]
    public void A_subagent_wait_row_names_its_wait_and_settles_in_place()
    {
        var proposal = Proposal("agent_wait", "{\"agent_ids\":[\"agent_one\"],\"timeout_ms\":30000}");
        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);
        Assert.Equal(AgentActivityKind.Status, started.Kind);
        Assert.Equal(AgentActivityProjector.SubagentWaitingCode, started.SafeCode);

        // The wake publishes the end under the same id, so the open row settles
        // instead of a second row appearing beside a row that never stops.
        var timedOut = AgentActivityProjector.ProjectSubagentWaitSettled(proposal.ToolCallId, timedOut: true);
        Assert.Equal(started.ActivityId, timedOut.ActivityId);
        Assert.Equal(AgentActivityState.Completed, timedOut.State);
        Assert.Equal("subagent_wait_timeout", timedOut.SafeCode);
        Assert.Equal("subagent_wait_completed",
            AgentActivityProjector.ProjectSubagentWaitSettled(proposal.ToolCallId, timedOut: false).SafeCode);

        // Other tools that fall to Status keep the generic live code.
        Assert.Equal("in_progress", AgentActivityProjector.ProjectTool(
            Proposal("agent_send", "{\"agent_id\":\"agent_one\",\"message\":\"go\"}"), AgentActivityState.Started).SafeCode);
    }

    [Fact]
    public void Model_step_projection_exposes_duration_but_never_reasoning()
    {
        var activity = AgentActivityProjector.ProjectModelStep(
            Step,
            AgentActivityState.Completed,
            durationMs: 5000);

        Assert.Equal("act_22222222222222222222222222222222", activity.ActivityId);
        Assert.Equal(AgentActivityKind.Thinking, activity.Kind);
        Assert.Equal(AgentActivityState.Completed, activity.State);
        Assert.Equal(5000, activity.DurationMs);
        Assert.Null(activity.FileName);
        Assert.Null(activity.Symbol);
        // A step projected without reasoning carries none, and names no stored reasoning.
        // (The record now has a ReasoningPayloadId field, so its ToString names the word.)
        Assert.Null(activity.Detail);
        Assert.Null(activity.ReasoningPayloadId);
    }

    [Theory]
    [InlineData("read", "{\"op\":\"list\",\"path\":\"D:\\\\LLM\"}", "LLM")]
    [InlineData("glob", "{\"pattern\":\"**/*.cs\",\"path\":\"D:\\\\LLM\"}", "LLM")]
    public void Discovery_tools_project_folder_leaf_and_count(string toolId, string argumentsJson, string expectedLeaf)
    {
        var proposal = Proposal(toolId, argumentsJson);
        var receipt = Receipt("{\"entries\":[{},{}],\"count\":2}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            receipt);

        Assert.Equal(AgentActivityKind.Explore, activity.Kind);
        Assert.Equal(2, activity.Count);
        Assert.Equal(expectedLeaf, activity.FileName);
        Assert.Null(activity.Symbol);
        Assert.DoesNotContain("D:\\", activity.FileName, StringComparison.Ordinal);
    }

    [Fact]
    public void Discovery_tool_without_usable_path_projects_no_leaf()
    {
        var proposal = Proposal("read", "{\"op\":\"list\",\"path\":\"D:\\\\\"}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Explore, activity.Kind);
        Assert.Null(activity.FileName);
    }

    [Fact]
    public void Search_projection_keeps_safe_symbol_and_result_count()
    {
        var proposal = Proposal(
            "grep",
            "{\"query\":\"OnChatInputPreviewKeyDown\",\"path\":\"D:\\\\LLM\"}");
        var receipt = Receipt("{\"results\":[{\"path\":\"Views/ChatView.xaml.cs\",\"line\":150}],\"count\":1}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            receipt);

        Assert.Equal(AgentActivityKind.Search, activity.Kind);
        Assert.Equal("OnChatInputPreviewKeyDown", activity.Symbol);
        Assert.Equal(1, activity.Count);
        Assert.Null(activity.FileName);
        Assert.Null(activity.LineStart);
    }

    [Fact]
    public void Read_projection_uses_basename_and_validated_line_range()
    {
        var proposal = Proposal(
            "read",
            "{\"op\":\"read\",\"path\":\"D:\\\\LLM\\\\ChatView.xaml.cs\",\"line_start\":150,\"line_end\":200}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Analyze, activity.Kind);
        Assert.Equal("ChatView.xaml.cs", activity.FileName);
        Assert.Equal(150, activity.LineStart);
        Assert.Equal(200, activity.LineEnd);
        Assert.DoesNotContain("D:\\", activity.FileName, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_file_projection_uses_the_returned_line_range_from_its_receipt()
    {
        var proposal = Proposal(
            "read_file",
            "{\"path\":\"D:\\\\LLM\\\\ChatView.xaml.cs\",\"start_line\":40,\"line_count\":20}");

        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);
        Assert.Equal(AgentActivityKind.Analyze, started.Kind);
        Assert.Null(started.LineStart);
        Assert.Null(started.LineEnd);

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt("{\"path\":\"ChatView.xaml.cs\",\"start_line\":40,\"line_count\":20,\"has_more\":false}"));

        Assert.Equal(40, completed.LineStart);
        Assert.Equal(59, completed.LineEnd);
    }

    [Fact]
    public void Read_file_projection_reports_only_the_lines_actually_returned()
    {
        var proposal = Proposal(
            "read_file",
            "{\"path\":\"notes.txt\",\"start_line\":40,\"line_count\":20}");

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt("{\"path\":\"notes.txt\",\"start_line\":40,\"line_count\":5,\"has_more\":false}"));

        Assert.Equal(40, completed.LineStart);
        Assert.Equal(44, completed.LineEnd);
    }

    [Fact]
    public void Read_file_projection_omits_the_range_when_the_page_returned_no_lines()
    {
        var proposal = Proposal(
            "read_file",
            "{\"path\":\"notes.txt\",\"start_line\":500,\"line_count\":20}");

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt("{\"path\":\"notes.txt\",\"start_line\":500,\"line_count\":0,\"has_more\":false}"));

        Assert.Null(completed.LineStart);
        Assert.Null(completed.LineEnd);
    }

    [Theory]
    [InlineData("{\"start_line\":0,\"line_count\":5}")]
    [InlineData("{\"start_line\":1000000,\"line_count\":2}")]
    [InlineData("{\"start_line\":10}")]
    [InlineData("{\"line_count\":5}")]
    public void Read_file_projection_ignores_unusable_returned_line_counts(string output)
    {
        var proposal = Proposal(
            "read_file",
            "{\"path\":\"notes.txt\",\"start_line\":10,\"line_count\":5}");

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt(output));

        Assert.Null(completed.LineStart);
        Assert.Null(completed.LineEnd);
    }

    [Fact]
    public void Read_projection_keeps_the_legacy_receipt_line_range()
    {
        var proposal = Proposal("read", "{\"op\":\"read\",\"path\":\"notes.txt\"}");

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt("{\"line_start\":10,\"line_end\":20}"));

        Assert.Equal(10, completed.LineStart);
        Assert.Equal(20, completed.LineEnd);
    }

    [Fact]
    public void Edit_projection_reports_only_bounded_line_counts()
    {
        var proposal = Proposal(
            "edit",
            "{\"path\":\"D:\\\\LLM\\\\ChatView.xaml\",\"old_string\":\"old\\ntext\",\"new_string\":\"new\\ntext\\nextra\",\"line_start\":10,\"line_end\":12}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Edit, activity.Kind);
        Assert.Equal("ChatView.xaml", activity.FileName);
        Assert.Equal(10, activity.LineStart);
        Assert.Equal(12, activity.LineEnd);
        Assert.Equal(3, activity.Added);
        Assert.Equal(2, activity.Removed);
        AssertPreview(activity.Detail, "old\ntext", "new\ntext\nextra");
    }

    [Theory]
    [InlineData("edit", "{\"path\":\"a.py\",\"old_string\":\"x = 1\",\"new_string\":\"x = 2\"}", 1, 1)]
    [InlineData("edit", "{\"path\":\"a.py\",\"old_string\":\"x = 1\\n\",\"new_string\":\"\"}", 0, 1)]
    [InlineData("write", "{\"path\":\"a.py\",\"content\":\"one\\ntwo\\n\"}", 2, null)]
    // edit_file arrives as the edit family with an edits array: its counts are summed.
    [InlineData("edit", "{\"path\":\"a.py\",\"edits\":[{\"old_string\":\"a\\nb\",\"new_string\":\"c\"},{\"old_string\":\"x\",\"new_string\":\"y\\nz\\nw\"}]}", 4, 3)]
    [InlineData("edit", "{\"path\":\"a.py\",\"edits\":[{\"old_string\":\"return a + b\",\"new_string\":\"\"}]}", 0, 1)]
    public void Edit_projection_counts_lines_not_line_breaks(string tool, string arguments, int added, int? removed)
    {
        var activity = AgentActivityProjector.ProjectTool(Proposal(tool, arguments), AgentActivityState.Started);

        Assert.Equal(added, activity.Added);
        Assert.Equal(removed, activity.Removed);
    }

    [Theory]
    [InlineData("{\"path\":\"a.py\",\"edits\":[]}")]
    [InlineData("{\"path\":\"a.py\",\"edits\":[{\"old_string\":\"a\"}]}")]
    [InlineData("{\"path\":\"a.py\",\"edits\":[\"not an object\"]}")]
    public void A_malformed_edits_array_reports_no_line_delta(string arguments)
    {
        var activity = AgentActivityProjector.ProjectTool(Proposal("edit", arguments), AgentActivityState.Started);

        Assert.Null(activity.Added);
    }

    [Theory]
    [InlineData("src\\\\App\\\\server.py", "src/App/server.py")]
    [InlineData("./tests/test_server.py", "tests/test_server.py")]
    [InlineData("README.md", "README.md")]
    [InlineData("D:\\\\LLM\\\\server.py", null)]
    [InlineData("/etc/server.py", null)]
    [InlineData("\\\\\\\\host\\\\share\\\\server.py", null)]
    [InlineData("../outside/server.py", null)]
    [InlineData("src/con/server.py", null)]
    [InlineData("src//server.py", null)]
    public void Edit_projection_carries_only_a_safe_workspace_relative_path(string path, string? expected)
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal("edit", $"{{\"path\":\"{path}\",\"old_string\":\"a\",\"new_string\":\"b\"}}"),
            AgentActivityState.Started);

        Assert.Equal(expected, activity.RelativePath);
        Assert.NotNull(activity.FileName);
    }

    [Fact]
    public void Only_edits_carry_a_relative_path()
    {
        var read = AgentActivityProjector.ProjectTool(Proposal("read", "{\"path\":\"src/App.cs\"}"), AgentActivityState.Started);
        Assert.Null(read.RelativePath);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("shell")]
    public void Terminal_projection_keeps_the_path_out_of_metadata(string mode)
    {
        var proposal = Proposal(
            "bash",
            "{\"mode\":\"" + mode + "\",\"command\":\"Get-ChildItem D:\\\\LLM\",\"cwd\":\"D:\\\\LLM\"}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Terminal, activity.Kind);

        // The metadata fields are the ones the row renders as file/line/symbol, and a
        // terminal call has none of them: a path must not arrive through them.
        Assert.Null(activity.FileName);
        Assert.Null(activity.Symbol);
        Assert.Null(activity.LineStart);
        Assert.Null(activity.Count);

        // The command itself is the detail, and the working directory is not part of it.
        Assert.Equal("Get-ChildItem D:\\LLM", activity.Detail);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("shell")]
    public void A_running_terminal_carries_the_command_it_is_running(string mode)
    {
        // The command used to appear only while it waited for an approval decision, so a
        // command the user had approved went dark the moment it started running.
        var proposal = Proposal(
            "bash",
            "{\"mode\":\"" + mode + "\",\"script\":\"dotnet test --nologo\"}");

        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);
        var waiting = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Waiting);

        Assert.Equal("dotnet test --nologo", started.Detail);
        Assert.Equal("dotnet test --nologo", waiting.Detail);
    }

    [Fact]
    public void A_settled_terminal_keeps_the_command()
    {
        // The row has to name the command it ran for as long as a reader can scroll back to
        // it: "Completed Terminal task" said only which kind of tool it was, so two commands
        // in a row were indistinguishable. The outcome is what the state and the colour say.
        var proposal = Proposal(
            "bash",
            "{\"mode\":\"run\",\"executable\":\"rm\",\"arguments\":[\"-rf\",\"node_modules\"]}");

        var completed = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Completed);

        Assert.Equal("rm -rf node_modules", completed.Detail);
    }

    [Fact]
    public void A_started_non_terminal_tool_carries_no_command_detail()
    {
        // The widening applies to terminal calls only: a read or a search must not pick
        // up a detail it never had.
        var proposal = Proposal("read", "{\"op\":\"read\",\"path\":\"README.md\"}");

        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);

        Assert.NotEqual(AgentActivityKind.Terminal, started.Kind);
        Assert.Null(started.Detail);
    }

    [Fact]
    public void Terminal_waiting_approval_projection_carries_command_detail_for_shell_and_run_modes()
    {
        var shellProposal = Proposal(
            "bash",
            "{\"mode\":\"shell\",\"script\":\"git reset --hard HEAD~1\"}");
        var shellActivity = AgentActivityProjector.ProjectTool(
            shellProposal,
            AgentActivityState.Waiting);

        Assert.Equal(AgentActivityKind.Terminal, shellActivity.Kind);
        Assert.Equal(AgentActivityState.Waiting, shellActivity.State);
        Assert.Equal("git reset --hard HEAD~1", shellActivity.Detail);

        var runProposal = Proposal(
            "bash",
            "{\"mode\":\"run\",\"executable\":\"rm\",\"arguments\":[\"-rf\",\"node_modules\"]}");
        var runActivity = AgentActivityProjector.ProjectTool(
            runProposal,
            AgentActivityState.Waiting);

        Assert.Equal(AgentActivityKind.Terminal, runActivity.Kind);
        Assert.Equal(AgentActivityState.Waiting, runActivity.State);
        Assert.Equal("rm -rf node_modules", runActivity.Detail);
    }

    [Theory]
    [InlineData("delete", "Delete")]
    [InlineData("restore", "Restore")]
    public void Delete_and_restore_project_basename_with_label(string op, string label)
    {
        var proposal = Proposal(
            "write",
            "{\"op\":\"" + op + "\",\"path\":\"D:\\\\LLM\\\\obsolete.txt\"}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Edit, activity.Kind);
        Assert.Equal(label, activity.ToolDisplay);
        Assert.Equal("obsolete.txt", activity.FileName);
        Assert.DoesNotContain("D:\\", activity.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Model_step_projection_carries_bounded_detail()
    {
        var activity = AgentActivityProjector.ProjectModelStep(
            Step,
            AgentActivityState.Completed,
            durationMs: 4700,
            detail: "  Considering folder scope.  ");

        Assert.Equal("Considering folder scope.", activity.Detail);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Model_step_projection_drops_blank_detail(string? detail)
    {
        var activity = AgentActivityProjector.ProjectModelStep(
            Step,
            AgentActivityState.Completed,
            detail: detail);

        Assert.Null(activity.Detail);
    }

    [Fact]
    public void Model_step_projection_clamps_oversized_detail()
    {
        var activity = AgentActivityProjector.ProjectModelStep(
            Step,
            AgentActivityState.Completed,
            detail: new string('x', 5_000));

        Assert.Equal(4_000, activity.Detail!.Length);
    }

    [Fact]
    public void Web_search_query_uses_redacted_detail_instead_of_symbol_metadata()
    {
        var proposal = Proposal(
            "web_search",
            "{\"query\":\"latest_release\"}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Web, activity.Kind);
        Assert.Equal("Web search", activity.ToolDisplay);
        Assert.Null(activity.Symbol);
        Assert.Equal("latest_release", activity.Detail);
    }

    [Fact]
    public void A_search_the_free_engines_answered_carries_the_key_notice_for_the_user()
    {
        var proposal = Proposal("web_search", "{\"query\":\"gold price\"}");
        const string notice = "Brave Search rejected the saved API key, so the free engines searched instead.";
        var fellBack = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Completed,
            Receipt("{\"citations\":[],\"fallback\":{\"provider\":\"brave\",\"code\":\"web_search_key_rejected\",\"notice\":\"" + notice + "\"}}"));
        Assert.Equal("gold price\n" + WebSearchFallbackActivity.NoticePrefix + notice, fellBack.Detail);
        Assert.Equal(("gold price", notice), WebSearchFallbackActivity.Split(fellBack.Detail));
        Assert.Equal("gold price — " + notice, WebSearchFallbackActivity.OneLine(fellBack.Detail));

        // A normal search, a started row and a notice that is not the Broker's plain sentence stay the query alone.
        Assert.Equal("gold price", AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Completed,
            Receipt("{\"citations\":[]}")).Detail);
        Assert.Equal("gold price", AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started).Detail);
        Assert.Equal("gold price", AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Completed,
            Receipt("{\"fallback\":{\"notice\":\"line\\nbreak\"}}")).Detail);
        Assert.Equal(("gold price", (string?)null), WebSearchFallbackActivity.Split("gold price"));
    }

    [Fact]
    public void Web_fetch_exposes_only_the_host_without_private_url_metadata()
    {
        var proposal = Proposal(
            "web_fetch",
            "{\"url\":\"https://example.com/secret\"}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Web, activity.Kind);
        Assert.Equal("Fetch", activity.ToolDisplay);
        Assert.Null(activity.Symbol);
        Assert.Null(activity.FileName);
        Assert.Equal("example.com", activity.Detail);
        Assert.DoesNotContain("/secret", activity.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_tool_falls_back_to_generic_status()
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal("unknown.tool", "{\"secret\":\"value\"}"),
            AgentActivityState.Failed,
            Receipt("{\"output\":\"private\"}", code: "denied"));

        Assert.Equal(AgentActivityKind.Status, activity.Kind);
        Assert.Equal(AgentActivityState.Failed, activity.State);
        Assert.Equal("denied", activity.SafeCode);
        Assert.Null(activity.FileName);
        Assert.Null(activity.Symbol);
    }

    [Fact]
    public void Invalid_metadata_is_omitted_instead_of_becoming_a_fallback_payload()
    {
        var proposal = Proposal(
            "read",
            "{\"op\":\"read\",\"path\":\"CON\",\"line_start\":200,\"line_end\":100}");

        var activity = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed);

        Assert.Equal(AgentActivityKind.Analyze, activity.Kind);
        Assert.Null(activity.FileName);
        Assert.Null(activity.LineStart);
        Assert.Null(activity.LineEnd);
        Assert.DoesNotContain("CON", activity.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Status_projection_carries_an_optional_bounded_reason()
    {
        var activity = AgentActivityProjector.ProjectStatus(
            "act_33333333333333333333333333333333",
            AgentActivityState.Waiting,
            "inspection_required",
            "Make one read-only inspection, or send Continue to override.");

        Assert.Equal(AgentActivityKind.Status, activity.Kind);
        Assert.Equal(AgentActivityState.Waiting, activity.State);
        Assert.Equal("inspection_required", activity.SafeCode);
        Assert.Contains("Continue", activity.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Publishing_to_a_failing_sink_does_not_throw_or_change_the_activity()
    {
        var activity = AgentActivityProjector.ProjectStatus("act_33333333333333333333333333333333", AgentActivityState.Completed);

        var exception = Record.Exception(() =>
            AgentActivityProjector.PublishSafe(new ThrowingSink(), Run, activity));

        Assert.Null(exception);
    }

    [Fact]
    public void Dropped_transient_frames_use_a_localized_status_code_and_bounded_count()
    {
        var activity = AgentActivityProjector.ProjectDropped(
            Step,
            toolFrames: false,
            droppedCount: 2_000_000);

        Assert.Equal(AgentActivityKind.Status, activity.Kind);
        Assert.Equal(AgentActivityState.Completed, activity.State);
        Assert.Equal("frames_dropped", activity.SafeCode);
        Assert.Equal(1_000_000, activity.Count);
        Assert.DoesNotContain("D:\\", activity.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ProjectTool_Maps_Read_To_View_Label()
    {
        var proposal = Proposal("read", "{\"op\":\"read\",\"path\":\"D:\\\\LLM\\\\a.txt\"}");
        var activity = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);
        Assert.Equal(AgentActivityKind.Analyze, activity.Kind);
        Assert.Equal("View", activity.ToolDisplay);
    }

    [Fact]
    public void Edit_started_frame_carries_a_bounded_two_pane_preview_in_detail()
    {
        var proposal = Proposal(
            "edit",
            "{\"path\":\"notes.txt\",\"old_string\":\"line one\\nline two\",\"new_string\":\"line one\\nline TWO\"}");

        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Edit, started.Kind);
        AssertPreview(started.Detail, "line one\nline two", "line one\nline TWO");

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt("{\"replacements\":1}"));
        Assert.Null(completed.Detail);
    }

    [Fact]
    public void Edit_file_batch_preview_is_read_from_the_edits_array()
    {
        // edit_file advertises an `edits` array; only the adapter's single old/new pair
        // was read, so every modern edit_file row reached Changes with no preview to open.
        var proposal = Proposal(
            "edit_file",
            "{\"path\":\"notes.txt\",\"edits\":[{\"old_string\":\"one\",\"new_string\":\"1\"},{\"old_string\":\"two\",\"new_string\":\"2\"}]}");

        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Edit, started.Kind);
        Assert.Equal("Edit", started.ToolDisplay);
        AssertPreview(started.Detail, "one\ntwo", "1\n2");
    }

    [Fact]
    public void Edit_preview_rejects_control_chars_and_stays_bounded()
    {
        var control = Proposal(
            "edit",
            "{\"path\":\"notes.txt\",\"old_string\":\"a\\u0001b\",\"new_string\":\"c\"}");
        Assert.Null(AgentActivityProjector.ProjectTool(control, AgentActivityState.Started).Detail);

        var big = Proposal(
            "edit",
            "{\"path\":\"notes.txt\",\"old_string\":\"" + new string('a', 5_000) + "\",\"new_string\":\"b\"}");
        var detail = AgentActivityProjector.ProjectTool(big, AgentActivityState.Started).Detail;
        Assert.NotNull(detail);
        Assert.True(detail.Length <= 4_000);
    }

    [Fact]
    public void Write_started_frame_carries_full_content_preview_in_detail()
    {
        var proposal = Proposal(
            "write",
            "{\"op\":\"write\",\"path\":\"script.js\",\"content\":\"line one\\nline two\"}");

        var started = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Edit, started.Kind);
        Assert.Equal("Write", started.ToolDisplay);
        AssertPreview(started.Detail, string.Empty, "line one\nline two");

        var completed = AgentActivityProjector.ProjectTool(
            proposal,
            AgentActivityState.Completed,
            Receipt("{\"bytes\":42}"));
        Assert.Null(completed.Detail);
    }

    [Fact]
    public void Write_preview_skips_delete_restore_and_empty_content()
    {
        var deleted = Proposal("write", "{\"op\":\"delete\",\"path\":\"old.txt\"}");
        Assert.Null(AgentActivityProjector.ProjectTool(deleted, AgentActivityState.Started).Detail);

        var empty = Proposal("write", "{\"op\":\"write\",\"path\":\"new.txt\",\"content\":\"\"}");
        Assert.Null(AgentActivityProjector.ProjectTool(empty, AgentActivityState.Started).Detail);

        var big = Proposal(
            "write",
            "{\"op\":\"write\",\"path\":\"big.js\",\"content\":\"" + new string('a', 10_000) + "\"}");
        var detail = AgentActivityProjector.ProjectTool(big, AgentActivityState.Started).Detail;
        Assert.NotNull(detail);
        Assert.True(detail.Length <= 4_000);
    }

    [Fact]
    public void ProjectTool_Maps_Unknown_Tool_To_Null_Label()
    {
        var proposal = Proposal("unknown.tool", "{\"query\":\"x\"}");
        var activity = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);
        Assert.Equal(AgentActivityKind.Status, activity.Kind);
        Assert.Null(activity.ToolDisplay);
    }

    [Fact]
    public void Compaction_projection_keeps_only_bounded_counts_and_duration()
    {
        var activity = AgentActivityProjector.ProjectCompaction(
            "run_77777777777777777777777777777777",
            9,
            AgentActivityState.Completed,
            coveredEntries: 12,
            durationMs: 1200);

        Assert.Equal("act_compaction_run_77777777777777777777777777777777_9", activity.ActivityId);
        Assert.Equal(AgentActivityKind.Compaction, activity.Kind);
        Assert.Equal(AgentActivityState.Completed, activity.State);
        Assert.Equal(12, activity.Count);
        Assert.Equal(1200, activity.DurationMs);
        Assert.Null(activity.FileName);
        Assert.Null(activity.Symbol);
    }

    [Fact]
    public void Compaction_projection_clamps_out_of_range_values_and_keeps_the_error_code()
    {
        var activity = AgentActivityProjector.ProjectCompaction(
            "run_77777777777777777777777777777777",
            10,
            AgentActivityState.Failed,
            coveredEntries: -5,
            durationMs: 86_400_001,
            safeCode: "commit_conflict");

        Assert.Equal(AgentActivityKind.Compaction, activity.Kind);
        Assert.Equal(AgentActivityState.Failed, activity.State);
        Assert.Null(activity.Count);
        Assert.Null(activity.DurationMs);
        Assert.Equal("commit_conflict", activity.SafeCode);
    }

    [Fact]
    public void Retry_projection_reuses_bounded_tool_metadata_and_attempt_number()
    {
        var proposal = Proposal(
            "edit",
            "{\"path\":\"D:\\\\LLM\\\\ChatView.xaml\",\"old_string\":\"a\",\"new_string\":\"b\"}");

        var activity = AgentActivityProjector.ProjectRetry(proposal, attempt: 2,
            causeSafeCode: "tool_transport_error");

        Assert.Equal("act_44444444444444444444444444444444_retry", activity.ActivityId);
        Assert.Equal(AgentActivityKind.Retry, activity.Kind);
        Assert.Equal(AgentActivityState.Completed, activity.State);
        Assert.Equal("ChatView.xaml", activity.FileName);
        Assert.Equal("Edit", activity.ToolDisplay);
        Assert.Equal(2, activity.Count);
        Assert.Equal("tool_transport_error", activity.SafeCode);
    }

    /// <summary>
    /// The task-list tool is its own kind, not a nameless status line.
    /// </summary>
    /// <remarks>
    /// It used to match no case in the kind map, so it fell to the default, became a Status
    /// activity, and had its metadata deliberately stripped -- the one row that explains the
    /// plan said nothing about it. Nothing failed; the row simply read "Completed".
    /// </remarks>
    [Fact]
    public void ProjectTool_gives_the_task_list_its_own_kind()
    {
        var proposal = Proposal("todo_write", "{\"todos\":[{\"content\":\"a\",\"status\":\"pending\"}]}");

        var activity = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Todo, activity.Kind);
        Assert.Equal("Plan", activity.ToolDisplay);
    }

    [Fact]
    public void ProjectTool_still_reports_an_unknown_tool_as_a_status_line()
    {
        // The default is for genuinely unknown tools, and must stay that way: giving the
        // task list a case must not swallow everything else.
        var proposal = Proposal("something_new", "{}");

        var activity = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Status, activity.Kind);
    }

    /// <summary>
    /// The advertised read tools name themselves instead of degrading to a status line.
    /// </summary>
    /// <remarks>
    /// read, read_file, list and help carry no <c>op</c> argument, so the op-keyed arms
    /// never matched them and every ordinary file read fell to Status. The feed then
    /// printed "status: in progress" for each read, and the settled row had no pending
    /// tool to merge into, so it read "Tool ... outcome unavailable".
    /// </remarks>
    [Theory]
    [InlineData("read", "{\"path\":\"src\\\\App.jsx\"}", AgentActivityKind.Analyze, "View")]
    [InlineData("read_file", "{\"path\":\"src\\\\App.jsx\"}", AgentActivityKind.Analyze, "View")]
    [InlineData("list", "{\"path\":\"src\"}", AgentActivityKind.Explore, "List")]
    [InlineData("help", "{\"query\":\"approval reasons\"}", AgentActivityKind.Analyze, "Docs")]
    public void ProjectTool_names_the_advertised_read_tools(
        string toolId, string argumentsJson, AgentActivityKind kind, string display)
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal(toolId, argumentsJson), AgentActivityState.Started);

        Assert.Equal(kind, activity.Kind);
        Assert.Equal(display, activity.ToolDisplay);
    }

    /// <summary>
    /// The subagent tools keep the Status kind but name themselves.
    /// </summary>
    /// <remarks>
    /// Without a display name a surface could only print the bare lifecycle code
    /// ("status: in progress") and settle the row as a nameless "Tool ... outcome
    /// unavailable", which is what a run that delegated looked like.
    /// </remarks>
    [Theory]
    [InlineData("agent_spawn", "Spawn subagent")]
    [InlineData("agent_send", "Message subagent")]
    [InlineData("agent_wait", "Wait for subagent")]
    [InlineData("agent_cancel", "Cancel subagent")]
    [InlineData("agent_apply", "Apply subagent")]
    [InlineData("agent_list", "List subagents")]
    [InlineData("team_task_create", "Create task")]
    [InlineData("team_task_list", "List tasks")]
    [InlineData("team_task_get", "Read task")]
    [InlineData("team_task_update", "Update task")]
    public void ProjectTool_names_the_subagent_tools(string toolId, string display)
    {
        var activity = AgentActivityProjector.ProjectTool(
            Proposal(toolId, "{}"), AgentActivityState.Started);

        Assert.Equal(AgentActivityKind.Status, activity.Kind);
        Assert.Equal(display, activity.ToolDisplay);
    }

    [Fact]
    public void ProjectTodos_carries_the_number_of_tasks()
    {
        // The row reads "Planned 4 tasks" from this count, and a replayed row is built from
        // the same projection, so the live and restored feeds agree.
        var activity = AgentActivityProjector.ProjectTodos(
            "act_todo_11111111111111111111111111111111",
            [
                new AgentTodoRow("one", "pending"),
                new AgentTodoRow("two", "in_progress"),
            ]);

        Assert.Equal(2, activity.Count);
        Assert.Equal(2, activity.Todos!.Count);
    }

    [Theory]
    [InlineData("mcp", "{\"op\":\"call\",\"server\":\"github\",\"tool\":\"list_issues\",\"arguments\":\"{}\"}", AgentActivityKind.Mcp, "MCP", "github › list_issues")]
    [InlineData("computer", "{\"action\":\"key\",\"keys\":\"ctrl+s\"}", AgentActivityKind.Computer, "Computer", "key ctrl+s")]
    [InlineData("computer", "{\"action\":\"set_value\",\"app\":\"notepad.exe\",\"x\":1,\"y\":1,\"text\":\"secret\"}", AgentActivityKind.Computer, "Computer", "set_value (6 characters)")]
    [InlineData("skill", "{\"name\":\"invoice-check\"}", AgentActivityKind.Skill, "Skill", "invoice-check")]
    [InlineData("skill", "{\"query\":\"pdf\"}", AgentActivityKind.Skill, "Skill", "search: pdf")]
    [InlineData("run_code", "{\"code\":\"return 1\"}", AgentActivityKind.Program, "Program", null)]
    [InlineData("advisor", "{}", AgentActivityKind.Advisor, "Advisor", null)]
    [InlineData("advisor", "{\"model\":\"claude-opus-5-5\",\"effort\":\"high\"}", AgentActivityKind.Advisor, "Advisor", "claude-opus-5-5 · high effort")]
    public void Tools_that_used_to_fall_to_a_status_line_get_their_own_kind(
        string toolId, string arguments, AgentActivityKind kind, string display, string? detail)
    {
        var activity = AgentActivityProjector.ProjectTool(Proposal(toolId, arguments), AgentActivityState.Started);

        Assert.Equal(kind, activity.Kind);
        Assert.Equal(display, activity.ToolDisplay);
        Assert.Equal(detail, activity.Detail);
        Assert.DoesNotContain("return 1", activity.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("read", "{\"op\":\"list\",\"path\":\"src\"}", AgentActivityKind.Explore, "List")]
    [InlineData("glob", "{\"path\":\"src\",\"pattern\":\"*.cs\"}", AgentActivityKind.Explore, "Glob")]
    [InlineData("read", "{\"op\":\"help\",\"topic\":\"tools\"}", AgentActivityKind.Analyze, "Docs")]
    [InlineData("terminal_read", "{\"execution_id\":\"exec_1\"}", AgentActivityKind.Terminal, "Output")]
    [InlineData("terminal_stop", "{\"execution_id\":\"exec_1\"}", AgentActivityKind.Terminal, "Stop")]
    public void Listing_globbing_docs_and_terminal_follow_ups_are_told_apart(
        string toolId, string arguments, AgentActivityKind kind, string display)
    {
        var activity = AgentActivityProjector.ProjectTool(Proposal(toolId, arguments), AgentActivityState.Completed);

        Assert.Equal(kind, activity.Kind);
        Assert.Equal(display, activity.ToolDisplay);
    }

    [Fact]
    public void A_terminal_row_carries_the_exit_code_its_receipt_reports()
    {
        var proposal = Proposal("run_process", "{\"executable\":\"python\",\"arguments\":[\"-c\",\"exit(7)\"]}");

        var failed = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Failed, Receipt("{\"exit_code\":7}", code: "process_exit_nonzero"));
        var read = AgentActivityProjector.ProjectTool(Proposal("read", "{\"op\":\"read\",\"path\":\"a.txt\"}"),
            AgentActivityState.Completed, Receipt("{\"exit_code\":3}"));

        Assert.Equal(7, failed.ExitCode);
        Assert.Null(read.ExitCode);
        Assert.Null(AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started).ExitCode);
    }

    [Fact]
    public void A_finished_question_row_carries_the_question_and_its_answer()
    {
        var proposal = Proposal("ask_user", "{\"question\":\"Comment bằng ngôn ngữ nào?\",\"options\":[\"Tiếng Việt\",\"Tiếng Anh\"]}");
        var answer = new ToolExecutionReceipt(
            new ExecutionId("exec_55555555555555555555555555555555"),
            new ToolCallId("call_44444444444444444444444444444444"),
            ToolExecutionOutcome.Succeeded,
            "input_answered",
            null,
            sideEffectsPossible: false,
            modelContent: Encoding.UTF8.GetBytes("Tiếng Việt"),
            contentEncoding: Persistence.HarnessPayloadEncoding.Utf8Text);

        var asked = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Started);
        var answered = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Completed, answer);

        var unanswered = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Failed);
        var longAnswer = AgentActivityProjector.ProjectTool(proposal, AgentActivityState.Completed, new ToolExecutionReceipt(
            new ExecutionId("exec_55555555555555555555555555555555"),
            new ToolCallId("call_44444444444444444444444444444444"),
            ToolExecutionOutcome.Succeeded,
            "input_answered",
            null,
            sideEffectsPossible: false,
            modelContent: Encoding.UTF8.GetBytes(new string('x', 8_000)),
            contentEncoding: Persistence.HarnessPayloadEncoding.Utf8Text));

        // A question written over several lines is one line, so the answer stays on line two.
        var multiLine = AgentActivityProjector.ProjectTool(
            Proposal("ask_user", "{\"question\":\"Which one?\\n1. A\\n2. B\"}"), AgentActivityState.Completed, answer);
        Assert.Equal("Which one? 1. A 2. B\n" + AgentActivityProjector.AnswerPrefix + "Tiếng Việt", multiLine.Detail);

        // A long answer is cut to the protocol's detail bound rather than dropping the row.
        Assert.Equal(AgentActivityProjector.MaximumDetailLength, longAnswer.Detail!.Length);
        Assert.EndsWith("…", longAnswer.Detail);
        Assert.Equal("Question", asked.ToolDisplay);
        // While open, the question panel shows the question; the row repeats nothing.
        Assert.Null(asked.Detail);
        Assert.Equal("Comment bằng ngôn ngữ nào?", unanswered.Detail);
        Assert.Equal("Comment bằng ngôn ngữ nào?\n" + AgentActivityProjector.AnswerPrefix + "Tiếng Việt", answered.Detail);
    }

    private static ToolProposal Proposal(string toolId, string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        return new ToolProposal(
            Run,
            Step,
            new ToolCallId("call_44444444444444444444444444444444"),
            "provider_call_1",
            1,
            toolId,
            "1",
            document.RootElement);
    }

    private static ToolExecutionReceipt Receipt(string content, string code = "ok")
    {
        return new ToolExecutionReceipt(
            new ExecutionId("exec_55555555555555555555555555555555"),
            new ToolCallId("call_44444444444444444444444444444444"),
            ToolExecutionOutcome.Succeeded,
            code,
            null,
            sideEffectsPossible: false,
            modelContent: Encoding.UTF8.GetBytes(content),
            contentEncoding: Persistence.HarnessPayloadEncoding.Json);
    }

    private sealed class ThrowingSink : IAgentActivitySink
    {
        public void Publish(RunId runId, AgentActivity activity) => throw new InvalidOperationException("sink_down");
    }
}
