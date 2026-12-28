using System.Net.Http.Headers;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RuBackend.Business;
using RuAgent.Harness.Persistence;
using RuBackend.Business.Settings;
using RuBackend.Diagnostics;
using RuBackend.Runtime;
using RuBackend.Tests.Fakes;

namespace RuBackend.Tests;

public sealed class BackendWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string? _ownedDataRoot;
    private readonly DataPaths? _dataPaths;
    private readonly ICredentialStore? _credentialStore;
    private readonly ISettingsStore? _settingsStore;
    private readonly IDiagnosticEmitter? _diagnosticEmitter;
    private readonly HttpMessageHandler? _providerHandler;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly IReadOnlyDictionary<string, string>? _settings;

    public BackendWebApplicationFactory(
        DataPaths? dataPaths = null,
        ICredentialStore? credentialStore = null,
        ISettingsStore? settingsStore = null,
        IDiagnosticEmitter? diagnosticEmitter = null,
        RuAgent.Harness.Core.IModelStepRunner? modelStepRunner = null,
        HttpMessageHandler? providerHandler = null,
        Action<IServiceCollection>? configureServices = null,
        IReadOnlyDictionary<string, string>? settings = null)
    {
        _configureServices = configureServices;
        _settings = settings;
        _ownedDataRoot = dataPaths is null
            ? Path.Combine(Path.GetTempPath(), "ru-backend-test-" + Guid.NewGuid().ToString("N"))
            : null;
        _dataPaths = dataPaths;
        _credentialStore = credentialStore;
        _settingsStore = settingsStore;
        _diagnosticEmitter = diagnosticEmitter;
        ModelStepRunnerOverride = modelStepRunner;
        _providerHandler = providerHandler;
    }

    internal RuAgent.Harness.Core.IModelStepRunner? ModelStepRunnerOverride { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("RU_DESKTOP_TOKEN", "test-secret");
        // A test Host never calls providers on its own as it starts.
        builder.UseSetting("RU_CATALOG_WARMUP", "0");
        if (_settings is not null)
        {
            foreach (var (key, value) in _settings)
            {
                builder.UseSetting(key, value);
            }
        }
        if (_ownedDataRoot is not null)
        {
            builder.UseSetting("RU_DATA_ROOT", _ownedDataRoot);
            builder.UseSetting("RU_LOG_ROOT", Path.Combine(_ownedDataRoot, "logs"));
        }
        else if (_dataPaths is not null)
        {
            // A caller-supplied DataPaths is already isolated per test.  Keep
            // the structured logger on that same root; otherwise parallel
            // WebApplicationFactory instances all append to the user's daily
            // %LOCALAPPDATA%\Ru\logs file and teardown races on its handle.
            builder.UseSetting("RU_LOG_ROOT", _dataPaths.LogRoot);
        }

        builder.ConfigureTestServices(services =>
        {
            if (ModelStepRunnerOverride is not null)
            {
                services.RemoveAll<RuAgent.Harness.Core.IModelStepRunner>();
                services.AddSingleton(ModelStepRunnerOverride);
            }

            if (_dataPaths is not null)
            {
                services.RemoveAll<DataPaths>();
                services.AddSingleton(_dataPaths);
            }

            services.RemoveAll<ICredentialStore>();
            services.AddSingleton<ICredentialStore>(_credentialStore ?? new EphemeralTestCredentialStore());
            services.AddHttpClient("ProviderCatalog")
                .ConfigurePrimaryHttpMessageHandler(() => new SyntheticCatalogHandler());
            if (_providerHandler is not null)
            {
                services.RemoveAll<HttpClient>();
                services.AddSingleton(new HttpClient(_providerHandler, disposeHandler: false)
                {
                    Timeout = Timeout.InfiniteTimeSpan,
                });
            }

            if (_settingsStore is not null)
            {
                services.RemoveAll<ISettingsStore>();
                services.AddSingleton(_settingsStore);
            }

            if (_diagnosticEmitter is not null)
            {
                services.RemoveAll<IDiagnosticEmitter>();
                services.AddSingleton(_diagnosticEmitter);
            }

            // Background AI titles/summaries (ADR 0076) default on in production and would
            // otherwise fire extra post-turn model calls into fake provider handlers during
            // loop tests. Off by default here; a test opts in through _configureServices below.
            services.RemoveAll<RuBackend.Harness.Insights.AiSessionInsightService>();
            services.AddSingleton<RuBackend.Harness.Insights.AiSessionInsightService>(provider =>
                new RuBackend.Harness.Insights.AiSessionInsightService(
                    provider.GetRequiredService<RuBackend.Harness.Insights.AgentAiSummaryStore>(),
                    provider.GetRequiredService<RuBackend.Business.Sessions.ISessionStore>(),
                    provider.GetRequiredService<RuBackend.Harness.AgentActivitiesService>(),
                    generator: null,
                    provider.GetRequiredService<SqliteAgentRunProviderSelectionStore>(),
                    provider.GetRequiredService<RuBackend.Harness.AgentV1SubagentGuard>(),
                    provider.GetRequiredService<RuAgent.Harness.Core.IHarnessEventStore>(),
                    provider.GetRequiredService<RuAgent.Harness.Core.IIdGenerator>(),
                    logger: null));

            // The execution authority is the production in-process one
            // (InProcessExecutionAuthority + InProcessToolGatewayFactory);
            // no test seam replaces it.
            _configureServices?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing || _ownedDataRoot is null)
        {
            return;
        }

        // The harness stores pool their connections to this root's database. The pool
        // has to be dropped before the delete below or the file handle survives and the
        // directory is leaked; clear only this root's pool, never the process-global
        // ClearAllPools() that used to hide this cleanup gap for unrelated tests.
        SqliteTestPools.ClearHarnessDatabase(
            Path.Combine(_ownedDataRoot, "agent_harness.db"));

        try
        {
            if (Directory.Exists(_ownedDataRoot))
            {
                Directory.Delete(_ownedDataRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public HttpClient CreateAuthenticatedClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test-secret");
        return client;
    }
}
