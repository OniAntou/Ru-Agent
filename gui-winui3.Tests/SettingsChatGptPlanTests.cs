using RuApp.Models;
using RuApp.Services;
using RuApp.ViewModels;
using Xunit;

namespace RuApp.Tests;

/// <summary>The ChatGPT plan card in Settings (ADR 0060).</summary>
public sealed partial class SettingsViewModelTests
{
    [Fact]
    public async Task Signing_in_opens_openai_in_the_browser_and_shows_the_account()
    {
        var backend = new FakeBackend { Settings = new AppSettingsDto { BackendChoice = "models.dev:302ai" } };
        var opened = new List<Uri>();
        using var viewModel = NewViewModel();
        viewModel.OpenBrowser = uri => { opened.Add(uri); return Task.CompletedTask; };
        await viewModel.AttachAsync(backend, new FakeCatalog());
        Assert.True(viewModel.IsChatGptSignedOut);

        backend.Settings.ChatGptPlanEmail = "user@example.com";
        await viewModel.SignInWithChatGptCommand.ExecuteAsync(null);

        Assert.Equal("auth.openai.com", Assert.Single(opened).Host);
        Assert.True(viewModel.IsChatGptSignedIn);
        Assert.False(viewModel.IsChatGptSigningIn);
        Assert.Equal("Using ChatGPT plan · user@example.com", viewModel.ChatGptPlanStatus);
        Assert.Contains("user@example.com", viewModel.ChatGptPlanMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_declined_sign_in_stays_signed_out_and_says_why()
    {
        var backend = new FakeBackend
        {
            Settings = new AppSettingsDto { BackendChoice = "models.dev:302ai" },
            ChatGptResult = new("failed", "chatgpt_sign_in_denied", null),
        };
        using var viewModel = NewViewModel();
        viewModel.OpenBrowser = _ => Task.CompletedTask;
        await viewModel.AttachAsync(backend, new FakeCatalog());

        await viewModel.SignInWithChatGptCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsChatGptSignedIn);
        Assert.Equal("ChatGPT sign-in was declined in the browser.", viewModel.ChatGptPlanMessage);
    }

    [Fact]
    public async Task Signing_out_removes_the_chatgpt_provider()
    {
        var backend = new FakeBackend
        {
            Settings = new AppSettingsDto { BackendChoice = "chatgpt", HasChatGptPlan = true },
        };
        using var viewModel = NewViewModel();
        await viewModel.AttachAsync(backend, new FakeCatalog());
        Assert.True(viewModel.IsChatGptSignedIn);
        // A signed-in plan is a working stored choice: it is not re-resolved to another provider.
        Assert.Equal("chatgpt", viewModel.ProviderChoice);

        backend.Settings.HasChatGptPlan = false;
        await viewModel.SignOutOfChatGptCommand.ExecuteAsync(null);

        Assert.Equal(["chatgpt"], backend.Removed);
        Assert.False(viewModel.IsChatGptSignedIn);
    }

    [Fact]
    public void The_plan_is_named_and_its_missing_sign_in_is_explained()
    {
        Assert.Equal("ChatGPT plan", ProviderSetupGuidance.DisplayName("chatgpt"));
        Assert.True(ProviderSetupGuidance.IsMissingKey(new AppSettingsDto(), "chatgpt"));
        Assert.False(ProviderSetupGuidance.IsMissingKey(new AppSettingsDto { HasChatGptPlan = true }, "chatgpt"));
        Assert.Contains("Continue with ChatGPT", ProviderSetupGuidance.MissingKeyMessage(new AppSettingsDto(), "chatgpt"),
            StringComparison.Ordinal);
    }
}
