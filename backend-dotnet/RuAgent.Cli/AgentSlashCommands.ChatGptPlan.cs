using System.Diagnostics;
using RuAgent.Client;
using RuAgent.Cli.Tui;

namespace RuAgent.Cli;

public sealed partial class AgentSlashCommands
{
    /// <summary>
    /// Signs in to the ChatGPT plan in the system browser (ADR 0060). The Host owns the flow
    /// and the tokens; the terminal only opens the page, prints its address in case the
    /// browser does not open, and waits. Esc (the command's cancellation) abandons it.
    /// </summary>
    private async Task<bool> SignInToChatGptAsync(CancellationToken ct)
    {
        await _humanOut.WriteLineAsync(TuiPalette.DimPaint("  Continue with ChatGPT in your browser…")).ConfigureAwait(false);
        await _humanOut.FlushAsync().ConfigureAwait(false);
        var result = await _settingsClient.SignInWithChatGptAsync(async uri =>
        {
            await _humanOut.WriteLineAsync(TuiPalette.DimPaint("  If no browser opened, visit: " + uri.AbsoluteUri))
                .ConfigureAwait(false);
            await _humanOut.FlushAsync().ConfigureAwait(false);
            BrowserOpener(uri);
        }, ct).ConfigureAwait(false);
        var message = SettingsApiClient.DescribeChatGptSignIn(result);
        if (!result.SignedIn)
        {
            await _err.WriteLineAsync((result.Code ?? "chatgpt_sign_in_" + result.State) + ": " + message).ConfigureAwait(false);
            return false;
        }

        await _humanOut.WriteLineAsync(TuiPalette.Ok("✓ " + message)).ConfigureAwait(false);
        await _humanOut.WriteLineAsync(TuiPalette.DimPaint(
            "  You're using your ChatGPT plan · manage usage: " + SettingsApiClient.ChatGptManageUsageUrl)).ConfigureAwait(false);
        await _humanOut.FlushAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Shows a sign-in page; tests replace it so no real browser opens.</summary>
    internal Action<Uri> BrowserOpener { get; set; } = OpenInBrowser;

    internal static void OpenInBrowser(Uri uri)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // The address is already printed for the user to open by hand.
        }
    }
}
