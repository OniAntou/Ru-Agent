using RuBackend.Providers;
using RuBackend.Providers.ChatGptPlan;

namespace RuBackend.Business;

public static partial class BusinessEndpoints
{
    /// <summary>
    /// Browser sign-in for a provider that has no key (ADR 0060); today only the ChatGPT
    /// plan. The Host owns the flow and the tokens; a client starts it, opens the returned
    /// URL in the system browser, and polls until it ends. Sign-out goes through
    /// <c>POST /settings/provider/remove</c> like every provider.
    /// </summary>
    private static void MapChatGptPlan(WebApplication app)
    {
        app.MapPost("/settings/provider/sign-in", StartChatGptSignInAsync);
        app.MapGet("/settings/provider/sign-in/{flowId}", GetChatGptSignIn);
        app.MapPost("/settings/provider/sign-in/{flowId}/cancel", CancelChatGptSignIn);
    }

    private static async Task<IResult> StartChatGptSignInAsync(
        System.Text.Json.Nodes.JsonObject payload,
        ChatGptPlanSession plan,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // The route is provider-shaped so it can serve another browser sign-in later; any
        // provider but the ChatGPT plan is refused rather than guessed.
        if (payload.Count != 1 || payload["backend_choice"] is not System.Text.Json.Nodes.JsonValue choice
            || !choice.TryGetValue<string>(out var backend)
            || RuAgent.Protocol.Providers.ProviderAliases.Normalize(backend) != ChatGptPlan.Backend)
            return Results.Json(new { status = "error", code = "provider_sign_in_unsupported",
                message = "This provider does not sign in through the browser." }, statusCode: StatusCodes.Status400BadRequest);
        try
        {
            var start = await plan.StartSignInAsync(cancellationToken).ConfigureAwait(false);
            return Results.Json(new
            {
                status = "ok",
                flow_id = start.FlowId,
                authorize_url = start.AuthorizeUri.AbsoluteUri,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is InvalidOperationException or System.Net.Sockets.SocketException
            or Business.Settings.CredentialStoreException or ProviderCatalogException)
        {
            LogFailure(loggers, "chatgpt sign-in start", error);
            return Unavailable("ChatGPT sign-in could not start.");
        }
    }

    private static IResult GetChatGptSignIn(string flowId, ChatGptPlanSession plan) =>
        plan.GetSignInStatus(flowId) is { } status
            ? Results.Json(new { status = "ok", state = status.State, code = status.Code, email = status.Email, detail = status.Detail })
            : Results.Json(new { status = "error", message = "Unknown sign-in." }, statusCode: StatusCodes.Status404NotFound);

    private static IResult CancelChatGptSignIn(string flowId, ChatGptPlanSession plan) =>
        Results.Json(new { status = "ok", canceled = plan.CancelSignIn(flowId) });
}
