using Xunit;

namespace RuAgent.Broker.Tests.Support;

/// <summary>
/// Tests that launch a real Chromium or Firefox. They run one at a time, after the parallel
/// tests: browsers started side by side on a loaded runner missed their 20-30 second startup
/// and request bounds. A shared persistent profile also needs one browser at a time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealBrowserCollection
{
    public const string Name = "Real browser";
}
