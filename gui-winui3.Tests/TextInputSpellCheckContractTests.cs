using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace RuApp.Tests;

/// <summary>
/// WinUI's spell checker underlines Vietnamese, other languages and code-heavy input
/// as misspelled. Every Ru text box turns it off; this guard covers the XAML, the
/// shared implicit style and the dialogs that create their text boxes in C#.
/// </summary>
public sealed class TextInputSpellCheckContractTests
{
    private static IEnumerable<string> ProductSources(string extension)
    {
        string root = GuiSource.Path();
        return Directory
            .EnumerateFiles(root, "*" + extension, SearchOption.AllDirectories)
            .Where(path => !path.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar })
                .Any(part => part is "bin" or "obj"))
            .OrderBy(path => path, StringComparer.Ordinal);
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(GuiSource.Path(), path).Replace('\\', '/');

    [Fact]
    public void The_implicit_text_box_style_turns_off_winui_spell_check()
    {
        // New text boxes inherit this default even before an explicit attribute is added.
        var app = GuiSource.Xml("App.xaml");
        var style = app.Descendants().FirstOrDefault(element =>
            element.Name.LocalName == "Style"
            && GuiSource.AttributeValue(element, "TargetType") == "TextBox");

        Assert.NotNull(style);
        var setter = style!.Elements().FirstOrDefault(element =>
            element.Name.LocalName == "Setter"
            && GuiSource.AttributeValue(element, "Property") == "IsSpellCheckEnabled");

        Assert.NotNull(setter);
        Assert.Equal("False", GuiSource.AttributeValue(setter!, "Value"));
    }

    [Fact]
    public void Editable_combo_boxes_use_a_spell_check_free_text_style()
    {
        // An editable ComboBox's inner TextBox uses the control's TextBoxStyle, not the
        // implicit TextBox style, so the two font-family pickers name that style explicitly.
        var app = GuiSource.Xml("App.xaml");
        var style = app.Descendants().FirstOrDefault(element =>
            element.Name.LocalName == "Style"
            && (string?)element.Attribute(GuiSource.Xaml + "Key") == "RuComboBoxTextBoxStyle");

        Assert.NotNull(style);
        var setter = style!.Elements().FirstOrDefault(element =>
            element.Name.LocalName == "Setter"
            && GuiSource.AttributeValue(element, "Property") == "IsSpellCheckEnabled");

        Assert.NotNull(setter);
        Assert.Equal("False", GuiSource.AttributeValue(setter!, "Value"));

        var missing = new List<string>();
        var count = 0;
        foreach (var file in ProductSources(".xaml"))
        {
            var document = XDocument.Load(file);
            foreach (var combo in document.Descendants().Where(element =>
                         element.Name.LocalName == "ComboBox"
                         && GuiSource.AttributeValue(element, "IsEditable") == "True"))
            {
                count++;
                if (GuiSource.AttributeValue(combo, "TextBoxStyle") != "{StaticResource RuComboBoxTextBoxStyle}")
                {
                    missing.Add(Relative(file));
                }
            }
        }

        Assert.True(count > 0, "Expected editable combo boxes in the GUI source.");
        Assert.True(missing.Count == 0,
            "Editable combo boxes without the spell-check-free text style: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_xaml_text_box_disables_winui_spell_check()
    {
        var missing = new List<string>();
        var count = 0;
        foreach (var file in ProductSources(".xaml"))
        {
            var document = XDocument.Load(file);
            foreach (var box in document.Descendants().Where(element => element.Name.LocalName == "TextBox"))
            {
                count++;
                if (GuiSource.AttributeValue(box, "IsSpellCheckEnabled") != "False")
                {
                    var name = (string?)box.Attribute(GuiSource.Xaml + "Name")
                        ?? GuiSource.AttributeValue(box, "AutomationProperties.Name")
                        ?? "(unnamed)";
                    missing.Add($"{Relative(file)}::{name}");
                }
            }
        }

        Assert.True(count > 0, "Expected XAML text boxes in the GUI source.");
        Assert.True(missing.Count == 0,
            "Text boxes without IsSpellCheckEnabled=\"False\": " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_code_created_text_box_disables_winui_spell_check()
    {
        var missing = new List<string>();
        var count = 0;
        foreach (var file in ProductSources(".cs"))
        {
            var source = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(source, @"\bnew\s+TextBox\b"))
            {
                count++;
                var initializer = InitializerAt(source, match.Index + match.Length);
                if (!Regex.IsMatch(initializer, @"\bIsSpellCheckEnabled\s*=\s*false\b"))
                {
                    var line = source[..match.Index].Count(character => character == '\n') + 1;
                    missing.Add($"{Relative(file)}:{line}");
                }
            }
        }

        Assert.True(count > 0, "Expected code-created text boxes in the GUI source.");
        Assert.True(missing.Count == 0,
            "Code-created text boxes without IsSpellCheckEnabled = false: " + string.Join(", ", missing));
    }

    [Fact]
    public void No_gui_source_explicitly_enables_winui_spell_check()
    {
        var enabled = new List<string>();
        foreach (var file in ProductSources(".cs"))
        {
            var source = File.ReadAllText(file);
            if (Regex.IsMatch(source, @"\bIsSpellCheckEnabled\s*=\s*true\b"))
            {
                enabled.Add(Relative(file));
            }
        }

        Assert.Empty(enabled);
    }

    private static string InitializerAt(string source, int start)
    {
        var index = start;
        while (index < source.Length && char.IsWhiteSpace(source[index]))
        {
            index++;
        }

        if (index >= source.Length || source[index] != '{')
        {
            return string.Empty;
        }

        var depth = 0;
        for (var cursor = index; cursor < source.Length; cursor++)
        {
            if (source[cursor] == '{')
            {
                depth++;
            }
            else if (source[cursor] == '}' && --depth == 0)
            {
                return source[index..(cursor + 1)];
            }
        }

        return source[index..];
    }
}
