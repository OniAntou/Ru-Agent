using RuBackend.Providers;
using RuBackend.Providers.ChatGptPlan;

namespace RuBackend.Business;

public static partial class BusinessEndpoints
{
    /// <summary>
    /// Browser sign-in: the ChatGPT plan (ADR 0060) and OpenRouter (ADR 0062). The Host owns
    /// the flow and what it yields; a client starts it, opens the returned URL in the system
    /// browser, and polls until it ends. Sign-out goes through
    /// <c>POST /settings/provider/remove</c> like every provider.
    /// </summary>
    private static void MapProviderSignIn(WebApplication app)
    {
        app.MapPost("/settings/provider/sign-in", StartSignInAsync);
        app.MapGet("/settings/provider/sign-in/{flowId}", GetSignIn);
        app.MapPost("/settings/provider/sign-in/{flowId}/cancel", CancelSignIn);
    }

    private static async Task<IResult> StartSignInAsync(
        System.Text.Json.Nodes.JsonObject payload,
        ChatGptPlanSession plan,
        OpenRouterSignIn openRouter,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        // Any provider without a browser sign-in is refused rather than guessed.
        var backend = payload.Count == 1 && payload["backend_choice"] is System.Text.Json.Nodes.JsonValue choice
            && choice.TryGetValue<string>(out var value)
            ? RuAgent.Protocol.Providers.ProviderAliases.Normalize(value)
            : null;
        if (backend != ChatGptPlan.Backend && backend != OpenRouterSignIn.Backend)
            return Results.Json(new { status = "error", code = "provider_sign_in_unsupported",
                message = "This provider does not sign in through the browser." }, statusCode: StatusCodes.Status400BadRequest);
        try
        {
            if (backend == OpenRouterSignIn.Backend)
            {
                var opened = openRouter.Start();
                return Started(opened.FlowId, opened.AuthorizeUri);
            }

            var start = await plan.StartSignInAsync(cancellationToken).ConfigureAwait(false);
            return Started(start.FlowId, start.AuthorizeUri);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error) when (error is InvalidOperationException or System.Net.Sockets.SocketException
            or Business.Settings.CredentialStoreException or ProviderCatalogException)
        {
            LogFailure(loggers, "provider sign-in start", error);
            return Unavailable("Sign-in could not start.");
        }

        static IResult Started(string flowId, Uri authorize) =>
            Results.Json(new { status = "ok", flow_id = flowId, authorize_url = authorize.AbsoluteUri });
    }

    private static IResult GetSignIn(string flowId, ChatGptPlanSession plan, OpenRouterSignIn openRouter)
    {
        if (plan.GetSignInStatus(flowId) is { } status)
            return Results.Json(new { status = "ok", state = status.State, code = status.Code, email = status.Email, detail = status.Detail });
        return openRouter.GetStatus(flowId) is { } other
            ? Results.Json(new { status = "ok", state = other.State, code = other.Code })
            : Results.Json(new { status = "error", message = "Unknown sign-in." }, statusCode: StatusCodes.Status404NotFound);
    }

    private static IResult CancelSignIn(string flowId, ChatGptPlanSession plan, OpenRouterSignIn openRouter) =>
        Results.Json(new { status = "ok", canceled = plan.CancelSignIn(flowId) || openRouter.Cancel(flowId) });
}
