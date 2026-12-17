using RuAgent.Cli.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;

namespace RuAgent.Cli.TerminalGui;

/// <summary>Searchable command list, drawn as the same card as the pickers.</summary>
public sealed class TgCommandPaletteView : View
{
    private const int CommandColumn = 13;

    /// <summary>Commands that open a new group while the list is unfiltered.</summary>
    private static readonly string[] GroupStarts = ["/new", "/help"];

    private readonly TgCommandPalette _palette;

    public TgCommandPaletteView(TgCommandPalette palette)
    {
        _palette = palette;
        SetScheme(TgPalette.Scheme(TuiToken.Ink));
    }

    internal int MeasureHeight(int width, int availableRows) =>
        Card(width - HaloX(width) * 2, availableRows - TgCard.HaloY * 2).Count + TgCard.HaloY * 2;

    /// <summary>A narrow terminal spends its columns on the commands rather than the margin.</summary>
    private static int HaloX(int width) => width >= TuiCard.MinWidth + TgCard.HaloX * 2 ? TgCard.HaloX : 0;

    private IReadOnlyList<CardLine> Card(int width, int maxRows)
    {
        width = Math.Max(1, width);
        var descriptionWidth = Math.Max(1, TuiCard.InnerWidth(width) - CommandColumn);
        var grouped = _palette.Query.Length == 0;
        var items = _palette.Matches
            .Select(command => new CardItem(
                TuiText.Pad(command.Command, CommandColumn),
                TuiText.Pad(TuiText.Truncate(command.Description, descriptionWidth), descriptionWidth),
                GapBefore: grouped && GroupStarts.Contains(command.Command)))
            .ToList();
        return TuiCard.ComposeListFitting(
            width,
            Math.Max(1, maxRows),
            "Commands",
            items,
            _palette.SelectedIndex,
            _palette.StatusMessage,
            _palette.Query.Length == 0 ? "Search" : "Search " + _palette.Query,
            showCounter: false,
            fillWidth: true,
            footerKind: _palette.StatusMessage is null ? CardRowKind.Footer : CardRowKind.Alert);
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        var width = Viewport.Width;
        var height = Viewport.Height;
        if (width <= 0 || height <= 0)
        {
            return true;
        }

        var lines = Card(width - HaloX(width) * 2, height - TgCard.HaloY * 2);
        for (var i = 0; i < lines.Count && TgCard.HaloY + i < height; i++)
        {
            TgCard.Draw(this, lines[i], HaloX(width), TgCard.HaloY + i);
        }

        return true;
    }

    internal int SelectedIndex => _palette.SelectedIndex;

    private void DrawRow(int row, string text, TuiToken token, int width)
    {
        SetAttribute(TgPalette.Attr(token));
        Move(0, row);
        AddStr(TuiText.Truncate(text, width));
    }
}
