using System.Net;
using System.Text;
using RuBackend.Providers;
using Xunit;

namespace RuBackend.Tests.Providers;

public sealed class LocalModelServersTests
{
    private sealed class Server(Func<string, string, string?> answer) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add(request.RequestUri!);
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            var key = $"{request.RequestUri!.Port}{request.RequestUri.AbsolutePath}";
            if (answer(key, body) is not { } json) throw new HttpRequestException("connection refused");
            return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static LocalModelServers Detector(Server server) => new(new HttpClient(server));

    [Fact]
    public async Task Nothing_listening_finds_nothing_and_only_loopback_is_asked()
    {
        var server = new Server((_, _) => null);

        Assert.Empty(await Detector(server).DetectAsync(CancellationToken.None));
        Assert.All(server.Requests, uri => Assert.Equal("127.0.0.1", uri.Host));
    }

    [Fact]
    public async Task Ollama_reports_only_the_window_in_effect_and_only_models_usable_here()
    {
        var server = new Server((key, body) => key switch
        {
            "11434/api/tags" => """
                {"models":[{"name":"loaded:7b"},{"name":"configured:7b"},{"name":"idle:7b"},
                  {"name":"embed:latest"},{"name":"notools:7b"},{"name":"big:cloud","remote_host":"https://ollama.com"}]}
                """,
            "11434/v1/models" => """
                {"data":[{"id":"loaded:7b"},{"id":"configured:7b"},{"id":"idle:7b"},{"id":"embed:latest"},{"id":"notools:7b"}]}
                """,
            "11434/api/ps" => """{"models":[{"name":"loaded:7b","context_length":4096}]}""",
            "11434/api/show" when body.Contains("embed") => """{"capabilities":["embedding"]}""",
            "11434/api/show" when body.Contains("notools") => """{"capabilities":["completion"]}""",
            "11434/api/show" when body.Contains("configured") =>
                """{"capabilities":["completion","tools"],"parameters":"temperature 0.7\nnum_ctx                        65536"}""",
            // The published maximum is not the window in effect and must not be reported.
            "11434/api/show" => """{"capabilities":["completion","tools"],"model_info":{"llama.context_length":131072}}""",
            _ => null,
        });

        var found = Assert.Single(await Detector(server).DetectAsync(CancellationToken.None));

        Assert.Equal("ollama", found.Kind);
        Assert.Equal("http://127.0.0.1:11434/v1", found.BaseUrl);
        Assert.Equal(
            [new LocalModel("loaded:7b", 4096), new LocalModel("configured:7b", 65536), new LocalModel("idle:7b", null)],
            found.Models);
        Assert.Equal(1, found.SkippedWithoutTools);
    }

    [Fact]
    public async Task Lm_studio_uses_the_loaded_instance_and_never_the_maximum()
    {
        var server = new Server((key, _) => key switch
        {
            "1234/api/v1/models" => """
                {"models":[
                  {"type":"llm","key":"loaded","max_context_length":131072,"loaded_instances":[{"id":"loaded","config":{"context_length":8192}}]},
                  {"type":"llm","key":"idle","max_context_length":131072,"loaded_instances":[]},
                  {"type":"llm","key":"chat-only","capabilities":{"trained_for_tool_use":false}},
                  {"type":"embedding","key":"embed"}]}
                """,
            "1234/v1/models" => """{"data":[{"id":"loaded"},{"id":"idle"},{"id":"chat-only"},{"id":"embed"}]}""",
            _ => null,
        });

        var found = Assert.Single(await Detector(server).DetectAsync(CancellationToken.None));

        Assert.Equal("lmstudio", found.Kind);
        Assert.Equal([new LocalModel("loaded", 8192), new LocalModel("idle", null)], found.Models);
        Assert.Equal(1, found.SkippedWithoutTools);
    }

    [Fact]
    public async Task Something_else_on_the_port_is_not_a_model_server()
    {
        var server = new Server((key, _) => key.StartsWith("11434", StringComparison.Ordinal)
            ? "<html>hello</html>" : """{"hello":true}""");

        Assert.Empty(await Detector(server).DetectAsync(CancellationToken.None));
    }
}
