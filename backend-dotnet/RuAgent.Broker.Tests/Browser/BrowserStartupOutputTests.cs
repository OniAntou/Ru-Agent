using RuAgent.Broker.Tools.Browser;
using Xunit;

namespace RuAgent.Broker.Tests.Browser;

/// <summary>
/// A browser that dies during startup must say why from the failed tool call: before this, its
/// output was drained and discarded and the model saw only an exit code.
/// </summary>
public sealed class BrowserStartupOutputTests
{
    [Fact]
    public async Task A_browser_that_exits_during_startup_reports_its_executable_profile_code_and_output()
    {
        // PowerShell takes the first Chromium switch as a command, prints an error and exits 1.
        var shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(shell)) return;

        var error = await Assert.ThrowsAsync<BrowserEngineException>(() =>
            CdpBrowserProcess.StartAsync(shell, headless: true, persistentProfile: false, CancellationToken.None));

        Assert.Equal("browser_launch_failed", error.Code);
        Assert.Contains("(powershell.exe) exited during startup with code 1", error.Detail, StringComparison.Ordinal);
        Assert.Contains("an isolated profile", error.Detail, StringComparison.Ordinal);
        Assert.Contains("remote-debugging", error.Detail, StringComparison.Ordinal);
    }
}
