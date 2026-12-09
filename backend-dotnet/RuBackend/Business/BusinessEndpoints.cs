using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using RuAgent.Harness.Core;
using RuAgent.Harness.Persistence;
using RuAgent.Harness.Persistence.Workspace;
using RuBackend.Business.Activity;
using RuBackend.Business.Sessions;
using RuBackend.Business.Settings;
using RuBackend.Conversation;
using RuBackend.Harness;
using RuBackend.Harness.Workspace;
using RuBackend.Providers;

namespace RuBackend.Business;

public static partial class BusinessEndpoints
{
    private const string DefaultSessionTitle = "Cuộc trò chuyện mới";

    public static void Map(WebApplication app)
    {
        app.MapGet("/settings", GetSettingsAsync);
        app.MapPost("/settings", SaveSettingsAsync);
        app.MapPost("/settings/provider/key", SaveValidatedProviderKeyAsync);
        app.MapPost("/settings/provider/remove", RemoveProviderAsync);
        app.MapGet("/settings/models-dev-keys", GetModelsDevKeysAsync);
        MapProviderSignIn(app);
        app.MapGet("/sessions", ListSessionsAsync);
        MapSessionHistory(app);
        app.MapPost("/sessions/new", CreateSessionAsync);
        app.MapPost("/sessions/{sessionId}/workspace/scratch", EnsureScratchWorkspaceAsync);
        app.MapPost("/sessions/{sessionId}/activate", ActivateSessionAsync);
        app.MapPost("/sessions/{sessionId}/rewind", RewindSessionAsync);
        app.MapPost("/sessions/{sessionId}/rewind/preview", PreviewRewindAsync);
        app.MapPost("/sessions/{sessionId}/fork", ForkSessionAsync);
        app.MapDelete("/sessions/{sessionId}", DeleteSessionAsync);
        app.MapGet("/activity-log", GetActivityAsync);
        app.MapDelete("/activity-log", ClearActivityAsync);
    }

    private static async Task<IResult> GetSettingsAsync(
        ISettingsStore settings,
        ICredentialStore credentials,
        ProviderCatalogService catalog,
        RuBackend.Providers.ChatGptPlan.ChatGptPlanSession chatGptPlan,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await settings.ReadAsync(cancellationToken).ConfigureAwait(false);
            var hasCustom = await HasCredentialAsync(
                credentials,
                "custom_api_key",
                cancellationToken).ConfigureAwait(false);
            var hasOpenAi = await HasCredentialAsync(
                credentials,
                "openai_api_key",
                cancellationToken).ConfigureAwait(false);
            var hasAnthropic = await HasCredentialAsync(
                credentials,
                "anthropic_api_key",
                cancellationToken).ConfigureAwait(false);
            // Which named custom providers have a key; the keys themselves never leave the vault.
            var customProviderKeys = new JsonArray();
            foreach (var provider in RuBackend.Providers.CustomProviders.Read(snapshot))
            {
                if (await HasCredentialAsync(credentials, provider.Account, cancellationToken).ConfigureAwait(false))
                    customProviderKeys.Add(provider.Id);
            }

            var response = ToSettingsResponse(
                snapshot,
                hasCustom,
                hasOpenAi,
                hasAnthropic,
                catalog.ReadSavedReasoningEffort(snapshot));
            response["custom_provider_keys"] = customProviderKeys;
            // Which search providers have a key; like every key, it never leaves the vault.
            var webSearchKeys = new JsonArray();
            foreach (var id in RuBackend.Providers.WebSearchProviderSettings.Ids)
            {
                if (await HasCredentialAsync(credentials, RuBackend.Providers.WebSearchProviderSettings.Account(id), cancellationToken).ConfigureAwait(false))
                    webSearchKeys.Add(id);
            }

            response[RuBackend.Providers.WebSearchProviderSettings.KeysField] = webSearchKeys;
            // Whether the ChatGPT plan is signed in, and as whom; its tokens never leave the vault.
            var plan = await chatGptPlan.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
            response["has_chatgpt_plan"] = plan.SignedIn;
            response["chatgpt_plan_email"] = plan.Email;
            return Results.Json(response);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "settings read", error);
            return Unavailable("Settings are temporarily unavailable.");
        }
    }

    private static async Task<IResult> SaveSettingsAsync(
        JsonObject payload,
        ISettingsTransitionService transition,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await transition.ApplyAsync(payload, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(new
            {
                status = result.Success ? "success" : "error",
                message = result.Message,
                code = result.Code,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "settings save", error);
            return Results.Ok(new
            {
                status = "error",
                message = "Runtime settings could not be applied.",
                code = "settings_apply_failed",
            });
        }
    }

    /// <summary>
    /// Models.dev provider ids with a stored key (`&lt;id&gt;_api_key`). The
    /// credential store has no enumeration, so each catalog id is probed; the
    /// catalog itself is cached for six hours, keeping this a single cheap call the
    /// GUI makes when Settings loads rather than per keystroke. The known-key
    /// list is bounded so a poisoned catalog cannot turn this into an
    /// unbounded vault-probe fan-out.
    /// </summary>
    private static async Task<IResult> GetModelsDevKeysAsync(
        ProviderCatalogService catalog,
        ICredentialStore credentials,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var providers = await catalog.GetModelsDevAsync(cancellationToken).ConfigureAwait(false);
            var withKeys = new List<string>();
            foreach (var provider in providers.Take(5000))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var id = provider.Id.Trim().ToLowerInvariant();
                if (id.Length == 0 || id.Length > 64
                    || id.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '_')))
                {
                    continue;
                }

                var account = id + "_api_key";
                if (await HasCredentialAsync(credentials, account, cancellationToken).ConfigureAwait(false))
                {
                    withKeys.Add(id);
                }
            }

            return Results.Json(new
            {
                status = "ok",
                provider_ids = withKeys.ToArray(),
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "models-dev keys read", error);
            return Unavailable("Settings are temporarily unavailable.");
        }
    }

    private static async Task<IResult> RemoveProviderAsync(
        JsonObject payload,
        ISettingsTransitionService transition,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var alias = payload["backend_choice"]?.GetValue<string>()?.Trim();
            if (string.IsNullOrEmpty(alias))
            {
                return Results.Ok(new
                {
                    status = "error",
                    message = "Provider alias is required.",
                });
            }

            var result = await transition.RemoveProviderAsync(alias, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(new
            {
                status = result.Success ? "success" : "error",
                message = result.Message,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "provider remove", error);
            return Results.Ok(new
            {
                status = "error",
                message = "Provider could not be removed.",
            });
        }
    }

    private static async Task<IResult> ListSessionsAsync(
        ISessionStore sessions,
        HarnessSqliteOptions sqliteOptions,
        SqliteWorkspaceStore workspaceStore,
        WorkspaceTrustService trustService,
        RuBackend.Harness.Workspace.ScratchWorkspaceStore scratchWorkspaces,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var listing = await sessions.ListWithMetadataAsync(cancellationToken).ConfigureAwait(false);
            var values = listing.Sessions
                .Take(SessionWorkspaceResolver.MaximumRequestedSessions)
                .ToArray();
            var isTruncated = listing.IsTruncated || listing.Sessions.Count > values.Length;
            var rows = await ProjectSessionSummariesAsync(values, sqliteOptions, workspaceStore,
                trustService, scratchWorkspaces, cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { status = "ok", sessions_truncated = isTruncated, sessions = rows });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "session list", error);
            return Unavailable("Sessions are temporarily unavailable.");
        }
    }

    private static async Task<IResult> CreateSessionAsync(
        HttpRequest request,
        ISessionStore sessions,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            string? clientSource = request.Headers["X-Ru-Client-Source"].ToString();
            if (clientSource.Length == 0) clientSource = null;
            if (clientSource is not (null or "gui" or "cli"))
                return Results.BadRequest(new { status = "error", code = "invalid_client_source" });
            var sessionId = await sessions.CreateForClientAsync(clientSource, cancellationToken).ConfigureAwait(false);
            if (sessionId is null)
            {
                return Results.Ok(new { status = "error", message = "Không tạo được session." });
            }

            var document = await sessions.GetAsync(sessionId, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(new
            {
                status = "ok",
                session_id = sessionId,
                session = new
                {
                    id = sessionId,
                    title = document?.Title ?? DefaultSessionTitle,
                },
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "session create", error);
            return Results.Ok(new { status = "error", message = "Không tạo được session." });
        }
    }

    /// <summary>
    /// Allocates the Ru-owned scratch workspace a folderless chat works in. A chat with
    /// no project has no path to stage a file before its first run, so the client asks
    /// the Host for the canonical path here and stages its attachment into that folder.
    /// The run later sends the same path; workspace kind still comes from the Host marker.
    /// </summary>
    private static async Task<IResult> EnsureScratchWorkspaceAsync(
        string sessionId,
        ISessionStore sessions,
        ScratchWorkspaceStore scratchWorkspaces,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!ScratchWorkspaceStore.IsValidSessionId(sessionId))
            {
                return Results.BadRequest(new { status = "error", code = "invalid_session_id" });
            }

            if (await sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false) is null)
            {
                return Results.NotFound(new { status = "error", code = "session_not_found" });
            }

            var path = scratchWorkspaces.Ensure(sessionId);
            return Results.Ok(new
            {
                status = "ok",
                workspace_path = path,
                workspace_kind = "scratch",
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            LogFailure(loggers, "scratch workspace ensure", error);
            return Results.Json(
                new
                {
                    status = "error",
                    code = ScratchWorkspaceFailure.Code,
                    message = ScratchWorkspaceFailure.CopyFor(error),
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> ActivateSessionAsync(
        string sessionId,
        ISessionStore sessions,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var document = await sessions.GetAsync(sessionId, cancellationToken)
                .ConfigureAwait(false);
            return document is null
                ? Results.Ok(new { status = "error", message = "Session không tồn tại." })
                : Results.Ok(new
                {
                    status = "ok",
                    session = new
                    {
                        id = document.Id,
                        title = document.Title,
                        history_revision = SessionStore.HistoryRevision(document),
                        messages = document.Messages,
                        message_offset = document.MessageOffset,
                        total_message_count = document.TotalMessageCount ?? document.Messages.Count,
                        history_epoch = document.HistoryEpoch,
                    },
                });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "session activate", error);
            return Results.Ok(new { status = "error", message = "Session không tồn tại." });
        }
    }

    private static async Task<IResult> DeleteSessionAsync(
        string sessionId,
        HttpRequest request,
        IHarnessSessionDeletionCoordinator deletion,
        ISessionStore sessions,
        ScratchWorkspaceStore scratchWorkspaces,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            // ?if_empty=true: the GUI tidying an abandoned New Chat draft. The row is removed
            // only if it still has no messages, checked in the same transaction, so a chat
            // whose first prompt has landed is never touched.
            if (string.Equals(request.Query["if_empty"], "true", StringComparison.OrdinalIgnoreCase))
            {
                var cleaned = await sessions.CleanupEmptyAsync(sessionId, cancellationToken).ConfigureAwait(false);
                // "cleaned" is the store's "no orphaned empty row remains" answer, which is also
                // true for a populated session it deliberately preserved. The scratch folder may
                // only follow a session that is really gone: deleting it for a started chat would
                // destroy the workspace its first prompt and staged attachments already use.
                if (cleaned
                    && ScratchWorkspaceStore.IsValidSessionId(sessionId)
                    && await sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false) is null)
                {
                    // A draft that staged an attachment before its first run owns a
                    // scratch folder too; the full deletion path removes it, this
                    // empty-row cleanup must not leave it behind.
                    scratchWorkspaces.TryDelete(sessionId);
                }
                return Results.Ok(new { status = cleaned ? "ok" : "error" });
            }

            var outcome = await deletion.DeleteAsync(sessionId, cancellationToken)
                .ConfigureAwait(false);
            return outcome switch
            {
                HarnessSessionDeletionOutcome.Deleted => Results.Ok(new { status = "ok" }),
                HarnessSessionDeletionOutcome.ArtifactsPending => Results.Ok(new { status = "error", message = "Session đã xoá nhưng artifacts còn sót, hãy thử xoá lại." }),
                HarnessSessionDeletionOutcome.SessionDeleteFailed => Results.Ok(new { status = "error", message = "Không xoá được session, hãy thử lại." }),
                _ => Results.Ok(new { status = "error", message = "Session không tồn tại." }),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "session delete", error);
            return Results.Ok(new { status = "error", message = "Không xoá được session." });
        }
    }

    public sealed record RewindSessionRequest(
        [property: JsonPropertyName("to_message_index")] int ToMessageIndex,
        [property: JsonPropertyName("restore_files")] bool RestoreFiles = false);

    /// <summary>
    /// Rewinds the chat to a message; with <c>restore_files</c> the files the rewound runs changed
    /// go back too (ADR 0059) and the result lists each file.
    /// </summary>
    private static async Task<IResult> RewindSessionAsync(
        string sessionId,
        RewindSessionRequest? request,
        RuBackend.Harness.FileCheckpoints.SessionRewindService rewinds,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var toIndex = request?.ToMessageIndex ?? 0;
            var outcome = await rewinds.RewindAsync(sessionId, toIndex, request?.RestoreFiles == true, cancellationToken)
                .ConfigureAwait(false);
            return outcome.Status switch
            {
                RuBackend.Harness.FileCheckpoints.SessionRewindStatus.Ok when outcome.Files is null =>
                    Results.Ok(new { status = "ok", session = outcome.Session }),
                RuBackend.Harness.FileCheckpoints.SessionRewindStatus.Ok =>
                    Results.Ok(new { status = "ok", session = outcome.Session, files = outcome.Files }),
                RuBackend.Harness.FileCheckpoints.SessionRewindStatus.RunActive =>
                    Results.Ok(new { status = "error", code = outcome.Code, message = "Hãy dừng lượt đang chạy trước khi rewind." }),
                _ => Results.Ok(new { status = "error", message = "Không tìm thấy session để rewind." }),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "session rewind", error);
            return Results.Ok(new { status = "error", message = "Lỗi khi rewind session." });
        }
    }

    public sealed record PreviewRewindRequest(
        [property: JsonPropertyName("to_message_index")] int ToMessageIndex);

    /// <summary>What a rewind with <c>restore_files</c> would do to each file, without changing anything.</summary>
    private static async Task<IResult> PreviewRewindAsync(
        string sessionId,
        PreviewRewindRequest? request,
        RuBackend.Harness.FileCheckpoints.SessionRewindService rewinds,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await rewinds.PreviewAsync(sessionId, request?.ToMessageIndex ?? 0, cancellationToken)
                .ConfigureAwait(false);
            return outcome.Files is { } files
                ? Results.Ok(new { status = "ok", files })
                : Results.Ok(new { status = "error", message = "Không tìm thấy session để rewind." });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "session rewind preview", error);
            return Results.Ok(new { status = "error", message = "Lỗi khi xem trước rewind." });
        }
    }

    private static async Task<IResult> GetActivityAsync(
        HttpContext context,
        IActivityLogStore activity,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            var events = await activity.ReadAsync(ReadLimit(context), cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(new { status = "ok", events });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "activity read", error);
            return Unavailable("Activity log is temporarily unavailable.");
        }
    }

    private static async Task<IResult> ClearActivityAsync(
        IActivityLogStore activity,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        try
        {
            await activity.ClearAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(new { status = "ok" });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            LogFailure(loggers, "activity clear", error);
            return Unavailable("Activity log could not be cleared.");
        }
    }

    private static JsonObject ToSettingsResponse(
        SettingsSnapshot value,
        bool hasCustom,
        bool hasOpenAi,
        bool hasAnthropic,
        string? reasoningEffort)
    {
        var result = value.Raw.DeepClone().AsObject();
        result.Remove("reasoning_preferences");
        result["reasoning_effort"] = reasoningEffort;
        result.Remove(RuBackend.Providers.ComputerUsePolicy.RetiredSettingField);
        result[RuBackend.Providers.BrowserPolicy.ProfileSettingField] = RuBackend.Providers.BrowserPolicy.IsPersistentProfileEnabled(value);
        result[RuBackend.Providers.ProviderWebSearchPolicy.SettingField] = RuBackend.Providers.ProviderWebSearchPolicy.IsEnabled(value);
        // The advisor belongs to each session (GET /agent/v1/sessions/{id}/advisor).
        result.Remove(RuBackend.Providers.AdvisorPolicy.BackendField);
        result.Remove(RuBackend.Providers.AdvisorPolicy.ModelField);
        foreach (var key in new[]
                 {
                     "api_key",
                     "opencode_api_key",
                     "kilo_api_key",
                     "gemini_vision_api_key",
                     "custom_api_key",
                     "openai_api_key",
                     "anthropic_api_key",
                     RuBackend.Providers.WebSearchProviderSettings.KeyField,
                     "allow_web_search",
                     "allow_online_search",
                 })
        {
            result.Remove(key);
        }

        result["status"] = "ok";
        result["backend"] = value.Backend;
        result["backend_choice"] = BackendAlias(value.Backend);
        result["model"] = value.Model;
        result["custom_model"] = value.CustomModel;
        result["custom_url"] = value.CustomUrl;
        result["cloudflare_account_id"] = value.CloudflareAccountId;
        result["openai_model"] = value.OpenAiModel;
        result["anthropic_model"] = value.AnthropicModel;
        // Null means the automatic trigger; a stored value outside the policy range reads as null.
        result[RuBackend.Business.Settings.SettingsSnapshot.CompactionTriggerTokensField] = value.CompactionTriggerTokens;
        result[RuBackend.Business.Settings.SettingsSnapshot.SubagentCompactionTriggerTokensField] = value.SubagentCompactionTriggerTokens;
        result.Remove("checkpoint_path");
        result["custom_api_key"] = string.Empty;
        result["openai_api_key"] = string.Empty;
        result["anthropic_api_key"] = string.Empty;
        result["has_custom_api_key"] = hasCustom;
        result["has_openai_api_key"] = hasOpenAi;
        result["has_anthropic_api_key"] = hasAnthropic;
        return result;
    }

    private static async Task<bool> HasCredentialAsync(
        ICredentialStore credentials,
        string account,
        CancellationToken cancellationToken)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(await credentials.GetAsync(
                "Ru",
                account,
                cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    private static string BackendAlias(string backend) => backend switch
    {
        "Custom OpenAI" => "custom",
        "OpenAI" => "openai",
        "Anthropic" => "anthropic",
        RuBackend.Providers.ChatGptPlan.ChatGptPlan.Backend => RuBackend.Providers.ChatGptPlan.ChatGptPlan.Alias,
        _ when RuBackend.Providers.ProviderSelection.IsModelsDevBackend(backend) => backend,
        _ when RuBackend.Providers.CustomProviders.IsCustomBackend(backend) => backend,
        _ => string.Empty,
    };

    private static int ReadLimit(HttpContext context) =>
        int.TryParse(context.Request.Query["limit"], out var value)
            ? Math.Clamp(value, 1, 500)
            : 200;

    private static IResult Unavailable(string message) => Results.Json(
        new { status = "error", message },
        statusCode: StatusCodes.Status503ServiceUnavailable);

    private static void LogFailure(
        ILoggerFactory loggers,
        string operation,
        Exception error)
    {
        loggers.CreateLogger("RuBackend.Business").LogWarning(
            "Business operation failed: operation={Operation}, exception_type={ExceptionType}.",
            operation,
            error.GetType().Name);
    }
}
