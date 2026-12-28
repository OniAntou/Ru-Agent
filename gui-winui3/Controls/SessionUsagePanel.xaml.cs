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
    /// The per-session token report: cost, tokens and cache hit rate, where the measured
    /// tokens went, and one table line per recent run.
    ///
    /// It is a panel rather than a chip because the question it answers is about a
    /// session, including one that is not the session on screen, while the composer
    /// only ever speaks for the conversation in front of the user.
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
            PaintCacheHit(null);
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
            // The figures cover the newest runs only, so say so once the read is full.
            CoverageText.Text = rows is null
                ? "unavailable"
                : count == 0
                    ? "no runs"
                    : (count >= SessionUsagePolicy.MaxReportedRuns
                        ? $"Newest {count} runs"
                        : count == 1 ? "1 run" : $"{count} runs")
                        + (summary.ReportedRuns < count ? $" · {summary.ReportedRuns} reported" : string.Empty)
                        + (elapsed != "—" ? $" · {elapsed}" : string.Empty);

            BilledValueText.Text = summary.HasAny ? ModelContextSpecs.FormatTokens(summary.BilledTokens) : "—";

            var prices = SessionUsagePricing.PriceRuns(all, rates);
            PaintCost(prices.Values, count, rates.Count);
            PaintCacheHit(summary);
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
            RowsPanel.Children.Clear();
            // Newest first: the run the user just watched is the one they opened the
            // panel for, and counting down from it is how a log reads.
            for (int index = count - 1; index >= 0; index--)
            {
                var row = rows![index];
                prices.TryGetValue(row.RunId, out var price);
                RowsPanel.Children.Add(BuildRow(count - index, row, price));
            }

            ApplyRunsExpanded();

            EmptyText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = rows is null
                ? "The session's runs could not be read. The host answered, but not with usage."
                : count == 0
                    ? "This session has no runs yet. Reports arrive with the first completed step."
                    : "No run in this session has reported usage yet.";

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
            CostValueText.Foreground = ThemeBrush(total is null ? "RuMutedBrush" : "RuInkBrush");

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
        /// The session's input hit rate. Unmeasured is a dash, never zero; a partial
        /// measurement says how many runs it covers.
        /// </summary>
        private void PaintCacheHit(SessionUsageSummary? summary)
        {
            double? hit = summary?.CacheHitPercent;
            CacheHitValueText.Text = hit is { } percent ? AgentModelUsage.FormatCacheHitShort(percent) : "—";
            CacheHitValueText.Foreground = ThemeBrush(hit is null ? "RuMutedBrush" : "RuInfoBrush");
            CacheHitNoteText.Text = summary?.CacheHitNote ?? string.Empty;
            CacheHitNoteText.Visibility = CacheHitNoteText.Text.Length > 0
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
        /// a list naming each part with its figure and share of all tokens.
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

            InputValueText.Text = summary.InputComplete ? ModelContextSpecs.FormatTokens(summary.TotalInput) : "—";
            OutputValueText.Text = summary.OutputComplete ? ModelContextSpecs.FormatTokens(summary.TotalOutput) : "—";
            CacheReadValueText.Text = summary.CacheReadComplete ? ModelContextSpecs.FormatTokens(summary.CacheRead) : "—";
            CacheWriteValueText.Text = summary.CacheWriteComplete ? ModelContextSpecs.FormatTokens(summary.CacheWrite) : "—";

            static string? ShareTip(string name, double share) =>
                share > 0 ? $"{name}: {FormatShare(share)} of total tokens" : null;
            ToolTipService.SetToolTip(InputLegendItem, ShareTip("Input", shares[0]));
            ToolTipService.SetToolTip(OutputLegendItem, ShareTip("Output", shares[1]));
            ToolTipService.SetToolTip(CacheReadLegendItem, ShareTip("Cache read", shares[2]));
            ToolTipService.SetToolTip(CacheWriteLegendItem, ShareTip("Cache write", shares[3]));

            // Cache parts appear only when something was read or written.
            CacheReadLegendItem.Visibility = summary.CacheRead > 0 ? Visibility.Visible : Visibility.Collapsed;
            CacheWriteLegendItem.Visibility = summary.CacheWrite > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string FormatShare(double share) => share <= 0
            ? string.Empty
            : share < 1 ? "<1%" : share.ToString("0", CultureInfo.InvariantCulture) + "%";

        private void OnRunsToggleClick(object sender, RoutedEventArgs e)
        {
            _runsExpanded = !_runsExpanded;
            ApplyRunsExpanded();
        }

        private void ApplyRunsExpanded()
        {
            RowsPanel.Visibility = _runsExpanded ? Visibility.Visible : Visibility.Collapsed;
            RunsColumnsHeader.Visibility = _runsExpanded && RowsPanel.Children.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            RunsChevron.Glyph = _runsExpanded ? "\uE70E" : "\uE70D";
            AutomationProperties.SetName(RunsToggleButton, _runsExpanded ? "Hide runs" : "Show runs");
        }
        /// <summary>
        /// One run as a table line: when it started, how long it took, what it billed,
        /// its cache hit rate and its cost.
        /// </summary>
        /// <remarks>
        /// The provider's input/output split stays one hover away, and the line
        /// announces all of it, so a screen reader does not have to stitch cells
        /// together.
        /// </remarks>
        private static FrameworkElement BuildRow(
            int position,
            SessionUsageRow row,
            SessionRunPrice? price)
        {
            var ink = ThemeBrush("RuInkBrush");
            var muted = ThemeBrush("RuMutedBrush");
            var mono = (FontFamily)Application.Current.Resources["RuMonoFontFamily"];
            var ui = (FontFamily)Application.Current.Resources["RuUiFontFamily"];

            string started = row.CreatedAt is { } created
                ? created.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture)
                : "—";
            string took = SessionTimeFormatter.FormatDuration(row.Duration);
            string tokens = row.BilledTokens > 0 ? ModelContextSpecs.FormatTokens(row.BilledTokens) : "—";
            string hit = row.Usage?.CacheHitPercent is { } percent
                ? AgentModelUsage.FormatCacheHitShort(percent)
                : "—";
            // Measured by the backend per request; a run recorded before that shows a dash.
            string speed = row.Usage?.TokensPerSecond is { } rate ? AgentModelUsage.FormatSpeed(rate) : "—";
            // An unpriced run leaves the cell empty: the reason is counted under Cost.
            string cost = price is { IsPriced: true } ? SessionUsagePricing.FormatDollars(price.Dollars) : string.Empty;

            var line = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 4, 0, 4), Background = ThemeBrush("RuSurfaceBrush") };
            foreach (var width in new[] { 44d, double.NaN, 64d, 64d, 56d, 56d })
            {
                line.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = double.IsNaN(width) ? new GridLength(1, GridUnitType.Star) : new GridLength(width),
                });
            }

            var facts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (took.Length > 0)
            {
                facts.Children.Add(Fact(took, mono, muted));
            }

            if (!row.HasUsage || row.DidNotSucceed)
            {
                // The host's own word, coloured by what it means. A run that reported no
                // usage has usually not failed, and the old wording made every quiet run
                // look like a broken one.
                facts.Children.Add(Fact(row.Outcome, ui, ThemeBrush(OutcomeBrush(row)), semiBold: true));
            }

            var detail = new StackPanel { Spacing = 2 };
            detail.Children.Add(facts);
            if (row.HasAdvisorUsage)
            {
                // Shown apart from the run's own model, as the advisor bills its own.
                detail.Children.Add(Fact(
                    "advisor " + ModelContextSpecs.FormatTokens(row.AdvisorUsage!.ResolvedTotal), mono, muted));
            }

            void Place(FrameworkElement cell, int column, bool right = false)
            {
                cell.HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                cell.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumn(cell, column);
                line.Children.Add(cell);
            }

            Place(Fact(started, mono, muted), 0);
            Place(detail, 1);
            Place(Fact(tokens, mono, ink), 2, right: true);
            Place(Fact(speed, mono, ink), 3, right: true);
            Place(Fact(hit, mono, ink), 4, right: true);
            Place(Fact(cost, mono, ink), 5, right: true);

            if (row.HasUsage)
            {
                ToolTipService.SetToolTip(line, row.Detail);
            }

            AutomationProperties.SetName(
                line,
                $"Run {position}, {row.Outcome}"
                + (row.CreatedAt is { } at ? $", started {at.ToLocalTime():HH:mm}" : string.Empty)
                + (row.Duration is { } duration ? $", took {SessionTimeFormatter.FormatDuration(duration)}" : string.Empty)
                + (row.BilledTokens > 0 ? $", {tokens} tokens" : string.Empty)
                + (speed != "—" ? $", {speed}" : string.Empty)
                + (row.HasUsage ? $", {row.Detail}" : string.Empty)
                + (cost.Length > 0 ? $", cost {cost}" : string.Empty));
            return line;
        }

        private static TextBlock Fact(string text, FontFamily family, Brush ink, bool semiBold = false) =>
            new()
            {
                Text = text,
                FontFamily = family,
                FontSize = AppearanceResources.ScaleFont(11),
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
