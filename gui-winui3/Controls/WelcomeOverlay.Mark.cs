using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using RuApp.Services;
using Microsoft.UI.Xaml.Shapes;

namespace RuApp.Controls;

/// <summary>The side of a block a stroke starts from.</summary>
internal enum MarkStroke { Up, Right, Down }

/// <summary>
/// The app icon as five blocks on a 4 × 6 grid. Grid cells rather than a scaled drawing,
/// so neighbouring blocks share pixel-rounded edges and show no seams.
/// </summary>
public sealed partial class WelcomeOverlay
{
    private const double CycleMilliseconds = 3200;
    private const double StrokeMilliseconds = 320;
    private const double RetractMilliseconds = 2048;
    // Column, row, column span, row span, stroke direction and start; listed in drawing order.
    private static readonly (int Column, int Row, int Width, int Height, MarkStroke Stroke, double Start)[] MarkCells =
    [
        (0, 0, 1, 6, MarkStroke.Up, 0), (1, 0, 2, 1, MarkStroke.Right, 200), (3, 0, 1, 2, MarkStroke.Down, 360),
        (1, 2, 2, 1, MarkStroke.Right, 500), (3, 3, 1, 3, MarkStroke.Down, 660),
    ];
    private bool _markLooping;
    private readonly Grid _mark = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly List<Rectangle> _blocks = new();

    private void BuildMark()
    {
        for (int column = 0; column < 4; column++) _mark.ColumnDefinitions.Add(new ColumnDefinition());
        for (int row = 0; row < 6; row++) _mark.RowDefinitions.Add(new RowDefinition());
        foreach (var cell in MarkCells)
        {
            var block = new Rectangle();
            Grid.SetColumn(block, cell.Column);
            Grid.SetRow(block, cell.Row);
            Grid.SetColumnSpan(block, cell.Width);
            Grid.SetRowSpan(block, cell.Height);
            _mark.Children.Add(block);
            _blocks.Add(block);
        }

        AutomationProperties.SetAccessibilityView(_mark, AccessibilityView.Raw);
        SizeMark(compact: false);
    }

    private void SizeMark(bool compact)
    {
        if (_mark.Width == (compact ? 64 : 88)) return;
        _mark.Width = compact ? 64 : 88;
        _mark.Height = compact ? 48 : 66;
        // Insets are in pixels, so a running loop is rebuilt for the new size.
        if (_markLooping) { StopBrandMotion(); StartBrandLoop(); }
    }

    /// <summary>
    /// Draws the mark stroke by stroke, holds it, retracts each stroke the way it was drawn and
    /// repeats. A clip, not opacity or movement: every block is either solid or absent.
    /// At rest there is no clip and the mark is complete.
    /// </summary>
    private void StartBrandLoop()
    {
        if (_markLooping || _disposed || _isDismissed || !UiTiming.AnimationsEnabled) return;
        _markLooping = true;
        for (int i = 0; i < _blocks.Count; i++)
        {
            var cell = MarkCells[i];
            var visual = ElementCompositionPreview.GetElementVisual(_blocks[i]);
            var compositor = visual.Compositor;
            // Past the nominal size: layout rounding at 125 % can leave a hairline otherwise.
            float length = (float)(cell.Stroke == MarkStroke.Right ? _mark.Width / 4 * cell.Width : _mark.Height / 6 * cell.Height) + 2;
            var (draw, retract) = cell.Stroke switch
            {
                MarkStroke.Up => (nameof(InsetClip.TopInset), nameof(InsetClip.BottomInset)),
                MarkStroke.Right => (nameof(InsetClip.RightInset), nameof(InsetClip.LeftInset)),
                _ => (nameof(InsetClip.BottomInset), nameof(InsetClip.TopInset)),
            };
            var clip = compositor.CreateInsetClip();
            visual.Clip = clip;
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.7f, 0f), new Vector2(0.2f, 1f));
            // Each start is baked into the keys so every block shares one cycle and never drifts.
            Animate(draw, (cell.Start, length), (cell.Start + StrokeMilliseconds, 0));
            Animate(retract, (cell.Start + RetractMilliseconds, 0), (cell.Start + RetractMilliseconds + StrokeMilliseconds, length));

            void Animate(string inset, (double At, float Value) from, (double At, float Value) to)
            {
                var animation = compositor.CreateScalarKeyFrameAnimation();
                animation.InsertKeyFrame(0f, from.Value);
                animation.InsertKeyFrame((float)(from.At / CycleMilliseconds), from.Value);
                animation.InsertKeyFrame((float)(to.At / CycleMilliseconds), to.Value, ease);
                animation.InsertKeyFrame(1f, to.Value);
                animation.Duration = TimeSpan.FromMilliseconds(CycleMilliseconds);
                animation.IterationBehavior = AnimationIterationBehavior.Forever;
                clip.StartAnimation(inset, animation);
            }
        }
    }

    private void StopBrandMotion()
    {
        _markLooping = false;
        foreach (var block in _blocks) ElementCompositionPreview.GetElementVisual(block).Clip = null;
    }

    /// <summary>Brand green, or grey after an error.</summary>
    private void ApplyMarkTheme()
    {
        var brush = ThemeBrush(_hasError ? "RuMutedBrush" : "RuBrandGreenBrush");
        foreach (var block in _blocks) block.Fill = brush;
    }
}
