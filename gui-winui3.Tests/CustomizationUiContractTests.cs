using System;
using System.Linq;
using Xunit;

namespace RuApp.Tests;

/// <summary>The instruction editors and the notification settings, as wired in the views.</summary>
public sealed class CustomizationUiContractTests
{
    [Fact]
    public void Customize_has_an_instructions_tab_with_two_editors()
    {
        var document = GuiSource.Xml("Views", "CustomizeView.xaml");
        Assert.Equal("instructions", GuiSource.AttributeValue(GuiSource.Require(document, "InstructionsTab"), "Tag"));
        var panel = GuiSource.Require(document, "InstructionsPanel");
        foreach (var name in new[] { "GlobalInstructionsBox", "WorkspaceInstructionsBox", "GlobalInstructionsSave", "WorkspaceInstructionsSave" })
            Assert.Contains(GuiSource.Require(document, name), panel.Descendants());
        Assert.Contains(panel.Descendants().Select(element => GuiSource.AttributeValue(element, "Text") ?? string.Empty),
            text => text.Contains("never permission", StringComparison.Ordinal));

        var code = GuiSource.Text("Views", "CustomizeView.Instructions.cs");
        // Overwriting an outside edit asks first, through the app's one dialog gate.
        Assert.Contains("ContentDialogGate.ShowAsync", GuiSource.MethodBody(code, "ConfirmOverwriteAsync"), StringComparison.Ordinal);
        Assert.Contains("InstructionFileStore.Save(parts.Snapshot, parts.Box.Text)", GuiSource.MethodBody(code, "SaveInstructions"), StringComparison.Ordinal);
        // Save and Discard start disabled and enable only for unsaved changes.
        foreach (var name in new[] { "GlobalInstructionsSave", "GlobalInstructionsRevert", "WorkspaceInstructionsSave", "WorkspaceInstructionsRevert" })
            Assert.Equal("False", GuiSource.AttributeValue(GuiSource.Require(document, name), "IsEnabled"));
        Assert.Contains("readable && changed", GuiSource.MethodBody(code, "UpdateInstructionsState"), StringComparison.Ordinal);
        GuiSource.Require(document, "WorkspaceInstructionsEmpty");
    }

    [Fact]
    public void The_plugins_tab_lists_user_plugins_above_the_built_in_ones()
    {
        var document = GuiSource.Xml("Views", "CustomizeView.xaml");
        var panel = GuiSource.Require(document, "PluginsPanel");
        var list = GuiSource.Require(document, "PluginsList");
        var browserProfile = GuiSource.Require(document, "BrowserProfileToggle");
        var order = panel.Descendants().ToList();
        Assert.True(order.IndexOf(list) < order.IndexOf(browserProfile));
        var clicks = GuiSource.Require(document, "NewPluginButton").Descendants()
            .Select(element => GuiSource.AttributeValue(element, "Click")).ToList();
        Assert.Contains("OnNewPluginClick", clicks);
        Assert.Contains("OnImportPluginClick", clicks);
        // Making and importing plugins live in the Add menu, not in the Marketplace.
        Assert.Contains("OnAskRuForPluginClick", clicks);
        Assert.Contains("\"create-plugin\"", GuiSource.MethodBody(GuiSource.Text("Views", "CustomizeView.UserPlugins.cs"), "OnAskRuForPluginClick"), StringComparison.Ordinal);
        Assert.Contains("client.ImportAsync", GuiSource.MethodBody(GuiSource.Text("Views", "CustomizeView.UserPlugins.cs"), "ImportPluginAsync"), StringComparison.Ordinal);
        Assert.Equal(2, clicks.Count(click => click == "OnInstallPluginPackageClick"));
        Assert.Contains("client.InstallPackageAsync", GuiSource.MethodBody(GuiSource.Text("Views", "CustomizeView.UserPlugins.cs"), "InstallPluginPackageAsync"), StringComparison.Ordinal);
        GuiSource.Require(document, "PluginsEmpty");

        var code = GuiSource.Text("Views", "CustomizeView.UserPlugins.cs");
        Assert.Contains("ContentDialogGate.ShowAsync", GuiSource.MethodBody(code, "OnNewPluginClick"), StringComparison.Ordinal);
        Assert.Contains("\"set_enabled\"", GuiSource.MethodBody(code, "OnPluginToggled"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_plugins_tab_switches_between_a_marketplace_and_the_installed_plugins()
    {
        var document = GuiSource.Xml("Views", "CustomizeView.xaml");
        var market = GuiSource.Require(document, "PluginsMarketView");
        var installed = GuiSource.Require(document, "PluginsInstalledView");
        Assert.Equal("Collapsed", GuiSource.AttributeValue(market, "Visibility"));
        // Installed holds the rows, the empty state and the built-in abilities; the Marketplace holds the ready-made plugins.
        foreach (var name in new[] { "PluginsList", "PluginsEmpty", "BrowserProfileToggle" })
            Assert.Contains(installed, GuiSource.Require(document, name).Ancestors());
        Assert.Contains(market, GuiSource.Require(document, "PluginsMarketGroups").Ancestors());
        Assert.Equal("OnPluginsModeClick", GuiSource.AttributeValue(GuiSource.Require(document, "PluginsMarketplaceMode"), "Click"));
        Assert.Equal("OnPluginsModeClick", GuiSource.AttributeValue(GuiSource.Require(document, "PluginsInstalledMode"), "Click"));
        Assert.Equal("OnPluginsSearchChanged", GuiSource.AttributeValue(GuiSource.Require(document, "PluginsSearchBox"), "TextChanged"));

        var code = GuiSource.Text("Views", "CustomizeView.UserPlugins.cs");
        // With nothing installed the Marketplace opens first, until the user picks a view.
        var render = GuiSource.MethodBody(code, "RenderPlugins");
        Assert.Contains("_pluginsModeChosen", render, StringComparison.Ordinal);
        Assert.Contains("\"marketplace\"", render, StringComparison.Ordinal);
        // Adding a ready-made plugin goes through the Host's own import, so it lands switched off.
        Assert.Contains("ImportPluginAsync(plugin.Directory)", GuiSource.MethodBody(GuiSource.Text("Views", "CustomizeView.Marketplace.cs"), "AddBundledPluginAsync"), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_bundled_plugin_is_valid_and_imports_switched_off()
    {
        var root = GuiSource.Path("Assets", "plugins");
        var catalog = RuApp.Services.BundledPluginCatalog.Load(root);
        Assert.Equal(Directory.GetDirectories(root).Length, catalog.Count);
        Assert.NotEmpty(catalog);
        // The shelves place every plugin once, and the featured one is a real plugin with a tint.
        var layout = RuApp.Services.BundledPluginCatalog.Layout(root);
        var placed = layout.Groups.SelectMany(group => group.Plugins.Select(plugin => plugin.Id)).ToList();
        Assert.Equal(catalog.Count, placed.Count);
        Assert.Equal(placed.Count, placed.Distinct().Count());
        Assert.DoesNotContain(layout.Groups, group => group.Title == "More");
        Assert.NotNull(layout.Featured);
        Assert.All(catalog, plugin => Assert.Matches("^#[0-9A-Fa-f]{6}$", plugin.Tint ?? string.Empty));
        // Every Marketplace plugin carries its own logo: a small, inert SVG (no script or external image), and its
        // NOTICE.md says where the logo comes from.
        Assert.All(catalog, plugin =>
        {
            var svg = File.ReadAllText(Assert.IsType<string>(plugin.Logo));
            Assert.StartsWith("<svg", svg, StringComparison.Ordinal);
            Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<image", svg, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("href", svg, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("logo", File.ReadAllText(Path.Combine(plugin.Directory, "NOTICE.md")), StringComparison.OrdinalIgnoreCase);
        });
        var temp = Path.Combine(Path.GetTempPath(), "ru-bundled-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var plugin in catalog)
            {
                Assert.False(string.IsNullOrWhiteSpace(plugin.Description));
                Assert.True(plugin.HasSkills || plugin.HasInstructions);
                var imported = RuAgent.Protocol.UserPlugins.Import(plugin.Directory, temp, temp);
                Assert.False(imported.Enabled);
                // Only plugins the catalog says run a program may carry one; those wait for consent.
                Assert.False(imported.HasHooks);
                Assert.Equal(plugin.RunsCommands, imported.HasMcpServers);
                Assert.Empty(imported.Diagnostics);
            }
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void A_plugin_opens_on_its_own_page_and_can_be_removed_from_the_installed_list_and_that_page()
    {
        var document = GuiSource.Xml("Views", "CustomizeView.xaml");
        var panel = GuiSource.Require(document, "PluginsPanel");
        var detail = GuiSource.Require(document, "PluginsDetailView");
        Assert.Contains(panel, detail.Ancestors());
        Assert.Equal("Collapsed", GuiSource.AttributeValue(detail, "Visibility"));
        Assert.Equal("OnPluginsBackClick", GuiSource.AttributeValue(GuiSource.Require(document, "PluginsBackButton"), "Click"));
        GuiSource.Require(document, "PluginDetailBody");
        // The toolbar hides while a plugin page is open.
        GuiSource.Require(document, "PluginsToolbar");

        var market = GuiSource.Text("Views", "CustomizeView.Marketplace.cs");
        var page = GuiSource.Text("Views", "CustomizeView.PluginDetail.cs");
        var list = GuiSource.Text("Views", "CustomizeView.UserPlugins.cs");
        // No popup for details: cards and rows open the page.
        Assert.DoesNotContain("ShowBundledDetailsAsync", market + page + list, StringComparison.Ordinal);
        Assert.Contains("OpenPluginDetail", GuiSource.MethodBody(market, "OnBundledRowTapped"), StringComparison.Ordinal);
        Assert.Contains("OpenPluginDetail", GuiSource.MethodBody(list, "OnInstalledRowTapped"), StringComparison.Ordinal);
        // Remove asks first, then goes through the Host; both the row and the page use the same handler.
        var remove = GuiSource.MethodBody(page, "OnRemovePluginClick");
        Assert.Contains("ContentDialogGate.ShowAsync", remove, StringComparison.Ordinal);
        Assert.Contains("\"remove\"", remove, StringComparison.Ordinal);
        Assert.Contains("remove.Click += OnRemovePluginClick", list, StringComparison.Ordinal);
        Assert.Contains("remove.Click += OnRemovePluginClick", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_cua_plugin_credits_its_author_licence_and_sources_and_ships_the_licence_text()
    {
        var root = GuiSource.Path("Assets", "plugins");
        var cua = Assert.Single(RuApp.Services.BundledPluginCatalog.Load(root), plugin => plugin.Id == "cua");
        var credits = Assert.IsType<RuApp.Services.BundledCredits>(cua.Credits);
        Assert.Equal("Cua AI, Inc.", credits.Author);
        Assert.Equal("MIT", credits.License);
        Assert.All(credits.Links.Select(link => link.Url).Append(credits.AuthorUrl!).Append(credits.LicenseUrl!).Append(cua.SetupLink!.Url),
            url => Assert.StartsWith("https://", url, StringComparison.Ordinal));
        Assert.Contains(credits.Links, link => link.Url == "https://github.com/trycua/cua");
        Assert.Contains("not an official Cua release", credits.PackagedBy, StringComparison.Ordinal);
        Assert.NotEmpty(credits.Notes);
        // The notice travels with the plugin (import copies the folder) and carries the MIT text verbatim.
        var notice = File.ReadAllText(Path.Combine(cua.Directory, "NOTICE.md"));
        Assert.Contains("Copyright (c) 2025 Cua AI, Inc.", notice, StringComparison.Ordinal);
        Assert.Contains("Permission is hereby granted, free of charge", notice, StringComparison.Ordinal);
        Assert.Contains("img/logo_black.svg", notice, StringComparison.Ordinal);
    }

    [Fact]
    public void The_github_and_chrome_devtools_plugins_are_on_the_developer_shelf_with_credits_and_a_token_hint()
    {
        var layout = RuApp.Services.BundledPluginCatalog.Layout(GuiSource.Path("Assets", "plugins"));
        var shelf = Assert.Single(layout.Groups, group => group.Title == "Developer tools");
        Assert.Equal(["chrome-devtools", "github"], shelf.Plugins.Select(plugin => plugin.Id).Order());
        var github = shelf.Plugins.Single(plugin => plugin.Id == "github");
        Assert.Equal("GitHub, Inc.", github.Credits!.Author);
        Assert.Equal("MIT", github.Credits.License);
        var hint = Assert.Single(github.CredentialHints!);
        Assert.Equal("ru-mcp-github", hint.Name);
        Assert.Equal("Google LLC", shelf.Plugins.Single(plugin => plugin.Id == "chrome-devtools").Credits!.Author);
        Assert.All(shelf.Plugins, plugin => Assert.True(File.Exists(Path.Combine(plugin.Directory, "NOTICE.md"))));

        // The page stores a credential only through the Host, and only on the user's Save or Remove.
        var page = GuiSource.Text("Views", "CustomizeView.PluginDetail.cs");
        Assert.Contains("\"set_credential\"", GuiSource.MethodBody(page, "OnSaveCredentialClick"), StringComparison.Ordinal);
        Assert.Contains("\"clear_credential\"", GuiSource.MethodBody(page, "OnClearCredentialClick"), StringComparison.Ordinal);
        Assert.Contains("editor.Box.Password = string.Empty", GuiSource.MethodBody(page, "OnSaveCredentialClick"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_catalog_keeps_only_https_links()
    {
        var temp = Path.Combine(Path.GetTempPath(), "ru-catalog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var plugin = Directory.CreateDirectory(Path.Combine(temp, "demo")).FullName;
            File.WriteAllText(Path.Combine(plugin, "ru-plugin.json"), "{\"id\":\"demo\",\"name\":\"Demo\"}");
            File.WriteAllText(Path.Combine(temp, "catalog.json"), """
                {"credits":{"demo":{"author":"A","authorUrl":"http://insecure.example","licenseUrl":"javascript:alert(1)",
                  "links":[{"label":"ok","url":"https://example.com/x"},{"label":"bad","url":"file:///c:/x"}]}},
                 "setup":{"demo":{"text":"t","link":{"label":"l","url":"ftp://example.com"}}}}
                """);

            var demo = Assert.Single(RuApp.Services.BundledPluginCatalog.Load(temp));

            Assert.Null(demo.Credits!.AuthorUrl);
            Assert.Null(demo.Credits.LicenseUrl);
            Assert.Equal(["https://example.com/x"], demo.Credits.Links.Select(link => link.Url));
            Assert.Null(demo.SetupLink);
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void Instruction_files_read_as_an_intro_and_rules_without_headings()
    {
        var (intro, bullets) = RuApp.Views.CustomizeView.ParseRules(string.Join('\n', "# Title", "", "While on:", "", "- First rule.", "- Second rule", "  continues here."));
        Assert.Equal("While on:", intro);
        Assert.Equal(["First rule.", "Second rule continues here."], bullets);
    }

    [Fact]
    public void Turning_on_a_plugin_with_commands_asks_first_and_approves_the_digest_it_showed()
    {
        var code = GuiSource.Text("Views", "CustomizeView.UserPlugins.cs");
        var toggled = GuiSource.MethodBody(code, "OnPluginToggled");
        Assert.Contains("plugin.NeedsConsent", toggled, StringComparison.Ordinal);
        Assert.Contains("AskPluginConsentAsync", toggled, StringComparison.Ordinal);
        Assert.Contains("\"approve\", id, Digest: plugin.Digest", toggled, StringComparison.Ordinal);
        var ask = GuiSource.MethodBody(code, "AskPluginConsentAsync");
        Assert.Contains("plugin.Executable", ask, StringComparison.Ordinal);
        Assert.Contains("ContentDialogGate.ShowAsync", ask, StringComparison.Ordinal);
        Assert.Contains("DefaultButton = ContentDialogButton.Close", ask, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("My team rules", "my-team-rules")]
    [InlineData("Quy tắc Đội", "quy-tac-doi")]
    [InlineData("  2024 Release_Notes ", "release-notes")]
    [InlineData("A very long plugin name that keeps going", "a-very-long-plugin-name")]
    [InlineData("!!!", "")]
    public void New_plugin_suggests_a_valid_id_from_the_name(string name, string expected)
    {
        var id = RuApp.Views.CustomizeView.SuggestPluginId(name);
        Assert.Equal(expected, id);
        if (id.Length > 0) Assert.True(RuAgent.Protocol.UserPlugins.IsValidId(id));
    }

    [Fact]
    public void Settings_offers_each_notification_choice()
    {
        var document = GuiSource.Xml("Views", "SettingsView.xaml");
        foreach (var name in new[] { "NotifyFinishedToggle", "NotifyAttentionToggle", "NotifyFlashToggle", "NotifySoundToggle", "NotifyToastToggle" })
            Assert.Equal("OnNotificationToggled", GuiSource.AttributeValue(GuiSource.Require(document, name), "Toggled"));
    }

    [Fact]
    public void Notifications_only_reach_the_user_while_ru_is_in_the_background()
    {
        var code = GuiSource.Text("MainWindow.Notifications.cs");
        var deliver = GuiSource.MethodBody(code, "Deliver");
        Assert.Contains("IsRuInForeground()", deliver, StringComparison.Ordinal);
        // A toast plays its own sound; the beep is only the fallback.
        Assert.Contains("!toastShown", deliver, StringComparison.Ordinal);
        // Windows notifications register only while the user has them on.
        Assert.Contains("Unregister()", GuiSource.MethodBody(code, "ApplyToastRegistration"), StringComparison.Ordinal);

        var window = GuiSource.Text("MainWindow.xaml.cs");
        Assert.Equal(2, window.Split("AttachNotifications(_agentController);").Length - 1);
        Assert.Contains("ShutdownNotifications();", GuiSource.MethodBody(window, "OnWindowClosed"), StringComparison.Ordinal);
    }
}
