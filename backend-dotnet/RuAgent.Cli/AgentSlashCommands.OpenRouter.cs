using RuAgent.Client;
using RuAgent.Cli.Tui;

namespace RuAgent.Cli;

public sealed partial class AgentSlashCommands
{
    /// <summary>
    /// Signs in to OpenRouter in the system browser (ADR 0062). The Host owns the flow and the
    /// key; the terminal opens the page, prints its address, and waits. Esc abandons it.
    /// </summary>
    private async Task<bool> SignInToOpenRouterAsync(CancellationToken ct)
    {
        await _humanOut.WriteLineAsync(TuiPalette.DimPaint("  Continue with OpenRouter in your browser…")).ConfigureAwait(false);
        await _humanOut.FlushAsync().ConfigureAwait(false);
        var result = await _settingsClient.SignInWithOpenRouterAsync(async uri =>
        {
            await _humanOut.WriteLineAsync(TuiPalette.DimPaint("  If no browser opened, visit: " + uri.AbsoluteUri))
                .ConfigureAwait(false);
            await _humanOut.FlushAsync().ConfigureAwait(false);
            BrowserOpener(uri);
        }, ct).ConfigureAwait(false);
        var message = SettingsApiClient.DescribeOpenRouterSignIn(result);
        if (!result.SignedIn)
        {
            await _err.WriteLineAsync((result.Code ?? "openrouter_sign_in_" + result.State) + ": " + message).ConfigureAwait(false);
            return false;
        }

        await _humanOut.WriteLineAsync(TuiPalette.Ok("✓ " + message)).ConfigureAwait(false);
        await _humanOut.FlushAsync().ConfigureAwait(false);
        return true;
    }
}
