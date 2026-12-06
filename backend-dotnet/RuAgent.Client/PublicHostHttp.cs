using System.Net;
using System.Net.Http.Headers;

namespace RuAgent.Client;

/// <summary>Request and response steps every Public Host client shares.</summary>
internal static class PublicHostHttp
{
    /// <summary>
    /// Attaches the session's bearer to one request. Never set it as a default header:
    /// a shared <see cref="HttpClient"/> may serve more than one session.
    /// </summary>
    public static void Authorize(HttpRequestMessage request, PublicHostSession session) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.BearerToken);

    /// <summary>A rejected bearer is <c>unauthorized</c> whatever the operation was.</summary>
    public static void ThrowIfUnauthorized(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new AgentApiException("unauthorized", "Bearer rejected.", (int)response.StatusCode);
    }

    /// <summary>The operation's own failure code for a non-success status.</summary>
    public static AgentApiException StatusFailure(HttpResponseMessage response, string errorCode) =>
        new(errorCode, $"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
}
