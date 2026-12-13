using System.Diagnostics;
using System.Text;

namespace RuAgent.Broker.Tools.Browser;

/// <summary>
/// Drains a launched browser's stdout and stderr for its whole life, as both pipes must be read
/// so a chatty browser never blocks, and keeps only the last few hundred characters. When the
/// browser dies during startup, that tail, the executable, the profile kind, the exit code and the
/// time it lived become the failure detail, so the cause is visible from the failed tool call.
/// </summary>
internal sealed class BrowserStartupOutput
{
    private const int MaxChars = 480;
    // A browser that exited may have left a child holding its pipes open; past this wait the
    // failure reports whatever output arrived.
    private static readonly TimeSpan PipeCloseWait = TimeSpan.FromSeconds(2);
    private readonly object _gate = new();
    private readonly StringBuilder _tail = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<Task> _pumps = new(2);

    public static BrowserStartupOutput Drain(Process process)
    {
        var output = new BrowserStartupOutput();
        output.Pump(process.StandardOutput);
        output.Pump(process.StandardError);
        return output;
    }

    public async Task<BrowserEngineException> ExitedDuringStartupAsync(
        Process process, string executable, bool persistentProfile, CancellationToken cancellationToken)
    {
        // The exit is seen before the pipes deliver their last lines: wait for both to reach
        // their end, as a fixed pause lost the output on a loaded machine.
        var elapsed = _clock.ElapsedMilliseconds;
        try
        {
            await Task.WhenAll(_pumps).WaitAsync(PipeCloseWait, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Report what arrived.
        }

        return new BrowserEngineException(
            "browser_launch_failed",
            $"The browser ({Path.GetFileName(executable)}) exited during startup with code {process.ExitCode} after " +
            $"{elapsed} ms, using {(persistentProfile ? "Ru's persistent profile" : "an isolated profile")}. " +
            "Browser output: " + Tail() + ".");
    }

    public BrowserEngineException TimedOut(string executable, bool persistentProfile, string waitedFor) =>
        new("browser_launch_failed",
            $"The browser ({Path.GetFileName(executable)}) did not {waitedFor}, using " +
            $"{(persistentProfile ? "Ru's persistent profile" : "an isolated profile")}. Browser output: " + Tail() + ".");

    private void Pump(StreamReader reader) => _pumps.Add(Task.Run(async () =>
    {
        var buffer = new char[1024];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                lock (_gate)
                {
                    _tail.Append(buffer, 0, read);
                    if (_tail.Length > MaxChars * 2) _tail.Remove(0, _tail.Length - MaxChars);
                }
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The browser closed its pipes; whatever arrived is kept.
        }
    }));

    private string Tail()
    {
        string text;
        lock (_gate) text = _tail.ToString();
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return "none";
        return text.Length <= MaxChars ? text : "…" + text[^MaxChars..];
    }
}
