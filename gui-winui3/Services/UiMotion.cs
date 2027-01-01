using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace RuApp.Services
{
    /// <summary>
    /// Shared shell motion for surfaces that appear, leave and swap content: a
    /// fade-and-lift entrance, a fade-and-drop exit that reports back once the
    /// element has left the screen, and a dip-faded content swap. Composition runs
    /// the animations off the UI thread, and every entry point degrades to the plain
    /// state change when the reader has animations off, so callers keep one path.
    /// </summary>
    public static class UiMotion
    {
        // Three steps: leaving, a routine arrival, a modal arrival.
        private const double QuickMilliseconds = 120;
        private const double StandardMilliseconds = 180;
        public const double EntranceMilliseconds = StandardMilliseconds;
        public const double ExitMilliseconds = QuickMilliseconds;
        public const double SwapOutMilliseconds = QuickMilliseconds;
        public const double SwapInMilliseconds = StandardMilliseconds;
        public const double ModalEnterMilliseconds = 240;
        public const double ModalExitMilliseconds = QuickMilliseconds;
        private const float ModalEnterScale = 0.97f;
        private const float ModalExitScale = 0.985f;
        public const double BrushFadeMilliseconds = 140;
        public const double StateFadeMilliseconds = 120;
        private const double RiseDistance = 8;

        /// <summary>
        /// The collapse callback runs after the animation plus this slack, so the
        /// element is already invisible when the layout drops it.
        /// </summary>
        private const double CompletionSlackMilliseconds = 40;

        /// <summary>
        /// Fades an element in and lifts it into place. A <paramref name="delayMilliseconds"/>
        /// holds it invisible first, so a run of cards can arrive one after another.
        /// </summary>
        public static void Enter(FrameworkElement element, double delayMilliseconds = 0)
        {
            ArgumentNullException.ThrowIfNull(element);
            if (!UiTiming.AnimationsEnabled)
            {
                Reset(element);
                return;
            }

            try
            {
                var visual = ElementVisual(element);
                visual.Opacity = 0f;
                visual.Properties.InsertVector3(TranslationProperty, new Vector3(0f, (float)RiseDistance, 0f));
                Animate(visual, toOpacity: 1f, translationY: 0f, EntranceMilliseconds, delayMilliseconds);
            }
            catch (Exception error)
            {
                Trace("enter", error);
                Reset(element);
            }
        }

        /// <summary>
        /// Fades an element out and drops it, then runs <paramref name="completed"/>
        /// — typically collapsing the element. Callers re-check their desired state
        /// in the callback, because a surface can be asked back before it has gone.
        /// </summary>
        public static void Exit(FrameworkElement element, Action? completed = null)
        {
            ArgumentNullException.ThrowIfNull(element);
            if (!UiTiming.AnimationsEnabled)
            {
                Reset(element);
                completed?.Invoke();
                return;
            }

            try
            {
                var visual = ElementVisual(element);
                Animate(visual, toOpacity: 0f, translationY: (float)RiseDistance, ExitMilliseconds, leaving: true);
                After(ExitMilliseconds + CompletionSlackMilliseconds, completed);
            }
            catch (Exception error)
            {
                Trace("exit", error);
                Reset(element);
                completed?.Invoke();
            }
        }

        /// <summary>
        /// Dip-fades a host around a content swap: the host fades out, the swap runs
        /// while it is invisible, and it fades back in. A swap that throws still
        /// leaves the host visible.
        /// </summary>
        public static void SwapContent(FrameworkElement host, Action swap)
        {
            ArgumentNullException.ThrowIfNull(host);
            ArgumentNullException.ThrowIfNull(swap);
            if (!UiTiming.AnimationsEnabled)
            {
                Reset(host);
                swap();
                return;
            }

            try
            {
                var visual = ElementVisual(host);
                Animate(visual, toOpacity: 0f, translationY: 0f, SwapOutMilliseconds, leaving: true);
                After(SwapOutMilliseconds, () => CompleteSwap(swap,
                    () => Animate(ElementVisual(host), toOpacity: 1f, translationY: 0f, SwapInMilliseconds),
                    () => Reset(host)));
            }
            catch (Exception error)
            {
                Trace("swap", error);
                Reset(host);
                swap();
            }
        }

        internal static void CompleteSwap(Action swap, Action reveal, Action restoreVisibility)
        {
            try
            {
                swap();
                reveal();
            }
            catch
            {
                // The timer's error handler reports the failure, but cannot reveal
                // a host left transparent by a failed mount or composition call.
                restoreVisibility();
                throw;
            }
        }

        /// <summary>
        /// Shows or hides a small panel: showing plays the entrance once. Hiding
        /// collapses at once unless <paramref name="animateExit"/> asks for the exit,
        /// and a show during that exit cancels the pending collapse.
        /// <paramref name="gone"/> runs once the panel has really collapsed.
        /// </summary>
        public static void SetVisible(FrameworkElement? element, bool visible, bool animateExit = false, Action? gone = null)
        {
            if (element is null)
            {
                return;
            }

            if (!visible)
            {
                if (!animateExit || element.Visibility != Visibility.Visible)
                {
                    EndLeaving(element);
                    element.Visibility = Visibility.Collapsed;
                    gone?.Invoke();
                    return;
                }

                if (IsLeaving(element))
                {
                    return;
                }

                var token = new object();
                Leaving.Add(element, token);
                // A card on its way out takes no more clicks.
                element.IsHitTestVisible = false;
                Exit(element, () =>
                {
                    if (!Leaving.TryGetValue(element, out var current) || !ReferenceEquals(current, token))
                    {
                        return;
                    }

                    EndLeaving(element);
                    element.Visibility = Visibility.Collapsed;
                    Reset(element);
                    gone?.Invoke();
                });
                return;
            }

            bool returning = EndLeaving(element);
            bool wasVisible = element.Visibility == Visibility.Visible;
            element.Visibility = Visibility.Visible;
            if (!wasVisible || returning)
            {
                Enter(element);
            }
        }

        /// <summary>Whether an element is still drawn only because its exit is playing.</summary>
        public static bool IsLeaving(FrameworkElement element) => Leaving.TryGetValue(element, out _);

        private static readonly ConditionalWeakTable<FrameworkElement, object> Leaving = new();

        private static bool EndLeaving(FrameworkElement element)
        {
            if (!Leaving.Remove(element))
            {
                return false;
            }

            element.IsHitTestVisible = true;
            return true;
        }

        /// <summary>
        /// Opens a modal: the overlay (scrim and card) fades in where it is while the
        /// card alone grows to size, so the dim never slides across the window.
        /// </summary>
        public static void EnterModal(FrameworkElement overlay, FrameworkElement card)
        {
            ArgumentNullException.ThrowIfNull(overlay);
            ArgumentNullException.ThrowIfNull(card);
            Reset(overlay);
            if (!UiTiming.AnimationsEnabled)
            {
                card.Scale = Vector3.One;
                return;
            }

            try
            {
                var visual = ElementVisual(overlay);
                visual.Opacity = 0f;
                Animate(visual, toOpacity: 1f, translationY: 0f, ModalEnterMilliseconds);
                overlay.UpdateLayout();
                ScaleCard(card, ModalEnterScale, 1f, ModalEnterMilliseconds, EnterCurve(visual.Compositor));
            }
            catch (Exception error)
            {
                Trace("modal enter", error);
                Reset(overlay);
                card.Scale = Vector3.One;
            }
        }

        /// <summary>Closes a modal: a quicker fade in place while the card settles back a little.</summary>
        public static void ExitModal(FrameworkElement overlay, FrameworkElement card, Action completed)
        {
            ArgumentNullException.ThrowIfNull(overlay);
            ArgumentNullException.ThrowIfNull(card);
            ArgumentNullException.ThrowIfNull(completed);
            if (!UiTiming.AnimationsEnabled)
            {
                Reset(overlay);
                card.Scale = Vector3.One;
                completed();
                return;
            }

            try
            {
                var visual = ElementVisual(overlay);
                Animate(visual, toOpacity: 0f, translationY: 0f, ModalExitMilliseconds, leaving: true);
                ScaleCard(card, null, ModalExitScale, ModalExitMilliseconds, ExitCurve(visual.Compositor));
                After(ModalExitMilliseconds + CompletionSlackMilliseconds, completed);
            }
            catch (Exception error)
            {
                Trace("modal exit", error);
                Reset(overlay);
                completed();
            }
        }

        // The modal cards cast their shadow through UIElement.Translation, so they are
        // scaled through the same UIElement properties, not through their hand-out visual.
        private static void ScaleCard(
            FrameworkElement card, float? from, float to, double milliseconds, CompositionEasingFunction ease)
        {
            card.CenterPoint = new Vector3((float)card.ActualWidth / 2f, (float)card.ActualHeight / 2f, 0f);
            var scale = CompositionTarget.GetCompositorForCurrentThread().CreateVector3KeyFrameAnimation();
            scale.Target = "Scale";
            if (from is { } start)
            {
                scale.InsertKeyFrame(0f, new Vector3(start, start, 1f));
            }

            scale.InsertKeyFrame(1f, new Vector3(to, to, 1f), ease);
            scale.Duration = TimeSpan.FromMilliseconds(milliseconds);
            card.StartAnimation(scale);
        }

        // One curve for arriving and one for leaving, in both animation systems.
        private static CompositionEasingFunction EnterCurve(Compositor compositor) =>
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1f), new Vector2(0.3f, 1f));

        private static CompositionEasingFunction ExitCurve(Compositor compositor) =>
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(1f, 1f));

        /// <summary>The storyboard counterpart of the composition arrival curve.</summary>
        public static EasingFunctionBase StoryboardEnterEase() =>
            new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 };

        /// <summary>The storyboard counterpart of the composition leaving curve.</summary>
        public static EasingFunctionBase StoryboardExitEase() =>
            new CubicEase { EasingMode = EasingMode.EaseIn };

        // The fade runs on a fresh brush that only carries a colour, so a source
        // brush's Opacity (the hairline) has to travel in the alpha channel.
        private static Windows.UI.Color EffectiveColor(SolidColorBrush? brush)
        {
            if (brush is null)
            {
                return Microsoft.UI.Colors.Transparent;
            }

            var color = brush.Color;
            color.A = (byte)Math.Round(color.A * brush.Opacity);
            return color;
        }

        /// <summary>
        /// Cross-fades one brush-valued property to <paramref name="target"/>. The
        /// theme brushes are shared instances, so animating one of those would repaint
        /// every element that uses it: each fade builds a private solid-colour brush
        /// and animates that instead. Non-solid targets (a gradient, or a reader with
        /// animations off) are applied instantly.
        /// </summary>
        public static void FadeBrush(
            DependencyObject owner,
            DependencyProperty property,
            Brush? target,
            double milliseconds = BrushFadeMilliseconds)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(property);

            if (!UiTiming.AnimationsEnabled || target is not null and not SolidColorBrush)
            {
                owner.SetValue(property, target);
                return;
            }

            // Read the live colour first: replacing the brush strands the old one,
            // and with it the animated value a second fade would start from.
            var from = EffectiveColor(owner.GetValue(property) as SolidColorBrush);
            var to = EffectiveColor(target as SolidColorBrush);
            if (from == to)
            {
                return;
            }

            try
            {
                var brush = new SolidColorBrush(from);
                owner.SetValue(property, brush);
                var animation = new ColorAnimation
                {
                    To = to,
                    Duration = TimeSpan.FromMilliseconds(milliseconds),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };
                Storyboard.SetTarget(animation, brush);
                Storyboard.SetTargetProperty(animation, "Color");
                var storyboard = new Storyboard();
                storyboard.Children.Add(animation);
                storyboard.Begin();
            }
            catch (Exception error)
            {
                Trace("brush fade", error);
                owner.SetValue(property, target);
            }
        }

        /// <summary>Fades one element's opacity to a target; instant with animations off.</summary>
        public static void FadeOpacity(FrameworkElement element, double target)
        {
            ArgumentNullException.ThrowIfNull(element);
            if (!UiTiming.AnimationsEnabled)
            {
                element.Opacity = target;
                return;
            }

            try
            {
                var fade = new DoubleAnimation
                {
                    To = target,
                    Duration = TimeSpan.FromMilliseconds(StateFadeMilliseconds),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };
                Storyboard.SetTarget(fade, element);
                Storyboard.SetTargetProperty(fade, "Opacity");
                var storyboard = new Storyboard();
                storyboard.Children.Add(fade);
                storyboard.Begin();
            }
            catch (Exception error)
            {
                Trace("opacity fade", error);
                element.Opacity = target;
            }
        }

        public const double SlideMilliseconds = 180;

        /// <summary>
        /// Moves an element sideways to <paramref name="x"/> (relative to its layout slot)
        /// with an eased glide, for a marker that follows a selection. With
        /// <paramref name="animate"/> false, or with animations off, it jumps.
        /// </summary>
        public static void SlideX(FrameworkElement element, double x, bool animate = true)
        {
            ArgumentNullException.ThrowIfNull(element);
            try
            {
                var visual = ElementVisual(element);
                visual.StopAnimation(TranslationProperty);
                var target = new Vector3((float)x, 0f, 0f);
                if (!animate || !UiTiming.AnimationsEnabled)
                {
                    visual.Properties.InsertVector3(TranslationProperty, target);
                    return;
                }

                var ease = EnterCurve(visual.Compositor);
                var glide = visual.Compositor.CreateVector3KeyFrameAnimation();
                glide.InsertKeyFrame(1f, target, ease);
                glide.Duration = TimeSpan.FromMilliseconds(SlideMilliseconds);
                visual.StartAnimation(TranslationProperty, glide);
            }
            catch (Exception error)
            {
                Trace("slide", error);
            }
        }

        /// <summary>
        /// Starts an element at a vertical offset from its layout slot and glides it
        /// back to zero. Used for sidebar rows after a chevron toggle; a new call
        /// stops the previous glide so rapid toggles retarget instead of stacking.
        /// </summary>
        internal static void GlideVertically(FrameworkElement element, double offset, double milliseconds)
        {
            ArgumentNullException.ThrowIfNull(element);
            try
            {
                var visual = ElementVisual(element);
                visual.StopAnimation(TranslationProperty);
                if (!UiTiming.AnimationsEnabled || Math.Abs(offset) < 0.5)
                {
                    visual.Properties.InsertVector3(TranslationProperty, Vector3.Zero);
                    return;
                }

                visual.Properties.InsertVector3(TranslationProperty, new Vector3(0f, (float)offset, 0f));
                var ease = EnterCurve(visual.Compositor);
                var glide = visual.Compositor.CreateVector3KeyFrameAnimation();
                glide.InsertKeyFrame(1f, Vector3.Zero, ease);
                glide.Duration = TimeSpan.FromMilliseconds(milliseconds);
                visual.StartAnimation(TranslationProperty, glide);
            }
            catch (Exception error)
            {
                Trace("vertical glide", error);
            }
        }

        /// <summary>Stops a vertical glide and returns the element to its layout slot.</summary>
        internal static void StopTranslation(FrameworkElement element)
        {
            ArgumentNullException.ThrowIfNull(element);
            try
            {
                var visual = ElementVisual(element);
                visual.StopAnimation(TranslationProperty);
                visual.Properties.InsertVector3(TranslationProperty, Vector3.Zero);
            }
            catch (Exception error)
            {
                Trace("stop translation", error);
            }
        }

        /// <summary>Returns an element to full opacity and no translation.</summary>
        public static void Reset(FrameworkElement element)
        {
            ArgumentNullException.ThrowIfNull(element);
            try
            {
                var visual = ElementVisual(element);
                visual.StopAnimation("Opacity");
                visual.StopAnimation(TranslationProperty);
                visual.Opacity = 1f;
                visual.Properties.InsertVector3(TranslationProperty, Vector3.Zero);
            }
            catch (Exception error)
            {
                Trace("reset", error);
                element.Opacity = 1;
            }
        }

        /// <summary>
        /// The composition property the motion moves. <c>Translation</c> adds to the
        /// element's layout position; <c>Offset</c> is that position, so animating it
        /// moved an element away from its column: the content frame, laid out right of
        /// the sidebar, was drawn from the window's left edge over the sidebar.
        /// </summary>
        private const string TranslationProperty = "Translation";

        /// <summary>
        /// The XAML element's container visual, with its translation enabled.
        /// <c>GetElementVisual</c> is typed as <see cref="Visual"/>, but a XAML element
        /// always hands back a container.
        /// </summary>
        private static ContainerVisual ElementVisual(FrameworkElement element)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            return (ContainerVisual)ElementCompositionPreview.GetElementVisual(element);
        }

        private static void Animate(
            ContainerVisual visual, float toOpacity, float translationY, double milliseconds,
            double delayMilliseconds = 0, bool leaving = false)
        {
            var compositor = visual.Compositor;
            var duration = TimeSpan.FromMilliseconds(milliseconds);
            var ease = leaving ? ExitCurve(compositor) : EnterCurve(compositor);

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1f, toOpacity, ease);
            fade.Duration = duration;
            ApplyDelay(fade, delayMilliseconds);
            visual.StartAnimation("Opacity", fade);

            var glide = compositor.CreateVector3KeyFrameAnimation();
            glide.InsertKeyFrame(1f, new Vector3(0f, translationY, 0f), ease);
            glide.Duration = duration;
            ApplyDelay(glide, delayMilliseconds);
            visual.StartAnimation(TranslationProperty, glide);
        }

        /// <summary>The element keeps its starting value until the delay has passed.</summary>
        private static void ApplyDelay(KeyFrameAnimation animation, double delayMilliseconds)
        {
            if (delayMilliseconds <= 0)
            {
                return;
            }

            animation.DelayTime = TimeSpan.FromMilliseconds(delayMilliseconds);
            animation.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }

        /// <summary>
        /// One-shot completion timers, held so they cannot be collected while they
        /// run; the DispatcherQueue owns a timer only while it is ticking.
        /// </summary>
        private static readonly List<DispatcherQueueTimer> PendingCompletions = new();

        internal static void After(double milliseconds, Action? completed)
        {
            if (completed is null)
            {
                return;
            }

            var queue = DispatcherQueue.GetForCurrentThread();
            if (queue is null)
            {
                completed();
                return;
            }

            var timer = queue.CreateTimer();
            timer.IsRepeating = false;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds));
            lock (PendingCompletions)
            {
                PendingCompletions.Add(timer);
            }

            timer.Tick += (_, _) =>
            {
                timer.Stop();
                lock (PendingCompletions)
                {
                    PendingCompletions.Remove(timer);
                }

                try
                {
                    completed();
                }
                catch (Exception error)
                {
                    Trace("completion", error);
                }
            };
            timer.Start();
        }

        private static void Trace(string what, Exception error) =>
            GuiDiagnosticWriter.AppendTraceLine($"[UiMotion] {what} failed: {error.Message}");
    }
}
