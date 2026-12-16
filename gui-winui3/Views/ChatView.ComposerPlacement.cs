using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using RuApp.Services;

namespace RuApp.Views;

/// <summary>
/// Where the composer stands: under the greeting in the middle of an empty chat, docked
/// at the bottom once there is a transcript. The change is a layout switch hidden by a
/// transform-only slide from the old position.
/// </summary>
public sealed partial class ChatView
{
    // The composer's row takes this share of the view while the chat is empty, which puts
    // greeting and composer together a little above the middle. It is a minimum: a long
    // draft or a prompt card grows the row instead of being clipped.
    private const double CenteredComposerRowShare = 0.58;

    private bool _composerCentered;
    private Storyboard? _composerSlide;
    private EventHandler<object>? _composerSlidePending;

    private void SetComposerCentered(bool centered)
    {
        if (_composerCentered == centered)
        {
            ApplyComposerPlacement();
            return;
        }

        bool animate = UiTiming.AnimationsEnabled && RootGrid.IsLoaded && RootGrid.ActualHeight > 0;
        // Read before stopping a slide in flight, so a reversal starts where the eye is.
        double inputFrom = animate ? TopInRoot(InputContainer) : 0;
        double heroFrom = animate && !centered ? TopInRoot(WelcomeHeroPanel) : 0;
        StopComposerSlide();

        _composerCentered = centered;
        ApplyComposerPlacement();
        if (!animate)
        {
            return;
        }

        // LayoutUpdated runs after the new positions are known and before they are drawn.
        _composerSlidePending = (_, _) =>
        {
            RootGrid.LayoutUpdated -= _composerSlidePending;
            _composerSlidePending = null;
            if (!centered)
            {
                // The greeting fades out where it stood instead of following its row down.
                WelcomeHeroSlide.Y = heroFrom - (TopInRoot(WelcomeHeroPanel) - WelcomeHeroSlide.Y);
            }

            PlayComposerSlide(inputFrom - TopInRoot(InputContainer));
        };
        RootGrid.LayoutUpdated += _composerSlidePending;
    }

    private void ApplyComposerPlacement()
    {
        RootGrid.RowDefinitions[2].MinHeight = _composerCentered
            ? RootGrid.ActualHeight * CenteredComposerRowShare
            : 0;
        InputContainer.VerticalAlignment = _composerCentered ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        WelcomeHeroPanel.VerticalAlignment = _composerCentered ? VerticalAlignment.Bottom : VerticalAlignment.Center;
    }

    private double TopInRoot(UIElement element) =>
        element.TransformToVisual(RootGrid).TransformPoint(default).Y;

    private void PlayComposerSlide(double offset)
    {
        if (Math.Abs(offset) < 1)
        {
            return;
        }

        InputContainerSlide.Y = offset;
        var slide = new DoubleAnimation
        {
            To = 0,
            Duration = TimeSpan.FromMilliseconds(260),
            EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(slide, InputContainerSlide);
        Storyboard.SetTargetProperty(slide, "Y");

        var storyboard = new Storyboard();
        storyboard.Children.Add(slide);
        storyboard.Completed += (_, _) =>
        {
            if (!ReferenceEquals(_composerSlide, storyboard))
            {
                return;
            }

            storyboard.Stop();
            InputContainerSlide.Y = 0;
            _composerSlide = null;
        };
        _composerSlide = storyboard;
        storyboard.Begin();
    }

    private void StopComposerSlide()
    {
        if (_composerSlidePending is not null)
        {
            RootGrid.LayoutUpdated -= _composerSlidePending;
            _composerSlidePending = null;
        }

        _composerSlide?.Stop();
        _composerSlide = null;
        InputContainerSlide.Y = 0;
    }
}
