using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using RuApp.Services;
using Windows.Foundation;
using Windows.UI;

namespace RuApp.Controls
{
    /// <summary>One message on the rail: its caption and how to preview it on hover.</summary>
    public readonly record struct MessageRailEntry(Func<MessageRailPreview> Preview, string Caption);

    /// <summary>
    /// A scrollable window of ticks in the transcript gutter for the newest
    /// messages at the viewport, that previews a message on hover and jumps
    /// to it on click. Its state and placement live in
    /// <see cref="MessageRailPresenter"/>; this control only draws them and hosts
    /// the preview card.
    /// </summary>
    public sealed partial class MessageRailControl : Grid
    {
        private const double TickWidth = 8;
        private const double TickLeft = 6;
        private const double RestingOpacity = 0.4;
        private const double CardWidth = 300;
        private const double CardGap = 8;

        private static readonly SolidColorBrush FallbackInkBrush = new(Color.FromArgb(255, 227, 229, 233));
        private static readonly SolidColorBrush FallbackMutedBrush = new(Color.FromArgb(255, 157, 163, 174));
    private static readonly SolidColorBrush FallbackSurfaceBrush = new(Color.FromArgb(255, 36, 38, 44));
    private static readonly SolidColorBrush FallbackLineBrush = new(Color.FromArgb(255, 58, 62, 71));
    private static readonly SolidColorBrush FallbackAccentBrush = new(Color.FromArgb(255, 122, 162, 247));

    private readonly MessageRailPresenter _presenter = new();
        private readonly Canvas _ticks = new()
        {
            Background = new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
            Width = MessageRailPolicy.RailWidth,
        };
        private readonly Canvas _cardLayer = new() { IsHitTestVisible = false };
        private readonly Border _card;
        private readonly TextBlock _cardCaption;
        private readonly TextBlock _cardTitle;
        private readonly TextBlock _cardBody;
    private readonly List<Rectangle> _tickShapes = new();
    private IReadOnlyList<MessageRailEntry> _entries = Array.Empty<MessageRailEntry>();
    private readonly Border _focusRing;
    private readonly TextBlock _keyboardStatus;
    private int _keyboardMessage = -1;

    /// <summary>Raised with the index of the message the clicked tick stands for.</summary>
    public event EventHandler<int>? MessageInvoked;

        public MessageRailControl()
        {
            Width = MessageRailPolicy.RailWidth;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetName(this, "Message navigation");
            AutomationProperties.SetAutomationId(this, "MessageRail");
            // Keyboard and assistive-technology entry: Tab lands on the rail, arrow keys
            // move the selection, Enter jumps to it. The ticks themselves are decoration.
            IsTabStop = true;
            AutomationProperties.SetHelpText(this,
                "Use Up and Down to move between messages; Enter jumps to the selected message.");

            _cardCaption = new TextBlock
            {
                FontSize = AppearanceResources.ScaleFont(11.5),
                Foreground = Brush("RuMutedBrush", FallbackMutedBrush),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            _cardTitle = new TextBlock
            {
                FontSize = AppearanceResources.ScaleFont(13),
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("RuInkBrush", FallbackInkBrush),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
            };
            _cardBody = new TextBlock
            {
                FontSize = AppearanceResources.ScaleFont(12.5),
                Foreground = Brush("RuMutedBrush", FallbackMutedBrush),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 3,
            };
            if (Application.Current?.Resources.TryGetValue("RuUiFontFamily", out var font) == true && font is FontFamily family)
            {
                _cardCaption.FontFamily = family;
                _cardTitle.FontFamily = family;
                _cardBody.FontFamily = family;
            }

            var cardText = new StackPanel { Spacing = 3 };
            cardText.Children.Add(_cardCaption);
            cardText.Children.Add(_cardTitle);
            cardText.Children.Add(_cardBody);
            _card = new Border
            {
                Width = CardWidth,
                Padding = new Thickness(12, 10, 12, 10),
                Background = Brush("RuBackdropSurfaceBrush", FallbackSurfaceBrush),
                BorderBrush = Brush("RuHairlineBrush", FallbackLineBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = UiCornerRadius.Card,
                Child = cardText,
                Visibility = Visibility.Collapsed,
            };
            Canvas.SetLeft(_card, MessageRailPolicy.RailWidth + CardGap);
            _cardLayer.Children.Add(_card);

            _focusRing = new Border
            {
                BorderBrush = Brush("RuAccentBrush", FallbackAccentBrush),
                BorderThickness = new Thickness(1),
                CornerRadius = UiCornerRadius.MicroPill,
                Margin = new Thickness(1, MessageRailPresenter.VerticalInset, 1, MessageRailPresenter.VerticalInset),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
            };
            // The rail's own name is static; the selection changes are announced through
            // a polite live region so a screen reader hears which message the arrows reach.
            _keyboardStatus = new TextBlock
            {
                Width = 0,
                Height = 0,
                Opacity = 0,
                IsHitTestVisible = false,
            };
            AutomationProperties.SetLiveSetting(
                _keyboardStatus, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

            Children.Add(_cardLayer);
            Children.Add(_ticks);
            Children.Add(_focusRing);
            Children.Add(_keyboardStatus);

            _ticks.PointerMoved += OnTicksPointerMoved;
            _ticks.PointerExited += OnTicksPointerExited;
            _ticks.PointerCanceled += OnTicksPointerExited;
            _ticks.Tapped += OnTicksTapped;
            PointerWheelChanged += OnPointerWheelChanged;
            KeyDown += OnRailKeyDown;
            GotFocus += OnRailGotFocus;
            LostFocus += OnRailLostFocus;
            SizeChanged += (_, _) => Layout();
        }

        public int MessageCount => _entries.Count;

        /// <summary>Replaces the rail's messages; the previews are read only when hovered.</summary>
        public void SetEntries(IReadOnlyList<MessageRailEntry> entries)
        {
            _entries = entries ?? Array.Empty<MessageRailEntry>();
            _keyboardMessage = -1;
            _keyboardStatus.Text = string.Empty;
            _presenter.Reset(_entries.Count, ActualHeight);
            SyncViewportGeometry();
            HideCard();
            RenderTicks();
        }

        /// <summary>Highlights the messages in view and slides the tick window to follow them.</summary>
        public void SetViewport(MessageRailSelection selection)
        {
            if (!_presenter.SetViewport(selection)) return;
            RenderTicks();
            ShowHoverCard();
        }

        /// <summary>Drops a manual rail scroll and brings the window back to the transcript viewport.</summary>
        public void FollowViewport()
        {
            if (!_presenter.FollowViewport()) return;
            RenderTicks();
            ShowHoverCard();
        }

        private void Layout()
        {
            _presenter.Layout(_entries.Count, ActualHeight);
            SyncViewportGeometry();
            RenderTicks();
            ShowHoverCard();
        }

        private void SyncViewportGeometry()
        {
            var viewportHeight = Math.Max(0, _presenter.ViewportHeight);
            _ticks.Height = viewportHeight;
            _ticks.Clip = new RectangleGeometry { Rect = new Rect(0, 0, MessageRailPolicy.RailWidth, viewportHeight) };
        }

        private void RenderTicks()
        {
            var ticks = _presenter.Ticks();
            for (var i = 0; i < ticks.Count; i++)
            {
                var tick = ticks[i];
                var shape = ShapeAt(i);
                shape.Visibility = Visibility.Visible;
                Canvas.SetTop(shape, tick.Top);
                shape.Scale = new Vector3((float)tick.Scale, 1, 1);
                shape.Fill = tick.Emphasized || tick.Visible
                    ? Brush("RuInkBrush", FallbackInkBrush)
                    : Brush("RuMutedBrush", FallbackMutedBrush);
                shape.Opacity = tick.Emphasized ? 1 : tick.Visible ? 0.75 : RestingOpacity;
            }
            for (var i = ticks.Count; i < _tickShapes.Count; i++) _tickShapes[i].Visibility = Visibility.Collapsed;
        }

        private Rectangle ShapeAt(int index)
        {
            while (_tickShapes.Count <= index)
            {
                var shape = new Rectangle
                {
                    Width = TickWidth,
                    Height = MessageRailPresenter.TickThickness,
                    RadiusX = 1,
                    RadiusY = 1,
                    IsHitTestVisible = false,
                    // Grow from the left end, toward the transcript.
                    CenterPoint = new Vector3(0, (float)(MessageRailPresenter.TickThickness / 2), 0),
                };
                if (UiTiming.AnimationsEnabled)
                    shape.ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) };
                Canvas.SetLeft(shape, TickLeft);
                _tickShapes.Add(shape);
                _ticks.Children.Add(shape);
            }
            return _tickShapes[index];
        }

        private void OnTicksPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_presenter.PointerMoved(e.GetCurrentPoint(_ticks).Position.Y)) return;
            RenderTicks();
            ShowHoverCard();
        }

        private void OnTicksPointerExited(object sender, PointerRoutedEventArgs e)
        {
            _presenter.PointerExited();
            RenderTicks();
            ShowHoverCard();
        }

        private void OnTicksTapped(object sender, TappedRoutedEventArgs e)
        {
            var message = _presenter.MessageAt(e.GetPosition(_ticks).Y);
            if (message < 0) return;
            e.Handled = true;
            if (FocusState != FocusState.Unfocused)
            {
                _keyboardMessage = message;
                AnnounceKeyboardSelection();
            }
            MessageInvoked?.Invoke(this, message);
        }

        private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
            if (delta == 0) return;
            e.Handled = true;
            if (!_presenter.Wheel(e.GetCurrentPoint(_ticks).Position.Y, delta)) return;
            RenderTicks();
            ShowHoverCard();
        }

        /// <summary>
        /// Arrow keys move the selection between messages, Home/End jump to the ends,
        /// Enter or Space opens the selected message, and Escape puts the preview away
        /// without leaving the rail. The pointer paths keep their existing behaviour.
        /// </summary>
        private void OnRailKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (_entries.Count == 0) return;
            switch (e.Key)
            {
                case Windows.System.VirtualKey.Down:
                    SelectKeyboardMessage(MessageRailKeyboard.Step(_keyboardMessage, _entries.Count, 1));
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.Up:
                    SelectKeyboardMessage(MessageRailKeyboard.Step(_keyboardMessage, _entries.Count, -1));
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.Home:
                    SelectKeyboardMessage(0);
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.End:
                    SelectKeyboardMessage(_entries.Count - 1);
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.Enter:
                case Windows.System.VirtualKey.Space:
                    if (_keyboardMessage >= 0)
                    {
                        e.Handled = true;
                        MessageInvoked?.Invoke(this, _keyboardMessage);
                    }
                    break;
                case Windows.System.VirtualKey.Escape:
                    if (_keyboardMessage >= 0)
                    {
                        e.Handled = true;
                        ClearKeyboardSelection();
                    }
                    break;
            }
        }

        private void OnRailGotFocus(object sender, RoutedEventArgs e)
        {
            _focusRing.Visibility = Visibility.Visible;
            if (_entries.Count == 0) return;
            if (_keyboardMessage < 0 || _keyboardMessage >= _entries.Count)
            {
                var start = _presenter.HoverMessage >= 0 ? _presenter.HoverMessage : _presenter.CurrentMessage;
                _keyboardMessage = start >= 0 && start < _entries.Count ? start : 0;
            }
            AnnounceKeyboardSelection();
            ShowCard(_keyboardMessage);
        }

        private void OnRailLostFocus(object sender, RoutedEventArgs e)
        {
            _focusRing.Visibility = Visibility.Collapsed;
            _keyboardMessage = -1;
            _keyboardStatus.Text = string.Empty;
            HideCard();
        }

        private void SelectKeyboardMessage(int message)
        {
            if (_entries.Count == 0) return;
            _keyboardMessage = Math.Clamp(message, 0, _entries.Count - 1);
            AnnounceKeyboardSelection();
            ShowCard(_keyboardMessage);
        }

        private void ClearKeyboardSelection()
        {
            _keyboardMessage = -1;
            _keyboardStatus.Text = string.Empty;
            HideCard();
        }

        private void AnnounceKeyboardSelection()
        {
            if (_keyboardMessage < 0 || _keyboardMessage >= _entries.Count)
            {
                _keyboardStatus.Text = string.Empty;
                return;
            }

            _keyboardStatus.Text = $"{_keyboardMessage + 1} of {_entries.Count}: {_entries[_keyboardMessage].Caption}";
        }

        private void ShowHoverCard()
        {
            // The pointer preview wins while hovering; otherwise a keyboard selection
            // keeps its card up so the arrow keys have somewhere to point.
            var message = _presenter.HoverMessage >= 0 ? _presenter.HoverMessage : _keyboardMessage;
            if (message >= 0) ShowCard(message);
            else HideCard();
        }

        private void ShowCard(int message)
        {
            if (message < 0 || message >= _entries.Count)
            {
                HideCard();
                return;
            }

            var entry = _entries[message];
            var preview = entry.Preview();
            _cardCaption.Text = entry.Caption;
            _cardTitle.Text = preview.Title;
            _cardBody.Text = preview.Body;
            _cardBody.Visibility = preview.Body.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _card.Visibility = Visibility.Visible;
            _card.Measure(new Size(CardWidth, double.PositiveInfinity));
            Canvas.SetTop(_card, _presenter.CardTop(message, _card.DesiredSize.Height, ActualHeight));
        }

        private void HideCard() => _card.Visibility = Visibility.Collapsed;

    private static Brush Brush(string resourceKey, Brush fallback)
        => Application.Current?.Resources is { } resources
               && resources.TryGetValue(resourceKey, out var value) && value is Brush brush
                ? brush
                : fallback;
    }
}

/// <summary>
/// Pure keyboard stepping for the message rail, kept apart from WinUI so the
/// start and edge rules can be tested directly.
/// </summary>
internal static class MessageRailKeyboard
{
    /// <summary>
    /// The message a vertical step lands on. With no selection, Down starts at the
    /// first message and Up at the newest; at either end the selection stays put.
    /// </summary>
    internal static int Step(int current, int count, int direction)
    {
        if (count <= 0) return -1;
        if (current < 0 || current >= count) return direction < 0 ? count - 1 : 0;
        return Math.Clamp(current + Math.Sign(direction), 0, count - 1);
    }
}
