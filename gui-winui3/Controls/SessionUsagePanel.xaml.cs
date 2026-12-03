using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.Controls
{
    /// <summary>
    /// The per-session token report: what the session was billed for, where the measured
    /// tokens went, and one ledger entry per recent run.
    ///
    /// It is a panel rather than a chip because the question it answers is about a
    /// session, including one that is not the session on screen, while the composer
    /// only ever speaks for the conversation in front of the user. Everything it shows
    /// is measured against the session's own largest step: it has no idea which model
    /// each run used, and a share of a limit it guessed would be a number nobody could
    /// act on.
    /// </summary>
    public sealed partial class SessionUsagePanel : UserControl
    {
        /// <summary>
        /// How long the body takes to arrive once the read lands. The only motion in the
        /// panel: it says the rows are new, and it is skipped entirely when the system
        /// has animations turned off.
        /// </summary>
        private static readonly TimeSpan LedgerArrival = TimeSpan.FromMilliseconds(180);

        // One read at a time: a second open cancels the first, and a late answer
        // from the old session never paints over the new one.
        private CancellationTokenSource? _loadCts;
        private long _loadGeneration;
        private string? _contextNow;
        private bool _runsExpanded;

        public SessionUsagePanel()
        {
            InitializeComponent();
            Unloaded += (_, _) =>
            {
                // Cancel only: the in-flight read still holds this token, so
                // disposing here could surface an ObjectDisposedException mid-walk.
                // The next LoadAsync disposes it.
                _loadCts?.Cancel();
            };
        }

        /// <summary>
        /// Reads the session's runs and paints the panel.
        ///
        /// The read is fresh on every open, with no cache: the panel is opened
        /// deliberately, and a cached answer would be wrong the moment the run the user
        /// just watched finishes. The read itself is bounded by
        /// <see cref="SessionUsagePolicy.MaxReportedRuns"/> runs.
        /// </summary>
        /// <param name="api">The session read.</param>
        /// <param name="sessionId">Which session's runs to read.</param>
        /// <param name="sessionTitle">Its name, for the heading.</param>
        /// <param name="contextNow">
        /// The window reading of the session open in the chat (for example "~25.1K / 1M"),
        /// or null for any other session. It is shown beside the total because the two
        /// answer different questions; a session that is not open has no current window.
        /// </param>
        /// <param name="catalog">
        /// The catalog whose published rates price the runs, or null when none is
        /// loaded. Null is not "everything is free": it means no run carries a figure
        /// and the panel says so.
        /// </param>
        public async Task LoadAsync(
            ApiService api,
            string sessionId,
            string? sessionTitle,
            ProviderCatalogState? catalog,
            string? contextNow = null)
        {
            ArgumentNullException.ThrowIfNull(api);
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

            SessionTitleText.Text = string.IsNullOrWhiteSpace(sessionTitle) ? "Session" : sessionTitle;
            CoverageText.Text = "reading…";
            _contextNow = string.IsNullOrWhiteSpace(contextNow) ? null : contextNow.Trim();
            ContextNowRow.Visibility = Visibility.Collapsed;
            RowsPanel.Children.Clear();
            EmptyText.Visibility = Visibility.Collapsed;

            // Clear the figures too. Leaving the previous session's totals on screen
            // under "reading…" states a number that belongs to a different session, and
            // a re-open is exactly when nobody is looking.
            BilledValueText.Text = "—";
            CostValueText.Text = "—";
            CostCoverageText.Text = string.Empty;
            CostCoverageText.Visibility = Visibility.Collapsed;
            InputValueText.Text = "—";
            OutputValueText.Text = "—";
            CacheReadValueText.Text = "—";
            CacheWriteValueText.Text = "—";
            PaintSplit(SessionUsagePolicy.Summarize(Array.Empty<SessionUsageRow>()));
            ShowLoading();

            var previous = _loadCts;
            _loadCts = new CancellationTokenSource();
            previous?.Cancel();
            previous?.Dispose();
            var generation = ++_loadGeneration;
            var token = _loadCts.Token;

            IReadOnlyList<SessionUsageRow>? rows;
            try
            {
                rows = await api.ListSessionUsageAsync(sessionId, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                GuiDiagnosticWriter.AppendTraceLine($"Session usage read failed: {exception.Message}");
                rows = null;
            }

            if (generation != _loadGeneration)
            {
                // A newer open took over while this read was in flight.
                return;
            }

            HideLoading();
            Render(rows, SessionUsagePricing.RatesFrom(catalog));
        }

        private void ShowLoading()
        {
            LoadingPanel.Visibility = Visibility.Visible;
            UsageLoadingRing.IsActive = true;
            BodyPanel.Opacity = 0.45;
        }

        private void HideLoading()
        {
            UsageLoadingRing.IsActive = false;
            LoadingPanel.Visibility = Visibility.Collapsed;
            BodyPanel.Opacity = 1.0;
        }

        private void Render(IReadOnlyList<SessionUsageRow>? rows, IReadOnlyDictionary<string, ProviderCatalogCost> rates)
        {
            var all = rows ?? Array.Empty<SessionUsageRow>();
            var summary = SessionUsagePolicy.Summarize(all);
            int count = rows?.Count ?? 0;

            string elapsed = FormatElapsed(rows);
            CoverageText.Text = rows is null
                ? "unavailable"
                : count == 0
                    ? "no runs"
                    : (count == 1 ? "1 run" : $"{count} runs")
                        + (summary.ReportedRuns < count ? $" · {summary.ReportedRuns} reported" : string.Empty)
                        + (elapsed != "—" ? $" · {elapsed}" : string.Empty);

            BilledValueText.Text = summary.HasAny ? ModelContextSpecs.FormatTokens(summary.BilledTokens) + " tokens" : "—";

            var prices = SessionUsagePricing.PriceRuns(all, rates);
            PaintCost(prices.Values, count, rates.Count);
            PaintSplit(summary);

            if (_contextNow is not null)
            {
                ContextNowValueText.Text = _contextNow;
                ContextNowRow.Visibility = Visibility.Visible;
            }
            RunsHeaderText.Text = count switch
            {
                0 => "Runs",
                1 => "1 run",
                _ => $"{count} runs",
            };
            RunsToggleButton.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ApplyRunsExpanded();

            RowsPanel.Children.Clear();
            // Newest first: the run the user just watched is the one they opened the
            // panel for, and counting down from it is how a log reads.
            for (int index = count - 1; index >= 0; index--)
            {
                var row = rows![index];
                prices.TryGetValue(row.RunId, out var price);
                RowsPanel.Children.Add(BuildRow(count - index, row, summary, price));
            }

            EmptyText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = rows is null
                ? "The session's runs could not be read. The host answered, but not with usage."
                : count == 0
                    ? "This session has no runs yet. Reports arrive with the first completed step."
                    : "No run in this session has reported usage yet.";

            FooterText.Text = count < SessionUsagePolicy.MaxReportedRuns && count > 0
                ? $"Whole session · {count} run{(count == 1 ? string.Empty : "s")}"
                : $"Newest {SessionUsagePolicy.MaxReportedRuns} runs";

            PlayArrival();
        }

        /// <summary>
        /// What the priced runs came to, and which runs that figure does not cover.
        /// </summary>
        /// <remarks>
        /// The count of unpriced runs is stated whenever there is one, because a total
        /// that quietly covers four of five runs reads as the cost of five. When no run
        /// could be priced at all the figure is absent rather than zero: a catalog that
        /// publishes no rates says the price is unknown, not that the session was free.
        /// </remarks>
        private void PaintCost(
            IEnumerable<SessionRunPrice> prices,
            int runCount,
            int rateCount)
        {
            var all = prices as IReadOnlyCollection<SessionRunPrice> ?? prices.ToList();

            // The two blockers are different facts. "no model" means the run predates
            // the field and will never be priceable; "no rate" means the catalog is
            // silent about a model it does list, which a later refresh could answer.
            // Merging them into one number would hide which kind of gap this is.
            int noModel = all.Count(price => price.Blocker == "no model");
            int noRate = all.Count(price => price.Blocker == "no rate");

            var total = SessionUsagePricing.Total(all);
            CostValueText.Text = SessionUsagePricing.FormatDollars(total);
            CostValueText.Foreground = ThemeBrush(total is null ? "RuMutedBrush" : "RuAccentBrush");

            if (all.Count == 0)
            {
                CostCoverageText.Text = rateCount == 0 ? "no published rates" : string.Empty;
            }
            else if (noModel > 0 && noRate > 0)
            {
                CostCoverageText.Text = $"{noModel} no model, {noRate} no rate";
            }
            else if (noModel > 0)
            {
                CostCoverageText.Text = noModel == 1
                    ? "1 run names no model"
                    : $"{noModel} runs name no model";
            }
            else if (noRate > 0)
            {
                CostCoverageText.Text = noRate == 1 ? "1 run has no rate" : $"{noRate} runs have no rate";
            }
            else
            {
                CostCoverageText.Text = string.Empty;
            }

            CostCoverageText.Visibility = CostCoverageText.Text.Length > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        /// <summary>
        /// Wall time from the first run's start to the last run's end.
        /// </summary>
        /// <remarks>
        /// Every terminal run has to carry both ends. Summing durations instead would
        /// answer a different question — how long the agent spent working, not how long
        /// the session took — and picking the earliest start and latest end from a
        /// partial set would understate the span without saying so.
        /// </remarks>
        private static string FormatElapsed(IReadOnlyList<SessionUsageRow>? rows)
        {
            if (rows is null || rows.Count == 0)
            {
                return "—";
            }

            DateTimeOffset? start = null;
            DateTimeOffset? end = null;
            foreach (var row in rows)
            {
                if (!row.IsTerminal || row.CreatedAt is not { } rowStart || row.TerminalAt is not { } rowEnd)
                {
                    return "—";
                }

                if (start is null || rowStart < start)
                {
                    start = rowStart;
                }

                if (end is null || rowEnd > end)
                {
                    end = rowEnd;
                }
            }

            return start is { } first && end is { } last && last >= first
                ? SessionTimeFormatter.FormatDuration(last - first)
                : "—";
        }

        /// <summary>
        /// Paints the split: one bar of four segments sized by their measured shares, and
        /// a legend naming each part with its figure.
        /// </summary>
        /// <remarks>
        /// Reads and writes stay separate parts. Adding them hid the one thing the split
        /// is for: a session that mostly re-read a warm cache looks identical to one that
        /// mostly paid for fresh input. The segments are star columns, not computed pixel
        /// widths, since a width is not known until layout runs. A part that measured
        /// nothing gets a zero-width column and draws nothing, never a sliver.
        /// </remarks>
        private void PaintSplit(SessionUsageSummary summary)
        {
            bool measured = summary.HasAny && summary.HasCompleteSplit;
            double[] shares =
            {
                measured ? summary.InputShare : 0,
                measured ? summary.OutputShare : 0,
                measured ? summary.CacheReadShare : 0,
                measured ? summary.CacheWriteShare : 0,
            };
            for (int index = 0; index < shares.Length; index++)
            {
                ShareBarGrid.ColumnDefinitions[index].Width = new GridLength(Math.Max(0, shares[index]), GridUnitType.Star);
            }

            InputValueText.Text = "Input " + (summary.InputComplete ? ModelContextSpecs.FormatTokens(summary.TotalInput) : "—");
            OutputValueText.Text = "Output " + (summary.OutputComplete ? ModelContextSpecs.FormatTokens(summary.TotalOutput) : "—");
            CacheReadValueText.Text = "Cache " + (summary.CacheReadComplete ? ModelContextSpecs.FormatTokens(summary.CacheRead) : "—");
            CacheWriteValueText.Text = "Cache write " + (summary.CacheWriteComplete ? ModelContextSpecs.FormatTokens(summary.CacheWrite) : "—");

            // Cache parts appear only when something was read or written.
            CacheReadLegendItem.Visibility = summary.CacheRead > 0 ? Visibility.Visible : Visibility.Collapsed;
            CacheWriteLegendItem.Visibility = summary.CacheWrite > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnRunsToggleClick(object sender, RoutedEventArgs e)
        {
            _runsExpanded = !_runsExpanded;
            ApplyRunsExpanded();
        }

        private void ApplyRunsExpanded()
        {
            RowsPanel.Visibility = _runsExpanded ? Visibility.Visible : Visibility.Collapsed;
            RunsScaleText.Visibility = _runsExpanded ? Visibility.Visible : Visibility.Collapsed;
            RunsChevron.Glyph = _runsExpanded ? "\uE70E" : "\uE70D";
            AutomationProperties.SetName(RunsToggleButton, _runsExpanded ? "Hide runs" : "Show runs");
        }
        /// <summary>
        /// One run: when it ran, how it ended, how long it took, what the provider
        /// counted, and its share of the session's billed total.
        /// </summary>
        /// <remarks>
        /// Two lines, because one line cannot hold all of it at a legible size. The
        /// entry announces the whole thing, so a screen reader does not have to stitch
        /// the lines together.
        /// </remarks>
        private static FrameworkElement BuildRow(
            int position,
            SessionUsageRow row,
            SessionUsageSummary summary,
            SessionRunPrice? price)
        {
            var ink = ThemeBrush("RuInkBrush");
            var muted = ThemeBrush("RuMutedBrush");
            var mono = (FontFamily)Application.Current.Resources["RuMonoFontFamily"];
            var ui = (FontFamily)Application.Current.Resources["RuUiFontFamily"];

            var place = new TextBlock
            {
                Text = $"#{position}",
                FontFamily = mono,
                FontSize = 11,
                Foreground = muted,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 1, 0, 0),
            };

            // The bar compares the run's own requests with the session's peak; its share of
            // the billed total also counts its advisor consultations (ADR 0047).
            int measured = row.Usage?.ResolvedTotal ?? 0;
            double share = SessionUsagePolicy.ShareOfPeak(measured, summary.PeakTotal);
            int billed = row.BilledTokens;
            string shareText = billed > 0 && summary.HasAny
                ? summary.ShareOfBilled(billed).ToString("0", CultureInfo.InvariantCulture) + "%"
                : string.Empty;

            string started = row.CreatedAt is { } created
                ? created.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)
                : string.Empty;
            string took = SessionTimeFormatter.FormatDuration(row.Duration);

            var head = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Top };
            var facts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (started.Length > 0)
            {
                facts.Children.Add(Fact(started, mono, muted));
            }

            if (!row.HasUsage || row.DidNotSucceed)
            {
                // The host's own word, coloured by what it means. A run that reported no
                // usage has usually not failed, and the old wording made every quiet run
                // look like a broken one.
                facts.Children.Add(Fact(row.Outcome, ui, ThemeBrush(OutcomeBrush(row)), semiBold: true));
            }

            if (took.Length > 0)
            {
                facts.Children.Add(Fact(took, mono, muted));
            }

            if (row.HasAdvisorUsage)
            {
                // Shown apart from the run's own model, as the advisor bills its own.
                facts.Children.Add(Fact(
                    "advisor " + ModelContextSpecs.FormatTokens(row.AdvisorUsage!.ResolvedTotal), mono, muted));
            }

            // The run's own cost, when it could be worked out. An unpriced run says
            // nothing here rather than showing a dash: a dash in a facts row reads as a
            // measurement that came back empty, and the reason is already counted in
            // the summary above.
            if (price is { IsPriced: true })
            {
                facts.Children.Add(Fact(
                    SessionUsagePricing.FormatDollars(price.Dollars), mono, ThemeBrush("RuAccentBrush")));
            }

            if (facts.Children.Count > 0)
            {
                head.Children.Add(facts);
            }

            // Thinner than the split bars above, in the same colours: the two carry the
            // same kind of reading on a different scale, and a table column that weighs
            // as much as the composition it sits under reads as a second composition.
            const double TrackWidth = 56;
            var track = new Grid { Width = TrackWidth, Height = 3, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            track.Children.Add(new Border
            {
                Background = ThemeBrush("RuCanvasBrush"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            });

            if (share > 0)
            {
                var fill = new Border
                {
                    Background = ThemeBrush("RuAccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Stretch,
                    Width = TrackWidth * share / 100.0,
                };
                Grid.SetColumn(fill, 0);
                track.Children.Add(fill);
            }

            var headGrid = new Grid { ColumnSpacing = 10 };
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26, GridUnitType.Pixel) });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(TrackWidth, GridUnitType.Pixel) });
            Grid.SetColumn(place, 0);
            Grid.SetColumn(head, 1);
            if (shareText.Length > 0)
            {
                var shareBlock = new TextBlock
                {
                    Text = shareText,
                    FontFamily = mono,
                    FontSize = 11,
                    Foreground = muted,
                    VerticalAlignment = VerticalAlignment.Top,
                };
                Grid.SetColumn(shareBlock, 2);
                headGrid.Children.Add(shareBlock);
            }

            Grid.SetColumn(track, 3);
            headGrid.Children.Add(place);
            headGrid.Children.Add(head);
            headGrid.Children.Add(track);

            var body = new StackPanel();
            if (row.HasUsage)
            {
                body.Children.Add(new TextBlock
                {
                    Text = row.Detail,
                    FontFamily = mono,
                    FontSize = 11,
                    Foreground = ink,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(36, 2, TrackWidth + 10, 0),
                });
            }

            var column = new StackPanel { Spacing = 2 };
            column.Children.Add(headGrid);
            column.Children.Add(body);

            // The rule belongs to the row, not to a container: a ledger whose last line
            // is underlined reads as an unfinished table.
            var line = new Border
            {
                BorderBrush = ThemeBrush("RuHairlineBrush"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 8, 0, 8),
                Child = column,
            };

            AutomationProperties.SetName(
                line,
                $"Run {position}, {row.Outcome}"
                + (row.CreatedAt is { } at ? $", started {at.ToLocalTime():HH:mm}" : string.Empty)
                + (row.Duration is { } duration ? $", took {SessionTimeFormatter.FormatDuration(duration)}" : string.Empty)
                + (row.HasUsage ? $", {row.Detail}" : string.Empty)
                + (price is { IsPriced: true } ? $", cost {SessionUsagePricing.FormatDollars(price.Dollars)}" : string.Empty)
                + (shareText.Length > 0 ? $", {shareText} of the session" : string.Empty));
            return line;
        }

        private static TextBlock Fact(string text, FontFamily family, Brush ink, bool semiBold = false) =>
            new()
            {
                Text = text,
                FontFamily = family,
                FontSize = 11,
                FontWeight = semiBold
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = ink,
            };

        /// <summary>The semantic colour for how a run ended.</summary>
        private static string OutcomeBrush(SessionUsageRow row) => row.Status switch
        {
            "completed" => "RuSuccessBrush",
            "failed" => "RuDangerBrush",
            "interrupted" or "cancelled" => "RuWarningBrush",
            _ when row.IsWaiting => "RuInfoBrush",
            _ => "RuMutedBrush",
        };

        /// <summary>
        /// Fades the body in once the read lands. One authored moment, and it is
        /// skipped when the system has animations turned off — the numbers arrive
        /// either way.
        /// </summary>
        private void PlayArrival()
        {
            if (RowsPanel.Children.Count == 0)
            {
                return;
            }

            var transform = new TranslateTransform();
            BodyPanel.RenderTransform = new TransformGroup { Children = { transform } };

            if (!UiTiming.AnimationsEnabled)
            {
                return;
            }

            BodyPanel.Opacity = 0;
            var fade = new DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = new Duration(LedgerArrival),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(fade, BodyPanel);
            Storyboard.SetTargetProperty(fade, "Opacity");

            var rise = new DoubleAnimation
            {
                From = 6.0,
                To = 0.0,
                Duration = new Duration(LedgerArrival),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            Storyboard.SetTarget(rise, transform);
            Storyboard.SetTargetProperty(rise, "Y");

            var storyboard = new Storyboard();
            storyboard.Children.Add(fade);
            storyboard.Children.Add(rise);
            storyboard.Begin();
        }

        private static Brush ThemeBrush(string key) =>
            Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush
                ? brush
                : new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }
}
