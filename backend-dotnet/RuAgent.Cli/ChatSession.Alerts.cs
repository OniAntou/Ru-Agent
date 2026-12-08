using RuAgent.Cli.Tui;
using RuAgent.Updates;

namespace RuAgent.Cli;

/// <summary>
/// The terminal bell. The terminal decides what it does with one (Windows Terminal can
/// flash the tab and taskbar); <c>RU_BELL=0</c> keeps Ru quiet.
/// </summary>
internal static class TerminalBell
{
    /// <summary>A shorter turn ended while the user was still looking at it.</summary>
    internal static readonly TimeSpan LongTurn = TimeSpan.FromSeconds(10);

    internal static bool Enabled(bool json, bool interactive, string? setting) =>
        !json && interactive && setting != "0";
}

public sealed partial class AgentCommands
{
    private sealed partial class ChatSession
    {
        void RingBell()
        {
            if (!TerminalBell.Enabled(cmd.Json, ReferenceEquals(_out, Console.Out) && !Console.IsOutputRedirected,
                    Environment.GetEnvironmentVariable("RU_BELL"))) return;
            static void Ring()
            {
                Console.Out.Write('\a');
                Console.Out.Flush();
            }

            // On the TUI loop, so the byte cannot land inside one of the driver's sequences.
            if (tgMode) RunOnTgUi(Ring);
            else Ring();
        }

        /// <summary>One line in the TUI when an installed release has a newer one. It only reads.</summary>
        async Task AnnounceUpdateAsync()
        {
            try
            {
                if (InstalledRelease.Load(AppContext.BaseDirectory) is not { } installed) return;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                using var client = new ReleaseUpdateClient();
                var channel = new UpdatePreferences().LoadChannel(installed.Version);
                var release = await client.CheckAsync(installed, channel, deadline.Token).ConfigureAwait(false);
                if (release is not null)
                    RunOnTgUi(() => tgWindow!.Hints.ShowFeedback($"Ru {release.Version} is available · /update"));
            }
            catch (Exception ex) when (ex is UpdateException or HttpRequestException or IOException
                or UnauthorizedAccessException or OperationCanceledException or ObjectDisposedException)
            {
                // A notice only: /update reports what went wrong when asked.
            }
        }
    }
}
