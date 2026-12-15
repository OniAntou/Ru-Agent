using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuAgent.Cli.Images;

namespace RuAgent.Cli.Rpc;

/// <summary>
/// Images a client attaches by path: a file it names, or a clipboard image this bridge
/// saves to a temp PNG. Only paths and labels cross the RPC; the bytes are read here when
/// a run or steer is sent, with the CLI's own loader (type checked by content, resized to
/// the Host's bounds). Whether the run's model can view them is the Host's to say: a
/// text-only model still receives the run and is told it cannot see the images.
/// </summary>
public sealed partial class RpcDispatcher
{
    /// <summary>Clipboard screenshots this bridge saved, deleted once sent and at shutdown.</summary>
    private readonly ConcurrentDictionary<string, byte> _tempImages = new(StringComparer.OrdinalIgnoreCase);

    private async Task<JsonNode> ImagePasteAsync(CancellationToken ct)
    {
        // The read joins an STA thread for up to a few seconds; it must not hold the dispatcher.
        var clipboard = await Task.Run(CliClipboard.TryReadImagePath, ct).ConfigureAwait(false);
        if (clipboard.Path is not { } path)
            throw Refuse("clipboard_has_no_image", "clipboard_has_no_image: copy a screenshot or an image file first.");
        if (IsOurTemp(path)) _tempImages[path] = 0;
        return await DescribeImageAsync(path, Directory.GetCurrentDirectory(), ct).ConfigureAwait(false);
    }

    private async Task<JsonNode> ImageCheckAsync(RpcRequest request, CancellationToken ct)
    {
        var path = RequireString(request, "path", AgentCliParser.MaxFilePathLength);
        var workspace = OptionalString(request, "workspace", AgentCliParser.MaxWorkspacePathLength) ?? Directory.GetCurrentDirectory();
        return await DescribeImageAsync(path, workspace, ct).ConfigureAwait(false);
    }

    private static async Task<JsonNode> DescribeImageAsync(string path, string workspace, CancellationToken ct)
    {
        var (image, error) = await CliImageFiles.LoadAsync(path, workspace, ct).ConfigureAwait(false);
        if (image is null) throw ImageRefusal(error);
        return new JsonObject
        {
            ["path"] = CliImageFiles.ResolvePath(path, workspace),
            ["name"] = image.FileName,
            ["width"] = image.Width,
            ["height"] = image.Height,
            ["bytes"] = image.ByteSize,
        };
    }

    /// <summary>
    /// The data URLs for a request's <c>images</c> paths, at most the Host's image count. A path
    /// that does not load fails the request before anything is sent.
    /// </summary>
    private async Task<IReadOnlyList<string>?> LoadImagesAsync(RpcRequest request, string workspace, CancellationToken ct)
    {
        if (!request.Params.TryGetProperty("images", out var images) || images.ValueKind == JsonValueKind.Null) return null;
        if (images.ValueKind != JsonValueKind.Array || images.GetArrayLength() > CliImagePolicy.MaxImageCount)
            throw new RpcDispatchException(RpcProtocol.InvalidParams,
                $"invalid_params: images must be an array of at most {CliImagePolicy.MaxImageCount} paths.");
        var urls = new List<string>();
        foreach (var item in images.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 } path
                || path.Length > AgentCliParser.MaxFilePathLength)
                throw new RpcDispatchException(RpcProtocol.InvalidParams, "invalid_params: each image is a file path.");
            var (image, error) = await CliImageFiles.LoadAsync(path, workspace, ct).ConfigureAwait(false);
            if (image is null) throw ImageRefusal(error);
            urls.Add(image.ToDataUrl());
        }

        return urls.Count == 0 ? null : urls;
    }

    /// <summary>Deletes the clipboard screenshots a request carried, once it is sent.</summary>
    private void ForgetSentImages(RpcRequest request)
    {
        if (!request.Params.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Array) return;
        foreach (var item in images.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } path && _tempImages.TryRemove(path, out _))
                TryDelete(path);
    }

    /// <summary>At shutdown: screenshots pasted but never sent.</summary>
    internal void DeleteTempImages()
    {
        foreach (var path in _tempImages.Keys)
            if (_tempImages.TryRemove(path, out _)) TryDelete(path);
    }

    private static bool IsOurTemp(string path) =>
        Path.GetFileName(path).StartsWith("ru-img-", StringComparison.Ordinal)
        && string.Equals(Path.GetDirectoryName(path), Path.GetTempPath().TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception) { /* a temp file left behind is the OS's to clear */ }
    }

    /// <summary>The loader's <c>code: text</c> as a refusal; its text names only the user's own path.</summary>
    private static RpcDispatchException ImageRefusal(string? error)
    {
        var text = string.IsNullOrWhiteSpace(error) ? "invalid_image: the file could not be read as an image." : error;
        var colon = text.IndexOf(':');
        var code = colon > 0 && text[..colon].All(c => c is '_' or (>= 'a' and <= 'z')) ? text[..colon] : "invalid_image";
        return Refuse(code, text);
    }
}
