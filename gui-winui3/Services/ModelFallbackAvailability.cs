using System;
using System.Linq;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>
/// Why a fallback model in Settings would be skipped (ADR 0066). The Host skips a model it
/// cannot pin when the fallback starts; this names the same reasons ahead of time from firm
/// signals only. A catalog that has not loaded, is stale or failed for another reason (a
/// timeout, an outage) says nothing, so a passing network problem never flags a row.
/// </summary>
internal static class ModelFallbackAvailability
{
    /// <summary>The catalog error a provider without a working key or sign-in reports.</summary>
    internal const string UnauthorizedCode = "catalog_unauthorized";

    /// <summary>The catalog errors of a backend Ru cannot resolve: an unknown alias or a provider id it rejects.</summary>
    internal static readonly string[] NotSetUpCodes = ["provider_not_active", "catalog_configuration_error"];

    /// <param name="entry">The stored fallback.</param>
    /// <param name="provider">The provider's display name.</param>
    /// <param name="providerConfigured">False when a custom provider the entry names was removed; null when unknown.</param>
    /// <param name="catalog">The provider's catalog, or null when it has not been read.</param>
    /// <returns>One sentence for the row, or null when nothing is known to be wrong.</returns>
    internal static string? Problem(ModelFallbackEntry entry, string provider, bool? providerConfigured, ProviderCatalogState? catalog)
    {
        if (providerConfigured == false) return $"{provider} is no longer set up, so Ru skips this model.";
        if (catalog is null || catalog.Stale) return null;
        if (!catalog.IsSuccess)
        {
            if (string.Equals(catalog.ErrorCode, UnauthorizedCode, StringComparison.Ordinal))
                return $"{provider} has no working key or sign-in, so Ru skips this model.";
            return NotSetUpCodes.Contains(catalog.ErrorCode, StringComparer.Ordinal)
                ? $"{provider} is not set up in Ru, so Ru skips this model."
                : null;
        }

        var listed = catalog.Catalog.FirstOrDefault(model =>
            string.Equals(model.Id, entry.Model, StringComparison.OrdinalIgnoreCase));
        if (listed is null && !catalog.Models.Contains(entry.Model, StringComparer.OrdinalIgnoreCase))
            return $"{provider} no longer offers this model, so Ru skips it.";
        if (listed is { Supported: false }) return "Ru cannot run this model, so it skips it.";
        if (entry.ReasoningEffort is { } effort && listed is not null
            && !ProviderReasoningOptions.For(catalog, entry.Model)
                .Any(option => string.Equals(option.Value, effort, StringComparison.OrdinalIgnoreCase)))
        {
            return $"This model no longer offers {effort} effort, so Ru skips it. Pick another level.";
        }

        return null;
    }
}
