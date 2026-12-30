using System;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using RuApp.Models;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class FileTreeListerTests
{
    [Fact]
    public void Folders_come_first_then_files_case_insensitively()
    {
        var root = TempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "zeta"));
            Directory.CreateDirectory(Path.Combine(root, "Alpha"));
            File.WriteAllText(Path.Combine(root, "b.txt"), string.Empty);
            File.WriteAllText(Path.Combine(root, "A.txt"), string.Empty);

            var listing = FileTreeLister.List(root, depth: 0);

            Assert.False(listing.Truncated);
            Assert.Equal(
                new[] { "Alpha", "zeta", "A.txt", "b.txt" },
                listing.Rows.Select(row => row.Name));
            Assert.True(listing.Rows[0].IsDirectory);
            Assert.True(listing.Rows[0].CanExpand);
            Assert.False(listing.Rows[2].IsDirectory);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Generated_folders_are_hidden_by_default_but_shown_on_request()
    {
        var root = TempRoot();
        try
        {
            foreach (string name in new[] { ".git", "node_modules", "bin", "dist", "build", "packages", "src" })
                Directory.CreateDirectory(Path.Combine(root, name));
            File.WriteAllText(Path.Combine(root, "Program.cs"), string.Empty);

            // packages is source in a JS monorepo: it is ordinary content and shows by default.
            Assert.Equal(
                new[] { "packages", "src", "Program.cs" },
                FileTreeLister.List(root, depth: 0).Rows.Select(row => row.Name));

            Assert.Equal(
                new[] { ".git", "bin", "build", "dist", "node_modules", "packages", "src", "Program.cs" },
                FileTreeLister.List(root, depth: 0, includeGenerated: true).Rows.Select(row => row.Name));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Sensitive_names_stay_hidden_even_when_generated_folders_are_shown()
    {
        var root = TempRoot();
        try
        {
            foreach (string name in new[] { ".ssh", "secrets", "credentials", "node_modules" })
                Directory.CreateDirectory(Path.Combine(root, name));
            foreach (string name in new[] { ".env", ".env.local", ".npmrc", ".netrc", "id_rsa", "id_ed25519" })
                File.WriteAllText(Path.Combine(root, name), string.Empty);
            File.WriteAllText(Path.Combine(root, "Program.cs"), string.Empty);

            Assert.Equal(new[] { "Program.cs" }, FileTreeLister.List(root, 0).Rows.Select(row => row.Name));
            Assert.Equal(
                new[] { "node_modules", "Program.cs" },
                FileTreeLister.List(root, 0, includeGenerated: true).Rows.Select(row => row.Name));
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Sensitive_and_generated_names_are_classified_apart()
    {
        // Sensitive: hidden from the tree and refused by the preview.
        Assert.True(FileTreeLister.IsSensitive(".ssh", isDirectory: true));
        Assert.True(FileTreeLister.IsSensitive("secrets", isDirectory: true));
        Assert.True(FileTreeLister.IsSensitive("credentials", isDirectory: true));
        Assert.True(FileTreeLister.IsSensitive(".env", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive(".env.local", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive(".npmrc", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive(".netrc", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive("id_rsa", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive("id_ed25519", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive("credentials", isDirectory: false));
        Assert.True(FileTreeLister.IsSensitive("secrets", isDirectory: false));

        // Generated/noisy: hidden from the default tree, still previewable.
        Assert.True(FileTreeLister.IsGenerated("node_modules", isDirectory: true));
        Assert.True(FileTreeLister.IsGenerated(".git", isDirectory: true));
        Assert.True(FileTreeLister.IsGenerated("dist", isDirectory: true));
        Assert.True(FileTreeLister.IsSkipped("build", isDirectory: true));
        Assert.False(FileTreeLister.IsSensitive("node_modules", isDirectory: true));
        Assert.False(FileTreeLister.IsSensitive("dist", isDirectory: true));

        // packages is ordinary source, and a generated directory name used as a file is ordinary too.
        Assert.False(FileTreeLister.IsSkipped("packages", isDirectory: true));
        Assert.False(FileTreeLister.IsSkipped("packages", isDirectory: false));
        Assert.False(FileTreeLister.IsGenerated("build", isDirectory: false));
        Assert.False(FileTreeLister.IsSkipped("build", isDirectory: false));
        Assert.Equal(1024, FileTreeLister.MaxEntriesPerDirectory);
    }

    [Fact]
    public void The_per_directory_cap_keeps_the_sorted_head_and_flags_truncation()
    {
        var root = TempRoot();
        try
        {
            Directory.CreateDirectory(root);
            for (var index = 0; index < 5; index++)
            {
                File.WriteAllText(Path.Combine(root, $"file-{index}.txt"), string.Empty);
            }

            var listing = FileTreeLister.List(root, depth: 0, maxEntries: 2);

            Assert.True(listing.Truncated);
            Assert.Equal(2, listing.Rows.Count);
            Assert.Equal("file-0.txt", listing.Rows[0].Name);
        }
        finally
        {
            Cleanup(root);
        }
    }

    [Fact]
    public void Installed_payload_is_hidden_but_user_files_and_mixed_subfolders_remain()
    {
        var root = TempRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "runtime"));
            Directory.CreateDirectory(Path.Combine(root, "mixed"));
            File.WriteAllText(Path.Combine(root, "ru-install.json"), "{}");
            File.WriteAllLines(Path.Combine(root, "ru-files.lst"), new[]
            {
                "RuApp.exe", @"runtime\framework.dll", @"mixed\owned.dll", @"..\outside.txt",
            });
            foreach (string name in new[] { "RuApp.exe", @"runtime\framework.dll", @"mixed\owned.dll", @"mixed\work.txt", "my-output.exe", "report.md" })
                File.WriteAllText(Path.Combine(root, name), string.Empty);

            var listing = FileTreeLister.List(root, depth: 0);
            Assert.Equal(new[] { "mixed", "my-output.exe", "report.md" }, listing.Rows.Select(row => row.Name));
            var expanded = FileTreeLister.List(Path.Combine(root, "mixed"), depth: 1);
            Assert.Equal(new[] { "work.txt" }, expanded.Rows.Select(row => row.Name));
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void Missing_inventory_does_not_guess_from_binary_extensions()
    {
        var root = TempRoot();
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "ru-install.json"), "{}");
            File.WriteAllText(Path.Combine(root, "RuApp.exe"), string.Empty);
            File.WriteAllText(Path.Combine(root, "custom.dll"), string.Empty);
            Assert.Contains(FileTreeLister.List(root, 0).Rows, row => row.Name == "RuApp.exe");
            Assert.Contains(FileTreeLister.List(root, 0).Rows, row => row.Name == "custom.dll");
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void An_inventory_without_installation_marker_does_not_hide_project_files()
    {
        var root = TempRoot();
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "ru-files.lst"), "project.dll");
            File.WriteAllText(Path.Combine(root, "project.dll"), string.Empty);
            var listing = FileTreeLister.List(root, 0);
            Assert.False(listing.InstallationFilesHidden);
            Assert.Contains(listing.Rows, row => row.Name == "project.dll");
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public void Rows_carry_their_depth_and_icon()
    {
        var row = new FileTreeRow("src", @"C:\x\src", isDirectory: true, canExpand: true, depth: 2);

        Assert.Equal(28, row.IndentMargin.Left);
        Assert.Equal("\uE8B7", row.IconGlyph);

        var note = FileTreeRow.Note("… more entries not listed", 1);

        Assert.True(note.IsNote);
        Assert.Equal(Visibility.Visible, note.NoteVisibility);
        Assert.Equal(Visibility.Collapsed, note.NameVisibility);
        Assert.Equal(string.Empty, note.IconGlyph);
    }

    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "ru-file-tree-tests", Guid.NewGuid().ToString("N"));

    private static void Cleanup(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
