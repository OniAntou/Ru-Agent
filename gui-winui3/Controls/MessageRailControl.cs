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
    /// to it on click.
    /// </summary>
    /// <remarks>
    /// The window normally follows the transcript: it ends at the last visible
    /// message, so scrolling the transcript slides it along. A mouse wheel over
    /// the ticks scrolls the rail's own content instead, clipping ticks at the
    /// top and bottom of the window, so older messages can be browsed without
    /// moving the transcript. Changing the transcript viewport (or clicking a
    /// tick) snaps the window back to the reader's position.
    ///
    /// The ticks are drawn shapes on one hit-test surface rather than buttons:
    /// the pointer's Y picks the nearest tick, so a dense rail stays steady to
    /// hover. The card never takes hit tests, so it cannot steal the pointer
    /// from the rail and set off a show/hide loop.
    ///
    /// Visible messages are brighter and the last visible message is emphasized.
    /// Hovering lifts the tick under the pointer and, less, its neighbours, by
    /// scaling toward the transcript rather than relaying out.
    /// </remarks>
    public sealed partial class MessageRailControl : Grid
    {
        private const double TickWidth = 8;
        private const double TickThickness = 2;
        private const double TickLeft = 6;
        private const double RestingOpacity = 0.4;
        private const double CardWidth = 300;
        private const double CardGap = 8;
        private const double EdgeInset = 8;
        private const double VerticalInset = 24;

        private static readonly SolidColorBrush FallbackInkBrush = new(Color.FromArgb(255, 241, 245, 249));
        private static readonly SolidColorBrush FallbackMutedBrush = new(Color.FromArgb(255, 148, 163, 184));
        private static readonly SolidColorBrush FallbackSurfaceBrush = new(Color.FromArgb(255, 38, 38, 38));
        private static readonly SolidColorBrush FallbackLineBrush = new(Color.FromArgb(255, 64, 64, 64));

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
        private int _tickCount;
        private double _pitch = MessageRailPolicy.MaxPitch;
        private MessageRailSelection _selection = MessageRailSelection.Empty;
        private int _currentMessage = -1;
        private int _hoverMessage = -1;
        private double _scrollOffset;
        private double _pointerY;
        private bool _pointerInside;
        private bool _browsing;

        /// <summary>Raised with the index of the message the clicked tick stands for.</summary>
        public event EventHandler<int>? MessageInvoked;

        public MessageRailControl()
        {
            Width = MessageRailPolicy.RailWidth;
            HorizontalAlignment = HorizontalAlignment.Left;
            VerticalAlignment = VerticalAlignment.Stretch;
            AutomationProperties.SetName(this, "Message navigation");
            AutomationProperties.SetAutomationId(this, "MessageRail");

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

            Children.Add(_cardLayer);
            Children.Add(_ticks);

            _ticks.PointerMoved += OnTicksPointerMoved;
            _ticks.PointerExited += OnTicksPointerExited;
            _ticks.PointerCanceled += OnTicksPointerExited;
            _ticks.Tapped += OnTicksTapped;
            PointerWheelChanged += OnPointerWheelChanged;
            SizeChanged += (_, _) => Layout();
        }

        public int MessageCount => _entries.Count;

        /// <summary>Replaces the rail's messages; the previews are read only when hovered.</summary>
        public void SetEntries(IReadOnlyList<MessageRailEntry> entries)
        {
            _entries = entries ?? Array.Empty<MessageRailEntry>();
            _selection = MessageRailSelection.Empty;
            _browsing = false;
            _pointerInside = false;
            _hoverMessage = -1;
            HideCard();
            Layout();
        }

        /// <summary>Highlights the messages in view and slides the tick window to follow them.</summary>
        public void SetViewport(MessageRailSelection selection)
        {
            if (_selection == selection) return;
            _selection = selection;
            _browsing = false;
            _scrollOffset = SyncedScrollOffset();
            _currentMessage = selection.IsEmpty ? -1 : selection.LastMessage;
            _hoverMessage = _pointerInside ? MessageAt(_pointerY) : -1;
            RenderTicks();
            ShowHoverCard();
        }

        /// <summary>Drops a manual rail scroll and brings the window back to the transcript viewport.</summary>
        public void FollowViewport()
        {
            if (!_browsing) return;
            _browsing = false;
            _scrollOffset = SyncedScrollOffset();
            _hoverMessage = _pointerInside ? MessageAt(_pointerY) : -1;
            RenderTicks();
            ShowHoverCard();
        }

        private double SyncedScrollOffset()
            => MessageRailPolicy.WindowStart(_entries.Count, _tickCount, _selection) * _pitch;

        private void ShowHoverCard()
        {
            if (_hoverMessage >= 0) ShowCard(_hoverMessage);
            else HideCard();
        }

        private void Layout()
        {
            var available = Math.Max(0, ActualHeight - 2 * VerticalInset);
            var tickCount = MessageRailPolicy.TickCount(_entries.Count, available);
            var pitch = MessageRailPolicy.Pitch(tickCount, available);
            _tickCount = tickCount;
            _pitch = pitch;
            var viewportHeight = Math.Max(0, tickCount * pitch);
            _ticks.Height = viewportHeight;
            _ticks.Clip = new RectangleGeometry { Rect = new Rect(0, 0, MessageRailPolicy.RailWidth, viewportHeight) };
            var synced = SyncedScrollOffset();
            if (_browsing)
            {
                _scrollOffset = Math.Clamp(_scrollOffset, 0, MessageRailPolicy.ScrollMaximum(_entries.Count, tickCount, pitch));
                if (Math.Abs(_scrollOffset - synced) < 0.01) _browsing = false;
            }
            else
            {
                _scrollOffset = synced;
            }
            _currentMessage = _selection.IsEmpty ? -1 : _selection.LastMessage;
            _pointerInside = false;
            _hoverMessage = -1;
            HideCard();
            RenderTicks();
        }

        private void RenderTicks()
        {
            if (_entries.Count == 0 || _tickCount <= 0 || _pitch <= 0)
            {
                for (var i = 0; i < _tickShapes.Count; i++) _tickShapes[i].Visibility = Visibility.Collapsed;
                return;
            }

            var viewportHeight = _tickCount * _pitch;
            var first = Math.Max(0, (int)Math.Floor(_scrollOffset / _pitch));
            var last = Math.Min(_entries.Count - 1, (int)Math.Ceiling((_scrollOffset + viewportHeight) / _pitch) - 1);
            var shapeIndex = 0;
            for (var message = first; message <= last; message++)
            {
                var top = message * _pitch - _scrollOffset + (_pitch - TickThickness) / 2;
                if (top + TickThickness <= 0 || top >= viewportHeight) continue;
                var shape = ShapeAt(shapeIndex++);
                shape.Visibility = Visibility.Visible;
                Canvas.SetTop(shape, top);
                StyleTick(shape, message);
            }
            for (var i = shapeIndex; i < _tickShapes.Count; i++) _tickShapes[i].Visibility = Visibility.Collapsed;
        }

        private Rectangle ShapeAt(int index)
        {
            while (_tickShapes.Count <= index)
            {
                var shape = new Rectangle
                {
                    Width = TickWidth,
                    Height = TickThickness,
                    RadiusX = 1,
                    RadiusY = 1,
                    IsHitTestVisible = false,
                    // Grow from the left end, toward the transcript.
                    CenterPoint = new Vector3(0, (float)(TickThickness / 2), 0),
                };
                if (UiTiming.AnimationsEnabled)
                    shape.ScaleTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(120) };
                Canvas.SetLeft(shape, TickLeft);
                _tickShapes.Add(shape);
                _ticks.Children.Add(shape);
            }
            return _tickShapes[index];
        }

        private void StyleTick(Rectangle shape, int message)
        {
            var emphasized = message == _currentMessage || message == _hoverMessage;
            var visible = MessageRailPolicy.IsVisibleMessage(message, _selection);
            shape.Scale = new Vector3((float)MessageRailPolicy.TickScale(message, _hoverMessage, _currentMessage), 1, 1);
            shape.Fill = emphasized || visible ? Brush("RuInkBrush", FallbackInkBrush) : Brush("RuMutedBrush", FallbackMutedBrush);
            shape.Opacity = emphasized ? 1 : visible ? 0.75 : RestingOpacity;
        }

        private int MessageAt(double y)
        {
            if (_entries.Count == 0 || _pitch <= 0 || !double.IsFinite(y)) return -1;
            var message = (int)Math.Floor((y + _scrollOffset) / _pitch);
            return message >= 0 && message < _entries.Count ? message : -1;
        }

        private void OnTicksPointerMoved(object sender, PointerRoutedEventArgs e)
        {
            _pointerInside = true;
            _pointerY = e.GetCurrentPoint(_ticks).Position.Y;
            var message = MessageAt(_pointerY);
            if (message == _hoverMessage) return;
            _hoverMessage = message;
            RenderTicks();
            ShowHoverCard();
        }

        private void OnTicksPointerExited(object sender, PointerRoutedEventArgs e)
        {
            _pointerInside = false;
            _hoverMessage = -1;
            RenderTicks();
            HideCard();
        }

        private void OnTicksTapped(object sender, TappedRoutedEventArgs e)
        {
            var message = MessageAt(e.GetPosition(_ticks).Y);
            if (message < 0) return;
            e.Handled = true;
            MessageInvoked?.Invoke(this, message);
        }

        private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            var delta = e.GetCurrentPoint(this).Properties.MouseWheelDelta;
            if (delta == 0) return;
            e.Handled = true;
            var next = MessageRailPolicy.ScrollOffset(_scrollOffset, _entries.Count, _tickCount, _pitch, delta);
            if (Math.Abs(next - _scrollOffset) < 0.0001) return;
            _scrollOffset = next;
            _browsing = Math.Abs(_scrollOffset - SyncedScrollOffset()) > 0.01;
            _pointerInside = true;
            _pointerY = e.GetCurrentPoint(_ticks).Position.Y;
            _hoverMessage = MessageAt(_pointerY);
            RenderTicks();
            ShowHoverCard();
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

            // Centre the card on the tick, kept inside the transcript area.
            var ticksTop = (ActualHeight - _ticks.Height) / 2;
            var tickY = ticksTop + message * _pitch - _scrollOffset + _pitch / 2;
            var top = tickY - _card.DesiredSize.Height / 2;
            var maxTop = Math.Max(EdgeInset, ActualHeight - _card.DesiredSize.Height - EdgeInset);
            Canvas.SetTop(_card, Math.Clamp(top, EdgeInset, maxTop));
        }

        private void HideCard() => _card.Visibility = Visibility.Collapsed;

        private static Brush Brush(string resourceKey, Brush fallback)
            => Application.Current?.Resources is { } resources
               && resources.TryGetValue(resourceKey, out var value) && value is Brush brush
                ? brush
                : fallback;
    }
}
