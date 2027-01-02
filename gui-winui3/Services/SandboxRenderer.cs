using System.Collections.Concurrent;
using Microsoft.Web.WebView2.Core;

namespace RuApp.Services;

/// <summary>
/// Draws Mermaid diagrams, TeX and SVG as pictures (ADR 0057). One hidden WebView2
/// controller, owned by the main window and never shown, loads the vendored
/// page from <c>Assets/render</c>; the app shows the PNG it returns with native controls.
///
/// The web view is locked down: it may fetch only from its own virtual host, navigate
/// only to its own page, open no window, start no download and grant no permission.
/// Model and workspace text reaches it only as a JSON string in a web message, and its
/// reply is read as untrusted data (<see cref="SandboxRenderPolicy"/>). It is
/// presentation only: no tool, grant or Broker path runs through it. Any failure (no
/// WebView2 runtime, a timeout, a crashed page) returns null and the caller keeps
/// showing the source.
/// </summary>
public sealed class SandboxRenderer
{
    public static SandboxRenderer Shared { get; } = new();

    private static readonly TimeSpan IdleReleaseDelay = TimeSpan.FromMinutes(3);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<string>> _pending = new();
    private readonly SandboxPictureCache _cache = new(
        SandboxRenderPolicy.MaxCachedPictures, SandboxRenderPolicy.MaxCachedBytes);
    private readonly Timer _idleTimer;
    private CoreWebView2Controller? _controller;

    // Held as long as the controller. The event subscriptions live on these wrappers; when the
    // garbage collector took them, replies stopped arriving and the UI thread deadlocked inside
    // WebView2.
    private CoreWebView2? _core;
    private CoreWebView2Environment? _environment;
    private TaskCompletionSource<bool>? _ready;
    private long _nextId;
    private bool _unavailable;
    private bool _shutdown;

    private SandboxRenderer()
    {
        _idleTimer = new Timer(OnIdleTimerElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// Renders <paramref name="source"/> or returns null. A picture drawn before with the
    /// same source and style comes from the cache without touching the web view.
    /// </summary>
    public async Task<SandboxPicture?> RenderAsync(SandboxRenderKind kind, string source, SandboxRenderStyle style,
        CancellationToken cancellationToken = default)
    {
        if (_unavailable || _shutdown || !SandboxRenderPolicy.Accepts(kind, source)) return null;
        string key = SandboxRenderPolicy.CacheKey(kind, source, style);
        if (_cache.TryGet(key, out var cached)) return cached;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            if (_cache.TryGet(key, out cached)) return cached;
            if (!await EnsureReadyAsync().ConfigureAwait(true) || _controller is null) return null;

            long id = Interlocked.Increment(ref _nextId);
            var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = reply;
            try
            {
                _core!.PostWebMessageAsJson(SandboxRenderPolicy.Request(id, kind, source, style));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(SandboxRenderPolicy.RenderTimeout);
                string json = await reply.Task.WaitAsync(timeout.Token).ConfigureAwait(true);
                var picture = SandboxRenderPolicy.ReadResult(json, id);
                if (picture is not null) _cache.Remember(key, picture);
                else GuiDiagnosticWriter.AppendTraceLine($"[SandboxRenderer] {SandboxRenderPolicy.WireKind(kind)} not drawn: {SandboxRenderPolicy.ErrorCode(json)}");
                return picture;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // A page that stops answering is replaced; the next render loads a fresh one.
                GuiDiagnosticWriter.AppendTraceLine($"[SandboxRenderer] {SandboxRenderPolicy.WireKind(kind)} render timed out");
                Reset();
                return null;
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[SandboxRenderer] render failed: {error.GetType().Name}");
            Reset();
            return null;
        }
        finally
        {
            ScheduleIdleRelease();
            _gate.Release();
        }
    }

    private void ScheduleIdleRelease()
    {
        if (_shutdown || _controller is null) return;
        _idleTimer.Change(IdleReleaseDelay, Timeout.InfiniteTimeSpan);
    }

    private void OnIdleTimerElapsed(object? state)
    {
        if (_shutdown || _controller is null || !_pending.IsEmpty) return;
        if (MainWindow.Instance is { } window)
        {
            window.DispatcherQueue.TryEnqueue(() =>
            {
                if (_shutdown || _controller is null || !_pending.IsEmpty) return;
                Reset();
            });
        }
    }

    /// <summary>Closes the web view; called when the app closes.</summary>
    public void Shutdown()
    {
        _shutdown = true;
        _idleTimer.Dispose();
        Reset();
    }

    private async Task<bool> EnsureReadyAsync()
    {
        if (_ready is not null) return await _ready.Task.ConfigureAwait(true);
        if (MainWindow.Instance is not { } window) return false;
        _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            nint owner = WinRT.Interop.WindowNative.GetWindowHandle(window);
            // Its own profile: the renderer's browser switches never touch the terminal's
            // web view, and nothing it stores is shared with it.
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                browserExecutableFolder: null,
                userDataFolder: SandboxRenderPolicy.UserDataFolder(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
                options: new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = SandboxRenderPolicy.BrowserArguments });
            var controller = await environment.CreateCoreWebView2ControllerAsync(
                CoreWebView2ControllerWindowReference.CreateFromWindowHandle((ulong)owner));
            controller.IsVisible = false;
            var core = controller.CoreWebView2;
            Lock(core, environment);
            core.WebMessageReceived += OnWebMessageReceived;
            core.ProcessFailed += (_, _) => Reset();
            _controller = controller;
            _core = core;
            _environment = environment;
            core.Navigate(SandboxRenderPolicy.PageUrl);
            using var timeout = new CancellationTokenSource(SandboxRenderPolicy.LoadTimeout);
            return await _ready.Task.WaitAsync(timeout.Token).ConfigureAwait(true);
        }
        catch (Exception error)
        {
            // No WebView2 runtime, or the page never said it was ready: stay on source.
            GuiDiagnosticWriter.AppendTraceLine($"[SandboxRenderer] unavailable: {error.GetType().Name}");
            _unavailable = true;
            Reset();
            return false;
        }
    }

    private static void Lock(CoreWebView2 core, CoreWebView2Environment environment)
    {
        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsWebMessageEnabled = true;
        core.SetVirtualHostNameToFolderMapping(
            SandboxRenderPolicy.HostName,
            Path.Combine(AppContext.BaseDirectory, "Assets", "render"),
            CoreWebView2HostResourceAccessKind.DenyCors);
        // Everything but the renderer's own files is refused before it leaves the process.
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) =>
        {
            if (!SandboxRenderPolicy.MayLoad(args.Request.Uri))
            {
                args.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", string.Empty);
            }
        };
        core.NavigationStarting += (_, args) =>
        {
            if (!SandboxRenderPolicy.IsRendererPage(args.Uri)) args.Cancel = true;
        };
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!SandboxRenderPolicy.IsRendererPage(args.Source)) return;
        string json = args.WebMessageAsJson;
        if (SandboxRenderPolicy.IsReady(json))
        {
            _ready?.TrySetResult(true);
            return;
        }

        if (SandboxRenderPolicy.ResultId(json) is long id && _pending.TryGetValue(id, out var reply))
        {
            reply.TrySetResult(json);
        }
    }

    /// <summary>Drops the web view and fails waiting renders; the next render starts a fresh one.</summary>
    private void Reset()
    {
        var controller = _controller;
        _controller = null;
        _core = null;
        _environment = null;
        _ready?.TrySetResult(false);
        _ready = null;
        foreach (var reply in _pending.Values) reply.TrySetCanceled();
        _pending.Clear();
        if (controller is null) return;
        try
        {
            controller.Close();
        }
        catch (Exception error)
        {
            GuiDiagnosticWriter.AppendTraceLine($"[SandboxRenderer] close failed: {error.GetType().Name}");
        }
    }
}

/// <summary>
/// Bounded LRU cache of rendered pictures, kept free of WebView2 so the eviction rules
/// are directly testable. A picture is evicted once the count or the byte budget would
/// be exceeded, oldest first; a picture larger than the whole budget is simply not kept.
/// </summary>
internal sealed class SandboxPictureCache
{
    private readonly object _gate = new();
    private readonly int _maxPictures;
    private readonly long _maxBytes;
    private readonly LinkedList<(string Key, SandboxPicture Picture)> _order = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, SandboxPicture Picture)>> _index = new(StringComparer.Ordinal);
    private long _totalBytes;

    internal SandboxPictureCache(int maxPictures, long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPictures, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBytes, 1L);
        _maxPictures = maxPictures;
        _maxBytes = maxBytes;
    }

    internal int Count
    {
        get
        {
            lock (_gate) return _index.Count;
        }
    }

    internal long TotalBytes
    {
        get
        {
            lock (_gate) return _totalBytes;
        }
    }

    /// <summary>Reads a picture and marks it the most recently used; false when absent.</summary>
    internal bool TryGet(string key, out SandboxPicture? picture)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                picture = node.Value.Picture;
                return true;
            }
        }

        picture = null;
        return false;
    }

    internal void Remember(string key, SandboxPicture picture)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(picture);
        lock (_gate)
        {
            if (_index.ContainsKey(key)) return;
            var node = _order.AddFirst((key, picture));
            _index[key] = node;
            _totalBytes += picture.Png.LongLength;
            // A single picture larger than the budget evicts itself and leaves the cache empty.
            while ((_index.Count > _maxPictures || _totalBytes > _maxBytes) && _order.Last is { } last)
            {
                _order.RemoveLast();
                _index.Remove(last.Value.Key);
                _totalBytes -= last.Value.Picture.Png.LongLength;
            }
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _order.Clear();
            _index.Clear();
            _totalBytes = 0;
        }
    }
}
