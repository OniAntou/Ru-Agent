using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Client;

namespace RuAgent.Cli.Rpc;

/// <summary>
/// Session history, model and reasoning selection for interactive clients. Each method
/// reads or writes the same Host settings the CLI's /model, /reasoning and /resume use:
/// a change applies to the next run, never to one already pinned.
/// </summary>
public sealed partial class RpcDispatcher
{
    /// <summary>Messages per session.get, matching the CLI's resume replay.</summary>
    private const int SessionMessageLimit = 20;

    /// <summary>
    /// Characters kept per message. Twenty of them, each char escaped at worst to six
    /// bytes, stay under the 1 MiB frame.
    /// </summary>
    private const int SessionMessageChars = 6000;

    private async Task<JsonNode> SessionGetAsync(RpcRequest request, CancellationToken ct)
    {
        var sessionId = RequireString(request, "sessionId", 64);
        var root = await _sessionClient.GetSessionAsync(sessionId, ct).ConfigureAwait(false);
        var replay = ChatSessionReplay.Parse(root);
        var messages = new JsonArray();
        var shortened = replay.Shortened;
        foreach (var message in replay.Messages)
        {
            var text = message.Text;
            if (text.Length > SessionMessageChars)
            {
                text = Tui.TuiText.SafeCut(text, SessionMessageChars).TrimEnd() + " …";
                shortened++;
            }

            messages.Add(new JsonObject
            {
                ["role"] = message.Role == "user" ? "user" : "assistant",
                ["text"] = text,
            });
        }

        var result = new JsonObject
        {
            ["session_id"] = sessionId,
            ["title"] = replay.Title,
            ["messages"] = messages,
            ["hidden"] = replay.Hidden,
            ["shortened"] = shortened,
        };
        // The turns with their tool rows; absent when the record cannot be read.
        var turns = await SessionTurnsAsync(sessionId, ReplayFrameBudget - result.ToJsonString().Length, ct).ConfigureAwait(false);
        if (turns is not null) result["turns"] = turns;
        if (await SessionContextAsync(sessionId, ct).ConfigureAwait(false) is { } context) result["context"] = context;
        if (await SessionSpeedAsync(sessionId, ct).ConfigureAwait(false) is { } speed) result["speed"] = Math.Round(speed, 1);
        return result;
    }

    /// <summary>
    /// Deletes a session through the Host's own route; the Host decides what else goes with
    /// it. A delete that left only artifacts behind still removed the session, so it answers
    /// as deleted with the Host's retry advice, as the CLI does.
    /// </summary>
    private async Task<JsonNode> SessionDeleteAsync(RpcRequest request, CancellationToken ct)
    {
        var sessionId = RequireString(request, "sessionId", 64);
        try
        {
            var result = await _sessionClient.DeleteAsync(sessionId, ct).ConfigureAwait(false);
            return JsonNode.Parse(result.GetRawText())!;
        }
        catch (AgentApiException ex) when (string.Equals(ex.Message, SessionDeleteResult.PartialArtifactsMessage, StringComparison.Ordinal))
        {
            return new JsonObject { ["status"] = "ok", ["artifacts_pending"] = true };
        }
    }

    private async Task<JsonNode> ModelListAsync(CancellationToken ct)
    {
        var settings = await _settingsClient.GetAsync(ct).ConfigureAwait(false);
        var backend = AgentSlashCommands.ReadBackend(settings);
        var currentModel = AgentSlashCommands.ReadModel(settings, backend);
        var reading = await new AgentSlashCommands(_settingsClient, TextWriter.Null, TextWriter.Null)
            .ReadModelCatalogAsync(settings, ct)
            .ConfigureAwait(false);

        var groups = new JsonArray();
        foreach (var group in reading.Groups)
        {
            var models = new JsonArray();
            foreach (var (id, supported) in Tui.TuiSurfaces.OrderedGroupModels(currentModel, group))
            {
                models.Add(new JsonObject { ["id"] = id, ["supported"] = supported });
            }

            groups.Add(new JsonObject
            {
                ["backend"] = group.Backend,
                ["wire_choice"] = group.WireChoice,
                ["display"] = group.Display,
                ["current"] = group.IsCurrent,
                ["error"] = group.Error,
                ["models"] = models,
            });
        }

        return new JsonObject
        {
            ["backend"] = backend,
            ["model"] = currentModel,
            ["groups"] = groups,
        };
    }

    private async Task<JsonNode> ModelSelectAsync(RpcRequest request, CancellationToken ct)
    {
        var wireChoice = RequireString(request, "wireChoice", 128);
        var model = RequireString(request, "model", 256);
        // One transition: the Host expands selected_model into the provider's own field.
        await _settingsClient.UpdateAsync(
            new JsonObject { ["backend_choice"] = wireChoice, ["selected_model"] = model },
            ct).ConfigureAwait(false);
        return new JsonObject { ["wire_choice"] = wireChoice, ["model"] = model };
    }

    private async Task<JsonNode> ReasoningGetAsync(CancellationToken ct)
    {
        var settings = await _settingsClient.GetAsync(ct).ConfigureAwait(false);
        var snapshot = await _settingsClient
            .GetReasoningAsync(AgentSlashCommands.ReadBackend(settings), ct)
            .ConfigureAwait(false);
        var options = new JsonArray();
        foreach (var option in snapshot.Options)
        {
            options.Add(option);
        }

        return new JsonObject
        {
            ["identity"] = snapshot.Identity,
            ["model"] = snapshot.SelectedModel,
            ["effort"] = snapshot.SelectedEffort,
            ["state"] = snapshot.State,
            ["options"] = options,
        };
    }

    private async Task<JsonNode> ReasoningSetAsync(RpcRequest request, CancellationToken ct)
    {
        var effort = RequireString(request, "effort", 32);
        var model = RequireString(request, "model", 256);
        // The identity the client displayed, echoed so the Host rejects a stale choice.
        var identity = RequireString(request, "identity", 512);
        await _settingsClient.UpdateAsync(
            new JsonObject
            {
                ["reasoning_effort"] = effort,
                ["reasoning_model"] = model,
                ["reasoning_identity"] = identity,
            },
            ct).ConfigureAwait(false);
        return new JsonObject { ["effort"] = effort, ["model"] = model };
    }
}
