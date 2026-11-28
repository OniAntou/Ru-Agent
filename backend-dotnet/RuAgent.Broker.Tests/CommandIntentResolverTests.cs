using System.Text.Json;
using RuAgent.Broker.Tools.Paths;
using RuAgent.Broker.Tools.Terminal;
using RuAgent.Protocol;
using Xunit;

namespace RuAgent.Broker.Tests;

public sealed class CommandIntentResolverTests
{
    private static readonly string[] EmptySearchDirectories = [];

    private static string CreateTemporaryRoot(string prefix)
    {
        var root = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static CommandIntentResolver CreateResolver(
        string workspaceRoot,
        IReadOnlyList<string>? searchDirectories = null) =>
        new(workspaceRoot, searchDirectories);

    [Fact]
    public void Resolves_bare_executable_through_sanitized_search_directories()
    {
        var workspace = CreateTemporaryRoot("ru-intent-ws-");
        var toolsDirectory = CreateTemporaryRoot("ru-intent-tools-");
        var fakeTool = Path.Combine(toolsDirectory, "ru-fake-tool.cmd");
        File.WriteAllText(fakeTool, "@echo ok\r\n");
        try
        {
            var resolver = CreateResolver(workspace, [toolsDirectory]);
            var intent = resolver.ResolveRun(new CanonicalCommandRequest("ru-fake-tool"));

            Assert.Equal(Path.GetFullPath(fakeTool), intent.ResolvedExecutable);
            Assert.True(File.Exists(intent.ResolvedExecutable));
            Assert.Equal(PathClassification.InsideWorkspace, intent.WorkingDirectoryClass);
            Assert.Equal(TerminalOperationClass.Unknown, intent.OperationClass);
            Assert.Equal(TerminalLimits.DefaultTimeoutMs, intent.TimeoutMs);
            Assert.Equal(TerminalTimeoutClass.StandardWindow, intent.TimeoutClass);
            Assert.False(intent.NetworkIntent);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(toolsDirectory, recursive: true);
        }
    }

    [Fact]
    public void Preserves_argument_vector_without_shell_joining()
    {
        var workspace = CreateTemporaryRoot("ru-intent-argv-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var arguments = new[] { "-la", "a b", "--flag=value", "\"quoted\"" };
            var intent = resolver.ResolveRun(
                new CanonicalCommandRequest(Path.Combine(Environment.SystemDirectory, "cmd.exe"), arguments));

            Assert.Equal(arguments, intent.Arguments.ToArray());
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Defaults_anchor_to_workspace_root()
    {
        var workspace = CreateTemporaryRoot("ru-intent-defaults-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var intent = resolver.ResolveRun(new CanonicalCommandRequest(executable));

            Assert.Equal(resolver.CanonicalWorkspaceRoot, intent.CanonicalWorkingDirectory);
            Assert.Equal(TerminalLimits.DefaultTimeoutMs, intent.TimeoutMs);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Classifies_canonical_working_directory()
    {
        var parent = CreateTemporaryRoot("ru-intent-classify-");
        var workspace = Path.Combine(parent, "workspace");
        Directory.CreateDirectory(workspace);
        var outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(outside);
        var protectedDirectory = Path.Combine(workspace, "harness_key");
        Directory.CreateDirectory(protectedDirectory);
        var subDirectory = Path.Combine(workspace, "sub", "dir");
        Directory.CreateDirectory(subDirectory);
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");

            var inside = resolver.ResolveRun(new CanonicalCommandRequest(executable, WorkingDirectory: "sub/dir"));
            Assert.Equal(subDirectory, inside.CanonicalWorkingDirectory);
            Assert.Equal(PathClassification.InsideWorkspace, inside.WorkingDirectoryClass);

            var outsideIntent = resolver.ResolveRun(new CanonicalCommandRequest(executable, WorkingDirectory: outside));
            Assert.Equal(PathClassification.OutsideWorkspace, outsideIntent.WorkingDirectoryClass);

            var protectedIntent = resolver.ResolveRun(new CanonicalCommandRequest(executable, WorkingDirectory: "harness_key"));
            Assert.Equal(PathClassification.Protected, protectedIntent.WorkingDirectoryClass);
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    // The standard window now reaches the foreground hard maximum, so every foreground
    // timeout a call may carry classifies as the standard window.
    [Theory]
    [InlineData(120_000, TerminalTimeoutClass.StandardWindow)]
    [InlineData(900_000, TerminalTimeoutClass.StandardWindow)]
    [InlineData(900_001, TerminalTimeoutClass.StandardWindow)]
    [InlineData(1_200_000, TerminalTimeoutClass.StandardWindow)]
    [InlineData(1_800_000, TerminalTimeoutClass.StandardWindow)]
    public void Timeout_is_recorded_in_the_intent_and_classified_against_the_standard_window(
        int timeoutMs,
        TerminalTimeoutClass expectedClass)
    {
        var workspace = CreateTemporaryRoot("ru-intent-timeout-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var intent = resolver.ResolveRun(new CanonicalCommandRequest(executable, TimeoutMs: timeoutMs));

            Assert.Equal(timeoutMs, intent.TimeoutMs);
            Assert.Equal(expectedClass, intent.TimeoutClass);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Rejects_timeouts_over_the_absolute_thirty_minute_cap()
    {
        var workspace = CreateTemporaryRoot("ru-intent-cap-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var error = Assert.Throws<CommandIntentException>(() =>
                resolver.ResolveRun(new CanonicalCommandRequest(executable, TimeoutMs: 1_800_001)));
            Assert.Equal("timeout_exceeds_hard_max", error.Code);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Background_requests_accept_the_background_lifetime_cap()
    {
        var workspace = CreateTemporaryRoot("ru-intent-background-cap-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var request = new CanonicalCommandRequest(
                executable,
                TimeoutMs: 3_600_000,
                MaximumTimeoutMs: TerminalLimits.BackgroundMaxLifetimeMs);

            var run = resolver.ResolveRun(request);
            Assert.Equal(3_600_000, run.TimeoutMs);
            Assert.Equal(TerminalTimeoutClass.ApprovalRequired, run.TimeoutClass);

            var shell = resolver.ResolveShell(new CanonicalShellRequest(
                "Get-Date",
                TimeoutMs: 3_600_000,
                MaximumTimeoutMs: TerminalLimits.BackgroundMaxLifetimeMs));
            Assert.Equal(3_600_000, shell.TimeoutMs);

            var overBackgroundCap = Assert.Throws<CommandIntentException>(() =>
                resolver.ResolveRun(new CanonicalCommandRequest(
                    executable,
                    TimeoutMs: TerminalLimits.BackgroundMaxLifetimeMs + 1,
                    MaximumTimeoutMs: TerminalLimits.BackgroundMaxLifetimeMs)));
            Assert.Equal("timeout_exceeds_hard_max", overBackgroundCap.Code);

            // A caller cannot widen the process-wide ceiling through the cap field.
            var overGlobalCap = Assert.Throws<CommandIntentException>(() =>
                resolver.ResolveRun(new CanonicalCommandRequest(
                    executable,
                    TimeoutMs: TerminalLimits.BackgroundMaxLifetimeMs + 1,
                    MaximumTimeoutMs: int.MaxValue)));
            Assert.Equal("timeout_exceeds_hard_max", overGlobalCap.Code);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Rejects_invalid_executable_and_unbounded_argument_vectors()
    {
        var workspace = CreateTemporaryRoot("ru-intent-bounds-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);

            Assert.Equal("executable_invalid", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(""))).Code);
            Assert.Equal("executable_invalid", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest("   "))).Code);
            Assert.Equal("argument_nul_rejected", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(
                    Path.Combine(Environment.SystemDirectory, "where.exe"), ["ok\0bad"]))).Code);
            Assert.Equal("argv_too_long", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(
                    Path.Combine(Environment.SystemDirectory, "where.exe"),
                    Enumerable.Range(0, TerminalLimits.MaxArguments + 1).Select(i => $"a{i}").ToArray()))).Code);
            Assert.Equal("argument_too_long", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(
                    Path.Combine(Environment.SystemDirectory, "where.exe"),
                    [new string('a', TerminalLimits.MaxArgumentChars + 1)]))).Code);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Run_command_line_over_the_windows_limit_is_refused_before_an_intent_exists()
    {
        var workspace = CreateTemporaryRoot("ru-intent-line-limit-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "cmd.exe");

            // Each argument is inside MaxArgumentChars, but eight quoted lines together are
            // past what CreateProcessW accepts: 8 * 4,096 characters plus the executable.
            var arguments = Enumerable.Repeat(new string('a', TerminalLimits.MaxArgumentChars), 8).ToArray();
            var error = Assert.Throws<CommandIntentException>(() =>
                resolver.ResolveRun(new CanonicalCommandRequest(executable, arguments)));
            Assert.Equal("command_line_too_long", error.Code);

            // The check must not reject a normal command.
            var small = resolver.ResolveRun(new CanonicalCommandRequest(executable, ["/c", "echo", "ok"]));
            Assert.Equal(["/c", "echo", "ok"], small.Arguments.ToArray());
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    /// <summary>
    /// Windows launches a .cmd/.bat file through "%COMSPEC% /c" with the same command line, and
    /// cmd.exe refuses its own line past 8,191 characters even when the CreateProcess line is
    /// legal. Such a batch call is refused by the same named code here instead of being launched
    /// to fail opaquely inside cmd.
    /// </summary>
    [Theory]
    [InlineData(".cmd")]
    [InlineData(".bat")]
    public void A_batch_command_line_over_the_cmd_exe_limit_is_refused_by_name(string extension)
    {
        var workspace = CreateTemporaryRoot("ru-intent-batch-line-limit-");
        var toolsDirectory = CreateTemporaryRoot("ru-intent-batch-line-tools-");
        var batch = Path.Combine(toolsDirectory, "ru-runner" + extension);
        File.WriteAllText(batch, "@echo ok\r\n");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);

            // Two max-length arguments stay far inside the 30,000-character CreateProcess bound
            // but already build the 8,191-character line cmd.exe cannot accept.
            var arguments = new[]
            {
                new string('a', TerminalLimits.MaxArgumentChars),
                new string('a', TerminalLimits.MaxArgumentChars),
            };
            Assert.True(SuspendedProcess.MeasureCommandLine(batch, arguments) < TerminalLimits.MaxCommandLineChars);
            Assert.True(SuspendedProcess.MeasureCommandLine(batch, arguments) > TerminalLimits.MaxCmdCommandLineChars);

            var error = Assert.Throws<CommandIntentException>(() =>
                resolver.ResolveRun(new CanonicalCommandRequest(batch, arguments)));
            Assert.Equal("command_line_too_long", error.Code);

            // The check must not reject a normal batch launch.
            var small = resolver.ResolveRun(new CanonicalCommandRequest(batch, ["echo", "ok"]));
            Assert.Equal(Path.GetFullPath(batch), small.ResolvedExecutable);

            // The bound belongs to the batch launcher: a native image of the same line is legal.
            var executable = Path.Combine(toolsDirectory, "ru-runner.exe");
            File.WriteAllText(executable, "stub");
            var native = resolver.ResolveRun(new CanonicalCommandRequest(executable, arguments));
            Assert.Equal(Path.GetFullPath(executable), native.ResolvedExecutable);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(toolsDirectory, recursive: true);
        }
    }

    [Fact]
    public void Shell_command_line_over_the_windows_limit_is_refused_while_the_script_fits_its_bound()
    {
        var workspace = CreateTemporaryRoot("ru-intent-shell-line-limit-");
        var toolsDirectory = CreateTemporaryRoot("ru-intent-shell-line-limit-tools-");
        File.WriteAllText(Path.Combine(toolsDirectory, "powershell.exe"), "stub");
        try
        {
            var resolver = CreateResolver(workspace, [toolsDirectory]);

            // A quote is escaped as \" (two characters) inside the quoted Command argument,
            // so 15,001 quotes produce a command line past 30,000 while the script is far
            // below MaxScriptChars.
            var script = new string('"', 15_001);
            Assert.True(script.Length < TerminalLimits.MaxScriptChars);
            var error = Assert.Throws<CommandIntentException>(() =>
                resolver.ResolveShell(new CanonicalShellRequest(script)));
            Assert.Equal("command_line_too_long", error.Code);

            // The check must not reject a normal script.
            var small = resolver.ResolveShell(new CanonicalShellRequest("Get-Date"));
            Assert.Equal(
                ["-NoProfile", "-NonInteractive", "-Command", CommandIntentResolver.Utf8OutputPrelude + "Get-Date"],
                small.Arguments.ToArray());
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(toolsDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData("--interactive")]
    [InlineData("--password")]
    [InlineData("--daemon")]
    [InlineData("sudo")]
    [InlineData("a; b | c & d\nnext")]
    public void Argument_literals_are_not_interpreted_as_shell_or_global_flags(string argument)
    {
        var workspace = CreateTemporaryRoot("ru-intent-literal-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var intent = resolver.ResolveRun(new CanonicalCommandRequest(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), [argument]));
            Assert.Equal(argument, Assert.Single(intent.Arguments));
        }
        finally { Directory.Delete(workspace, recursive: true); }
    }

    [Fact]
    public void Shell_requests_require_explicit_powershell_runtimes()
    {
        var workspace = CreateTemporaryRoot("ru-intent-shell-");
        try
        {
            var resolver = CreateResolver(workspace, ["C:\\Windows\\System32"]);
            var powershellIntent = resolver.ResolveShell(new CanonicalShellRequest("Get-Date"));
            Assert.Contains("powershell", Path.GetFileName(powershellIntent.ResolvedExecutable), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["-NoProfile", "-NonInteractive", "-Command", CommandIntentResolver.Utf8OutputPrelude + "Get-Date"], powershellIntent.Arguments.ToArray());

            Assert.Equal("unsupported_shell_runtime", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveShell(new CanonicalShellRequest("dir", ShellRuntime: "cmd"))).Code);
            Assert.Equal("unsupported_shell_runtime", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveShell(new CanonicalShellRequest("dir", ShellRuntime: "git-bash"))).Code);
            Assert.Equal("unsupported_shell_runtime", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveShell(new CanonicalShellRequest("dir", ShellRuntime: "wsl"))).Code);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Shell_runtime_choice_is_bound_in_the_intent_hash()
    {
        var workspace = CreateTemporaryRoot("ru-intent-shell-bind-");
        try
        {
            var bin = Path.Combine(workspace, "bin");
            Directory.CreateDirectory(bin);
            File.WriteAllText(Path.Combine(bin, "powershell.exe"), "stub");
            File.WriteAllText(Path.Combine(bin, "pwsh.exe"), "stub");
            var resolver = CreateResolver(workspace, [bin]);

            var powershellIntent = resolver.ResolveShell(new CanonicalShellRequest("Get-Date"));
            var pwshIntent = resolver.ResolveShell(new CanonicalShellRequest("Get-Date", ShellRuntime: "pwsh"));

            Assert.NotEqual(powershellIntent.IntentHash, pwshIntent.IntentHash);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Invalid_or_non_directory_working_directories_fail_closed()
    {
        var workspace = CreateTemporaryRoot("ru-intent-cwd-invalid-");
        try
        {
            var resolver = CreateTemporaryRootResolver(workspace);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var filePath = Path.Combine(workspace, "not-a-dir.txt");
            File.WriteAllText(filePath, "x");

            Assert.Equal("working_directory_invalid", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(executable, WorkingDirectory: "not-a-dir.txt"))).Code);
            Assert.Equal("working_directory_invalid", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(executable, WorkingDirectory: "missing-dir/deeper"))).Code);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Absolute_executables_resolve_directly_and_missing_paths_fail_closed()
    {
        var workspace = CreateTemporaryRoot("ru-intent-abs-");
        var toolsDirectory = CreateTemporaryRoot("ru-intent-abs-tools-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var fakeTool = Path.Combine(toolsDirectory, "abs-tool.cmd");
            File.WriteAllText(fakeTool, "@echo ok\r\n");

            var direct = resolver.ResolveRun(new CanonicalCommandRequest(fakeTool));
            Assert.Equal(Path.GetFullPath(fakeTool), direct.ResolvedExecutable);

            var missing = Path.Combine(toolsDirectory, "missing-tool.exe");
            Assert.Equal("executable_not_found", Assert.Throws<CommandIntentException>(
                () => resolver.ResolveRun(new CanonicalCommandRequest(missing))).Code);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(toolsDirectory, recursive: true);
        }
    }

    [Fact]
    public void A_bare_name_resolved_from_a_user_directory_binds_the_actual_file()
    {
        var workspace = CreateTemporaryRoot("ru-intent-trust-");
        var untrusted = CreateTemporaryRoot("ru-intent-untrusted-");
        var fakeTool = Path.Combine(untrusted, "ru-fake-tool.cmd");
        File.WriteAllText(fakeTool, "@echo ok\r\n");
        try
        {
            var resolverDirectory = untrusted;
            var resolver = CreateResolver(workspace, [untrusted]);

            var intent = resolver.ResolveRun(new CanonicalCommandRequest("ru-fake-tool"));
            Assert.Equal(Path.GetFullPath(Path.Combine(resolverDirectory, "ru-fake-tool.cmd")), intent.ResolvedExecutable);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(untrusted, recursive: true);
        }
    }

    [Fact]
    public void Search_directory_can_be_a_toolchain_subdirectory()
    {
        var installRoot = CreateTemporaryRoot("ru-intent-install-");
        var workspace = CreateTemporaryRoot("ru-intent-trust-sub-");
        var binDirectory = Path.Combine(installRoot, "cmd");
        Directory.CreateDirectory(binDirectory);
        File.WriteAllText(Path.Combine(binDirectory, "ru-fake-tool.cmd"), "@echo ok\r\n");
        try
        {
            var resolver = CreateResolver(workspace, [binDirectory]);
            var intent = resolver.ResolveRun(new CanonicalCommandRequest("ru-fake-tool"));

            Assert.Equal(Path.GetFullPath(Path.Combine(binDirectory, "ru-fake-tool.cmd")), intent.ResolvedExecutable);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(installRoot, recursive: true);
        }
    }

    [Fact]
    public void Search_directory_resolves_without_an_install_location_allowlist()
    {
        var parent = CreateTemporaryRoot("ru-intent-prefix-");
        var trustedRoot = Path.Combine(parent, "trusted");
        var siblingRoot = Path.Combine(parent, "trusted-evil");
        var workspace = Path.Combine(parent, "workspace");
        Directory.CreateDirectory(trustedRoot);
        Directory.CreateDirectory(siblingRoot);
        Directory.CreateDirectory(workspace);
        File.WriteAllText(Path.Combine(siblingRoot, "ru-fake-tool.cmd"), "@echo ok\r\n");
        try
        {
            var resolverDirectory = siblingRoot;
            var resolver = CreateResolver(workspace, [siblingRoot]);

            var intent = resolver.ResolveRun(new CanonicalCommandRequest("ru-fake-tool"));
            Assert.Equal(Path.GetFullPath(Path.Combine(resolverDirectory, "ru-fake-tool.cmd")), intent.ResolvedExecutable);
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void Path_qualified_executable_binds_the_actual_file()
    {
        var workspace = CreateTemporaryRoot("ru-intent-qualified-");
        var untrusted = CreateTemporaryRoot("ru-intent-qualified-tools-");
        var executable = Path.Combine(untrusted, "ru-fake-tool.cmd");
        File.WriteAllText(executable, "@echo ok\r\n");
        try
        {
            var resolver = CreateResolver(workspace, [untrusted]);
            var request = new CanonicalCommandRequest(executable);

            var intent = resolver.ResolveRun(request);

            Assert.Equal(Path.GetFullPath(executable), intent.ResolvedExecutable);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
            Directory.Delete(untrusted, recursive: true);
        }
    }

    [Fact]
    public void Intent_hash_is_stable_and_binds_every_execution_identity_field()
    {
        var parent = CreateTemporaryRoot("ru-intent-hash-");
        var workspace = Path.Combine(parent, "workspace");
        Directory.CreateDirectory(workspace);
        var other = Path.Combine(parent, "other");
        Directory.CreateDirectory(other);
        var toolsDirectory = CreateTemporaryRoot("ru-intent-hash-tools-");
        try
        {
            var resolver = CreateResolver(workspace, [toolsDirectory]);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var baseline = resolver.ResolveRun(new CanonicalCommandRequest(executable, ["-q"], NetworkIntent: true));

            var same = resolver.ResolveRun(new CanonicalCommandRequest(executable, ["-q"], NetworkIntent: true));
            Assert.Equal(baseline.IntentHash, same.IntentHash);

            var differentArguments = resolver.ResolveRun(new CanonicalCommandRequest(executable, ["-r"], NetworkIntent: true));
            Assert.NotEqual(baseline.IntentHash, differentArguments.IntentHash);

            var differentTimeout = resolver.ResolveRun(new CanonicalCommandRequest(executable, ["-q"], TimeoutMs: 60_000));
            Assert.NotEqual(baseline.IntentHash, differentTimeout.IntentHash);

            var differentNetwork = resolver.ResolveRun(new CanonicalCommandRequest(executable, ["-q"]));
            Assert.NotEqual(baseline.IntentHash, differentNetwork.IntentHash);

            var differentExecutable = resolver.ResolveRun(
                new CanonicalCommandRequest(Path.Combine(Environment.SystemDirectory, "cmd.exe")));
            Assert.NotEqual(baseline.IntentHash, differentExecutable.IntentHash);

            var differentWorkingDirectory = resolver.ResolveRun(
                new CanonicalCommandRequest(executable, ["-q"], WorkingDirectory: other));
            Assert.NotEqual(baseline.IntentHash, differentWorkingDirectory.IntentHash);

            Assert.Equal(64, baseline.IntentHash.Length);
            Assert.True(baseline.IntentHash.All(char.IsAsciiHexDigit));

            var classified = baseline.Classified(TerminalOperationClass.ReadOnly);
            Assert.Equal(TerminalOperationClass.ReadOnly, classified.OperationClass);
            Assert.NotEqual(baseline.IntentHash, classified.IntentHash);
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
            Directory.Delete(toolsDirectory, recursive: true);
        }
    }

    [Fact]
    public void Intent_hash_preserves_argument_boundaries_when_arguments_contain_separator_characters()
    {
        var workspace = CreateTemporaryRoot("ru-intent-boundaries-");
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var executable = Path.Combine(Environment.SystemDirectory, "where.exe");
            var left = resolver.ResolveRun(
                new CanonicalCommandRequest(executable, ["alpha\u001fbeta", "gamma"]));
            var right = resolver.ResolveRun(
                new CanonicalCommandRequest(executable, ["alpha", "beta\u001fgamma"]));

            Assert.NotEqual(left.Arguments, right.Arguments);
            Assert.NotEqual(left.IntentHash, right.IntentHash);
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    [Fact]
    public void Resolved_executable_uses_final_file_identity_through_workspace_junction()
    {
        var parent = CreateTemporaryRoot("ru-intent-executable-link-");
        var workspace = Path.Combine(parent, "workspace");
        var outside = Path.Combine(parent, "outside");
        Directory.CreateDirectory(workspace);
        Directory.CreateDirectory(outside);
        var outsideTool = Path.Combine(outside, "tool.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), outsideTool);
        var link = Path.Combine(workspace, "bin");
        CreateJunction(link, outside);
        try
        {
            var resolver = CreateResolver(workspace, EmptySearchDirectories);
            var intent = resolver.ResolveRun(new CanonicalCommandRequest("bin/tool.exe", ["cmd.exe"]));

            Assert.Equal(Path.GetFullPath(outsideTool), intent.ResolvedExecutable, ignoreCase: true);
        }
        finally
        {
            new DirectoryInfo(link).Delete();
            Directory.Delete(parent, recursive: true);
        }
    }

    private static void CreateJunction(string junction, string target)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
            Arguments = $"/c mklink /J \"{junction}\" \"{target}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        Assert.True(process.WaitForExit(15_000));
        Assert.Equal(0, process.ExitCode);
    }

    [Theory]
    [InlineData("Get-ChildItem", true)]
    [InlineData("  using namespace System.Text\nGet-Date", false)]
    [InlineData("param($x)\n$x", false)]
    [InlineData("#Requires -Version 5\nGet-Date", false)]
    [InlineData("# note\nparam($x)\n$x", false)]
    [InlineData("<# header\n#>\r\n  using namespace System.Text\nGet-Date", false)]
    [InlineData("param (\n$x)\n$x", false)]
    [InlineData("# note\nGet-Date", true)]
    [InlineData("ParamTool.exe --version", true)]
    [InlineData("<# unterminated", true)]
    public void Shell_scripts_get_the_utf8_prelude_unless_a_leading_statement_forbids_it(string script, bool prefixed)
    {
        var resolved = CommandIntentResolver.WithUtf8Output(script);

        Assert.Equal(prefixed ? CommandIntentResolver.Utf8OutputPrelude + script : script, resolved);
    }

    private static CommandIntentResolver CreateTemporaryRootResolver(string workspace) =>
        new(workspace, ["C:\\Windows\\System32"]);
}
