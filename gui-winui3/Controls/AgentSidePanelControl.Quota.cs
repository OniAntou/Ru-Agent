using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;

namespace RuApp.Controls;

public sealed partial class AgentSidePanelControl
{
    public ObservableCollection<QuotaMeterRow> QuotaRows { get; } = new();

    /// <summary>Fills the quota card; no meters hides it (ADR 0064).</summary>
    public void ShowQuota(string provider, IReadOnlyList<QuotaMeterRow> meters)
    {
        QuotaProviderText.Text = provider;
        // Unchanged figures keep their rows, so a repeated read does not redraw the bars.
        if (QuotaRows.Count == meters.Count && QuotaRows.Zip(meters).All(pair => pair.First.SameFigures(pair.Second)))
        {
            foreach (var (shown, next) in QuotaRows.Zip(meters)) shown.Reset = next.Reset;
        }
        else
        {
            QuotaRows.Clear();
            foreach (var meter in meters) QuotaRows.Add(meter);
        }

        QuotaCardHost.Visibility = meters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public static string QuotaCompactDetail(string detail) =>
        detail.EndsWith(" used", StringComparison.OrdinalIgnoreCase)
            ? detail[..^" used".Length]
            : detail;

    public static Brush QuotaBarBrush(QuotaLevel level) => Resource(level switch
    {
        QuotaLevel.Reached => "RuDangerBrush",
        QuotaLevel.Warning => "RuWarningBrush",
        _ => "RuAccentBrush",
    });

    public static Brush QuotaTextBrush(QuotaLevel level) => Resource(level switch
    {
        QuotaLevel.Reached => "RuDangerBrush",
        QuotaLevel.Warning => "RuWarningBrush",
        _ => "RuInkBrush",
    });

    private static Brush Resource(string key) => (Brush)Application.Current.Resources[key];
}
