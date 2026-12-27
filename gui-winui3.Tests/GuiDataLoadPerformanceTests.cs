using System.Net;
using System.Text;
using RuAgent.Client;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// Load-path regressions: session open reuses one run listing and bounded event tails,
/// and the startup shell builds cold pages only when first needed while hidden views stay idle.
/// </summary>
public sealed class GuiDataLoadPerformanceTests
{
    private const string RunId = "run_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly BackendSession Session = new(new Uri("http://127.0.0.1:59999/"), "synthetic-token");

    [Fact]
    public async Task Run_listing_reads_the_last_sequence_used_by_tail_usage_replay()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("/sessions/session-a/runs", StringComparison.Ordinal) => Json("""
                {"items":[
                    {"run_id":"run_new","status":"completed","last_sequence":500,"created_at":"2026-12-01T00:00:00Z"},
                    {"run_id":"run_old","status":"failed","last_sequence":12,"created_at":"2026-11-01T00:00:00Z"}
                ]}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var api = new ApiService(Session, handler);

        var runs = await api.ListSessionRunIdsAsync("session-a", CancellationToken.None);

        Assert.NotNull(runs);
        Assert.Collection(runs!,
            older =>
            {
                Assert.Equal("run_old", older.RunId);
                Assert.Equal(12, older.LastSequence);
            },
            newer =>
            {
                Assert.Equal("run_new", newer.RunId);
                Assert.Equal(500, newer.LastSequence);
            });
    }

    [Fact]
    public async Task Session_usage_restore_replays_only_the_event_tail_and_reuses_the_run_listing()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("/events", StringComparison.Ordinal) => request.RequestUri.Query.Contains("after_sequence=372", StringComparison.Ordinal)
                ? Sse("""data: {"event_type":"model.usage_recorded","payload_ref":"usage-1","sequence":490}""")
                : new HttpResponseMessage(HttpStatusCode.InternalServerError),
            var path when path.EndsWith("/payloads/usage-1", StringComparison.Ordinal) => Json("""{"content":"{\"input_tokens\":100,\"output_tokens\":20,\"total_tokens\":120,\"input_tokens_include_cache\":true}"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var api = new ApiService(Session, handler);
        ApiService.SessionRunRef[] runs =
        [
            new(RunId, true, "completed", null, null, LastSequence: 500),
        ];

        var usage = await api.GetLatestSessionUsageAsync(runs, CancellationToken.None);

        Assert.NotNull(usage);
        Assert.Equal(100, usage!.InputTokens);
        Assert.DoesNotContain(handler.Requests, uri => uri.Contains("/sessions/", StringComparison.Ordinal));
        var events = Assert.Single(handler.Requests, uri => uri.Contains("/events", StringComparison.Ordinal));
        Assert.Contains("after_sequence=372", events, StringComparison.Ordinal);
        Assert.Single(handler.Requests, uri => uri.Contains("/payloads/usage-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Session_usage_restore_falls_back_to_the_full_log_when_the_tail_has_no_usage()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("/events", StringComparison.Ordinal) => request.RequestUri.Query.Contains("after_sequence=372", StringComparison.Ordinal)
                ? Sse("""data: {"event_type":"run.state_changed","sequence":500}""")
                : Sse("""data: {"event_type":"model.usage_recorded","payload_ref":"usage-1","sequence":42}"""),
            var path when path.EndsWith("/payloads/usage-1", StringComparison.Ordinal) => Json("""{"content":"{\"input_tokens\":64,\"output_tokens\":8,\"total_tokens\":72}"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var api = new ApiService(Session, handler);
        ApiService.SessionRunRef[] runs = [new(RunId, true, "completed", null, null, LastSequence: 500)];

        var usage = await api.GetLatestSessionUsageAsync(runs, CancellationToken.None);

        Assert.NotNull(usage);
        Assert.Equal(64, usage!.InputTokens);
        var events = handler.Requests.Where(uri => uri.Contains("/events", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, events.Length);
        Assert.Contains("after_sequence=372", events[0], StringComparison.Ordinal);
        Assert.Contains("after_sequence=0", events[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Session_usage_restore_reads_the_full_log_once_without_a_known_last_sequence()
    {
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("/events", StringComparison.Ordinal) => Sse("""data: {"event_type":"model.usage_recorded","payload_ref":"usage-1","sequence":42}"""),
            var path when path.EndsWith("/payloads/usage-1", StringComparison.Ordinal) => Json("""{"content":"{\"input_tokens\":32,\"output_tokens\":4,\"total_tokens\":36}"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var api = new ApiService(Session, handler);
        ApiService.SessionRunRef[] runs = [new(RunId, true, "completed", null, null)];

        var usage = await api.GetLatestSessionUsageAsync(runs, CancellationToken.None);

        Assert.Equal(32, usage!.InputTokens);
        var events = Assert.Single(handler.Requests, uri => uri.Contains("/events", StringComparison.Ordinal));
        Assert.Contains("after_sequence=0", events, StringComparison.Ordinal);
    }

    [Fact]
    public void Session_open_uses_one_run_listing_and_starts_independent_reads_together()
    {
        string open = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OpenSessionAsync");
        Assert.Equal(1, Count(open, "ListSessionRunIdsAsync"));
        int activation = open.IndexOf("await _apiService.ActivateSessionAsync", StringComparison.Ordinal);
        int history = open.IndexOf("var historyTask = _apiService.GetSessionHistoryPageAsync", StringComparison.Ordinal);
        int runs = open.IndexOf("var runsTask = _apiService.ListSessionRunIdsAsync", StringComparison.Ordinal);
        Assert.True(history >= 0 && runs >= 0 && history < activation && runs < activation);
        Assert.Contains("AgentActivityReplayLoader.LoadAsync(", open, StringComparison.Ordinal);
        Assert.Contains("sessionId, runs, _apiService.ListRunActivitiesAsync, openToken", open, StringComparison.Ordinal);
        Assert.Contains("GetLatestSessionUsageAsync(runs, openToken)", open, StringComparison.Ordinal);
        Assert.Contains("TryAdoptSessionRunAsync(sessionId, openToken, generation, runs)", open, StringComparison.Ordinal);
        Assert.Contains("Task.WhenAll(steersTask, usageTask, presetTask, advisorTask)", open, StringComparison.Ordinal);
        Assert.DoesNotContain("GetLatestSessionUsageAsync(sessionId, openToken)", open, StringComparison.Ordinal);
        Assert.DoesNotContain("AgentActivityReplayLoader.LoadAsync(\n                    sessionId, _apiService.ListSessionRunIdsAsync", open, StringComparison.Ordinal);
        string adopt = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "TryAdoptSessionRunAsync");
        Assert.Contains("knownRuns is { Count: > 0 } known && !known[^1].IsTerminal", adopt, StringComparison.Ordinal);
    }

    [Fact]
    public void Session_open_skips_the_session_listing_when_no_prompt_carries_a_session_reference()
    {
        string open = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OpenSessionAsync");
        Assert.Contains("HasSessionReferences(history)", open, StringComparison.Ordinal);
        Assert.Contains("? EnsureSessionReferenceTitlesAsync(openToken)", open, StringComparison.Ordinal);
        Assert.DoesNotContain("await EnsureSessionReferenceTitlesAsync(openToken);", open, StringComparison.Ordinal);
        string helper = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "HasSessionReferences");
        Assert.Contains("SessionReferenceText.Occurrences", helper, StringComparison.Ordinal);
        string draft = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "RestoreComposerDraft");
        Assert.Contains("EnsureSessionReferenceLookup();", draft, StringComparison.Ordinal);

        string reload = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "ReloadSessionHistoryAsync");
        int historyReady = reload.IndexOf("var history = FlattenHistoryPages(pages);", StringComparison.Ordinal);
        int titles = reload.IndexOf("await EnsureSessionReferenceTitlesAsync(cancellationToken);", historyReady, StringComparison.Ordinal);
        Assert.True(historyReady >= 0 && titles > historyReady, "A reload loads reference titles only after history proves a prompt mentions a session.");

        string earlier = GuiSource.MethodBody(GuiSource.ViewText("ChatView"), "OnLoadEarlierHistoryClick");
        int pageFetched = earlier.IndexOf("var page = await api.GetSessionHistoryPageAsync(", StringComparison.Ordinal);
        int earlierTitles = earlier.IndexOf("await EnsureSessionReferenceTitlesAsync(cancellationToken);", pageFetched, StringComparison.Ordinal);
        int earlierBuild = earlier.IndexOf("var earlier = SessionTranscriptBuilder.Build(", StringComparison.Ordinal);
        Assert.True(pageFetched >= 0 && earlierTitles > pageFetched && earlierBuild > earlierTitles,
            "An older page loads reference titles on demand before building its rows.");
    }

    [Fact]
    public void Cold_views_are_built_on_first_navigation_and_do_not_load_while_hidden()
    {
        string main = GuiSource.ViewText("MainWindow");
        string init = GuiSource.MethodBody(main, "InitializeAppAsync");
        Assert.DoesNotContain("_logView = new LogView()", init, StringComparison.Ordinal);
        Assert.DoesNotContain("_diagnosticsView = new DiagnosticsView()", init, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateCustomizeView()", init, StringComparison.Ordinal);
        Assert.Contains("_chatView.CustomizeRequested += OnChatCustomizeRequested", init, StringComparison.Ordinal);
        string viewFor = GuiSource.MethodBody(main, "ViewFor");
        Assert.Contains("EnsureLogView()", viewFor, StringComparison.Ordinal);
        Assert.Contains("EnsureDiagnosticsView()", viewFor, StringComparison.Ordinal);
        Assert.Contains("EnsureCustomizeView()", viewFor, StringComparison.Ordinal);
        string customize = GuiSource.MethodBody(main, "EnsureCustomizeView");
        Assert.Contains("new CustomizeView()", customize, StringComparison.Ordinal);
        Assert.DoesNotContain("CustomizeRequested +=", customize, StringComparison.Ordinal);
        Assert.DoesNotContain("CurrentWorkspaceChanged +=", customize, StringComparison.Ordinal);

        string log = GuiSource.Text("Views", "LogView.xaml.cs");
        Assert.Contains("private bool _isActive;", log, StringComparison.Ordinal);
        Assert.DoesNotContain("private bool _isActive = true;", log, StringComparison.Ordinal);
        string diagnostics = GuiSource.Text("Views", "DiagnosticsView.xaml.cs");
        string initialize = GuiSource.MethodBody(diagnostics, "Initialize");
        Assert.Contains("if (_isActive)", initialize, StringComparison.Ordinal);
        Assert.DoesNotContain("_refreshController.SetActive(_isActive);\n            _ = _refreshController.RefreshAsync();", initialize, StringComparison.Ordinal);
    }

    [Fact]
    public void Sidebar_refresh_starts_before_the_chat_and_settings_are_built()
    {
        string init = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "InitializeAppAsync");
        int refresh = init.IndexOf("var sidebarRefreshTask = Sidebar.RefreshAsync();", StringComparison.Ordinal);
        int settings = init.IndexOf("_settingsView = new SettingsView();", StringComparison.Ordinal);
        Assert.True(refresh >= 0 && settings > refresh);
        Assert.Contains("await _startup.RunAsync(_ => sidebarRefreshTask)", init, StringComparison.Ordinal);
        Assert.Equal(1, Count(init[..settings], "Sidebar.RefreshAsync()"));
    }

    [Fact]
    public void Settings_api_and_its_provider_loads_wait_until_the_page_first_opens()
    {
        string main = GuiSource.ViewText("MainWindow");
        string init = GuiSource.MethodBody(main, "InitializeAppAsync");
        Assert.DoesNotContain("_settingsView.Initialize(", init, StringComparison.Ordinal);

        string open = GuiSource.MethodBody(main, "OpenSettingsPopup");
        int snapshot = open.IndexOf("bool settingsInitialized = _settingsViewInitialized;", StringComparison.Ordinal);
        int ensure = open.IndexOf("EnsureSettingsViewInitialized();", StringComparison.Ordinal);
        int refresh = open.IndexOf("if (settingsInitialized) _ = _settingsView?.RefreshProviderCatalogAsync();", StringComparison.Ordinal);
        Assert.True(snapshot >= 0 && ensure > snapshot, "The first open attaches the API without a duplicate refresh.");
        Assert.True(refresh > ensure, "Later opens refresh the attached Settings view.");

        string gate = GuiSource.MethodBody(main, "EnsureSettingsViewInitialized");
        Assert.Contains("_settingsView.Initialize(_apiService, _providerCatalogController);", gate, StringComparison.Ordinal);
        Assert.Contains("_settingsViewInitialized", gate, StringComparison.Ordinal);
        string rebind = GuiSource.MethodBody(main, "RebindBackendAsync");
        Assert.Contains(
            "if (_settingsViewInitialized) _settingsView?.Initialize(_apiService, _providerCatalogController);",
            rebind, StringComparison.Ordinal);
    }

    [Fact]
    public void Host_boot_starts_before_the_window_is_built_and_uses_the_one_prestarted_attempt()
    {
        string app = GuiSource.Text("App.xaml.cs");
        int prestart = app.IndexOf("composition.BackendProvider.StartAsync(projectRoot, CancellationToken.None)", StringComparison.Ordinal);
        int window = app.IndexOf("_window = new MainWindow(composition, prestartedBackend);", StringComparison.Ordinal);
        Assert.True(prestart >= 0 && window > prestart, "The Host boots before the window is constructed.");

        string init = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "InitializeAppAsync");
        Assert.Contains("Shell.StartAsync(token, prestartedBackend)", init, StringComparison.Ordinal);
        string ctor = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "MainWindow");
        int startup = ctor.IndexOf("_startupTask = InitializeAppSafelyAsync();", StringComparison.Ordinal);
        int notifications = ctor.IndexOf("InitializeNotifications();", StringComparison.Ordinal);
        Assert.True(startup >= 0 && notifications > startup,
            "Toast registration runs while the Host is starting, not before it.");
        Assert.True(ctor.IndexOf("this.Closed += OnWindowClosed;", StringComparison.Ordinal) < startup,
            "Close handling is wired before the startup task begins.");
    }

    [Fact]
    public void Shell_is_revealed_only_after_the_first_sidebar_page_is_applied()
    {
        string init = GuiSource.MethodBody(GuiSource.ViewText("MainWindow"), "InitializeAppAsync");
        int sidebarHandled = init.IndexOf("await _startup.RunAsync(_ => sidebarRefreshTask);", StringComparison.Ordinal);
        int ready = init.IndexOf("_startupSurfaceReady = true;", StringComparison.Ordinal);
        Assert.True(sidebarHandled >= 0 && ready > sidebarHandled,
            "The welcome overlay must not lift while the session list is still empty.");
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        for (int index = 0; (index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0; index += value.Length) count++;
        return count;
    }

    private static HttpResponseMessage Sse(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/event-stream") };

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(respond(request));
        }
    }
}
