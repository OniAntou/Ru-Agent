using System.Globalization;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>Words a provider's quota meters for the quota card (ADR 0064).</summary>
internal static class ProviderQuotaText
{
    internal static IReadOnlyList<QuotaMeterRow> Rows(ProviderQuotaDto? quota, DateTimeOffset now) =>
        quota is null ? [] : quota.Meters.Select(meter => new QuotaMeterRow(
            meter.Label, meter.Detail, Reset(meter.ResetsAt, now), meter.Percent ?? 0, meter.Percent is not null,
            meter.Percent switch
            {
                >= 100 => QuotaLevel.Reached,
                >= 80 => QuotaLevel.Warning,
                _ => QuotaLevel.Normal,
            })).ToArray();

    private static string Reset(DateTimeOffset? resetsAt, DateTimeOffset now)
    {
        if (resetsAt is not { } at || at <= now) return string.Empty;
        var left = at - now;
        if (left < TimeSpan.FromHours(1)) return $"resets in {Math.Max(1, (int)left.TotalMinutes)} min";
        if (left < TimeSpan.FromHours(24)) return $"resets in {(int)left.TotalHours} h {left.Minutes} min";
        return "resets " + at.ToOffset(now.Offset).ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
    }
}
