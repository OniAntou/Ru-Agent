using RuAgent.Cli.TerminalGui;
using RuAgent.Cli.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class TgPanelsTests
{
    [Theory]
    [InlineData(false, "previous")]
    [InlineData(true, "next")]
    public void TabbedPickerArrowsResolveNavigationWithoutSubmittingTheDraft(bool right, string expected)
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        var list = new ChoiceList("Customize", [new ChoiceItem("Unavailable", "", "item", Enabled: false)]);
        Task<string?>? pending = null;

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.Composer.Input.Text = "existing draft";
            pending = TgPanelRequests.RequestChoiceAsync(window, list, CancellationToken.None,
                direction => direction > 0 ? "next" : "previous");
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(350), () =>
        {
            app.InjectKey(right ? Key.CursorRight : Key.CursorLeft);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(600), () =>
        {
            Assert.True(pending?.IsCompletedSuccessfully);
            Assert.Equal(expected, pending!.Result);
            Assert.Equal("existing draft", window.Composer.Input.Text);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    [Fact]
    public void Picker_AtShortHeightKeepsTheSelectedChoiceAndFooterVisible()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.Transcript.Append("session list", TranscriptStyle.Prose);
        var items = Enumerable.Range(1, 18)
            .Select(index => new ChoiceItem($"session {index:D2}", "workspace", index.ToString()))
            .ToArray();

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.ShowPicker(
                "sessions",
                items,
                selected: 17,
                footer: "↑↓ select · enter open · esc cancel");
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            ResizeTo(app, 80, 14, () =>
            {
                Assert.Equal(80, app.Driver!.Cols);
                Assert.Equal(14, app.Driver.Rows);
                var text = string.Join('\n', TgSnapshot.Capture(app));
                Assert.Contains("session 18", text, StringComparison.Ordinal);
                Assert.Contains("↑↓ select · enter open · esc cancel", text, StringComparison.Ordinal);
                app.RequestStop();
            });
            return false;
        });

        app.Run(window);
    }

    [Fact]
    public void Picker_ModalHostIsSizedToTheCardNotTheFullEnvelope()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.ShowPicker(
                "sessions",
                [new ChoiceItem("one", "ws", "one")],
                footer: "↑↓ select · enter open · esc cancel");
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            var size = window.ModalPanelSize;
            Assert.NotNull(size);

            var availableWidth = Math.Max(1, window.Viewport.Width - 4);
            var candidateWidth = Math.Max(1, TuiCard.ComputeWidth(availableWidth));
            var maxRows = Math.Max(1, Math.Min(20, window.Viewport.Height - 2));
            var expected = TuiCard.ComposeListFitting(
                candidateWidth,
                maxRows,
                "sessions",
                [new CardItem("one", "ws", true)],
                0,
                "↑↓ select · enter open · esc cancel");

            // The host equals the composed card, not the 20-row modal envelope; otherwise
            // Terminal.Gui paints the difference as an opaque band around the panel.
            Assert.Equal(expected[0].Width, size!.Value.Width);
            Assert.Equal(expected.Count, size.Value.Height);
            Assert.True(size.Value.Height < maxRows);
            app.RequestStop();
            return false;
        });

        app.Run(window);
    }

    [Fact]
    public void Picker_StripsTerminalControlsFromCatalogText()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.Transcript.Append("picker", TranscriptStyle.Prose);

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.ShowPicker(
                "models\u001b[2J",
                [new ChoiceItem("model\u0007name", "provider\u001b]0;pwn\u0007", "model-name")]);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            var text = string.Join('\n', TgSnapshot.Capture(app));
            Assert.DoesNotContain('\u001b', text);
            Assert.DoesNotContain('\u0007', text);
            Assert.Contains("model name", text, StringComparison.Ordinal);
            app.RequestStop();
            return false;
        });

        app.Run(window);
    }

    [Fact]
    public void Approval_AtShortHeightKeepsEveryChoiceAndActionFooterVisible()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.Transcript.Append("approval request", TranscriptStyle.Prose);
        window.Hints.SetRunning(2);
        var prompt = new ApprovalPrompt(
            "external_directory_required_with_a_long_but_safe_summary_code",
            [
                new ApprovalChoice("1 · once", "allow this call", ApprovalPrompt.AllowOnce),
                new ApprovalChoice("2 · deny", "abort this tool call", ApprovalPrompt.Deny),
                new ApprovalChoice("3 · folder", "allow this folder for this session", ApprovalPrompt.AllowDirectory),
                new ApprovalChoice("4 · always", "remember for this project", ApprovalPrompt.AllowAlways),
            ]);

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.ShowApproval(prompt);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            ResizeTo(app, 80, 14, () =>
            {
                Assert.Equal(80, app.Driver!.Cols);
                Assert.Equal(14, app.Driver.Rows);
                var text = string.Join('\n', TgSnapshot.Capture(app));
                Assert.Equal(TgHintsState.WaitingForApproval, window.Hints.ActiveState);
                Assert.Contains("1 · once", text, StringComparison.Ordinal);
                Assert.Contains("2 · deny", text, StringComparison.Ordinal);
                Assert.Contains("3 · folder", text, StringComparison.Ordinal);
                Assert.Contains("4 · always", text, StringComparison.Ordinal);
                Assert.Contains("esc deny", text, StringComparison.Ordinal);
                app.InjectKey(Key.Esc);
                app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
                {
                    Assert.Equal(TgHintsState.Running, window.Hints.ActiveState);
                    Assert.Equal(2, window.Hints.QueuedCount);
                    app.RequestStop();
                    return false;
                });
            });
            return false;
        });

        app.Run(window);
    }

    [Fact]
    public void Enter_on_a_disabled_no_match_row_does_not_confirm()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.Transcript.Append("existing conversation", TranscriptStyle.Prose);
        var confirmed = "sentinel";
        window.PanelConfirmed += value => confirmed = value;

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.FocusComposer();
            window.ShowPicker("models", [new ChoiceItem("gpt-4o", string.Empty, "gpt-4o")]);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            app.InjectKey(new Key('z'));
            app.InjectKey(Key.Enter);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(500), () =>
        {
            Assert.Equal("sentinel", confirmed);
            app.RequestStop();
            return false;
        });

        app.Run(window);
    }

    [Fact]
    public void DismissingPickerRestoresComposerFocusDraftAndCaret()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.Transcript.Append("existing conversation", TranscriptStyle.Prose);
        window.Composer.Input.Text = "keep this draft";
        window.Composer.Input.InsertionPoint = 5;

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            window.FocusComposer();
            window.ShowPicker("models", [new ChoiceItem("model", string.Empty, "model")]);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            // Printable picker input may filter choices but must never reach the draft behind it.
            app.InjectKey(new Key('x'));
            // An unrecognized control chord is consumed by the modal instead of reaching
            // global composer editing bindings.
            app.InjectKey(Key.A.WithCtrl);
            app.InjectKey(Key.Esc);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(500), () =>
        {
            Assert.True(window.Composer.Input.HasFocus);
            Assert.Equal("keep this draft", window.Composer.Input.Text?.ToString());
            Assert.Equal(5, window.Composer.Input.InsertionPoint);
            Assert.Equal(CursorStyle.SteadyBar, window.Composer.Input.Cursor?.Style);
            app.RequestStop();
            return false;
        });

        app.Run(window);
    }

    [Fact]
    public void SlashDropdown_ListsCommandsAboveTheComposer()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.Composer.Input.Text = "/";
        window.ShowSlashDropdown();
        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            var rows = TgSnapshot.Capture(app);
            Assert.Contains("/model", string.Join('\n', rows));
            Assert.Contains("/preset", string.Join('\n', rows));
            Assert.DoesNotContain("/attach", string.Join('\n', rows));
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    [Fact]
    public void ApprovalPanel_RendersChoicesAndEsc()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.ShowApproval("terminal_delete_requires_approval");
        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            var text = string.Join('\n', TgSnapshot.Capture(app));
            Assert.Contains("Allow once", text);
            Assert.Contains("Deny", text);
            Assert.Contains("Always allow in this project", text);
            Assert.Contains("esc deny", text);
            Assert.DoesNotContain("1 ·", text);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    /// <summary>
    /// Task 12's parked finding: the panel must render the caller's built prompt, never a
    /// rebuild from the 60-char truncated summary. A long summary that carries an always
    /// choice would otherwise lose it (the rebuild cannot match the full safe-code).
    /// </summary>
    [Fact]
    public void ApprovalPanel_KeepsCallerBuiltChoices_ForLongSummary()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        var longSafeCode = new string('x', 80) + "_requires_approval";
        var prompt = new ApprovalPrompt(
            longSafeCode,
            [
                new ApprovalChoice("1 · once", "allow this call", ApprovalPrompt.AllowOnce),
                new ApprovalChoice("2 · deny", "abort this tool call", ApprovalPrompt.Deny),
                new ApprovalChoice("3 · always", "allow and remember for this project", ApprovalPrompt.AllowAlways),
            ]);
        window.ShowApproval(prompt);
        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            var text = string.Join('\n', TgSnapshot.Capture(app));
            Assert.Contains("3 · always", text);
            Assert.DoesNotContain("3 · folder", text);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    /// <summary>Task 12's parked finding: the directory decisions must survive the TG path.</summary>
    [Fact]
    public void ApprovalPanel_ShowsFolderAndRememberChoices_WhenThePromptOffersTheDirectory()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        window.ShowApproval(ApprovalPrompt.For("external_directory_required", offerDirectory: true));
        app.AddTimeout(TimeSpan.FromMilliseconds(200), () =>
        {
            var text = string.Join('\n', TgSnapshot.Capture(app));
            Assert.Contains("Allow this folder for this session", text);
            Assert.Contains("Always allow this folder in this project", text);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    /// <summary>
    /// I1: the picker wired for the TG slash commands. Arrow navigation and Enter must
    /// resolve the chosen item's value through <see cref="TgPanelRequests"/>.
    /// </summary>
    [Fact]
    public void Picker_ArrowAndEnter_ResolvesTheChosenValue()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        var list = new ChoiceList("backend",
        [
            new ChoiceItem("OpenAI", string.Empty, "OpenAI"),
            new ChoiceItem("Anthropic", string.Empty, "Anthropic"),
        ]);
        Task<string?>? pending = null;

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () => { window.FocusComposer(); return false; });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            pending = TgPanelRequests.RequestChoiceAsync(window, list, CancellationToken.None);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(400), () =>
        {
            Assert.Contains("Anthropic", string.Join('\n', TgSnapshot.Capture(app)));
            app.InjectKey(Key.CursorDown);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(500), () =>
        {
            app.InjectKey(Key.Enter);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(700), () =>
        {
            // Fail fast rather than await a task a dropped key injection would never resolve.
            Assert.NotNull(pending);
            Assert.True(pending!.IsCompleted);
            Assert.Equal("Anthropic", pending.Result);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    /// <summary>
    /// I1: the masked secret panel accepts typed characters and resolves the exact value,
    /// while the screen only ever shows bullets.
    /// </summary>
    [Fact]
    public void Secret_TypedCharacters_ResolveTheMaskedValue()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        Task<string?>? pending = null;

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () => { window.FocusComposer(); return false; });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            pending = TgPanelRequests.RequestSecretAsync(window, "OpenAI", CancellationToken.None);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(400), () =>
        {
            app.InjectKey(new Key('s'));
            app.InjectKey(new Key('k'));
            app.InjectKey(new Key('-'));
            app.InjectKey(new Key('1'));
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(500), () =>
        {
            var text = string.Join('\n', TgSnapshot.Capture(app));
            Assert.DoesNotContain("sk-1", text);
            Assert.Contains("•", text);
            app.InjectKey(Key.Enter);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(700), () =>
        {
            // Fail fast rather than await a task a dropped key injection would never resolve.
            Assert.NotNull(pending);
            Assert.True(pending!.IsCompleted);
            Assert.Equal("sk-1", pending.Result);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    /// <summary>I1: Escape on the picker resolves null so the command can fall back.</summary>
    [Fact]
    public void Picker_Escape_ResolvesNull()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        var list = new ChoiceList("backend", [new ChoiceItem("OpenAI", string.Empty, "OpenAI")]);
        Task<string?>? pending = null;

        app.AddTimeout(TimeSpan.FromMilliseconds(200), () => { window.FocusComposer(); return false; });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            pending = TgPanelRequests.RequestChoiceAsync(window, list, CancellationToken.None);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(400), () =>
        {
            app.InjectKey(Key.Esc);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(600), () =>
        {
            Assert.NotNull(pending);
            Assert.True(pending!.IsCompleted);
            Assert.Null(pending.Result);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    [Fact]
    public void Choice_and_model_question_are_serialized_and_cannot_consume_each_others_answer()
    {
        using IApplication app = Application.Create(); app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        Task<string?>? first = null; Task<string?>? second = null;
        var stage = 0;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            if (stage == 0)
            {
                first = TgPanelRequests.RequestChoiceAsync(window, new ChoiceList("Customize", [new ChoiceItem("Refresh", "", "refresh")]), default);
                second = TgPanelRequests.RequestQuestionAsync(window, ChatInputWorkflowTests.Question, default);
                stage++; return true;
            }
            if (stage == 1 && window.IsModalPanelOpen)
            {
                Assert.False(second!.IsCompleted);
                app.InjectKey(Key.Enter); stage++; return true;
            }
            if (stage == 2 && window.IsModalPanelOpen && first!.IsCompleted)
            {
                Assert.Equal("refresh", first.Result);
                Assert.False(second!.IsCompleted);
                window.TryPasteText("manual answer"); app.InjectKey(Key.Enter); stage++; return true;
            }
            if (stage == 3 && second!.IsCompleted)
            {
                Assert.Equal("manual answer", second.Result);
                stage++; app.RequestStop(); return false;
            }
            return true;
        });
        app.AddTimeout(TimeSpan.FromSeconds(5), () => { app.RequestStop(); return false; });
        app.Run(window);
        Assert.Equal(4, stage);
    }

    /// <summary>
    /// Drives the ANSI test driver to an exact cell size before opening a panel. The driver can
    /// briefly reject a requested size while its resize settles, so assertions run only after
    /// the reported dimensions match.
    /// </summary>
    private static void ResizeTo(IApplication app, int width, int height, Action then, int attempts = 60)
    {
        var left = attempts;
        var stableTicks = 0;
        void Step()
        {
            if (app.Driver!.Cols == width && app.Driver.Rows == height)
            {
                if (++stableTicks >= 2)
                {
                    then();
                    return;
                }

                app.AddTimeout(TimeSpan.FromMilliseconds(25), () =>
                {
                    Step();
                    return false;
                });
                return;
            }

            stableTicks = 0;

            if (left-- <= 0)
            {
                Assert.Equal(width, app.Driver.Cols);
                Assert.Equal(height, app.Driver.Rows);
                return;
            }

            // Reissue the request until the dimensions persist across two driver turns. The
            // ANSI driver can report the requested size immediately, then restore its prior
            // dimensions while queued resize events settle.
            app.Driver.SetScreenSize(width, height);
            app.AddTimeout(TimeSpan.FromMilliseconds(25), () =>
            {
                Step();
                return false;
            });
        }

        Step();
    }
}
