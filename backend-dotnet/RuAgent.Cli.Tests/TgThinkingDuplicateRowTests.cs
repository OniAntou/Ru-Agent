using System.Runtime.ExceptionServices;
using RuAgent.Cli.TerminalGui;
using RuAgent.Cli.Tui;
using RuAgent.Client;
using RuAgent.Protocol.Harness;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Xunit;

namespace RuAgent.Cli.Tests;

/// <summary>
/// An open provider-reported thought shares the screen with the pinned live status row.
/// Only one of them may read "Thinking", while settlement still replaces the hidden
/// placeholder in place above the answer its step introduced.
/// </summary>
public sealed class TgThinkingDuplicateRowTests
{
    [Fact]
    public void An_open_thought_shows_only_the_live_Thinking_row_and_settles_above_the_answer()
    {
        WithScreen((view, renderer) =>
        {
            var started = new AgentActivityModel(
                "act_think", AgentActivityKind.Thinking, AgentActivityState.Started,
                null, null, null, null, null, null, null, null, "started", null, null, null);
            renderer.BeginTurn();
            renderer.Transcript.ApplyActivity(started);
            view.UpdateLive(renderer.PresentActivity(100));

            // The plain "  Thinking" placeholder is hidden; the pinned live row is the
            // only visible "Thinking" line, with its spinner and elapsed/tool metrics.
            Assert.NotNull(view.Live);
            Assert.Equal("Thinking", view.Live!.Action);
            Assert.DoesNotContain(Visible(view), text => text.Contains("Thinking", StringComparison.Ordinal));

            renderer.Transcript.AppendAssistant("The answer.\n\n");
            renderer.Transcript.ApplyActivity(started with
            {
                State = AgentActivityState.Completed,
                DurationMs = 2_000,
                Detail = "reasoning note",
            });
            renderer.Transcript.Flush();
            view.UpdateLive(renderer.PresentActivity(100));

            var rows = Visible(view);
            var thought = Array.FindIndex(rows, text => text.Contains("Thought 2.0s", StringComparison.Ordinal));
            var answer = Array.FindIndex(rows, text => text.Contains("The answer", StringComparison.Ordinal));
            Assert.True(thought >= 0, "the settled thought row is missing");
            Assert.True(answer > thought, "the settled thought must precede the answer");
            Assert.DoesNotContain(rows, text => text.Contains("Thinking", StringComparison.Ordinal));
            Assert.NotNull(view.Live);
            Assert.NotEqual("Thinking", view.Live!.Action);
            Assert.True(view.ToggleThoughtAt(thought));
            Assert.Contains(Visible(view), text => text.Contains("reasoning note", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void An_empty_thought_leaves_no_visible_row_after_settling()
    {
        WithScreen((view, renderer) =>
        {
            var started = new AgentActivityModel(
                "act_empty", AgentActivityKind.Thinking, AgentActivityState.Started,
                null, null, null, null, null, null, null, null, "started", null, null, null);
            renderer.BeginTurn();
            renderer.Transcript.ApplyActivity(started);
            view.UpdateLive(renderer.PresentActivity(100));
            Assert.NotNull(view.Live);
            Assert.Equal("Thinking", view.Live!.Action);
            Assert.DoesNotContain(Visible(view), text => text.Contains("Thinking", StringComparison.Ordinal));

            renderer.Transcript.AppendAssistant("The answer.\n\n");
            renderer.Transcript.ApplyActivity(started with
            {
                State = AgentActivityState.Completed,
                DurationMs = 400,
            });
            renderer.Transcript.Flush();
            view.UpdateLive(renderer.PresentActivity(100));

            Assert.DoesNotContain(Visible(view), text =>
                text.Contains("Thinking", StringComparison.Ordinal)
                || text.Contains("Thought", StringComparison.Ordinal));
        });
    }

    private static string[] Visible(TgTranscriptView view) =>
        view.WrappedLines.Select(row => row.Text).ToArray();

    private static void WithScreen(Action<TgTranscriptView, TuiSessionRenderer> action)
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        var writer = new TgTranscriptWriter(app, window.Transcript);
        var renderer = AgentCommands.CreateSessionRenderer(writer);
        Exception? failure = null;
        var ran = false;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try { ran = true; window.Transcript.Frame = new(0, 0, 100, 24); action(window.Transcript, renderer); }
            catch (Exception error) { failure = error; }
            finally { app.RequestStop(); }
            return false;
        });
        app.Run(window);
        Assert.True(ran);
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
