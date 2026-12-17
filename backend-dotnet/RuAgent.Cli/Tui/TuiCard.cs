namespace RuAgent.Cli.Tui;

/// <summary>
/// What a card row is, so the view picks its colours from the role instead of parsing text.
/// </summary>
public enum CardRowKind
{
    /// <summary>An empty row: the air around the title, the search field and the footer.</summary>
    Blank,

    /// <summary>The card heading; its right text says what Escape does.</summary>
    Title,

    /// <summary>Explanatory copy above the choices, such as what an approval is for.</summary>
    Text,

    /// <summary>The filter field; its label is what has been typed so far.</summary>
    Search,

    /// <summary>A plain input row (the masked secret), painted bright like typed content.</summary>
    Field,

    /// <summary>A group heading, painted in the accent colour.</summary>
    Section,

    Item,

    /// <summary>The chosen entry: drawn as a filled bar across the whole card.</summary>
    Selected,

    /// <summary>An entry that cannot be chosen.</summary>
    Disabled,

    Footer,

    /// <summary>A footer that reports a refusal instead of a hint.</summary>
    Alert,
}

/// <summary>One card row: a role, the left label, and optional right-aligned text.</summary>
public sealed record CardRow(CardRowKind Kind, string Label, string? Right = null, TuiToken? RightTone = null);

/// <summary>A selectable card entry, optionally filed under a group heading.</summary>
public sealed record CardItem(
    string Label,
    string? Right = null,
    bool Enabled = true,
    string? Group = null,
    TuiToken? RightTone = null,
    bool Heading = false,
    bool GapBefore = false);

/// <summary>
/// A composed card row: the text is already padded to the card width, so a view only has to
/// paint the background behind it and place it. That keeps every card identical whichever
/// view draws it. A right-aligned segment may carry its own tone (the signed-in checkmark);
/// <see cref="RightStart"/> is its first character in <see cref="Text"/> and
/// <see cref="RightColumn"/> its display column, which differ when the label holds wide
/// characters.
/// </summary>
public sealed record CardLine(
    string Text,
    CardRowKind Kind,
    int Width,
    int? RightStart = null,
    TuiToken? RightTone = null,
    int? RightColumn = null);

/// <summary>
/// A floating card: no border glyphs, the filled surface is the frame. Rows carry a role
/// instead of a colour, so this stays pure arithmetic that snapshot tests can pin without a
/// terminal and the Terminal.Gui view is the only place that decides how a role looks.
/// </summary>
public static class TuiCard
{
    public const int MinWidth = 34;
    public const int MaxWidth = 88;
    public const string EscapeHint = "esc";

    /// <summary>Blank cells kept on each side of a row so the text never touches the edge.</summary>
    public const int PadX = 3;

    /// <summary>A list keeps its blank rows as long as this many entry rows still fit with them.</summary>
    private const int MinPaddedListRows = 5;

    public static int ComputeWidth(int screenWidth) => Math.Clamp(screenWidth - 8, MinWidth, MaxWidth);

    /// <summary>Cells a row may use once the side padding is out.</summary>
    public static int InnerWidth(int width) => Math.Max(1, width - PadX * 2);

    /// <summary>
    /// Rows the frame spends around the body: the title, the search field, the footer and, when
    /// padded, a blank row above the card, below it and after each of those.
    /// </summary>
    public static int FrameRows(bool search, bool footer, bool padded = true)
    {
        var rows = 1 + (search ? 1 : 0) + (footer ? 1 : 0);
        return padded ? rows + 3 + (search ? 1 : 0) + (footer ? 1 : 0) : rows;
    }

    /// <summary>Rows the padded frame spends on a card with no search field and no footer.</summary>
    public const int TuiCardFrameRows = 4;

    /// <summary>
    /// Composes the card at <paramref name="width"/> into rows already padded to that width.
    /// Nothing here paints: the caller knows which terminal surface the card sits on and
    /// supplies the colours, which is why only the role travels with the text.
    /// </summary>
    public static IReadOnlyList<CardLine> Compose(
        int width,
        string title,
        IReadOnlyList<CardRow> body,
        string? footer,
        string? footerRight = null,
        bool fillWidth = false,
        string escape = EscapeHint,
        bool padded = true,
        CardRowKind footerKind = CardRowKind.Footer)
    {
        var w = fillWidth ? Math.Max(1, width) : Math.Clamp(width, MinWidth, MaxWidth);
        return Frame(title, body, footer, footerRight, escape, padded, footerKind)
            .Select(row => Row(w, row))
            .ToList();
    }

    /// <summary>Composes a list card: the search field, the entries and the footer.</summary>
    public static IReadOnlyList<CardLine> ComposeList(
        int width,
        string title,
        IReadOnlyList<CardItem> items,
        int selected,
        int maxVisible,
        string? footer,
        string? search = null,
        bool fillWidth = false,
        bool showCounter = true,
        string escape = EscapeHint,
        bool padded = true,
        CardRowKind footerKind = CardRowKind.Footer) =>
        Compose(
            width,
            title,
            ListRows(items, selected, maxVisible, search),
            footer,
            // A clipped list says where the cursor sits; a short one needs no ratio.
            showCounter && ListRows(items, selected, int.MaxValue).Count > maxVisible
                ? $"{Math.Clamp(selected, 0, items.Count - 1) + 1}/{items.Count}"
                : null,
            fillWidth,
            escape,
            padded,
            footerKind);

    /// <summary>
    /// Composes a list within the rows available. On a short screen it drops the blank rows
    /// first, and only then clips entries around the selected one.
    /// </summary>
    public static IReadOnlyList<CardLine> ComposeListFitting(
        int width,
        int maxRows,
        string title,
        IReadOnlyList<CardItem> items,
        int selected,
        string? footer,
        string? search = null,
        bool showCounter = true,
        bool fillWidth = false,
        string escape = EscapeHint,
        CardRowKind footerKind = CardRowKind.Footer)
    {
        var hasSearch = search is not null;
        var hasFooter = !string.IsNullOrEmpty(footer);
        var needed = ListRows(items, selected, int.MaxValue).Count;
        var padded = maxRows - FrameRows(hasSearch, hasFooter) >= Math.Min(needed, MinPaddedListRows);
        var visible = Math.Max(1, maxRows - FrameRows(hasSearch, hasFooter, padded));
        if (showCounter && !hasFooter && needed > visible)
        {
            // The position counter needs the footer row it is printed on.
            visible = Math.Max(1, maxRows - FrameRows(hasSearch, footer: true, padded));
        }

        return ComposeList(width, title, items, selected, visible, footer, search, fillWidth,
            showCounter, escape, padded, footerKind);
    }

    /// <summary>
    /// Composes a modal card within the rows available. The blank rows are dropped when they
    /// would push a choice off the card.
    /// </summary>
    public static IReadOnlyList<CardLine> ComposeFitting(
        int width,
        int maxRows,
        string title,
        IReadOnlyList<CardRow> body,
        string? footer,
        string escape = EscapeHint) =>
        Compose(width, title, body, footer, escape: escape,
            padded: body.Count + FrameRows(search: false, !string.IsNullOrEmpty(footer)) <= maxRows);

    private static CardLine Row(int width, CardRow row)
    {
        var inner = InnerWidth(width);
        var text = new string(' ', PadX);
        var right = string.Empty;
        if (!string.IsNullOrEmpty(row.Right))
        {
            right = TuiText.Truncate(row.Right, inner);
        }

        // The Escape hint is the first thing to go when it would cut into the title.
        if (row.Kind == CardRowKind.Title
            && TuiText.VisibleWidth(row.Label) + 1 + TuiText.VisibleWidth(right) > inner)
        {
            right = string.Empty;
        }

        var labelRoom = Math.Max(0, inner - TuiText.VisibleWidth(right));
        var label = row.Kind == CardRowKind.Field
            // An input field shows the end of its content: the caret must stay visible even
            // when the typed value overflows the card.
            ? TuiText.Tail(row.Label, labelRoom)
            : TuiText.Truncate(row.Label, labelRoom);
        text += TuiText.Pad(label, labelRoom);
        int? rightStart = null;
        int? rightColumn = null;
        TuiToken? tone = null;
        if (right.Length > 0)
        {
            rightColumn = TuiText.VisibleWidth(text);
            rightStart = text.Length;
            tone = row.RightTone ?? TuiToken.Meta;
            text += right;
        }

        return new CardLine(TuiText.Pad(text, width), row.Kind, width, rightStart, tone, rightColumn);
    }

    /// <summary>
    /// The whole card: a title row that names the Escape action, the body, and a footer only
    /// when there is something to say. Padded cards put a blank row above, below and after the
    /// title, the search field and the body that precedes a footer. The caller supplies the
    /// body so a picker, an approval and a document share one frame.
    /// </summary>
    public static IReadOnlyList<CardRow> Frame(
        string title,
        IReadOnlyList<CardRow> body,
        string? footer,
        string? footerRight = null,
        string escape = EscapeHint,
        bool padded = true,
        CardRowKind footerKind = CardRowKind.Footer)
    {
        var blank = new CardRow(CardRowKind.Blank, string.Empty);
        var rows = new List<CardRow>(body.Count + 8);
        if (padded) rows.Add(blank);
        rows.Add(new CardRow(CardRowKind.Title, title, escape));
        if (padded) rows.Add(blank);
        foreach (var row in body)
        {
            rows.Add(row);
            if (padded && row.Kind == CardRowKind.Search) rows.Add(blank);
        }

        if (!string.IsNullOrEmpty(footer) || !string.IsNullOrEmpty(footerRight))
        {
            if (padded) rows.Add(blank);
            rows.Add(new CardRow(footerKind, footer ?? string.Empty, footerRight));
        }

        if (padded) rows.Add(blank);
        return rows;
    }

    /// <summary>
    /// Body rows for a list of entries: the search field, a heading whenever the group
    /// changes, then one row per entry. The visible window always holds the chosen entry.
    /// </summary>
    public static IReadOnlyList<CardRow> ListRows(
        IReadOnlyList<CardItem> items,
        int selected,
        int maxVisible,
        string? search = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        var rows = new List<CardRow>();
        if (search is not null)
        {
            rows.Add(new CardRow(CardRowKind.Search, search));
        }

        if (items.Count == 0)
        {
            rows.Add(new CardRow(CardRowKind.Disabled, "no matches"));
            return rows;
        }

        var all = new List<CardRow>(items.Count + 4);
        string? group = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Group is { } name && name != group)
            {
                group = name;
                if (all.Count > 0) all.Add(new CardRow(CardRowKind.Blank, string.Empty));
                all.Add(new CardRow(CardRowKind.Section, name));
            }
            else if (items[i].GapBefore && all.Count > 0)
            {
                all.Add(new CardRow(CardRowKind.Blank, string.Empty));
            }

            var kind = items[i].Heading
                ? CardRowKind.Section
                : !items[i].Enabled
                    ? CardRowKind.Disabled
                    : i == selected ? CardRowKind.Selected : CardRowKind.Item;
            all.Add(new CardRow(kind, items[i].Label, items[i].Right, items[i].RightTone));
        }

        var window = Window(all.Count, SelectedRow(all), Math.Max(1, maxVisible));
        rows.AddRange(all.GetRange(window.Start, window.End - window.Start));
        return rows;
    }

    /// <summary>
    /// The card width for a viewport and the number of entry rows that fit in a viewport
    /// height inside the padded frame.
    /// </summary>
    public static (int Width, int VisibleRows) Fit(int screenWidth, int screenHeight)
    {
        var width = ComputeWidth(screenWidth);
        return (width, Math.Max(1, screenHeight - TuiCardFrameRows));
    }

    private static int SelectedRow(IReadOnlyList<CardRow> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Kind == CardRowKind.Selected)
            {
                return i;
            }
        }

        return 0;
    }

    private static (int Start, int End) Window(int count, int selectedRow, int size)
    {
        if (count <= size)
        {
            return (0, count);
        }

        var start = Math.Clamp(selectedRow - size / 2, 0, count - size);
        return (start, start + size);
    }
}
