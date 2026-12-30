using RuApp.Controls;
using RuApp.Services;
using Xunit;

namespace RuApp.Tests;

public sealed class FilePreviewSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-preview-tests-" + Guid.NewGuid().ToString("N"));
    public FilePreviewSourceTests() => Directory.CreateDirectory(_root);

    [Theory]
    [InlineData("report.DOCX", FilePreviewKind.Office)]
    [InlineData("slides.pptx", FilePreviewKind.Office)]
    [InlineData("sheet.xlsx", FilePreviewKind.Office)]
    [InlineData("book.pdf", FilePreviewKind.Pdf)]
    [InlineData("photo.png", FilePreviewKind.Image)]
    [InlineData("notes.md", FilePreviewKind.Markdown)]
    [InlineData("app.html", FilePreviewKind.Text)]
    [InlineData("main.go", FilePreviewKind.Text)]
    [InlineData("lib.rs", FilePreviewKind.Text)]
    [InlineData("App.kt", FilePreviewKind.Text)]
    [InlineData("engine.cpp", FilePreviewKind.Text)]
    [InlineData("project.csproj", FilePreviewKind.Text)]
    [InlineData("change.diff", FilePreviewKind.Text)]
    [InlineData("theme.scss", FilePreviewKind.Text)]
    [InlineData("Dockerfile", FilePreviewKind.Text)]
    [InlineData("Makefile", FilePreviewKind.Text)]
    [InlineData(".gitignore", FilePreviewKind.Text)]
    [InlineData("README", FilePreviewKind.Text)]
    [InlineData("go.mod", FilePreviewKind.Text)]
    public void Formats_choose_read_only_renderers(string path, FilePreviewKind expected) => Assert.Equal(expected, FilePreviewSource.Classify(path));

    [Fact]
    public void Unsupported_executables_are_refused() => Assert.Throws<NotSupportedException>(() => FilePreviewSource.Classify("program.exe"));

    /// <summary>
    /// The highlighter's extension table is the one list of source types: a language it
    /// colors can never be refused by the preview, which is how a .go file used to fail.
    /// </summary>
    [Fact]
    public void Every_extension_the_highlighter_colors_is_previewable_as_text()
    {
        var extensions = CodeHighlighter.KnownExtensions.ToList();
        Assert.NotEmpty(extensions);
        foreach (string extension in extensions)
        {
            Assert.Equal(FilePreviewKind.Text, FilePreviewSource.Classify("sample" + extension));
        }
    }

    [Fact]
    public void Corrupt_office_packages_are_refused_before_calling_an_external_renderer()
    {
        using var source = new MemoryStream("not a document"u8.ToArray());
        var failure = Assert.Throws<IOException>(() => FilePreviewSource.ValidateOfficePackage(source, "broken.docx"));
        Assert.StartsWith("preview_invalid_document", failure.Message);
        Assert.Equal(0, source.Position);
    }

    [Fact]
    public void An_explicit_file_click_reads_a_stable_handle_without_allowing_writes()
    {
        string path = Path.Combine(_root, "sample.txt");
        File.WriteAllText(path, "read-only preview");
        using var source = FilePreviewSource.Open(_root, path);
        Assert.True(source.CanRead);
        Assert.False(source.CanWrite);
        Assert.Throws<IOException>(() => File.WriteAllText(path, "mutated"));
        Assert.Equal("read-only preview", new StreamReader(source).ReadToEnd());
    }

    [Fact]
    public void The_header_facts_describe_the_handle_that_was_validated()
    {
        string path = Path.Combine(_root, "facts.txt");
        File.WriteAllText(path, "twelve bytes");
        var written = new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, written);
        using var source = FilePreviewSource.Open(_root, path);
        var facts = FilePreviewSource.Describe(source);
        Assert.Equal(new FileInfo(path).Length, facts.Length);
        Assert.NotNull(facts.LastWriteTimeUtc);
        Assert.Equal(written, facts.LastWriteTimeUtc!.Value, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void Outside_paths_hidden_files_and_oversized_text_are_refused()
    {
        Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(Path.GetDirectoryName(_root)!, "outside.txt")));
        File.WriteAllText(Path.Combine(_root, ".env"), "synthetic secret");
        Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(_root, ".env")));
        string large = Path.Combine(_root, "large.txt");
        using (var file = File.Create(large)) file.SetLength(FilePreviewSource.MaximumTextBytes + 1);
        var failure = Assert.Throws<IOException>(() => FilePreviewSource.Open(_root, large));
        Assert.StartsWith("preview_too_large", failure.Message);
    }

    [Fact]
    public void Generated_folders_are_previewable_while_sensitive_paths_stay_refused()
    {
        string module = Path.Combine(_root, "node_modules", "pkg");
        Directory.CreateDirectory(module);
        File.WriteAllText(Path.Combine(module, "index.js"), "module.exports = 1;");
        string packages = Path.Combine(_root, "packages", "lib");
        Directory.CreateDirectory(packages);
        File.WriteAllText(Path.Combine(packages, "index.ts"), "export const one = 1;");
        string ssh = Path.Combine(_root, ".ssh");
        Directory.CreateDirectory(ssh);
        File.WriteAllText(Path.Combine(ssh, "id_rsa"), "synthetic key");
        string secrets = Path.Combine(_root, "secrets");
        Directory.CreateDirectory(secrets);
        File.WriteAllText(Path.Combine(secrets, "token.txt"), "synthetic secret");
        File.WriteAllText(Path.Combine(_root, ".npmrc"), "synthetic token");
        File.WriteAllText(Path.Combine(_root, "credentials"), "synthetic credential");

        // Generated build folders and monorepo package folders are previewable through
        // Markdown links, presented files and Changes rows even though the default tree
        // hides build output.
        using (var source = FilePreviewSource.Open(_root, Path.Combine(module, "index.js")))
        {
            Assert.True(source.CanRead);
        }
        using (var source = FilePreviewSource.Open(_root, Path.Combine(packages, "index.ts")))
        {
            Assert.True(source.CanRead);
        }

        // Sensitive directories and files stay refused with the hidden-path code.
        var sshRefusal = Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(ssh, "id_rsa")));
        Assert.Contains("preview_hidden_path", sshRefusal.Message, StringComparison.Ordinal);
        Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(secrets, "token.txt")));
        Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(_root, ".npmrc")));
        Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(_root, "credentials")));
    }

    [Fact]
    public void A_directory_junction_cannot_redirect_a_preview_read()
    {
        string actual = Path.Combine(_root, "actual");
        Directory.CreateDirectory(actual);
        File.WriteAllText(Path.Combine(actual, "sample.txt"), "synthetic");
        string link = Path.Combine(_root, "redirect");
        // Junction creation does not require Windows developer-mode symlink privileges.
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-NoProfile", "-Command", $"New-Item -ItemType Junction -Path '{link}' -Target '{actual}' | Out-Null" },
        })!;
        Assert.True(process.WaitForExit(10000));
        Assert.Equal(0, process.ExitCode);
        Assert.Throws<UnauthorizedAccessException>(() => FilePreviewSource.Open(_root, Path.Combine(link, "sample.txt")));
    }

    public void Dispose()
    {
        // Remove the owned junction before its target. Recursive enumeration can
        // otherwise delete the target first and leave a dangling junction.
        string link = Path.Combine(_root, "redirect");
        if (Directory.Exists(link)) Directory.Delete(link, recursive: false);
        Directory.Delete(_root, recursive: true);
    }
}
