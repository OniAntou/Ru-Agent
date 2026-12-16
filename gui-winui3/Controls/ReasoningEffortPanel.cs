using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Controls;

/// <summary>
/// The composer's reasoning panel: one segmented choice, built into a flyout's container.
/// The chat composer and a subagent's composer share it, so the two read the same.
/// </summary>
/// <remarks>
/// A pill marks the segment the pointer or the keys are on and glides between
/// segments. Clicking or pressing Enter commits the marked effort and closes the
/// panel, and leaving without a commit changes nothing. Each segment carries its
/// <see cref="ReasoningEffortDescriptions"/> sentence for screen readers only. A model
/// that offers only its default shows a single dimmed segment and says so.
///
/// The container takes the focus and the segments are not tab stops, so Tab leaves
/// the flyout rather than walking the buttons to get out of it.
/// </remarks>
internal sealed class ReasoningEffortPanel(StackPanel container)
{
    // The flyout's content width at its 300px minimum (12px padding each side), the track's padding, and the room each label keeps from
    // the edges of the pill.
    private const double MinimumContentWidth = 276;
    private const double TrackChrome = 6;
    private const double SegmentInset = 12;

    private readonly List<Button> _rows = new();
    private readonly List<TextBlock> _labels = new();
    private readonly List<string> _efforts = new();
    private OptionListKeyboard _keyboard = new(0, _ => { }, () => { });
    private Border? _pill;
    private Grid? _segments;
    private bool _pillPlaced;
    private Action<string>? _commit;
    private Action? _hide;

    /// <summary>Fills the container; <paramref name="commit"/> gets the chosen effort after <paramref name="hide"/>.</summary>
    public void Build(IReadOnlyList<ProviderReasoningOption> options, string? selectedEffort, string modelLabel,
        Action<string> commit, Action hide)
    {
        Detach();
        container.Children.Clear();
        _rows.Clear();
        _labels.Clear();
        _efforts.Clear();
        _pillPlaced = false;
        _commit = commit;
        _hide = hide;
        bool adjustable = options.Count > 1;

        var resources = Application.Current.Resources;
        var font = (FontFamily)resources["RuUiFontFamily"];
        var muted = (Brush)resources["RuMutedBrush"];
        var rowStyle = (Style)resources["RuOptionRowStyle"];

        container.Children.Add(new TextBlock
        {
            Text = $"Reasoning effort · {modelLabel}",
            FontFamily = font,
            FontSize = AppearanceResources.ScaleFont(12),
            Foreground = muted,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(4, 2, 4, 8),
        });

        var segments = new Grid();
        var pill = new Border
        {
            Background = (Brush)resources["RuAccentSoftBrush"],
            CornerRadius = UiCornerRadius.Control,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
        };
        Grid.SetColumnSpan(pill, Math.Max(1, options.Count));
        segments.Children.Add(pill);
        _pill = pill;
        _segments = segments;

        int selectedIndex = 0;
        foreach (var option in options)
        {
            bool isSelected = string.Equals(option.Value, selectedEffort, StringComparison.OrdinalIgnoreCase);
            string label = option.Label ?? option.Value;
            int index = _rows.Count;
            if (isSelected) selectedIndex = index;

            segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var text = new TextBlock
            {
                Text = Capitalize(label),
                FontFamily = font,
                FontSize = AppearanceResources.ScaleFont(12.5),
                Foreground = muted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var button = new Button
            {
                Style = rowStyle,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Padding = new Thickness(0),
                MinHeight = 30,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Content = text,
                Tag = index,
            };
            AutomationProperties.SetName(button, $"Reasoning effort: {label}");
            AutomationProperties.SetHelpText(button, ReasoningEffortDescriptions.For(option.Value));
            button.PointerEntered += OnRowPointerEntered;
            button.Click += OnRowClicked;
            Grid.SetColumn(button, index);
            segments.Children.Add(button);
            _rows.Add(button);
            _labels.Add(text);
            _efforts.Add(option.Value);
        }

        container.Width = ContentWidth(_labels);
        segments.SizeChanged += OnSegmentsSizeChanged;
        container.Children.Add(new Border
        {
            Background = (Brush)resources["RuCanvasBrush"],
            CornerRadius = UiCornerRadius.Inset,
            Padding = new Thickness(3),
            Opacity = adjustable ? 1 : 0.55,
            Child = segments,
        });

        // A model with one fixed level says why the track is dimmed.
        if (!adjustable)
        {
            container.Children.Add(new TextBlock
            {
                Text = ReasoningEffortDescriptions.NotAdjustable,
                FontFamily = font,
                FontSize = AppearanceResources.ScaleFont(12),
                Foreground = muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 8, 4, 2),
            });
        }

        _keyboard = new OptionListKeyboard(_rows.Count, Commit, () => _hide?.Invoke());
        _keyboard.CursorChanged += OnCursorChanged;
        _keyboard.MoveCursor(selectedIndex);

        container.Focus(FocusState.Programmatic);
    }

    /// <summary>The flyout closed: stop following the segments' size.</summary>
    public void Detach()
    {
        if (_segments is not null) _segments.SizeChanged -= OnSegmentsSizeChanged;
    }

    /// <summary>The container's key handler: Left and Right walk the segments, Enter and Space commit.</summary>
    public void HandleKeyDown(KeyRoutedEventArgs e)
    {
        // The segments run left to right, so Left and Right walk them like Up and Down.
        if (e.Key is Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right)
        {
            _keyboard.MoveCursorBy(e.Key == Windows.System.VirtualKey.Left ? -1 : 1);
            e.Handled = true;
            return;
        }

        // No text field holds the focus here, so Space is free to commit.
        if (_keyboard.HandleKey(e.Key, spaceActivates: true)) e.Handled = true;
    }

    internal static string Capitalize(string label) =>
        string.IsNullOrEmpty(label) ? label : char.ToUpperInvariant(label[0]) + label[1..];

    /// <summary>
    /// The segments share the width equally (the pill is one segment wide), so every
    /// segment must fit the widest label at the SemiBold weight the cursor gives it.
    /// The label is measured rather than assumed because the user picks the UI font.
    /// The width is fixed so the header wraps instead of widening the flyout.
    /// </summary>
    private static double ContentWidth(IReadOnlyList<TextBlock> labels)
    {
        double widest = 0;
        foreach (var label in labels)
        {
            var weight = label.FontWeight;
            label.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            label.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, label.DesiredSize.Width);
            label.FontWeight = weight;
        }

        double segments = labels.Count * (Math.Ceiling(widest) + SegmentInset) + TrackChrome;
        return Math.Max(MinimumContentWidth, segments);
    }

    private void Commit(int index)
    {
        if (index < 0 || index >= _efforts.Count) return;
        _hide?.Invoke();
        _commit?.Invoke(_efforts[index]);
    }

    /// <summary>
    /// The pointer is the cursor, exactly as in the model picker: one marked segment,
    /// so "what will Enter pick" has a single answer whichever device the user reached for.
    /// </summary>
    private void OnRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is Button { Tag: int index }) _keyboard.MoveCursor(index, show: false);
    }

    private void OnRowClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int index }) Commit(index);
    }

    // The pill is as wide as one segment; it is sized, and put under the cursor, once
    // the segments have a width.
    private void OnSegmentsSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_pill is null || _rows.Count == 0 || e.NewSize.Width <= 0) return;
        _pill.Width = e.NewSize.Width / _rows.Count;
        _pill.Height = e.NewSize.Height;
        MovePill(Math.Max(0, _keyboard.Cursor), animate: false);
        _pillPlaced = true;
    }

    private void MovePill(int index, bool animate)
    {
        if (_pill is null || _segments is null || _rows.Count == 0) return;
        double width = _segments.ActualWidth / _rows.Count;
        UiMotion.SlideX(_pill, index * width, animate);
    }

    private void OnCursorChanged(int index)
    {
        var resources = Application.Current.Resources;
        var ink = (Brush)resources["RuInkBrush"];
        var muted = (Brush)resources["RuMutedBrush"];
        for (int i = 0; i < _labels.Count; i++)
        {
            _labels[i].Foreground = i == index ? ink : muted;
            _labels[i].FontWeight = i == index
                ? Microsoft.UI.Text.FontWeights.SemiBold
                : Microsoft.UI.Text.FontWeights.Normal;
        }

        MovePill(index, animate: _pillPlaced);
    }
}
