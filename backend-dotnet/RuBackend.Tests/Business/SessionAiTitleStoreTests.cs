using RuBackend.Business;
using RuBackend.Business.Sessions;
using Xunit;

namespace RuBackend.Tests.Business;

public sealed class SessionAiTitleStoreTests
{
    [Fact]
    public async Task Ai_title_updates_title_summary_and_document_without_reordering_and_is_never_re_derived()
    {
        var (store, _) = CreateStore();
        var id = (await store.CreateAsync(CancellationToken.None))!;
        Assert.True(await store.AppendAsync(id,
            [new SessionMessage("user", "Đầu tiên hãy sửa lỗi cache")], CancellationToken.None));
        var before = (await store.GetAsync(id, CancellationToken.None))!;
        Assert.Equal("prompt", before.TitleSource);

        Assert.True(await store.TrySetAiTitleAsync(id, before.Title, "Sửa lỗi cache phiên đăng nhập", CancellationToken.None));

        var after = (await store.GetAsync(id, CancellationToken.None))!;
        Assert.Equal("Sửa lỗi cache phiên đăng nhập", after.Title);
        Assert.Equal("ai", after.TitleSource);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);

        var listed = Assert.Single(await store.ListAsync(CancellationToken.None), row => row.Id == id);
        Assert.Equal(after.Title, listed.Title);
        Assert.Equal("ai", listed.TitleSource);
        var page = await store.ListPageAsync(null, 20, "Sửa lỗi cache phiên", CancellationToken.None);
        Assert.Contains(page.Sessions, row => row.Id == id && row.Title == after.Title && row.TitleSource == "ai");

        // Even a literal "New Session" AI title is protected by provenance, not string equality.
        Assert.False(await store.TrySetAiTitleAsync(id, after.Title, "New Session", CancellationToken.None));
        Assert.True(await store.AppendAsync(id,
            [new SessionMessage("user", "Tiếp tục thêm test nhé")], CancellationToken.None));
        Assert.Equal("Sửa lỗi cache phiên đăng nhập", (await store.GetAsync(id, CancellationToken.None))!.Title);

        // Once AI-titled, a later prompt never overwrites it either.
        Assert.False(await store.TrySetAiTitleAsync(id, after.Title, "Tên khác", CancellationToken.None));
    }

    [Fact]
    public async Task Cas_refuses_a_title_changed_while_model_was_running_and_manual_titles_win()
    {
        var (store, paths) = CreateStore();
        var id = (await store.CreateAsync(CancellationToken.None))!;
        await store.AppendAsync(id, [new SessionMessage("user", "Prompt A")], CancellationToken.None);
        Assert.False(await store.TrySetAiTitleAsync(id, "Wrong expected", "AI title", CancellationToken.None));

        // Simulate a manual title writer using a future rename path.
        var database = new BusinessSqliteDatabaseForTests(paths.AgentHarnessDatabase);
        await database.SetTitleSourceAsync(id, "manual", "Tên tôi tự đặt");
        Assert.False(await store.TrySetAiTitleAsync(id, "Tên tôi tự đặt", "AI title", CancellationToken.None));
        Assert.Equal("Tên tôi tự đặt", (await store.GetAsync(id, CancellationToken.None))!.Title);
    }

    [Fact]
    public async Task Mention_only_prompt_stays_default_until_real_text()
    {
        var (store, _) = CreateStore();
        var id = (await store.CreateAsync(CancellationToken.None))!;
        await store.AppendAsync(id, [new SessionMessage("user", "@session:0123456789abcdef0123456789abcdef")], CancellationToken.None);
        Assert.Equal("default", (await store.GetAsync(id, CancellationToken.None))!.TitleSource);

        await store.AppendAsync(id, [new SessionMessage("user", "Hỏi về session đó")], CancellationToken.None);
        var prompted = (await store.GetAsync(id, CancellationToken.None))!;
        Assert.Equal("prompt", prompted.TitleSource);
        Assert.Equal("Hỏi về session đó", prompted.Title);
    }

    private static (SessionStore Store, DataPaths Paths) CreateStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "ru-session-ai-title-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var paths = new DataPaths(Path.Combine(root, "settings.json"), Path.Combine(root, "sessions"), Path.Combine(root, "activity.json"));
        return (new SessionStore(paths), paths);
    }

    private sealed class BusinessSqliteDatabaseForTests(string databasePath)
    {
        public async Task SetTitleSourceAsync(string sessionId, string source, string title)
        {
            var options = new RuAgent.Harness.Persistence.HarnessSqliteOptions(databasePath);
            await using var connection = await options.OpenConnectionAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE business_sessions SET title = $title, title_source = $source WHERE session_id = $id;";
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$source", source);
            command.Parameters.AddWithValue("$id", sessionId);
            await command.ExecuteNonQueryAsync();
        }
    }
}
