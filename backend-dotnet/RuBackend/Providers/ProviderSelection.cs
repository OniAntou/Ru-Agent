using System.Security.Cryptography;
using System.Text;
using RuAgent.Protocol.Providers;
using RuAgent.Runtime.Adapters.Bootstrap;
using RuBackend.Business.Settings;

namespace RuBackend.Providers;

public sealed record ProviderSelection(string Backend, string Alias, string Protocol, Uri BaseUri, string Model, string? Account)
{
    public Uri ModelsUri => Alias switch
    {
        "openai" or ChatGptPlan.ChatGptPlan.Alias => new Uri("https://api.openai.com/v1/models"),
        "anthropic" => new Uri("https://api.anthropic.com/v1/models"),
        // OpenCode publishes its model list beside the protocol root, so the
        // published chat base cannot serve /models. The override is keyed by
        // provider id and applies only on the OpenCode host.
        _ when ProviderOverrides.CatalogBaseUrl(Alias, BaseUri) is { } catalog =>
            new(catalog.TrimEnd('/') + "/models"),
        _ => new(BaseUri.AbsoluteUri.TrimEnd('/') + "/models"),
    };
    public Uri CompletionUri => Alias switch
    {
        // The ChatGPT plan calls the public Responses API with the plan's token (ADR 0060).
        "openai" or ChatGptPlan.ChatGptPlan.Alias => new Uri("https://api.openai.com/v1/responses"),
        "anthropic" => new Uri("https://api.anthropic.com/v1/messages"),
        // A named custom provider may speak the Anthropic protocol at its own base (ADR 0034).
        _ when Protocol == ProviderProtocols.AnthropicMessages => new(BaseUri.AbsoluteUri.TrimEnd('/') + "/messages"),
        // A Models.dev model routed to the Responses API by its own declaration (ADR 0052).
        _ when Protocol == ProviderProtocols.OpenAiResponses => new(BaseUri.AbsoluteUri.TrimEnd('/') + "/responses"),
        _ => new(BaseUri.AbsoluteUri.TrimEnd('/') + "/chat/completions"),
    };

    /// <summary>
    /// The selection a new run pins for this Models.dev model: the protocol and root its
    /// own declaration names, or this selection unchanged. The catalog, the saved effort
    /// and the key stay the entry's; only the generation route moves (ADR 0052).
    /// </summary>
    internal ProviderSelection RoutedBy(ModelsDevProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!IsModelsDev
            || !string.Equals(provider.Id, Alias, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(provider.BaseUrl.TrimEnd('/'), BaseUri.AbsoluteUri.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
            || ProviderOverrides.IsOverridden(Alias)
            || provider.ModelRoutes is not { } routes
            || !routes.TryGetValue(Model, out var route)
            || !Uri.TryCreate(route.BaseUrl, UriKind.Absolute, out var root)
            || root.Scheme != Uri.UriSchemeHttps
            || !string.Equals(root.Host, BaseUri.Host, StringComparison.OrdinalIgnoreCase)
            || root.Port != BaseUri.Port)
        {
            return this;
        }

        return this with { Protocol = route.Protocol, BaseUri = root };
    }

    /// <summary>A named custom provider (ADR 0034); its alias is its canonical backend.</summary>
    public bool IsCustomProvider => CustomProviders.IsCustomBackend(Backend);
    public string PreferenceKey => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{Backend}\n{BaseUri.AbsoluteUri}\n{Model}")));

    /// <summary>
    /// Cloud providers that require a signed-in credential. A missing credential makes
    /// their catalog fail closed, so no picker offers a model that cannot run. Custom
    /// OpenAI stays exempt because a keyless local endpoint is a supported
    /// configuration.
    /// </summary>
    public bool RequiresCredential => Alias is "openai" or "anthropic" or ChatGptPlan.ChatGptPlan.Alias || IsModelsDev;

    /// <summary>The ChatGPT plan: its credential is a refreshed access token, never a stored key (ADR 0060).</summary>
    public bool IsChatGptPlan => Alias == ChatGptPlan.ChatGptPlan.Alias;

    public bool IsModelsDev => IsModelsDevBackend(Backend);

    public static bool IsModelsDevBackend(string? backend) =>
        NormalizeModelsDevBackend(backend) is not null;

    /// <summary>
    /// Canonical <c>models.dev:&lt;provider-id&gt;</c> form, or null when the value
    /// is not a generic backend. The id is restricted to a bounded slug so it can
    /// safely derive credential account names.
    /// </summary>
    public static string? NormalizeModelsDevBackend(string? value) =>
        ProviderAliases.NormalizeModelsDev(value);

    public static ProviderSelection From(SettingsSnapshot settings) => Describe(settings.Backend, settings);

    public static ProviderSelection From(SettingsSnapshot settings, string alias) =>
        Describe(NormalizeAlias(alias), settings);

    /// <summary>
    /// Resolves only the credential account for a provider choice. This path
    /// intentionally does not resolve a generic provider endpoint through the
    /// Models.dev catalog, so signing out works offline.
    /// </summary>
    public static string? CredentialAccountForAlias(string alias)
    {
        var backend = NormalizeAlias(alias);
        if (NormalizeModelsDevBackend(backend) is { } generic)
        {
            return generic["models.dev:".Length..] + "_api_key";
        }

        if (CustomProviders.NormalizeBackend(backend) is { } custom)
        {
            return CustomProviders.CredentialAccount(custom[CustomProviders.BackendPrefix.Length..]);
        }

        return backend switch
        {
            "Custom OpenAI" => "custom_api_key",
            "OpenAI" => "openai_api_key",
            "Anthropic" => "anthropic_api_key",
            ChatGptPlan.ChatGptPlan.Backend => ChatGptPlan.ChatGptPlan.RefreshAccount,
            _ => null,
        };
    }

    /// <summary>
    /// Generic <c>models.dev:&lt;provider-id&gt;</c> backends resolve their base URL
    /// from the Models.dev catalog. Unknown ids fail closed: the URL is never guessed.
    /// </summary>
    public static ProviderSelection From(SettingsSnapshot settings, IReadOnlyList<ModelsDevProvider> modelsDevCatalog) =>
        Describe(settings.Backend, settings, modelsDevCatalog);

    private static string NormalizeAlias(string alias)
    {
        if (ProviderAliases.Normalize(alias) is { } named)
        {
            return named;
        }

        if (CustomProviders.NormalizeBackend(alias) is { } custom)
        {
            return custom;
        }

        throw new UnknownProviderAliasException();
    }

    private static ProviderSelection Describe(string backend, SettingsSnapshot settings, IReadOnlyList<ModelsDevProvider>? modelsDevCatalog = null)
    {
        if (CustomProviders.NormalizeBackend(backend) is { } customBackend)
        {
            // A deleted or never-saved provider fails closed; its endpoint is never guessed.
            var definition = CustomProviders.Find(settings, customBackend)
                ?? throw new ArgumentException("Unknown custom provider.");
            return new(customBackend, customBackend, definition.Protocol, new Uri(definition.BaseUrl),
                settings.Model?.Trim() ?? string.Empty, definition.Account);
        }

        if (NormalizeModelsDevBackend(backend) is { } generic)
        {
            const string prefix = "models.dev:";
            var id = generic[prefix.Length..];
            var provider = modelsDevCatalog?.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (provider is null
                || !Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out var providerUri)
                || !string.Equals(providerUri.Scheme, "https", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Unknown models.dev provider.");
            }

            // Override providers do not use the catalog's templated URL:
            // the account id comes from settings, and a missing one fails
            // closed here rather than producing a guessed base URL.
            if (ProviderOverrides.IsOverridden(id))
            {
                var filled = ProviderOverrides.CloudflareBaseUrl(settings.CloudflareAccountId);
                if (!Uri.TryCreate(filled, UriKind.Absolute, out var overrideUri))
                {
                    throw new ArgumentException("Invalid Cloudflare base URL.");
                }

                providerUri = overrideUri;
            }

            var genericModel = settings.Model?.Trim() ?? string.Empty;
            return new(generic, provider.Id, provider.Protocol, providerUri, genericModel, provider.Id.ToLowerInvariant() + "_api_key");
        }

        var (alias, protocol, url, model, account) = backend switch
        {
            "Custom OpenAI" => ("custom", "chat_completions", settings.CustomUrl, settings.CustomModel, "custom_api_key"),
            "OpenAI" => ("openai", "openai_responses", "https://api.openai.com/v1", settings.OpenAiModel, "openai_api_key"),
            "Anthropic" => ("anthropic", "anthropic_messages", "https://api.anthropic.com/v1", settings.AnthropicModel, "anthropic_api_key"),
            // The plan's model is the generic selection, like a Models.dev provider's.
            ChatGptPlan.ChatGptPlan.Backend => (ChatGptPlan.ChatGptPlan.Alias, "openai_responses", "https://api.openai.com/v1",
                settings.Model, ChatGptPlan.ChatGptPlan.RefreshAccount),
            _ => throw new ArgumentException("Unsupported model provider."),
        };
        if (!Uri.TryCreate(url.TrimEnd('/'), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length != 0
            || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Invalid provider endpoint.");
        model = model?.Trim() ?? string.Empty;
        return new(backend, alias, protocol, uri, model, account);
    }
}

public sealed class UnknownProviderAliasException : Exception
{
    public UnknownProviderAliasException()
        : base("Unsupported model provider alias.")
    {
    }
}
