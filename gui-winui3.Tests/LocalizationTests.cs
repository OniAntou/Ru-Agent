using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void Embedded_catalogs_cover_the_shell_and_sidebar_keys_in_both_languages()
    {
        var english = new Localization(Localization.English);
        var vietnamese = new Localization(Localization.Vietnamese);
        var chinese = new Localization(Localization.Chinese);
        Assert.Equal("New Chat", english.NavNewChat);
        Assert.Equal("Trò chuyện mới", vietnamese.NavNewChat);
        Assert.Equal("新建对话", chinese.NavNewChat);
        Assert.Equal("Không gian làm việc", vietnamese.Get("sidebar.workspaces"));
        Assert.Equal("工作区", chinese.Get("sidebar.workspaces"));
        Assert.Equal("Ẩn thanh bên", vietnamese.SidebarHide);
        foreach (var key in new[]
                 {
                     "nav.customize", "nav.chat", "nav.settings", "sidebar.recents",
                     "sidebar.cliSessions", "sidebar.toggleWorkspace", "sidebar.expanded",
                     "sidebar.collapsed", "sidebar.showMore",
                 })
        {
            Assert.NotEqual(key, english.Get(key));
            Assert.NotEqual(key, vietnamese.Get(key));
        }
    }

    [Fact]
    public void Setting_language_notifies_bound_properties_and_normalizes_unknown_values()
    {
        var localization = new Localization();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)localization).PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        localization.SetLanguage("vi-VN");
        Assert.Equal("vi-VN", localization.Language);
        Assert.Contains(nameof(Localization.NavNewChat), changed);
        Assert.Contains(nameof(Localization.NavChat), changed);
        Assert.Contains(nameof(Localization.SidebarHide), changed);
        Assert.Equal("Tùy chỉnh", localization.NavCustomize);
        changed.Clear();
        localization.SetLanguage("vi-vn");
        Assert.Empty(changed);
        localization.SetLanguage("fr-FR");
        Assert.Equal(Localization.English, localization.Language);
        Assert.Contains(nameof(Localization.NavNewChat), changed);
    }

    [Fact]
    public void Placeholder_formatting_uses_the_current_catalog()
    {
        var localization = new Localization("vi-VN");
        Assert.Equal("Đóng/mở không gian LLM", localization.Format("sidebar.toggleWorkspace", "LLM"));
        Assert.Equal("Hiện thêm 3", localization.Format("sidebar.showMore", 3));
    }

    [Fact]
    public void Appearance_language_is_sanitized_and_survives_preset_apply()
    {
        Assert.Equal("vi-VN", new AppearancePreferences { Language = "vi-VN" }.Sanitized().Language);
        Assert.Equal("zh-CN", new AppearancePreferences { Language = "zh-CN" }.Sanitized().Language);
        Assert.Equal("en-US", new AppearancePreferences { Language = "xx-YY" }.Sanitized().Language);
        var preset = new AppearancePreset("Test look", new AppearancePreferences { Language = "en-US" });
        var applied = AppearancePresetStore.Apply(new AppearancePreferences { Language = "vi-VN" }, preset);
        Assert.Equal("vi-VN", applied.Language);
    }

    [Fact]
    public void Appearance_language_switch_is_exposed_in_settings()
    {
        var document = GuiSource.Xml("Views", "SettingsView.xaml");
        var box = GuiSource.Require(document, "AppearanceLanguageBox");
        var tags = box.Descendants().Where(element => element.Name.LocalName == "ComboBoxItem")
            .Select(element => GuiSource.AttributeValue(element, "Tag")).ToList();
        Assert.Contains("en-US", tags);
        Assert.Contains("vi-VN", tags);
        Assert.Contains("zh-CN", tags);
        var code = GuiSource.ViewText("SettingsView");
        var changed = GuiSource.MethodBody(code, "OnAppearanceLanguageChanged");
        Assert.Contains("SaveAppearance(current => current with { Language = language })", changed, StringComparison.Ordinal);
    }

    [Fact]
    public void Xaml_views_bind_their_static_copy_to_the_catalog()
    {
        var main = GuiSource.Xml("MainWindow.xaml");
        var label = GuiSource.Require(main, "LabelNewChat");
        var raw = label.Attribute("Text")?.Value ?? string.Empty;
        Assert.Contains("Loc", raw, StringComparison.Ordinal);
        var settings = GuiSource.Xml("Views", "SettingsView.xaml");
        var general = GuiSource.Require(settings, "NavGeneralBtn");
        var generalRaw = general.Attribute("Content")?.Value ?? string.Empty;
        Assert.StartsWith("{Binding Source={StaticResource Loc}, Path=S_", generalRaw, StringComparison.Ordinal);
        Assert.Equal("General", GuiSource.AttributeValue(general, "Content"));
        var settingsText = settings.Descendants().Count(element =>
            (element.Attribute("Text")?.Value ?? string.Empty).StartsWith("{Binding Source={StaticResource Loc}, Path=S_", StringComparison.Ordinal));
        Assert.True(settingsText > 100, $"expected SettingsView to bind its static copy, found {settingsText}");
    }
}
