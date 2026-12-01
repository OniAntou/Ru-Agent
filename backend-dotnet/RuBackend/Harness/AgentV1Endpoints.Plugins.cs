using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RuAgent.Broker.Skills;
using RuAgent.Protocol;
using RuBackend.Harness.Plugins;

namespace RuBackend.Harness;

public static partial class AgentV1Endpoints
{
    private static void MapPlugins(WebApplication app)
    {
        // User plugins (ADR 0044). Enabling a plugin adds guidance (skills, instructions) for
        // new runs; its hooks and MCP servers run only after the user approves exactly the
        // commands shown (approve carries the digest of what the user saw). Neither grants
        // execution authority over tool calls, which policy still decides.
        app.MapGet("/agent/v1/plugins", GetPlugins);
        app.MapPost("/agent/v1/plugins/settings", PostPluginSettingsAsync);
        app.MapPost("/agent/v1/plugins/packages", PostPluginPackageAsync);
    }

    /// <summary>The managed plugin installer: ADR 0036's pinned-package rules over the plugin root.</summary>
    public sealed class PluginPackageInstaller(SkillPackageInstaller installer)
    {
        public SkillPackageInstaller Installer { get; } = installer;
    }

    private sealed record PluginPackageRequest(
        [property: JsonPropertyName("source_url")] string SourceUrl,
        [property: JsonPropertyName("action")] string Action);

    /// <summary>
    /// Installs or updates a plugin from a GitHub tree URL pinned to a commit (ADR 0044 phase 3).
    /// Nothing runs during install, and an installed plugin stays off until the user enables
    /// it; an update whose commands changed pauses them until the user approves again.
    /// </summary>
    private static async Task<IResult> PostPluginPackageAsync(HttpContext context, PluginPackageInstaller packages, CancellationToken ct)
    {
        PluginPackageRequest? request;
        try
        {
            var text = await ReadBoundedBodyTextAsync(context.Request, ct).ConfigureAwait(false);
            request = text is null ? null : JsonSerializer.Deserialize<PluginPackageRequest>(text);
        }
        catch (RequestBodyTooLargeException) { return PluginError(413, "request_too_large", "Plugin request is too large."); }
        catch (Exception error) when (error is JsonException or DecoderFallbackException)
        { return PluginError(400, "invalid_request", "Invalid plugin request."); }
        if (request is null || request.Action is not ("install" or "update") || string.IsNullOrWhiteSpace(request.SourceUrl))
            return PluginError(400, "invalid_request", "Give a pinned GitHub tree URL and install or update.");

        // A local plugin with the same id would hide the installed one; refuse rather than install a shadow.
        var folder = request.SourceUrl.TrimEnd('/').Split('/')[^1].ToLowerInvariant();
        if (UserPlugins.IsValidId(folder) && Directory.Exists(Path.Combine(UserPlugins.LocalRoot(), folder)))
            return PluginError(409, "plugin_target_exists", $"You already have a local plugin named {folder}.");

        try
        {
            var receipt = await packages.Installer.InstallAsync(request.SourceUrl,
                request.Action == "update" ? SkillPackageInstallAction.Update : SkillPackageInstallAction.Install, ct).ConfigureAwait(false);
            if (receipt.Action == "installed")
            {
                // A fresh install may reuse the id of a plugin removed earlier; its old enable
                // flag and approval must not carry over to new content.
                UserPlugins.SetEnabled(receipt.Id, false);
                UserPlugins.SetApproval(receipt.Id, null);
            }
            return PluginListResponse(new
            {
                action = receipt.Action, id = receipt.Id, name = receipt.Name, source = receipt.Source,
                commit = receipt.Commit, package_sha256 = receipt.PackageSha256, file_count = receipt.FileCount,
            });
        }
        catch (SkillPackageInstallException error)
        {
            var status = error.Code switch
            {
                "plugin_target_exists" or "plugin_target_unmanaged" or "plugin_target_modified"
                    or "plugin_update_target_missing" or "plugin_install_busy" => 409,
                "plugin_source_unavailable" or "plugin_source_redirect" => 502,
                "plugin_source_timeout" => 504,
                "plugin_archive_too_large" => 413,
                "plugin_install_failed" or "plugin_install_root_unsafe" => 500,
                _ => 400,
            };
            return PluginError(status, error.Code, error.Message);
        }
    }

    private sealed record PluginSettingsRequest(
        [property: JsonPropertyName("action")] string Action,
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("enabled")] bool? Enabled,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("with_instructions")] bool? WithInstructions,
        [property: JsonPropertyName("with_skill")] bool? WithSkill,
        [property: JsonPropertyName("digest")] string? Digest,
        [property: JsonPropertyName("path")] string? Path = null,
        [property: JsonPropertyName("secret")] string? Secret = null);

    private static IResult GetPlugins() => PluginListResponse();

    private static async Task<IResult> PostPluginSettingsAsync(HttpContext context, CancellationToken ct)
    {
        PluginSettingsRequest? request;
        try
        {
            var text = await ReadBoundedBodyTextAsync(context.Request, ct).ConfigureAwait(false);
            request = text is null ? null : JsonSerializer.Deserialize<PluginSettingsRequest>(text);
        }
        catch (RequestBodyTooLargeException) { return PluginError(413, "request_too_large", "Plugin request is too large."); }
        catch (Exception error) when (error is JsonException or DecoderFallbackException)
        { return PluginError(400, "invalid_request", "Invalid plugin request."); }

        if (request is { Action: "import" }) return ImportPlugin(request.Path);
        if (request is null || !UserPlugins.IsValidId(request.Id))
            return PluginError(400, "invalid_plugin_id", "A plugin id is 1 to 24 lowercase letters, digits or dashes, starting with a letter.");

        try
        {
            switch (request.Action)
            {
                case "set_enabled" when request.Enabled is { } enabled:
                    if (enabled && UserPlugins.Discover().All(plugin => plugin.Id != request.Id))
                        return PluginError(404, "plugin_not_found", "No plugin with that id is installed.");
                    UserPlugins.SetEnabled(request.Id!, enabled);
                    break;
                case "approve" when request.Digest is { Length: 64 }:
                    // Consent binds to the exact commands the user was shown: if the plugin
                    // changed since the list was read, nothing is approved.
                    var surface = PluginExecutableSurface.ForAll().FirstOrDefault(item => item.Plugin.Id == request.Id);
                    if (surface is null) return PluginError(404, "plugin_not_found", "No plugin with that id is installed.");
                    if (surface.Digest is null) return PluginError(400, "plugin_runs_nothing", "This plugin declares no hooks or MCP servers.");
                    if (!string.Equals(surface.Digest, request.Digest, StringComparison.Ordinal))
                        return PluginError(409, "plugin_changed", "The plugin's commands changed since you looked; review them again.");
                    UserPlugins.SetApproval(request.Id!, request.Digest);
                    break;
                case "revoke":
                    UserPlugins.SetApproval(request.Id!, null);
                    break;
                case "remove":
                    UserPlugins.Remove(request.Id!);
                    break;
                case "install_runtime":
                    return await InstallPluginRuntimeAsync(request.Id!, ct).ConfigureAwait(false);
                case "set_credential" or "clear_credential":
                    // The name must be one this plugin's own servers declare, so the page can fill in what the
                    // plugin reads and nothing else; the value is never echoed back.
                    var owner = PluginExecutableSurface.ForAll().FirstOrDefault(item => item.Plugin.Id == request.Id);
                    if (owner is null) return PluginError(404, "plugin_not_found", "No plugin with that id is installed.");
                    if (request.Name is not { Length: > 0 } entry
                        || !PluginCredentials.NamesOf(owner.Servers).Contains(entry, StringComparer.Ordinal))
                        return PluginError(400, "plugin_credential_not_declared", "That plugin does not read that credential.");
                    var credentials = new PluginCredentials(new RuBackend.Business.Settings.WindowsCredentialApi());
                    if (request.Action == "clear_credential") credentials.Clear(entry);
                    else credentials.Set(entry, request.Secret ?? string.Empty);
                    break;
                case "create" when request.Name is { Length: > 0 }:
                    UserPlugins.Create(request.Id!, request.Name, request.Description,
                        request.WithInstructions ?? true, request.WithSkill ?? true);
                    break;
                default:
                    return PluginError(400, "invalid_request", "Invalid plugin action or arguments.");
            }
        }
        catch (ArgumentException error) when (error.Message.StartsWith("plugin_credential_", StringComparison.Ordinal))
        {
            return PluginError(400, error.Message.Split(' ')[0].Split('(')[0], "That credential name or value is not valid.");
        }
        catch (ArgumentException error)
        {
            return PluginError(400, error.Message, "The plugin name or description is not valid.");
        }
        catch (IOException error) when (error.Message == "plugin_exists")
        {
            return PluginError(409, "plugin_exists", "A plugin with that id already exists.");
        }
        catch (IOException error) when (error.Message == "plugin_not_found")
        {
            return PluginError(404, "plugin_not_found", "No plugin with that id is installed.");
        }
        catch (IOException error) when (error.Message is "plugin_remove_unsafe" or "plugin_root_is_link")
        {
            return PluginError(400, error.Message, "The plugin folder contains a link or junction; Ru will not delete it. Remove the folder yourself.");
        }
        catch (RuBackend.Business.Settings.CredentialStoreException)
        {
            return PluginError(500, "plugin_credential_failed", "Windows Credential Manager did not accept that change.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return PluginError(500, "plugin_io_failed", "Ru could not write the plugin files.");
        }

        return PluginListResponse();
    }

    /// <summary>
    /// Copies a plugin draft folder into <c>~/.ru/plugins</c> (ADR 0044 phase 4). Only the user
    /// reaches this route; the plugin is added switched off, and its commands still need consent.
    /// </summary>
    private static IResult ImportPlugin(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 1024)
            return PluginError(400, "plugin_import_path_invalid", "Give the full path of a plugin folder.");
        try
        {
            UserPlugins.Import(path.Trim().Trim('"'));
        }
        catch (ArgumentException)
        {
            return PluginError(400, "plugin_import_path_invalid", "That folder does not exist. Give the full path of a plugin folder.");
        }
        catch (InvalidDataException error)
        {
            var problem = error.Message.StartsWith("plugin_import_invalid: ", StringComparison.Ordinal)
                ? error.Message["plugin_import_invalid: ".Length..] : "ru-plugin.json is missing or invalid";
            return PluginError(400, "plugin_import_invalid", $"Not a valid plugin folder: {problem}.");
        }
        catch (IOException error) when (error.Message is "plugin_exists" or "plugin_import_already_installed"
            or "plugin_import_unsafe" or "plugin_import_too_large")
        {
            return error.Message switch
            {
                "plugin_exists" => PluginError(409, "plugin_exists", "A plugin with that id is already installed. Remove it first."),
                "plugin_import_already_installed" => PluginError(409, "plugin_import_already_installed", "That folder is already an installed plugin."),
                "plugin_import_unsafe" => PluginError(400, "plugin_import_unsafe", "The folder contains a link or junction; Ru copies only plain files."),
                _ => PluginError(413, "plugin_import_too_large", $"A plugin can hold at most {UserPlugins.MaxImportFiles} files and 64 MiB."),
            };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return PluginError(500, "plugin_io_failed", "Ru could not copy the plugin files.");
        }

        return PluginListResponse();
    }

    private static readonly HttpClient PluginRuntimeHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(30),
    })
    { Timeout = TimeSpan.FromMinutes(15) };

    /// <summary>
    /// Downloads the runtimes an approved plugin's MCP servers need (ADR 0044 amendment). Only the user reaches
    /// this route, only for a plugin whose current commands, including the pinned download, they approved, and
    /// never as a side effect of a model call.
    /// </summary>
    private static async Task<IResult> InstallPluginRuntimeAsync(string id, CancellationToken ct)
    {
        var surface = PluginExecutableSurface.ForAll().FirstOrDefault(item => item.Plugin.Id == id);
        if (surface is null) return PluginError(404, "plugin_not_found", "No plugin with that id is installed.");
        if (surface.RuntimeStatuses.Count == 0) return PluginError(400, "plugin_needs_no_runtime", "This plugin does not use a downloaded program.");
        if (surface.Consent != PluginConsentState.Approved)
            return PluginError(409, "plugin_not_approved", "Approve the plugin's commands before Ru downloads its program.");
        var installer = new PluginRuntimeInstaller(PluginRuntimeHttp);
        try
        {
            foreach (var status in surface.RuntimeStatuses)
                await installer.EnsureAsync(status.Pin, ct).ConfigureAwait(false);
        }
        catch (PluginRuntimeException error)
        {
            return PluginError(error.Code is "runtime_download_failed" ? 502 : 422, error.Code, error.Message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return PluginError(500, "plugin_io_failed", "Ru could not write the downloaded program.");
        }

        return PluginListResponse();
    }

    private static IResult PluginListResponse(object? receipt = null)
    {
        var credentialStore = new PluginCredentials(new RuBackend.Business.Settings.WindowsCredentialApi());
        var skipped = new List<string>();
        IReadOnlyList<PluginExecutableSurface> plugins;
        try
        {
            plugins = PluginExecutableSurface.ForAll(skipped: skipped);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return PluginError(500, "plugin_io_failed", "Ru could not read the plugin folders.");
        }

        return Results.Json(new
        {
            local_root = UserPlugins.LocalRoot(),
            receipt,
            plugins = plugins.Select(surface => new
            {
                id = surface.Plugin.Id,
                name = surface.Plugin.Manifest.Name,
                description = surface.Plugin.Manifest.Description,
                version = surface.Plugin.Manifest.Version,
                source = surface.Plugin.Source == UserPluginSource.Managed ? "managed" : "local",
                directory = surface.Plugin.Directory,
                enabled = surface.Plugin.Enabled,
                has_skills = surface.Plugin.HasSkills,
                has_instructions = surface.Plugin.HasInstructions,
                has_hooks = surface.Hooks.Count > 0,
                has_mcp_servers = surface.Servers.Count > 0,
                diagnostics = surface.Plugin.Diagnostics.Concat(surface.Problems),
                consent = surface.Consent switch
                {
                    PluginConsentState.NeedsApproval => "needs_approval",
                    PluginConsentState.Approved => "approved",
                    PluginConsentState.Changed => "changed",
                    _ => "not_needed",
                },
                executable = surface.Lines,
                digest = surface.Digest,
                servers = surface.Servers.Select(server => new
                {
                    name = server.Name,
                    command = server.Command,
                    args = server.Arguments,
                    cwd = server.WorkingDirectory,
                    env = server.Environment.Keys.Order(StringComparer.Ordinal),
                }),
                credentials = PluginCredentials.NamesOf(surface.Servers).Select(name => new
                {
                    name,
                    present = credentialStore.IsStored(name),
                }),
                runtimes = surface.RuntimeStatuses.Select(status => new
                {
                    name = status.Pin.Name,
                    title = status.Pin.Title,
                    version = status.Pin.Version,
                    bytes = status.Pin.Bytes,
                    source = status.Pin.Source,
                    sha256 = status.Pin.Sha256,
                    signer = status.Pin.SignerName,
                    directory = PluginRuntimes.Directory(status.Pin),
                    state = status.State switch
                    {
                        PluginRuntimeState.Ready => "ready",
                        PluginRuntimeState.Damaged => "damaged",
                        _ => "missing",
                    },
                }),
            }),
            skipped,
        });
    }

    private static IResult PluginError(int status, string? code, string? message) =>
        Results.Json(new { error_code = code, message }, statusCode: status);
}
