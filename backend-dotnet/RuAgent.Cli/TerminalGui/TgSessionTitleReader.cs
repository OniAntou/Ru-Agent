using System.Text.Json;

namespace RuAgent.Cli.TerminalGui;

internal readonly record struct TgSessionTitleInfo(string? Title, string? Source);

/// <summary>Optional header metadata must not wait for the normal HTTP timeout at turn completion.</summary>
internal static class TgSessionTitleReader
{
    internal static async Task<string?> ReadAsync(
        Func<CancellationToken, Task<JsonElement>> readSession,
        CancellationToken cancellationToken) =>
        (await ReadInfoAsync(readSession, cancellationToken).ConfigureAwait(false))?.Title;

    internal static async Task<TgSessionTitleInfo?> ReadInfoAsync(
        Func<CancellationToken, Task<JsonElement>> readSession,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(250));
        try
        {
            var doc = await readSession(deadline.Token).ConfigureAwait(false);
            if (doc.ValueKind == JsonValueKind.Object
                && doc.TryGetProperty("session", out var session)
                && session.ValueKind == JsonValueKind.Object)
            {
                string? title = null;
                if (session.TryGetProperty("title", out var titleElement)
                    && titleElement.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(titleElement.GetString()))
                    title = titleElement.GetString()!.Trim();
                var source = session.TryGetProperty("title_source", out var sourceElement)
                    && sourceElement.ValueKind == JsonValueKind.String
                    ? sourceElement.GetString() : null;
                return new TgSessionTitleInfo(title, source);
            }

            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            Tui.TuiDebug.Log("header", "session title probe timed out");
            return null;
        }
    }

    /// <summary>
    /// A server title updates the header when the header has none, or when it is an AI
    /// title replacing a prompt-derived one. Other changes never clobber a visible title.
    /// </summary>
    internal static string? TitleToApply(string? currentTitle, string? probedTitle, string? probedSource) =>
        string.IsNullOrWhiteSpace(probedTitle) ? null
        : string.IsNullOrWhiteSpace(currentTitle) || probedSource == "ai" ? probedTitle
        : null;

    internal static bool NeedsAiTitleProbes(string? titleSource) => titleSource is not ("ai" or "manual");
}
