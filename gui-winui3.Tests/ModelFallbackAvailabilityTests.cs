using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>Settings names why Ru would skip a fallback model, from firm signals only (ADR 0066).</summary>
public sealed class ModelFallbackAvailabilityTests
{
    private const string Provider = "OpenCode Go";
    private static readonly ModelFallbackEntry Entry = new("models.dev:opencode-go", "deepseek", "low");

    private static ProviderCatalogState Catalog(string status = "ok", string? error = null, bool stale = false,
        string model = "deepseek", bool supported = true, params string[] levels) => new()
    {
        Status = status,
        ErrorCode = error,
        Stale = stale,
        Backend = Entry.Backend,
        Models = status == "ok" ? [model] : [],
        Catalog = status == "ok"
            ?
            [
                new ProviderCatalogModel
                {
                    Id = model,
                    Supported = supported,
                    Reasoning = new ProviderReasoningCapabilities
                    {
                        State = ProviderReasoningCapabilities.Levels,
                        Options = levels.Length == 0 ? ["low", "high"] : levels,
                    },
                },
            ]
            : [],
    };

    [Fact]
    public void A_listed_model_at_an_offered_level_has_no_warning() =>
        Assert.Null(ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog()));

    [Theory]
    [InlineData("error", "catalog_timeout", false)]
    [InlineData("error", "catalog_unavailable", false)]
    [InlineData("ok", null, true)]
    public void A_catalog_that_says_nothing_firm_never_flags_the_row(string status, string? error, bool stale) =>
        Assert.Null(ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog(status, error, stale, "gone-model")));

    [Fact]
    public void An_unread_catalog_never_flags_the_row() =>
        Assert.Null(ModelFallbackAvailability.Problem(Entry, Provider, null, null));

    [Fact]
    public void A_removed_custom_provider_is_named_before_any_catalog() =>
        Assert.Contains("no longer set up", ModelFallbackAvailability.Problem(Entry, "Limit mock", false, null));

    [Fact]
    public void A_provider_without_a_working_key_is_named() =>
        Assert.Contains("no working key",
            ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog("error", ModelFallbackAvailability.UnauthorizedCode)));

    [Theory]
    [InlineData("provider_not_active")]
    [InlineData("catalog_configuration_error")]
    public void A_backend_Ru_cannot_resolve_is_named(string code) =>
        Assert.Contains("not set up", ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog("error", code)));

    [Fact]
    public void A_model_the_catalog_no_longer_lists_is_named() =>
        Assert.Contains("no longer offers this model",
            ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog(model: "other-model")));

    [Fact]
    public void A_model_Ru_cannot_run_is_named() =>
        Assert.Contains("cannot run",
            ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog(supported: false)));

    [Fact]
    public void A_level_the_model_lost_is_named_and_the_default_never_is()
    {
        Assert.Contains("low effort",
            ModelFallbackAvailability.Problem(Entry, Provider, null, Catalog(levels: ["high", "max"])));
        Assert.Null(ModelFallbackAvailability.Problem(Entry with { ReasoningEffort = null }, Provider, null,
            Catalog(levels: ["high", "max"])));
    }
}
