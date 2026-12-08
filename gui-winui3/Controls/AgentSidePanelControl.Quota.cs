using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using RuApp.Models;

namespace RuApp.Controls;

public sealed partial class AgentSidePanelControl
{
    /// <summary>Fills the quota card; no meters hides it (ADR 0064).</summary>
    public void ShowQuota(string provider, IReadOnlyList<QuotaMeterRow> meters)
    {
        QuotaProviderText.Text = provider;
        QuotaMetersList.ItemsSource = meters;
        QuotaCardHost.Visibility = meters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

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
