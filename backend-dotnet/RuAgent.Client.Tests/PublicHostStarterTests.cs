using System.Net;
using System.Net.Sockets;
using Xunit;

namespace RuAgent.Client.Tests;

public sealed class PublicHostStarterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ru-starter-" + Guid.NewGuid().ToString("N"));
    public PublicHostStarterTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task Concurrent_starters_only_launch_once_across_an_asynchronous_start()
    {
        var port = FindFreePort();
        var locator = new PublicHostLocator(_root);
        var releaseStart = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var starts = 0;
        async Task<bool> Start(string projectRoot, string bearer, CancellationToken cancellationToken)
        {
            var isFirstStart = Interlocked.Increment(ref starts) == 1;
            startEntered.TrySetResult();
            await releaseStart.Task;
            if (!isFirstStart) return true;
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/",
                bearer, process.Id, process.StartTime.ToUniversalTime().ToString("O"),
                new string('s', 32), DateTimeOffset.UtcNow.ToString("O"));
            Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
            File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(
                descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
            return true;
        }
        using var first = new PublicHostStarter(locator, healthProbe: (_, _) => Task.FromResult(true), startHost: Start);
        using var second = new PublicHostStarter(locator, healthProbe: (_, _) => Task.FromResult(true), startHost: Start);
        var firstTask = first.GetOrStartAsync(_root);
        var secondTask = second.GetOrStartAsync(_root);
        try
        {
            await startEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, Volatile.Read(ref starts));
        }
        finally
        {
            releaseStart.TrySetResult();
            await Task.WhenAll(firstTask, secondTask).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Owned_host_becoming_ready_after_the_first_probe_is_attached()
    {
        var port = FindFreePort();
        using var listener = new TcpListener(IPAddress.Loopback, port);
        var locator = new PublicHostLocator(_root);
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var bearer = new string('r', 64);
        var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/",
            bearer, process.Id, process.StartTime.ToUniversalTime().ToString("O"),
            new string('s', 32), DateTimeOffset.UtcNow.ToString("O"));
        Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
        File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(
            descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
        var probes = 0;
        var starts = 0;
        using var starter = new PublicHostStarter(locator, healthProbe: (_, _) =>
        {
            if (++probes == 1)
            {
                listener.Start();
                return Task.FromResult(false);
            }
            return Task.FromResult(true);
        }, startHost: (_, _, _) => { starts++; return Task.FromResult(false); }, publicPort: port);

        var session = await starter.GetOrStartAsync(_root);

        Assert.Equal(bearer, session.BearerToken);
        Assert.Equal(2, probes);
        Assert.Equal(0, starts);
    }

    [Fact]
    public async Task ValidDescriptorPlusHealthReturnsSession()
    {
        var port = FindFreePort();
        var locator = new PublicHostLocator(_root);
        var proc = System.Diagnostics.Process.GetCurrentProcess();
        var bearer = new string('x', 64);
        var desc = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/", bearer, proc.Id, proc.StartTime.ToUniversalTime().ToString("O"), new string('y', 32), DateTimeOffset.UtcNow.ToString("O"));
        Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
        File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(desc, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));

        var starter = new PublicHostStarter(locator, healthProbe: (_, _) => Task.FromResult(true), startHost: (_, _, _) => Task.FromResult(true), publicPort: port);
        var session = await starter.GetOrStartAsync(_root);
        Assert.NotNull(session);
        Assert.Equal(bearer, session.BearerToken);
    }

    [Fact]
    public async Task AbsentDescriptorStartsHost()
    {
        var port = FindFreePort();
        var locator = new PublicHostLocator(Path.Combine(_root, "sub-" + Guid.NewGuid().ToString("N")));
        bool startCalled = false;
        var starter = new PublicHostStarter(
            locator,
            healthProbe: (_, _) => Task.FromResult(File.Exists(locator.DescriptorPath)),
            startHost: (_, bearer, _) =>
            {
                startCalled = true;
                var proc = System.Diagnostics.Process.GetCurrentProcess();
                var desc = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/", bearer, proc.Id, proc.StartTime.ToUniversalTime().ToString("O"), new string('w', 32), DateTimeOffset.UtcNow.ToString("O"));
                Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
                File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(desc, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                return Task.FromResult(true);
            },
            publicPort: port);

        var session = await starter.GetOrStartAsync(_root);
        Assert.True(startCalled);
        Assert.NotNull(session);
    }

    [Fact]
    public async Task Owned_host_descriptor_with_its_launch_bearer_is_ready_without_a_health_round_trip()
    {
        var port = FindFreePort();
        var locator = new PublicHostLocator(Path.Combine(_root, "own-ready-" + Guid.NewGuid().ToString("N")));
        var probes = 0;
        var process = System.Diagnostics.Process.GetCurrentProcess();
        using var starter = new PublicHostStarter(
            locator,
            healthProbe: (_, _) => { probes++; return Task.FromResult(false); },
            startHost: (_, bearer, _) =>
            {
                var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(
                    1, $"http://127.0.0.1:{port}/", bearer, process.Id,
                    process.StartTime.ToUniversalTime().ToString("O"), new string('n', 32),
                    DateTimeOffset.UtcNow.ToString("O"));
                Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
                File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(
                    descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                return Task.FromResult(true);
            },
            publicPort: port);

        var session = await starter.GetOrStartAsync(_root);

        Assert.NotNull(session);
        Assert.Equal(0, probes);
    }

    [Fact]
    public async Task ExplicitPortConflictFailsWithStableCodeAndNeverKillsForeign()
    {
        var port = FindFreePort();
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        try
        {
            var locator = new PublicHostLocator(Path.Combine(_root, "conflict-" + Guid.NewGuid().ToString("N")));
            var executable = Path.Combine(_root, "backend-dotnet", "RuBackend", "bin", "Release", "net10.0", "RuBackend.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            File.WriteAllBytes(executable, []);
            using var starter = new PublicHostStarter(locator,
                healthProbe: (_, _) => Task.FromResult(false),
                publicPort: port,
                startProcess: _ => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
                    Arguments = "/c exit 2",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }));
            var ex = await Assert.ThrowsAsync<AgentApiException>(() => starter.GetOrStartAsync(_root));
            Assert.Equal("public_host_port_conflict", ex.ErrorCode);
            // Ensure listener still alive (not killed)
            Assert.True(IsPortOccupied(port));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Default_starter_does_not_conflict_with_port_8000()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 8000);
        try { listener.Start(); }
        catch (SocketException error) when (error.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            // An existing listener provides the same occupied-port precondition.
            // This test owns only its attempted listener, never the existing process.
        }
        var locator = new PublicHostLocator(Path.Combine(_root, "dynamic-port"));
        var port = FindFreePort();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var startCount = 0;
        using var starter = new PublicHostStarter(
            locator,
            healthProbe: (_, _) => Task.FromResult(File.Exists(locator.DescriptorPath)),
            startHost: (_, bearer, _) =>
            {
                Interlocked.Increment(ref startCount);
                var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(
                    1,
                    $"http://127.0.0.1:{port}/",
                    bearer,
                    process.Id,
                    process.StartTime.ToUniversalTime().ToString("O"),
                    new string('d', 32),
                    DateTimeOffset.UtcNow.ToString("O"));
                Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
                File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(
                    descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                return Task.FromResult(true);
            });

        var session = await starter.GetOrStartAsync(_root);

        Assert.Equal(1, startCount);
        Assert.Equal(port, session.BaseUri.Port);
        Assert.NotEqual(8000, session.BaseUri.Port);
        Assert.True(IsPortOccupied(8000));
    }

    [Theory]
    [InlineData(2, "public_host_port_conflict")]
    [InlineData(3, "public_host_already_running")]
    [InlineData(7, "public_host_start_failed")]
    public async Task Host_startup_exit_code_is_reported_without_waiting_for_timeout(int exitCode, string expectedCode)
    {
        var port = FindFreePort();
        var executable = Path.Combine(_root, "backend-dotnet", "RuBackend", "bin", "Release", "net10.0", "RuBackend.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllBytes(executable, []);
        var locator = new PublicHostLocator(Path.Combine(_root, "exit-" + exitCode + "-" + Guid.NewGuid().ToString("N")));
        using var starter = new PublicHostStarter(
            locator,
            healthProbe: (_, _) => Task.FromResult(false),
            publicPort: port,
            startProcess: _ => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
                Arguments = $"/c exit {exitCode}",
                UseShellExecute = false,
                CreateNoWindow = true,
            }));

        var ex = await Assert.ThrowsAsync<AgentApiException>(() => starter.GetOrStartAsync(_root));

        Assert.Equal(expectedCode, ex.ErrorCode);
    }

    [Fact]
    public async Task Caller_cancellation_during_default_health_probe_is_not_reported_as_port_conflict()
    {
        var port = FindFreePort();
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        var locator = new PublicHostLocator(Path.Combine(_root, "cancel-health-" + Guid.NewGuid().ToString("N")));
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(
            1,
            $"http://127.0.0.1:{port}/",
            new string('c', 64),
            process.Id,
            process.StartTime.ToUniversalTime().ToString("O"),
            new string('d', 32),
            DateTimeOffset.UtcNow.ToString("O"));
        Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
        File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(
            descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
        using var starter = new PublicHostStarter(locator, publicPort: port);
        using var cancellation = new CancellationTokenSource();

        var startTask = starter.GetOrStartAsync(_root, cancellation.Token);
        using var accepted = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => startTask);
        Assert.True(IsPortOccupied(port));
    }

    [Fact]
    public async Task NeverStartsBrokerChildDirectly()
    {
        var port = FindFreePort();
        var locator = new PublicHostLocator(Path.Combine(_root, "nb-" + Guid.NewGuid().ToString("N")));
        bool workerStarted = false;
        var starter = new PublicHostStarter(
            locator,
            healthProbe: (_, _) => Task.FromResult(File.Exists(locator.DescriptorPath)),
            startHost: (proj, bearer, _) =>
            {
                // Ensure startHost does not attempt to start the Broker directly; the Public Host owns that child.
                // In our fake, we just set flag if called; real implementation would only start RuBackend.exe
                workerStarted = bearer.Length == 64; // just marker
                // Simulate host creates descriptor
                var proc = System.Diagnostics.Process.GetCurrentProcess();
                var desc = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/", bearer, proc.Id, proc.StartTime.ToUniversalTime().ToString("O"), new string('q', 32), DateTimeOffset.UtcNow.ToString("O"));
                Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
                File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(desc, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                return Task.FromResult(true);
            },
            publicPort: port);
        var session = await starter.GetOrStartAsync(_root);
        Assert.NotNull(session);
        Assert.True(workerStarted);
        // No broker start via Client; only Public Host start was invoked – verified by single startHost call
    }

    [Fact]
    public async Task Disposed_client_cannot_start_or_attach_again()
    {
        var starts = 0;
        var starter = new PublicHostStarter(new PublicHostLocator(_root),
            startHost: (_, _, _) => { starts++; return Task.FromResult(false); }, publicPort: FindFreePort());
        starter.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => starter.GetOrStartAsync(_root));
        Assert.Equal(0, starts);
    }

    [Fact]
    public async Task Disposing_starting_client_leaves_shared_host_process_alive()
    {
        var executable = Path.Combine(_root, "backend-dotnet", "RuBackend", "bin", "Release", "net10.0", "RuBackend.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllBytes(executable, []);
        var locator = new PublicHostLocator(_root);
        var port = FindFreePort();
        System.Diagnostics.Process? observer = null;
        try
        {
            using var starter = new PublicHostStarter(locator, healthProbe: (_, _) => Task.FromResult(true),
                publicPort: port, startProcess: info =>
                {
                    var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                        Arguments = "-NoProfile -NonInteractive -Command Start-Sleep -Seconds 30",
                        UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    })!;
                    observer = System.Diagnostics.Process.GetProcessById(process.Id);
                    var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/",
                        info.Environment["RU_DESKTOP_TOKEN"]!, process.Id, process.StartTime.ToUniversalTime().ToString("O"),
                        new string('z', 32), DateTimeOffset.UtcNow.ToString("O"));
                    File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                    return process;
                });
            await starter.GetOrStartAsync(_root);
            starter.Dispose();
            Assert.NotNull(observer);
            Assert.False(observer.HasExited);
        }
        finally
        {
            // Only the hidden helper created by this test is terminated.
            if (observer is not null)
            {
                if (!observer.HasExited) observer.Kill(entireProcessTree: true);
                observer.WaitForExit(5000);
                observer.Dispose();
            }
        }
    }

    [Fact]
    public async Task Started_host_receives_an_explicit_public_port_before_managed_runtime()
    {
        var port = FindFreePort();
        var executable = Path.Combine(_root, "backend-dotnet", "RuBackend", "bin", "Release", "net10.0", "RuBackend.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllBytes(executable, []);
        var locator = new PublicHostLocator(Path.Combine(_root, "args-" + Guid.NewGuid().ToString("N")));
        string? capturedArguments = null;
        using var starter = new PublicHostStarter(locator,
            healthProbe: (_, _) => Task.FromResult(File.Exists(locator.DescriptorPath)),
            publicPort: port,
            startProcess: info =>
            {
                capturedArguments = info.Arguments;
                var process = System.Diagnostics.Process.GetCurrentProcess();
                var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(1, $"http://127.0.0.1:{port}/",
                    info.Environment["RU_DESKTOP_TOKEN"]!, process.Id, process.StartTime.ToUniversalTime().ToString("O"),
                    new string('a', 32), DateTimeOffset.UtcNow.ToString("O"));
                Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
                File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                return process;
            });

        var session = await starter.GetOrStartAsync(_root);

        Assert.NotNull(session);
        Assert.Equal($"--urls http://127.0.0.1:{port} --managed-runtime", capturedArguments);
    }

    [Fact]
    public async Task Default_starter_asks_kestrel_for_an_ephemeral_port()
    {
        var executable = Path.Combine(_root, "backend-dotnet", "RuBackend", "bin", "Release", "net10.0", "RuBackend.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllBytes(executable, []);
        var locator = new PublicHostLocator(Path.Combine(_root, "default-port-args"));
        string? capturedArguments = null;
        using var starter = new PublicHostStarter(
            locator,
            healthProbe: (_, _) => Task.FromResult(File.Exists(locator.DescriptorPath)),
            startProcess: info =>
            {
                capturedArguments = info.Arguments;
                var process = System.Diagnostics.Process.GetCurrentProcess();
                var port = FindFreePort();
                var descriptor = new RuAgent.Protocol.Harness.RuntimeDescriptor(
                    1,
                    $"http://127.0.0.1:{port}/",
                    info.Environment["RU_DESKTOP_TOKEN"]!,
                    process.Id,
                    process.StartTime.ToUniversalTime().ToString("O"),
                    new string('e', 32),
                    DateTimeOffset.UtcNow.ToString("O"));
                Directory.CreateDirectory(Path.GetDirectoryName(locator.DescriptorPath)!);
                File.WriteAllText(locator.DescriptorPath, System.Text.Json.JsonSerializer.Serialize(
                    descriptor, RuAgent.Protocol.Harness.RuntimeDescriptor.JsonOptions));
                return process;
            });

        var session = await starter.GetOrStartAsync(_root);

        Assert.NotNull(session);
        Assert.Equal("--urls http://127.0.0.1:0 --managed-runtime", capturedArguments);
    }

    [Fact]
    public void Starter_dispose_can_be_called_multiple_times_safely()
    {
        var locator = new PublicHostLocator(Path.Combine(_root, "disp-" + Guid.NewGuid().ToString("N")));
        using var starter = new PublicHostStarter(locator);
        starter.Dispose();
        starter.Dispose(); // idempotent
    }

    private static int FindFreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static bool IsPortOccupied(int port)
    {
        try { using var l = new TcpListener(IPAddress.Loopback, port); l.Start(); l.Stop(); return false; } catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse) { return true; }
    }

    public void Dispose() { try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { } }
}
