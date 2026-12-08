using System.Reflection;
using System.Text.Json;

namespace RuAgent.Updates;

public enum UpdateChannel { Stable, Preview }
public enum UpdateProduct { Desktop, Cli }

public sealed record InstalledRelease(string Product, string Version, string Architecture, int UpdateProtocol = 1)
{
    public const string MarkerName = "ru-install.json";
    public static string SoftwareVersion => typeof(InstalledRelease).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public UpdateProduct ProductKind => Product == "desktop" ? UpdateProduct.Desktop : UpdateProduct.Cli;

    public static InstalledRelease? Load(string directory)
    {
        var path = Path.Combine(directory, MarkerName);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 4096) throw new UpdateException("update_installation_invalid");
        InstalledRelease? marker;
        try { marker = JsonSerializer.Deserialize<InstalledRelease>(File.ReadAllText(path)); }
        catch (JsonException) { throw new UpdateException("update_installation_invalid"); }
        if (marker is null || marker.Product is not ("desktop" or "cli") || marker.Architecture != "win-x64"
            || marker.UpdateProtocol != 1 || ReleaseVersion.Parse(marker.Version) is null)
            throw new UpdateException("update_installation_invalid");
        return marker;
    }
}

public sealed class UpdateException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

/// <summary>Local maintenance preference, separate from provider settings and credentials.</summary>
public sealed class UpdatePreferences(string? root = null)
{
    public string DirectoryPath { get; } = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ru", "updates");
    /// <summary>
    /// The chosen channel. With no choice yet, an installed prerelease follows Preview:
    /// Stable would never offer it a newer prerelease.
    /// </summary>
    public UpdateChannel LoadChannel(string? installedVersion = null)
    {
        var path = Path.Combine(DirectoryPath, "channel.txt");
        if (!File.Exists(path))
            return ReleaseVersion.Parse(installedVersion)?.Prerelease is null ? UpdateChannel.Stable : UpdateChannel.Preview;
        if (new FileInfo(path).Length > 32) return UpdateChannel.Stable;
        return File.ReadAllText(path).Trim() == "preview" ? UpdateChannel.Preview : UpdateChannel.Stable;
    }
    public string? LoadLastResult()
    {
        var path = Path.Combine(DirectoryPath, "last-update.json");
        if (!File.Exists(path)) return null;
        try
        {
            if (new FileInfo(path).Length > 4096) return "Previous update status is unreadable.";
            using var document = JsonDocument.Parse(File.ReadAllText(path).TrimStart('\uFEFF'));
            var result = document.RootElement;
            if (result.GetProperty("status").GetString() == "installed")
            {
                var version = ReleaseVersion.Parse(result.GetProperty("version").GetString());
                return version is null ? "Previous update status is unreadable." : $"Last update installed Ru {version}.";
            }
            // Persisted error text never carries executable output into the UI: only a
            // known code is turned into words.
            var reason = result.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? UpdateFailures.Describe(error.GetString()) : null;
            return "The previous update failed. " + (reason ?? "Close other Ru windows and try again; the update log has details.");
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException)
        { return "Previous update status is unreadable."; }
    }
    /// <summary>
    /// Removes downloads left by earlier updates. A week keeps a failed install's log
    /// for diagnosis; what cannot be removed now is tried again another time.
    /// </summary>
    public void RemoveStaleDownloads(DateTime utcNow)
    {
        try
        {
            if (!Directory.Exists(DirectoryPath)) return;
            foreach (var directory in new DirectoryInfo(DirectoryPath).GetDirectories())
            {
                if (!Guid.TryParseExact(directory.Name, "N", out _)
                    || (directory.Attributes & FileAttributes.ReparsePoint) != 0
                    || utcNow - directory.LastWriteTimeUtc < TimeSpan.FromDays(7)) continue;
                try { directory.Delete(recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The release the user has already been notified about, so it is said once.</summary>
    public string? LoadNotifiedVersion()
    {
        try
        {
            var path = Path.Combine(DirectoryPath, "notified.txt");
            return File.Exists(path) && new FileInfo(path).Length <= 128 ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public void SaveNotifiedVersion(string version)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(Path.Combine(DirectoryPath, "notified.txt"), version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void SaveChannel(UpdateChannel channel)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = Path.Combine(DirectoryPath, "channel.txt");
        var temporary = path + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(temporary, channel == UpdateChannel.Preview ? "preview" : "stable");
        File.Move(temporary, path, overwrite: true);
    }
}
