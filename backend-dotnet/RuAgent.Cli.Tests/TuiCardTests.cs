using RuAgent.Cli.TerminalGui;
using RuAgent.Cli.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Xunit;

namespace RuAgent.Cli.Tests;

public sealed class TuiCardTests
{
    private static IReadOnlyList<CardItem> Items(int count) =>
        Enumerable.Range(1, count).Select(i => new CardItem($"model {i:D2}", "Free")).ToList();

    [Fact]
    public void Compose_PadsEveryRowToTheCardWidth()
    {
        var lines = TuiCard.ComposeList(60, "model", Items(3), 0, 8, "footer");

        Assert.All(lines, line => Assert.Equal(60, line.Width));
        Assert.All(lines, line => Assert.Equal(60, TuiText.VisibleWidth(line.Text)));
    }

    [Fact]
    public void Compose_ShowCounterFalse_OmitsTheSelectedRatio()
    {
        var withCounter = string.Join('\n', TuiCard.ComposeList(60, "model", Items(30), 0, 8, null)
            .Select(line => line.Text));
        var withoutCounter = string.Join('\n', TuiCard.ComposeList(
                60, "model", Items(30), 0, 8, null, showCounter: false)
            .Select(line => line.Text));

        Assert.Contains("1/30", withCounter, StringComparison.Ordinal);
        Assert.DoesNotContain("/30", withoutCounter, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_RightTone_AnchorsTheColouredSegmentAtTheRightColumn()
    {
        var lines = TuiCard.ComposeList(
            40,
            "provider",
            [new CardItem("OpenCode Go", "✓", true, null, TuiToken.Ok)],
            0,
            8,
            null);

        var row = Assert.Single(lines, line => line.Kind == CardRowKind.Selected);
        Assert.Equal(TuiToken.Ok, row.RightTone);
        Assert.NotNull(row.RightStart);
        Assert.Equal("✓", row.Text[row.RightStart!.Value..].TrimEnd());
        Assert.Equal(TuiText.VisibleWidth(row.Text[..row.RightStart.Value]), row.RightColumn);
    }

    [Fact]
    public void ChoiceList_HideFooterSuppressesTheCaptionAndCounter()
    {
        var list = new ChoiceList(
            "model",
            [new ChoiceItem("a", string.Empty, "a"), new ChoiceItem("b", string.Empty, "b")],
            hideFooter: true,
            showCounter: false);

        var rendered = string.Join('\n', list.Render(40));

        Assert.DoesNotContain("↑↓", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("1/2", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_PutsABlankRowAroundTheTitleAndNamesTheEscapeKey()
    {
        var lines = TuiCard.ComposeList(60, "model", Items(3), 0, 8, null);

        Assert.Equal(
            [CardRowKind.Blank, CardRowKind.Title, CardRowKind.Blank, CardRowKind.Selected,
                CardRowKind.Item, CardRowKind.Item, CardRowKind.Blank],
            lines.Select(line => line.Kind));
        Assert.StartsWith("   model", lines[1].Text, StringComparison.Ordinal);
        Assert.EndsWith("esc", lines[1].Text.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_SeparatesSearchAndFooterFromTheEntries()
    {
        var lines = TuiCard.ComposeList(60, "model", Items(1), 0, 8, "note", "Search");

        Assert.Equal(
            [CardRowKind.Blank, CardRowKind.Title, CardRowKind.Blank, CardRowKind.Search, CardRowKind.Blank,
                CardRowKind.Selected, CardRowKind.Blank, CardRowKind.Footer, CardRowKind.Blank],
            lines.Select(line => line.Kind));
    }

    [Fact]
    public void ComposeListFitting_DropsTheBlankRowsBeforeClippingEntries()
    {
        var lines = TuiCard.ComposeListFitting(60, 6, "model", Items(5), 0, null);

        Assert.DoesNotContain(lines, line => line.Kind == CardRowKind.Blank);
        Assert.Equal(5, lines.Count(line => line.Kind is CardRowKind.Item or CardRowKind.Selected));
    }

    [Fact]
    public void Compose_DrawsHeadingsAsSectionsAndGapsAsBlankRows()
    {
        var items = new[]
        {
            new CardItem("Anthropic", Enabled: false, Heading: true),
            new CardItem("sonnet"),
            new CardItem("rules", GapBefore: true),
        };

        var kinds = TuiCard.ListRows(items, 1, 8).Select(row => row.Kind);

        Assert.Equal([CardRowKind.Section, CardRowKind.Selected, CardRowKind.Blank, CardRowKind.Item], kinds);
    }

    [Fact]
    public void Compose_MarksTheChosenEntryByItsRoleAlone()
    {
        var lines = TuiCard.ComposeList(60, "model", Items(3), 1, 8, null);

        Assert.Equal(CardRowKind.Selected, lines.Single(l => l.Kind == CardRowKind.Selected).Kind);
        Assert.DoesNotContain(lines, l => l.Text.Contains('●', StringComparison.Ordinal));
        Assert.Equal(2, lines.Count(l => l.Kind == CardRowKind.Item));
    }

    [Fact]
    public void Compose_RightsAlignsTheTrailingText()
    {
        var line = TuiCard
            .ComposeList(60, "model", new[] { new CardItem("gpt", "Free") }, 0, 8, null)
            .Single(l => l.Kind == CardRowKind.Selected);

        var text = TuiText.Strip(line.Text);
        Assert.EndsWith("Free", text.TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(60, TuiText.VisibleWidth(text));
    }

    [Fact]
    public void Compose_AddsAGroupHeadingOnlyWhenTheGroupChanges()
    {
        var items = new[]
        {
            new CardItem("a", Group: "Recent"),
            new CardItem("b", Group: "Recent"),
            new CardItem("c", Group: "OpenCode Go"),
        };

        var lines = TuiCard.ComposeList(60, "model", items, 0, 8, null);
        var sections = lines.Where(l => l.Kind == CardRowKind.Section).Select(l => l.Text.Trim()).ToList();

        Assert.Equal(["Recent", "OpenCode Go"], sections);
    }

    [Fact]
    public void Compose_SeparatesGroupsAndCountsEntriesRatherThanRows()
    {
        var items = new[]
        {
            new CardItem("a", Group: "Today"),
            new CardItem("b", Group: "Yesterday"),
            new CardItem("c", Group: "Older"),
        };

        Assert.Equal(
            [CardRowKind.Section, CardRowKind.Selected, CardRowKind.Blank, CardRowKind.Section, CardRowKind.Item,
                CardRowKind.Blank, CardRowKind.Section, CardRowKind.Item],
            TuiCard.ListRows(items, 0, int.MaxValue).Select(row => row.Kind));

        // Headings make three entries taller than five rows, so the card says it is clipped.
        var clipped = TuiCard.ComposeList(60, "sessions", items, 0, 5, null);
        Assert.Contains(clipped, line => line.Text.Contains("1/3", StringComparison.Ordinal));
    }

    [Fact]
    public void Compose_KeepsTheChosenEntryOnScreen()
    {
        var lines = TuiCard.ComposeList(60, "model", Items(30), 20, 8, null);
        var visible = lines.Where(l => l.Kind is CardRowKind.Item or CardRowKind.Selected).ToList();

        Assert.True(visible.Count <= 9, $"showed {visible.Count} entries");
        Assert.Contains(visible, l => l.Kind == CardRowKind.Selected && l.Text.Contains("model 21", StringComparison.Ordinal));
    }

    [Fact]
    public void Compose_SaysWhenNothingMatches()
    {
        var lines = TuiCard.ComposeList(60, "model", [], 0, 8, null);

        Assert.Contains(lines, l => l.Kind == CardRowKind.Disabled && l.Text.Contains("no matches", StringComparison.Ordinal));
    }

    [Fact]
    public void Compose_ShowsTheSearchFieldOnlyWhenAskedFor()
    {
        Assert.DoesNotContain(
            TuiCard.ComposeList(60, "model", Items(2), 0, 8, null),
            l => l.Kind == CardRowKind.Search);
        Assert.Contains(
            TuiCard.ComposeList(60, "model", Items(2), 0, 8, null, "Search"),
            l => l.Kind == CardRowKind.Search);
    }

    [Fact]
    public void Width_StaysCompactAndNeverBelowTheMinimum()
    {
        Assert.Equal(TuiCard.MinWidth, TuiCard.ComputeWidth(4));
        Assert.Equal(TuiCard.MaxWidth, TuiCard.ComputeWidth(400));
        Assert.Equal(72, TuiCard.ComputeWidth(80));
    }

    [Fact]
    public void Compose_WithoutFooterSpendsOnlyTheTitleAndBlankRowsOnFrame()
    {
        var lines = TuiCard.ComposeList(60, "model", Items(2), 0, 8, null);

        Assert.Equal(2 + TuiCard.TuiCardFrameRows, lines.Count);
        Assert.DoesNotContain(lines, line => line.Text.Contains('─', StringComparison.Ordinal));
    }

    [Fact]
    public void Compose_ShowsTheScrollPositionOnlyWhenTheListIsClipped()
    {
        var clipped = TuiCard
            .ComposeList(60, "model", Items(30), 20, 8, "↑↓ select")
            .Single(line => line.Kind == CardRowKind.Footer);
        var short_ = TuiCard
            .ComposeList(60, "model", Items(3), 1, 8, "↑↓ select")
            .Single(line => line.Kind == CardRowKind.Footer);

        Assert.EndsWith("21/30", TuiText.Strip(clipped.Text).TrimEnd(), StringComparison.Ordinal);
        Assert.StartsWith("↑↓ select", TuiText.Strip(clipped.Text).TrimStart(), StringComparison.Ordinal);
        Assert.DoesNotContain("/3", TuiText.Strip(short_.Text), StringComparison.Ordinal);
    }
}

/// <summary>
/// The card has to look like a card, which is a claim about pixels and not about text: these
/// read the driver's cell buffer and check the fill behind the rows and the reversed colours
/// on the chosen entry.
/// </summary>
public sealed class TgCardTests
{
    private static readonly ChoiceItem[] Models =
    [
        new("Space Bunny Free Default / OpenCode", "Free", "a"),
        new("Muse Spark 1.3 Free Default", "Free", "b"),
        new("GPT-6 Luna", string.Empty, "c"),
    ];

    private static void WithPicker(Action<IApplication> assert)
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        app.AddTimeout(TimeSpan.FromMilliseconds(150), () =>
        {
            window.FocusComposer();
            window.ShowPicker("model", Models);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(500), () =>
        {
            assert(app);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    [Fact]
    public void Picker_FillsTheCardInsteadOfDrawingABorder()
    {
        WithPicker(app =>
        {
            var rows = TgSnapshot.Capture(app);
            var screen = string.Join('\n', rows);
            var card = rows.Where(row => row.Contains("   Model", StringComparison.Ordinal)).ToList();

            Assert.Single(card);
            // Three entries are read at a glance; the search field waits for typing.
            Assert.DoesNotContain("Search", screen, StringComparison.Ordinal);
            Assert.DoesNotContain("╭", string.Join('\n', rows.TakeWhile(row => !row.Contains("┌", StringComparison.Ordinal))), StringComparison.Ordinal);
            Assert.DoesNotContain("│", card[0], StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Picker_PaintsTheCardFillBehindEveryRow()
    {
        WithPicker(app =>
        {
            var rows = TgSnapshot.Capture(app);
            var titleRow = Array.FindIndex(rows, row => row.Contains("   Model", StringComparison.Ordinal));
            Assert.True(titleRow > 0);

            var expected = TgPalette.ToColor(TgPalette.CardBgRgb());
            Assert.Equal(expected, TgSnapshot.CellAttribute(app, titleRow, 20).Background);
        });
    }

    [Fact]
    public void Picker_ReversesTheChosenEntryOntoTheHighlightBar()
    {
        WithPicker(app =>
        {
            var rows = TgSnapshot.Capture(app);
            var chosen = Array.FindIndex(rows, row => row.Contains("Space Bunny", StringComparison.Ordinal));
            Assert.True(chosen > 0);

            var attr = TgSnapshot.CellAttribute(app, chosen, 20);
            Assert.Equal(TgPalette.ToColor(TgPalette.CardSelectionRgb()), attr.Background);
            Assert.Equal(TgPalette.ToColor(TgPalette.CardOnSelectionRgb()), attr.Foreground);

            // An entry that is not chosen keeps the card fill, so only one row is a bar.
            var other = Array.FindIndex(rows, row => row.Contains("Muse Spark", StringComparison.Ordinal));
            Assert.Equal(
                TgPalette.ToColor(TgPalette.CardBgRgb()),
                TgSnapshot.CellAttribute(app, other, 20).Background);
        });
    }

    [Fact]
    public void Picker_DrawsTheTitleBrightOnTheCardFill()
    {
        WithPicker(app =>
        {
            var rows = TgSnapshot.Capture(app);
            var titleRow = Array.FindIndex(rows, row => row.Contains("   Model", StringComparison.Ordinal));
            Assert.True(titleRow > 0);
            var col = rows[titleRow].IndexOf("Model", StringComparison.Ordinal);

            var attr = TgSnapshot.CellAttribute(app, titleRow, col);
            Assert.Equal(TgPalette.ToColor(TuiToken.Bright), attr.Foreground);
            Assert.Equal(TgPalette.ToColor(TgPalette.CardBgRgb()), attr.Background);
            // No rule sits between the title and the first row.
            Assert.DoesNotContain('─', rows[titleRow + 1]);
        });
    }

    [Fact]
    public void Picker_DeleteKey_RequestsTheRowUnderTheCursorOnlyWhenAllowed()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        var requested = new List<string>();
        app.AddTimeout(TimeSpan.FromMilliseconds(150), () =>
        {
            window.FocusComposer();
            window.PanelDeleteRequested += value => requested.Add(value);
            window.ShowPicker("sessions", Models, allowDelete: false);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            app.InjectKey(Key.Delete);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(450), () =>
        {
            // A picker without the delete affordance ignores the key.
            Assert.Empty(requested);
            window.ShowPicker("sessions", Models, allowDelete: true);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(600), () =>
        {
            app.InjectKey(Key.Delete);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(800), () =>
        {
            Assert.Equal(["a"], requested);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }

    [Fact]
    public void TypingInThePicker_NarrowsTheCard()
    {
        using IApplication app = Application.Create();
        app.Init(DriverRegistry.Names.ANSI);
        using var window = TgChatWindow.Build();
        app.AddTimeout(TimeSpan.FromMilliseconds(150), () =>
        {
            window.FocusComposer();
            window.ShowPicker("model", Models);
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(300), () =>
        {
            app.InjectKey(new Terminal.Gui.Input.Key('l'));
            app.InjectKey(new Terminal.Gui.Input.Key('u'));
            app.InjectKey(new Terminal.Gui.Input.Key('n'));
            return false;
        });
        app.AddTimeout(TimeSpan.FromMilliseconds(600), () =>
        {
            var rows = TgSnapshot.Capture(app);
            var card = string.Join('\n', rows.Where(row => row.Trim().Length > 0));

            // The search field carries what was typed and the list is down to the one match.
            Assert.Contains("Search lun", card, StringComparison.Ordinal);
            Assert.Contains("GPT-6 Luna", card, StringComparison.Ordinal);
            Assert.DoesNotContain("Muse Spark", card, StringComparison.Ordinal);
            app.RequestStop();
            return false;
        });
        app.Run(window);
    }
}
