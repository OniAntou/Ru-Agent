using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Client;

namespace RuAgent.Cli;

/// <summary>
/// Provider credentials, model selection and report commands for terminal chat.
/// </summary>
public sealed partial class AgentSlashCommands
{
    private readonly SettingsApiClient _settingsClient;
    private TextWriter _humanOut;
    private readonly TextWriter _err;
    private readonly SessionApiClient? _sessionClient;

    /// <summary>
    /// Writer for human-facing text. Defaults to the construction writer; the chat REPL
    /// repoints it at stderr when --json owns stdout, so no panel ever lands on stdout.
    /// </summary>
    public TextWriter HumanOut
    {
        get => _humanOut;
        set => _humanOut = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>
    /// True when --json owns stdout. Human text still renders (on <see cref="HumanOut"/>),
    /// but commands whose bare form needs a picker or a secret entry refuse with a bounded
    /// <c>interactive_required</c> on stderr instead of prompting or reading stdin.
    /// </summary>
    public bool Json { get; set; }

    /// <summary>
    /// Runs the native picker. Absence enables text listing; a null answer means
    /// cancellation and must never fall through to that listing.
    /// </summary>
    public Func<Tui.ChoiceList, CancellationToken, Task<string?>>? Picker { get; set; }

    /// <summary>
    /// Reads one secret without echo or history. Wired by the CLI to the line reader;
    /// null means cancelled or non-interactive. Secrets never reach output, history, or logs.
    /// </summary>
    public Func<string, CancellationToken, Task<string?>>? SecretPrompt { get; set; }

    /// <summary>
    /// Masked panel variant of <see cref="SecretPrompt"/>: takes the provider display
    /// name and renders the framed bullet input. Preferred when wired; otherwise the
    /// CLI falls back to <see cref="SecretPrompt"/>.
    /// </summary>
    public Func<string, CancellationToken, Task<string?>>? SecretPanelPrompt { get; set; }

    public int PanelWidth { get; set; } = Tui.TuiViewport.FallbackWidth;
    public bool FramelessReports { get; set; }

    public AgentSlashCommands(SettingsApiClient settingsClient, TextWriter outWriter, TextWriter errWriter)
        : this(settingsClient, null, outWriter, errWriter)
    {
    }

    public AgentSlashCommands(SettingsApiClient settingsClient, SessionApiClient? sessionClient, TextWriter outWriter, TextWriter errWriter)
    {
        _settingsClient = settingsClient ?? throw new ArgumentNullException(nameof(settingsClient));
        _sessionClient = sessionClient;
        _humanOut = outWriter ?? throw new ArgumentNullException(nameof(outWriter));
        _err = errWriter ?? throw new ArgumentNullException(nameof(errWriter));
    }

    /// <returns>True if the slash command was handled (caller should continue).</returns>
    public Task<bool> TryHandleAsync(string slashCmd, string? arg, CancellationToken cancellationToken) =>
        TryHandleAsync(slashCmd, arg, null, null, null, cancellationToken);

    public async Task<bool> TryHandleAsync(string slashCmd, string? arg, string? currentSessionId, string? preset, string? workspacePath, CancellationToken cancellationToken)
    {
        if (slashCmd is "/backend")
        {
            await HandleBackendAsync(arg, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/provider")
        {
            await HandleProviderAsync(arg, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/model")
        {
            await HandleModelAsync(arg, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/key")
        {
            await HandleKeyAsync(arg, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/reasoning")
        {
            await HandleReasoningAsync(arg, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/advisor")
        {
            await HandleAdvisorAsync(arg, currentSessionId, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/browser")
        {
            await HandleBrowserProfileAsync(arg, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (slashCmd is "/help")
        {
            WriteHelpPanel();
            await _humanOut.FlushAsync().ConfigureAwait(false);
            return true;
        }


        return false;
    }

    private static readonly (string Backend, string Alias, string Field, string HasKeyField)[] KnownBackends =
    [
        ("OpenAI", "openai", "openai_model", "has_openai_api_key"),
        ("Anthropic", "anthropic", "anthropic_model", "has_anthropic_api_key"),
        ("ChatGPT", "chatgpt", "model", "has_chatgpt_plan"),
        ("Custom OpenAI", "custom", "custom_model", "has_custom_api_key"),
    ];

    private static string ModelFieldFor(string? backend) =>
        KnownBackends.FirstOrDefault(b => string.Equals(b.Backend, backend, StringComparison.OrdinalIgnoreCase)).Field
        ?? "model";

    internal static string? ReadModel(JsonElement settings, string? backend) =>
        ReadSettingString(settings, ModelFieldFor(backend));

    private static bool? ReadApiKeyState(JsonElement settings, string? backend)
    {
        var field = KnownBackends.FirstOrDefault(b => string.Equals(b.Backend, backend, StringComparison.OrdinalIgnoreCase)).HasKeyField;
        if (string.IsNullOrEmpty(field))
        {
            return null;
        }

        return settings.TryGetProperty(field, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
    }

    internal static string? ReadBackend(JsonElement settings) =>
        ReadSettingString(settings, "backend");

    private static string? ReadSettingString(JsonElement settings, string field) =>
        settings.ValueKind == JsonValueKind.Object
        && settings.TryGetProperty(field, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    private static bool IsModelsDevBackend(string? backend) =>
        !string.IsNullOrWhiteSpace(backend)
        && backend.Trim().StartsWith("models.dev:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Credential presence per provider alias. Local providers have no key field and are
    /// omitted, so callers only ever mark providers that can actually be signed out.
    /// </summary>
    private static IReadOnlyDictionary<string, bool> ReadKeyStates(JsonElement settings)
    {
        var states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (_, alias, _, hasKeyField) in KnownBackends)
        {
            if (string.IsNullOrEmpty(hasKeyField))
            {
                continue;
            }

            if (settings.TryGetProperty(hasKeyField, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                states[alias] = value.GetBoolean();
            }
        }

        return states;
    }

    /// <summary>
    /// Built-in key states plus signed-in Models.dev ids, so pickers can mark a
    /// provider without a credential instead of letting a run discover it.
    /// Best-effort: a failed lookup keeps the settings-derived states.
    /// </summary>
    internal async Task<IReadOnlyDictionary<string, bool>> ReadAllKeyStatesAsync(JsonElement settings, CancellationToken cancellationToken)
    {
        var states = new Dictionary<string, bool>(ReadKeyStates(settings), StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var id in await _settingsClient.GetModelsDevKeysAsync(cancellationToken).ConfigureAwait(false))
            {
                states["models.dev:" + id.Trim().ToLowerInvariant()] = true;
            }
        }
        catch (Exception)
        {
        }

        return states;
    }

    /// <summary>
    /// The Host's <c>provider_key_status</c> by canonical backend: what it last learned
    /// about each stored key. Empty when the Host reports none.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> ReadKeyStatuses(JsonElement settings)
    {
        var statuses = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (settings.ValueKind != JsonValueKind.Object
            || !settings.TryGetProperty("provider_key_status", out var map)
            || map.ValueKind != JsonValueKind.Object)
        {
            return statuses;
        }

        foreach (var entry in map.EnumerateObject().Take(256))
        {
            if (entry.Value.ValueKind == JsonValueKind.Object
                && entry.Value.TryGetProperty("state", out var state)
                && state.ValueKind == JsonValueKind.String)
            {
                statuses[entry.Name] = state.GetString()!;
            }
        }

        return statuses;
    }

    /// <summary>
    /// The live models.dev catalog for the backend picker, plus the reason it is missing.
    /// A failed lookup must reach the operator: the WinUI settings surface had the same
    /// fetch failure and swallowed it into a silently short list, so the caller prints
    /// the reason and falls back to the providers the CLI has always known.
    /// </summary>
    internal async Task<(IReadOnlyList<(string Id, string Name)>? Providers, string? Error)> ReadModelsDevProvidersAsync(CancellationToken cancellationToken)
    {
        try
        {
            var providers = await _settingsClient.GetModelsDevAsync(cancellationToken).ConfigureAwait(false);
            return providers.Count > 0
                ? (providers, null)
                : (null, "provider list empty");
        }
        catch (Exception ex)
        {
            return (null, CliErrorText.ShortMessage(ex.Message));
        }
    }

    private async Task HandleBackendAsync(string? arg, CancellationToken cancellationToken)
    {
        if (Json && string.IsNullOrWhiteSpace(arg))
        {
            // The bare form is a picker; --json must not prompt or read stdin, and
            // picking for the user would mutate settings they never chose.
            await _err.WriteLineAsync("interactive_required: /backend needs a picker; pass '/backend <name>' or run without --json.").ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(arg))
        {
            // No argument: offer the picker instead of making the operator recall the names.
            var settings = await TryReadSettingsAsync(cancellationToken).ConfigureAwait(false);
            var current = settings.HasValue ? ReadBackend(settings.Value) : null;
            var keyStates = settings.HasValue
                ? await ReadAllKeyStatesAsync(settings.Value, cancellationToken).ConfigureAwait(false)
                : null;
            var (providers, providerError) = await ReadModelsDevProvidersAsync(cancellationToken).ConfigureAwait(false);
            var notice = ProviderListNotice(providers, providerError);

            var choices = Tui.TuiSurfaces.BackendChoices(current, keyStates, providers,
                settings.HasValue ? ReadKeyStatuses(settings.Value) : null);
            if (Picker is null)
            {
                await _humanOut.WriteLineAsync(Tui.TuiPalette.DimPaint("  " + notice)).ConfigureAwait(false);
                WriteBackendPanel(current, keyStates, providers);
                await _humanOut.FlushAsync().ConfigureAwait(false);
                return;
            }
            var list = new Tui.ChoiceList("backend", choices, footer: notice);
            var picked = await Picker(list, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (picked is null) return;
            arg = picked;
        }

        await SwitchBackendAsync(arg, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Says which provider list is on screen. Without this the operator cannot tell a
    /// short catalog from a failed fetch, which is exactly the confusion the WinUI
    /// provider list hit with the same call.
    /// </summary>
    private static string ProviderListNotice(
        IReadOnlyList<(string Id, string Name)>? providers,
        string? error) => providers is not null
        ? $"{providers.Count} providers from models.dev"
        : $"models.dev list unavailable ({ChatDisplayText.Sanitize(error, 160)}) - showing the known providers only";

    /// <summary>
    /// Shows or sets the active model's reasoning effort. With no argument it offers a
    /// picker when there is something to choose, matching <c>/backend</c>: only the bare
    /// form needs a terminal, the argument form writes either way.
    /// </summary>
    private async Task HandleReasoningAsync(string? arg, CancellationToken cancellationToken)
    {
        if (Json && string.IsNullOrWhiteSpace(arg))
        {
            // The bare form is a picker; --json must not prompt or read stdin, and
            // picking for the user would update settings they never chose.
            await _err.WriteLineAsync("interactive_required: /reasoning needs a picker; pass '/reasoning <effort>' or run without --json.").ConfigureAwait(false);
            return;
        }

        ModelReasoningSnapshot snapshot;
        try
        {
            var settings = await _settingsClient.GetAsync(cancellationToken).ConfigureAwait(false);
            snapshot = await _settingsClient.GetReasoningAsync(ReadBackend(settings), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync($"reasoning_unavailable: {CliErrorText.Format(ex)}").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
            return;
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"reasoning_unavailable: {CliErrorText.ShortMessage(ex.Message)}").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
            return;
        }

        var choices = Tui.TuiSurfaces.ReasoningChoices(snapshot.SelectedEffort, snapshot.Options);
        if (string.IsNullOrWhiteSpace(arg))
        {
            if (choices.Count == 0)
            {
                await _humanOut.WriteLineAsync(Tui.TuiPalette.DimPaint(
                    $"  {snapshot.SelectedModel ?? "(no model)"} offers no reasoning effort ({snapshot.State}).")).ConfigureAwait(false);
                await _humanOut.FlushAsync().ConfigureAwait(false);
                return;
            }

            if (Picker is null)
            {
                WriteReasoningPanel(snapshot, choices);
                return;
            }

            var picked = await Picker(new Tui.ChoiceList("reasoning", choices), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (picked is null) return;
            arg = picked;
        }

        await SaveReasoningAsync(snapshot, choices, arg.Trim(), cancellationToken).ConfigureAwait(false);
    }

    private void WriteReasoningPanel(ModelReasoningSnapshot snapshot, IReadOnlyList<Tui.ChoiceItem> choices)
    {
        var rows = choices
            .Select(item => new Tui.PanelRow(item.Label, item.Detail))
            .ToList();

        foreach (var line in Tui.TuiPanel.Compose(PanelWidth, "reasoning", [new Tui.PanelSection(snapshot.SelectedModel, rows)], "/reasoning <effort>"))
        {
            _humanOut.WriteLine(line);
        }

        _humanOut.Flush();
    }

    private async Task SaveReasoningAsync(
        ModelReasoningSnapshot snapshot,
        IReadOnlyList<Tui.ChoiceItem> choices,
        string effort,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(snapshot.SelectedModel) || string.IsNullOrEmpty(snapshot.Identity))
        {
            await _err.WriteLineAsync("reasoning_unavailable: the host returned no model to bind the effort to.").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
            return;
        }

        // default is always a legal save: the host only resolves a non-default effort
        // against the catalog, so a model with no published level can still be reset.
        var allowed = new HashSet<string>(choices.Select(item => item.Value), StringComparer.Ordinal) { "default" };
        if (!allowed.Contains(effort))
        {
            await _err.WriteLineAsync($"reasoning_unsupported: '{effort}' is not offered by {snapshot.SelectedModel}. Try: {string.Join(", ", allowed)}").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            // Exactly these three fields: the host rejects a reasoning save that carries
            // anything else, and it checks identity/model against the catalog snapshot.
            var body = new JsonObject
            {
                ["reasoning_effort"] = effort,
                ["reasoning_model"] = snapshot.SelectedModel,
                ["reasoning_identity"] = snapshot.Identity,
            };
            await _settingsClient.UpdateAsync(body, cancellationToken).ConfigureAwait(false);
            await _humanOut.WriteLineAsync(Tui.TuiPalette.Ok($"✓ reasoning effort: {effort}")).ConfigureAwait(false);
            await _humanOut.FlushAsync().ConfigureAwait(false);
        }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync(CliErrorText.Format(ex)).ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"reasoning_save_failed: {CliErrorText.ShortMessage(ex.Message)}").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
        }
    }

    private void WriteBackendPanel(
        string? current,
        IReadOnlyDictionary<string, bool>? keyStates,
        IReadOnlyList<(string Id, string Name)>? providers)
    {
        var rows = Tui.TuiSurfaces.BackendChoices(current, keyStates, providers)
            .Select(item => new Tui.PanelRow(item.Label, item.Detail))
            .ToList();

        foreach (var line in Tui.TuiPanel.Compose(PanelWidth, "backend", [new Tui.PanelSection(null, rows)], "/backend <name>"))
        {
            _humanOut.WriteLine(line);
        }
    }

    private async Task SwitchBackendAsync(string arg, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(arg))
        {
            await _err.WriteLineAsync("invalid_backend: no backend selected").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            var targetBackend = NormalizeBackendArgument(arg);
            var saveBody = new JsonObject { ["backend"] = targetBackend };
            await _settingsClient.UpdateAsync(saveBody, cancellationToken).ConfigureAwait(false);
            await _humanOut.WriteLineAsync(Tui.TuiPalette.Ok($"✓ Switched backend to: {targetBackend}")).ConfigureAwait(false);
        }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync($"{CliErrorText.Format(ex)}").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"backend_error: {ex.Message}").ConfigureAwait(false);
        }

        await _humanOut.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>The backend name a typed provider argument stands for; the Host validates the result.</summary>
    private static string NormalizeBackendArgument(string arg)
    {
        var trimmed = arg.Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "openai" or "openai api" => "OpenAI",
            "anthropic" or "anthropic claude" or "claude" => "Anthropic",
            "chatgpt" or "chatgpt plan" or "chatgpt subscription" => "ChatGPT",
            "custom" or "custom openai" or "custom openai api" => "Custom OpenAI",
            "openrouter" => "models.dev:openrouter",
            _ when trimmed.StartsWith("models.dev:", StringComparison.OrdinalIgnoreCase)
                => "models.dev:" + trimmed["models.dev:".Length..].Trim().ToLowerInvariant(),
            _ => trimmed,
        };
    }

    private static string? ProviderHeading(string? backend) =>
        string.IsNullOrWhiteSpace(backend) ? null
        : backend.StartsWith("models.dev:", StringComparison.OrdinalIgnoreCase) ? backend["models.dev:".Length..]
        : backend;

    private async Task<JsonElement?> TryReadSettingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _settingsClient.GetAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task HandleModelAsync(string? arg, CancellationToken cancellationToken)
    {
        if (Json && string.IsNullOrWhiteSpace(arg))
        {
            // The bare form offers the model picker; --json must not prompt or read
            // stdin, and picking for the user would update settings they never chose.
            await _err.WriteLineAsync("interactive_required: /model needs a picker; pass '/model <name>' or run without --json.").ConfigureAwait(false);
            return;
        }

        try
        {
            if (string.IsNullOrWhiteSpace(arg))
            {
                var root = await _settingsClient.GetAsync(cancellationToken).ConfigureAwait(false);
                var backend = ReadBackend(root);
                var reading = await ReadModelCatalogAsync(root, cancellationToken).ConfigureAwait(false);
                var keyStates = reading.KeyStates;

                // Two or more connected providers: one picker across their catalogs, so a
                // model of another signed-in provider is reachable without switching first.
                if (reading.Groups.Count > 1)
                {
                    await ShowGroupedModelChoicesAsync(root, reading.Groups, keyStates, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var configured = KnownBackends
                    .Select(b => (b.Backend, ReadModel(root, b.Backend)))
                    .ToList();
                if (IsModelsDevBackend(backend))
                {
                    configured.Insert(0, (backend ?? string.Empty, ReadModel(root, backend)));
                }

                IReadOnlyList<(string Id, bool Supported)>? catalog = reading.Groups.Count == 1
                    ? reading.Groups[0].Models
                    : null;
                string? catalogError = reading.Groups.Count == 1 ? reading.Groups[0].Error : null;
                if (catalog is null)
                {
                    try
                    {
                        catalog = await _settingsClient.GetModelsAsync(backend, cancellationToken).ConfigureAwait(false);
                        if (catalog.Count == 0)
                        {
                            catalogError = "model list empty";
                        }
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                    catch (Exception ex)
                    {
                        // Live catalog is best-effort; configured models still answer. The
                        // reason is kept so a short fallback list cannot read as a live catalog.
                        catalogError = CliErrorText.ShortMessage(ex.Message);
                    }
                }

                IReadOnlyList<Tui.ChoiceItem>? candidates = catalog is { Count: > 0 }
                    ? Tui.TuiSurfaces.ModelCatalogChoices(backend, ReadModel(root, backend), catalog, keyStates)
                    : null;
                candidates ??= Tui.TuiSurfaces.ModelChoices(backend, configured, keyStates);
                var catalogNotice = catalogError is null ? null
                    : $"catalog unavailable ({catalogError}) - showing configured models";

                // A live catalog is listed under its provider's name, like the session list's
                // day headings. Configured fallbacks span providers, so they stay ungrouped.
                if (catalog is { Count: > 0 })
                {
                    var provider = ProviderHeading(reading.Groups.Count == 1 ? reading.Groups[0].Display : backend);
                    candidates = [.. candidates.Select(item => item with { Group = provider })];
                }

                // Fewer than two candidates means there is nothing to choose between: show
                // the card instead of a one-row picker. The sequential engine has no
                // picker, so it always prints the candidate panel.
                if (candidates.Count > 1 && Picker is not null)
                {
                    var list = new Tui.ChoiceList("model", candidates, footer: catalogNotice);
                    var picked = await Picker(list, cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!string.IsNullOrWhiteSpace(picked))
                    {
                        await SetModelAsync(root, backend, picked, cancellationToken).ConfigureAwait(false);
                        await _humanOut.FlushAsync().ConfigureAwait(false);
                    }
                    return;
                }

                if (catalogNotice is not null)
                    await _humanOut.WriteLineAsync(Tui.TuiPalette.DimPaint("  " + catalogNotice)).ConfigureAwait(false);

                if (candidates.Count > 0)
                {
                    WriteModelPanel(root, backend, candidates);
                }
                else
                {
                    WriteModelCard(root, backend);
                }

                await _humanOut.FlushAsync().ConfigureAwait(false);
                return;
            }

            var current = await _settingsClient.GetAsync(cancellationToken).ConfigureAwait(false);
            await SetModelAsync(current, ReadBackend(current), arg, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync($"{CliErrorText.Format(ex)}").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"settings_error: {ex.Message}").ConfigureAwait(false);
        }

        await _humanOut.FlushAsync().ConfigureAwait(false);
    }

    private async Task SetModelAsync(JsonElement settings, string? backend, string model, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            await _err.WriteLineAsync("invalid_model: no model selected").ConfigureAwait(false);
            await _err.FlushAsync().ConfigureAwait(false);
            return;
        }

        var saveBody = new JsonObject { [ModelFieldFor(backend)] = model };
        await _settingsClient.UpdateAsync(saveBody, cancellationToken).ConfigureAwait(false);
        await _humanOut.WriteLineAsync(Tui.TuiPalette.Ok($"✓ Switched active model to: {model}")).ConfigureAwait(false);
    }

    /// <summary>
    /// The non-picker model surface: the active selection plus the same catalog rows the
    /// picker would show when no picker is available, or when there is at most one choice.
    /// </summary>
    private void WriteModelPanel(JsonElement settings, string? backend, IReadOnlyList<Tui.ChoiceItem> candidates)
    {
        var model = ReadModel(settings, backend) ?? string.Empty;
        var hasKey = ReadApiKeyState(settings, backend);
        var current = new List<Tui.PanelRow>
        {
            new("backend", string.IsNullOrWhiteSpace(backend) ? "unknown" : backend),
            new("model", string.IsNullOrWhiteSpace(model) ? "not set" : model),
        };

        if (hasKey is { } configured)
        {
            current.Add(new Tui.PanelRow("api key", configured ? "configured" : "missing"));
        }
        else if (IsModelsDevBackend(backend))
        {
            current.Add(new Tui.PanelRow("api key", "use /provider <name> to sign in"));
        }

        var rows = candidates
            .Select(item => new Tui.PanelRow(item.Label, item.Detail))
            .ToList();
        var sections = new List<Tui.PanelSection> { new("session", current) };
        if (rows.Count > 0)
        {
            sections.Add(new Tui.PanelSection("catalog", rows));
        }

        foreach (var line in Tui.TuiPanel.Compose(PanelWidth, "model", sections, "/model <name>", framed: !FramelessReports))
        {
            _humanOut.WriteLine(line);
        }
    }

    private void WriteModelCard(JsonElement settings, string? backend)
    {
        var model = ReadModel(settings, backend) ?? string.Empty;
        var hasKey = ReadApiKeyState(settings, backend);
        var rows = new List<Tui.PanelRow>
        {
            new("backend", string.IsNullOrWhiteSpace(backend) ? "unknown" : backend),
            new("model", string.IsNullOrWhiteSpace(model) ? "not set" : model),
        };

        if (hasKey is { } configured)
        {
            rows.Add(new Tui.PanelRow("api key", configured ? "configured" : "missing"));
        }
        else if (IsModelsDevBackend(backend))
        {
            rows.Add(new Tui.PanelRow("api key", "use /provider <name> to sign in"));
        }

        foreach (var line in Tui.TuiPanel.Compose(PanelWidth, "model", [new Tui.PanelSection(null, rows)], "/model <name>", framed: !FramelessReports))
        {
            _humanOut.WriteLine(line);
        }
    }

    /// <summary>
    /// The /key argument is never echoed: a key pasted where the provider name belongs
    /// (/key sk-...) would otherwise be printed back to the screen.
    /// </summary>
    internal const string UnknownProviderMessage =
        "unknown_provider: that is not a provider. Use openai, anthropic, custom, or models.dev:<id>.";

    private async Task HandleKeyAsync(string? arg, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(arg))
        {
            await WriteKeyStatusAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var parts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var isRemove = parts.Length == 2 && string.Equals(parts[0], "remove", StringComparison.OrdinalIgnoreCase);
        if (Json && !isRemove)
        {
            // /key <provider> opens the masked secret panel; --json never prompts and
            // never reads stdin. Signing out stays available: it needs no secret.
            await _err.WriteLineAsync("interactive_required: /key needs a terminal to enter the secret; run without --json or use '/key remove <provider>'.").ConfigureAwait(false);
            return;
        }

        if (isRemove)
        {
            await RemoveKeyAsync(parts[1], cancellationToken).ConfigureAwait(false);
            return;
        }

        if (parts.Length != 1)
        {
            await _err.WriteLineAsync("usage: /key [provider] or /key remove <provider>").ConfigureAwait(false);
            return;
        }

        await SaveKeyAsync(parts[0], cancellationToken).ConfigureAwait(false);
    }

    private async Task SaveKeyAsync(string providerArg, CancellationToken cancellationToken)
    {
        // Provider names and key fields live in one table shared with the desktop app;
        // see ProviderCredential for why a second copy is not allowed.
        var provider = ProviderCredential.Resolve(providerArg);
        if (provider is null)
        {
            await _err.WriteLineAsync(UnknownProviderMessage).ConfigureAwait(false);
            return;
        }

        if (provider.SignInOnly)
        {
            try { await SignInToChatGptAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (AgentApiException ex) { await _err.WriteLineAsync(CliErrorText.Format(ex)).ConfigureAwait(false); }
            return;
        }

        if (SecretPrompt is null && SecretPanelPrompt is null)
        {
            await _err.WriteLineAsync("interactive_required: /key <provider> needs an interactive terminal.").ConfigureAwait(false);
            return;
        }

        var canSignIn = provider.Choice == SettingsApiClient.OpenRouterChoice;
        var hint = canSignIn ? " · Enter signs in with browser" : "";
        string? secret;
        try
        {
            secret = SecretPanelPrompt is not null
                ? await SecretPanelPrompt(provider.DisplayName + hint, cancellationToken).ConfigureAwait(false)
                : await SecretPrompt!($"API key for {provider.DisplayName}{hint} (ctrl+v to paste, esc to cancel): ", cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (secret is null)
        {
            await _humanOut.WriteLineAsync(Tui.TuiPalette.DimPaint("  no key entered — key unchanged.")).ConfigureAwait(false);
            return;
        }

        secret = secret.Trim();
        if (secret.Length == 0 && canSignIn)
        {
            try { await SignInToOpenRouterAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (AgentApiException ex) { await _err.WriteLineAsync(CliErrorText.Format(ex)).ConfigureAwait(false); }
            return;
        }

        if (secret.Length == 0)
        {
            await _err.WriteLineAsync("key must be non-empty — nothing was saved.").ConfigureAwait(false);
            return;
        }

        if (await StoreProviderKeyAsync(provider, secret, cancellationToken).ConfigureAwait(false))
        {
            await _humanOut.WriteLineAsync(Tui.TuiPalette.Ok($"✓ Signed in to {provider.DisplayName}")).ConfigureAwait(false);
        }

        await _humanOut.FlushAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Stores a key through the Host's checked save, which asks the provider (or the
    /// custom server) first, and reports a refusal by name. Returns whether the key is
    /// now stored.
    /// </summary>
    /// <remarks>
    /// Host and transport errors can quote the request, which holds the key, so after a
    /// secret prompt only codes and fixed text are printed, never an exception message.
    /// </remarks>
    private async Task<bool> StoreProviderKeyAsync(ProviderCredentialTarget provider, string secret, CancellationToken ct)
    {
        var payload = ProviderCredential.KeyPayload(provider, secret);
        try
        {
            var result = await _settingsClient.SaveVerifiedKeyAsync(payload, ct).ConfigureAwait(false);
            if (result.Saved)
            {
                if (result.Code == "provider_key_unchecked")
                {
                    await _humanOut.WriteLineAsync(Tui.TuiPalette.DimPaint(
                        $"  {provider.DisplayName} could not check the key before use; the first request will.")).ConfigureAwait(false);
                }

                return true;
            }

            await _err.WriteLineAsync(ProviderKeyRefusal(provider, result.Code)).ConfigureAwait(false);
            return false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync($"{ex.ErrorCode}: could not confirm the key was saved; check the logs before trying again.").ConfigureAwait(false);
            return false;
        }
        catch (Exception)
        {
            await _err.WriteLineAsync("key_save_failed: could not confirm the key was saved; check the logs before trying again.").ConfigureAwait(false);
            return false;
        }
    }

    internal static string ProviderKeyRefusal(ProviderCredentialTarget provider, string? code) => code switch
    {
        "provider_key_rejected" => $"provider_key_rejected: {provider.DisplayName} refused this key; the saved key is unchanged.",
        "provider_key_unverified" => $"provider_key_unverified: could not reach {provider.DisplayName} to check the key; the saved key is unchanged. Try again.",
        "provider_key_malformed" => "provider_key_malformed: the key contains a line break or another control character; nothing was saved.",
        "provider_key_too_long" => "provider_key_too_long: the key is longer than Windows Credential Manager holds; nothing was saved.",
        _ => $"{code ?? "key_save_failed"}: the key was not saved; the saved key is unchanged.",
    };

    private async Task RemoveKeyAsync(string providerArg, CancellationToken cancellationToken)
    {
        var provider = ProviderCredential.Resolve(providerArg);
        if (provider is null)
        {
            await _err.WriteLineAsync(UnknownProviderMessage).ConfigureAwait(false);
            return;
        }

        try
        {
            var message = await _settingsClient.RemoveProviderAsync(provider.Choice, cancellationToken).ConfigureAwait(false);
            await _humanOut.WriteLineAsync(Tui.TuiPalette.Ok($"✓ {message}")).ConfigureAwait(false);
        }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync(CliErrorText.Format(ex)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"key_error: {ex.Message}").ConfigureAwait(false);
        }

        await _humanOut.FlushAsync().ConfigureAwait(false);
    }

    private async Task WriteKeyStatusAsync(CancellationToken cancellationToken)
    {
        JsonElement? settings;
        try
        {
            settings = await _settingsClient.GetAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (AgentApiException ex)
        {
            await _err.WriteLineAsync(CliErrorText.Format(ex)).ConfigureAwait(false);
            return;
        }
        catch (Exception ex)
        {
            await _err.WriteLineAsync($"settings_error: {ex.Message}").ConfigureAwait(false);
            return;
        }

        var rows = new List<Tui.PanelRow>();
        if (settings.HasValue)
        {
            var states = ReadKeyStates(settings.Value);
            foreach (var (backend, alias, _, _) in KnownBackends)
            {
                var state = states.TryGetValue(alias, out var hasKey) && hasKey ? "signed in" : "no key";
                rows.Add(new Tui.PanelRow(backend, state));
            }

            try
            {
                var signedIn = await _settingsClient.GetModelsDevKeysAsync(cancellationToken).ConfigureAwait(false);
                foreach (var id in signedIn)
                {
                    var normalized = "models.dev:" + id.Trim().ToLowerInvariant();
                    if (!rows.Any(r => string.Equals(r.Label, normalized, StringComparison.OrdinalIgnoreCase)))
                    {
                        rows.Add(new Tui.PanelRow(normalized, "signed in"));
                    }
                }
            }
            catch (Exception)
            {
                // Key presence is best-effort; the legacy rows above still answer.
            }
        }

        foreach (var line in Tui.TuiPanel.Compose(PanelWidth, "keys", [new Tui.PanelSection(null, rows)], "/key <provider> · /key remove <provider>", framed: !FramelessReports))
        {
            _humanOut.WriteLine(line);
        }

        await _humanOut.FlushAsync().ConfigureAwait(false);
    }

    private void WriteHelpPanel()
    {
        foreach (var line in Tui.TuiSurfaces.Help(PanelWidth, !FramelessReports))
        {
            _humanOut.WriteLine(line);
        }
    }

}
