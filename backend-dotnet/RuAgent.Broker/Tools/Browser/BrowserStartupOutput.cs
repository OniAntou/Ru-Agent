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
    private readonly object _gate = new();
    private readonly StringBuilder _tail = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public static BrowserStartupOutput Drain(Process process)
    {
        var output = new BrowserStartupOutput();
        output.Pump(process.StandardOutput);
        output.Pump(process.StandardError);
        return output;
    }

    public BrowserEngineException ExitedDuringStartup(Process process, string executable, bool persistentProfile)
    {
        // The exit is reported as soon as it is seen; give the pipes a moment to deliver the last lines.
        Thread.Sleep(150);
        return new BrowserEngineException(
            "browser_launch_failed",
            $"The browser ({Path.GetFileName(executable)}) exited during startup with code {process.ExitCode} after " +
            $"{_clock.ElapsedMilliseconds} ms, using {(persistentProfile ? "Ru's persistent profile" : "an isolated profile")}. " +
            "Browser output: " + Tail() + ".");
    }

    public BrowserEngineException TimedOut(string executable, bool persistentProfile, string waitedFor) =>
        new("browser_launch_failed",
            $"The browser ({Path.GetFileName(executable)}) did not {waitedFor}, using " +
            $"{(persistentProfile ? "Ru's persistent profile" : "an isolated profile")}. Browser output: " + Tail() + ".");

    private void Pump(StreamReader reader) => _ = Task.Run(async () =>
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
    });

    private string Tail()
    {
        string text;
        lock (_gate) text = _tail.ToString();
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return "none";
        return text.Length <= MaxChars ? text : "…" + text[^MaxChars..];
    }
}
