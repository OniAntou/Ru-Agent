using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace RuBackend.Harness.Plugins;

/// <summary>A runtime install that failed, with a bounded named code the client can show.</summary>
public sealed class PluginRuntimeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public enum PluginRuntimeState
{
    /// <summary>Nothing is installed for this pin.</summary>
    Missing,
    /// <summary>The folder and its receipt are there and the files still have their recorded sizes.</summary>
    Ready,
    /// <summary>A folder exists but its receipt or files do not match.</summary>
    Damaged,
}

/// <summary>
/// Fetches, checks and unpacks one pinned runtime (ADR 0044 amendment). It runs only when the user
/// approved the plugin that names the runtime and then turned it on, never from a model call. The archive
/// must match the pinned size and SHA-256, every executable must carry the pinned publisher's Authenticode
/// signature, the unpack refuses anything but plain files inside the folder, and a receipt of every file's
/// hash lets Ru confirm before each use that nothing was swapped. Redirects are followed only to named
/// GitHub hosts over https.
/// </summary>
public sealed class PluginRuntimeInstaller
{
    public const string ReceiptFileName = ".ru-runtime.json";
    public const int MaxFiles = 256;
    private const int MaxRedirects = 5;
    private static readonly ConcurrentDictionary<string, string> VerifiedSnapshots = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new(StringComparer.OrdinalIgnoreCase);

    private readonly HttpClient _http;
    private readonly string? _localApplicationDataRoot;
    private readonly Func<string, string, bool> _signedBy;

    /// <param name="http">A client whose handler does not follow redirects itself.</param>
    /// <param name="signedBy">Test seam for the Authenticode check; defaults to <see cref="AuthenticodeVerifier"/>.</param>
    public PluginRuntimeInstaller(HttpClient http, string? localApplicationDataRoot = null, Func<string, string, bool>? signedBy = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _localApplicationDataRoot = localApplicationDataRoot;
        _signedBy = signedBy ?? AuthenticodeVerifier.IsSignedBy;
    }

    /// <summary>The cheap check shown in the plugin list: receipt present and every file at its recorded size.</summary>
    public static PluginRuntimeState State(PluginRuntimePin pin, string? localApplicationDataRoot = null)
    {
        var directory = PluginRuntimes.Directory(pin, localApplicationDataRoot);
        if (!Directory.Exists(directory)) return PluginRuntimeState.Missing;
        var receipt = ReadReceipt(directory);
        if (receipt is null || receipt.Sha256 != pin.Sha256 || receipt.Files.Count == 0) return PluginRuntimeState.Damaged;
        foreach (var entry in receipt.Files)
        {
            var file = new FileInfo(Path.Combine(directory, entry.Path));
            if (!file.Exists || file.Length != entry.Bytes) return PluginRuntimeState.Damaged;
        }

        return PluginRuntimeState.Ready;
    }

    /// <summary>
    /// The full check before a server may start: every file hashed against the receipt. A file set that has
    /// not changed (names, sizes, write times) since it last passed in this process is not hashed again.
    /// </summary>
    public static bool Verify(PluginRuntimePin pin, string? localApplicationDataRoot = null)
    {
        if (State(pin, localApplicationDataRoot) != PluginRuntimeState.Ready) return false;
        var directory = PluginRuntimes.Directory(pin, localApplicationDataRoot);
        var receipt = ReadReceipt(directory)!;
        var snapshot = string.Join('|', receipt.Files.Select(entry =>
        {
            var info = new FileInfo(Path.Combine(directory, entry.Path));
            return $"{entry.Path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }));
        if (VerifiedSnapshots.TryGetValue(directory, out var known) && known == snapshot) return true;
        foreach (var entry in receipt.Files)
        {
            if (HashFile(Path.Combine(directory, entry.Path)) != entry.Sha256) return false;
        }

        VerifiedSnapshots[directory] = snapshot;
        return true;
    }

    /// <summary>Downloads and installs the runtime unless it is already installed and intact.</summary>
    public async Task EnsureAsync(PluginRuntimePin pin, CancellationToken cancellationToken)
    {
        var directory = PluginRuntimes.Directory(pin, _localApplicationDataRoot);
        var gate = Locks.GetOrAdd(directory, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Verify(pin, _localApplicationDataRoot)) return;
            var root = PluginRuntimes.Root(_localApplicationDataRoot);
            Directory.CreateDirectory(root);
            if (new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new PluginRuntimeException("runtime_root_is_link", "Ru's runtimes folder is a link; Ru will not use it.");
            var stage = Path.Combine(root, ".stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                var archive = Path.Combine(stage, "package.zip");
                await DownloadAsync(pin, archive, cancellationToken).ConfigureAwait(false);
                var unpacked = Path.Combine(stage, "unpacked");
                Extract(pin, archive, unpacked, cancellationToken);
                CheckExecutables(pin, unpacked);
                File.WriteAllBytes(Path.Combine(unpacked, ReceiptFileName), JsonSerializer.SerializeToUtf8Bytes(BuildReceipt(pin, unpacked)));

                var runtimeFolder = Path.GetDirectoryName(directory)!;
                Directory.CreateDirectory(runtimeFolder);
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                Directory.Move(unpacked, directory);
                VerifiedSnapshots.TryRemove(directory, out _);
                Prune(runtimeFolder, keep: pin.Slug);
            }
            finally
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* the stage folder is dot-prefixed scratch */ }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task DownloadAsync(PluginRuntimePin pin, string destination, CancellationToken cancellationToken)
    {
        var uri = pin.Url;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            RequireAllowed(uri);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException error)
            {
                throw new PluginRuntimeException("runtime_download_failed", "Ru could not reach the download server: " + error.Message);
            }

            using (response)
            {
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } next)
                {
                    uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                    throw new PluginRuntimeException("runtime_download_failed", $"The download server answered {(int)response.StatusCode}.");
                if (response.Content.Headers.ContentLength is { } length && length != pin.Bytes)
                    throw new PluginRuntimeException("runtime_size_mismatch", "The download is not the size Ru expects, so it was not kept.");

                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long total = 0;
                await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        total += read;
                        if (total > pin.Bytes)
                            throw new PluginRuntimeException("runtime_size_mismatch", "The download is larger than Ru expects, so it was stopped.");
                        hasher.AppendData(buffer, 0, read);
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                }

                if (total != pin.Bytes || !string.Equals(Convert.ToHexString(hasher.GetHashAndReset()), pin.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new PluginRuntimeException("runtime_hash_mismatch", "The download does not match the SHA-256 Ru pinned, so it was not kept.");
                return;
            }
        }

        throw new PluginRuntimeException("runtime_download_failed", "The download redirected too many times.");
    }

    private static void RequireAllowed(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || !PluginRuntimes.AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            throw new PluginRuntimeException("runtime_host_refused", $"Ru will not download a runtime from {uri.Host}.");
    }

    /// <summary>Unpacks plain files only, under one folder, within the pinned size and file count.</summary>
    private static void Extract(PluginRuntimePin pin, string archivePath, string destination, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destination);
        var destinationRoot = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(archivePath);
        var files = zip.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToList();
        if (files.Count == 0 || files.Count > MaxFiles)
            throw new PluginRuntimeException("runtime_archive_unsafe", "The archive holds no files or too many.");

        // Release zips hold one top folder; drop it so the program sits directly in the runtime folder.
        var firstSegments = files.Select(entry => entry.FullName.Split('/')[0]).Distinct(StringComparer.Ordinal).ToList();
        var strip = firstSegments.Count == 1 && files.All(entry => entry.FullName.Contains('/'));
        long unpacked = 0;
        foreach (var entry in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = strip ? entry.FullName[(entry.FullName.IndexOf('/') + 1)..] : entry.FullName;
            if (relative.Length == 0 || relative.Contains('\\') || relative.Contains(':')
                || relative.StartsWith('/') || relative.Split('/').Any(part => part is "" or "." or ".."))
                throw new PluginRuntimeException("runtime_archive_unsafe", "The archive holds a path Ru will not unpack.");
            if (relative.Equals(ReceiptFileName, StringComparison.OrdinalIgnoreCase))
                throw new PluginRuntimeException("runtime_archive_unsafe", "The archive holds a file Ru reserves.");
            var target = Path.GetFullPath(Path.Combine(destination, relative));
            if (!target.StartsWith(destinationRoot, StringComparison.OrdinalIgnoreCase))
                throw new PluginRuntimeException("runtime_archive_unsafe", "The archive holds a path that leaves its folder.");

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                unpacked += read;
                if (unpacked > pin.MaxUnpackedBytes)
                    throw new PluginRuntimeException("runtime_archive_unsafe", "The archive unpacks to more than Ru allows.");
                output.Write(buffer, 0, read);
            }
        }
    }

    private void CheckExecutables(PluginRuntimePin pin, string unpacked)
    {
        if (!File.Exists(Path.Combine(unpacked, pin.ExecutableName)))
            throw new PluginRuntimeException("runtime_archive_unsafe", $"The archive has no {pin.ExecutableName}.");
        // A publisher that does not code-sign is vouched for by the SHA-256 pin alone.
        if (pin.SignerName is null) return;
        foreach (var executable in Directory.EnumerateFiles(unpacked, "*.exe", SearchOption.AllDirectories))
        {
            if (!_signedBy(executable, pin.SignerName))
                throw new PluginRuntimeException("runtime_signature_invalid",
                    $"{Path.GetFileName(executable)} is not signed by {pin.SignerName}, so the runtime was not kept.");
        }
    }

    private static Receipt BuildReceipt(PluginRuntimePin pin, string unpacked)
    {
        var files = Directory.EnumerateFiles(unpacked, "*", SearchOption.AllDirectories)
            .Select(path => new ReceiptFile(
                Path.GetRelativePath(unpacked, path).Replace('\\', '/'),
                new FileInfo(path).Length,
                HashFile(path)))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToList();
        return new Receipt(pin.Name, pin.Version, pin.Architecture.ToString(), pin.Sha256, files);
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static Receipt? ReadReceipt(string directory)
    {
        try
        {
            var path = Path.Combine(directory, ReceiptFileName);
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 1024 * 1024) return null;
            var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllBytes(path));
            // A receipt may only name plain relative paths inside its own folder.
            return receipt is not null && receipt.Files.All(entry =>
                entry.Path.Length > 0 && !Path.IsPathRooted(entry.Path) && !entry.Path.Contains("..", StringComparison.Ordinal)) ? receipt : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Removes other builds of the same runtime once the new one is in place.</summary>
    private static void Prune(string runtimeFolder, string keep)
    {
        foreach (var other in new DirectoryInfo(runtimeFolder).EnumerateDirectories().Where(folder => folder.Name != keep))
        {
            try { other.Delete(recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* an old build in use is left for next time */ }
        }
    }

    private sealed record Receipt(string Name, string Version, string Architecture, string Sha256, List<ReceiptFile> Files);

    private sealed record ReceiptFile(string Path, long Bytes, string Sha256);
}
