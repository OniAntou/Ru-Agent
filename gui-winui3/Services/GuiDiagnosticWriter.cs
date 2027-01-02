using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace RuApp.Services;

/// <summary>
/// Bounded, privacy-safe diagnostic writer for the desktop process.
/// Enqueueing never serializes exception text and never performs file I/O.
/// </summary>
public sealed class GuiDiagnosticWriter : IDisposable
{
    private const int MaxBatchSize = 64;
    private readonly object _gate = new();
    private readonly Queue<GuiDiagnosticEvent> _queue = new();
    private readonly int _capacity;
    private readonly AutoResetEvent _signal = new(false);
    private readonly ManualResetEventSlim _drained = new(true);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private bool _closed;
    private int _droppedCount;
    private int _writeFailureCount;

    public GuiDiagnosticWriter(string? logRoot = null, int capacity = 256)
    {
        _capacity = Math.Max(1, capacity);
        LogRoot = ResolveLogRoot(logRoot);
        _worker = Task.Factory.StartNew(
            WorkerLoop,
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    public string LogRoot { get; }

    public int DroppedCount
    {
        get
        {
            lock (_gate)
            {
                return _droppedCount;
            }
        }
    }

    public int WriteFailureCount
    {
        get
        {
            lock (_gate)
            {
                return _writeFailureCount;
            }
        }
    }

    public bool TryEnqueueCrash(Exception? exception)
    {
        var diagnosticEvent = new GuiDiagnosticEvent(
            EventId: $"evt_{Guid.NewGuid():N}",
            Timestamp: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
            Iso: DateTimeOffset.UtcNow.ToString("O"),
            Level: "critical",
            Component: "gui",
            EventCode: "gui_crash",
            Status: "failed",
            ErrorCode: "gui_exception",
            ExceptionKind: ClassifyException(exception));

        return TryEnqueueEvent(diagnosticEvent);
    }

    public bool TryEnqueueApiError(string method, string errorType, int? statusCode = null)
    {
        if (string.IsNullOrWhiteSpace(method) || method.Length > 128)
        {
            throw new ArgumentException("API diagnostic method must be 1-128 characters.", nameof(method));
        }

        string safeType = string.IsNullOrWhiteSpace(errorType) || errorType.Length > 64
            ? "unknown"
            : errorType.Trim();
        string code = statusCode.HasValue
            ? $"api_{SanitizeCode(method)}_{statusCode.Value}"
            : $"api_{SanitizeCode(method)}";
        if (code.Length > 64)
        {
            code = code[..64];
        }

        var diagnosticEvent = new GuiDiagnosticEvent(
            EventId: $"evt_{Guid.NewGuid():N}",
            Timestamp: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
            Iso: DateTimeOffset.UtcNow.ToString("O"),
            Level: "error",
            Component: "gui",
            EventCode: "gui_api_error",
            Status: "failed",
            ErrorCode: code,
            ExceptionKind: safeType.Length > 32 ? safeType[..32] : safeType);

        return TryEnqueueEvent(diagnosticEvent);
    }

    public bool TryEnqueueGuiError(string component, string errorCode)
    {
        if (string.IsNullOrWhiteSpace(component) || component.Length > 64)
        {
            throw new ArgumentException("GUI diagnostic component must be 1-64 characters.", nameof(component));
        }

        if (string.IsNullOrWhiteSpace(errorCode) || errorCode.Length > 64)
        {
            throw new ArgumentException("GUI diagnostic error code must be 1-64 characters.", nameof(errorCode));
        }

        var diagnosticEvent = new GuiDiagnosticEvent(
            EventId: $"evt_{Guid.NewGuid():N}",
            Timestamp: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
            Iso: DateTimeOffset.UtcNow.ToString("O"),
            Level: "error",
            Component: "gui",
            EventCode: component.Trim(),
            Status: "failed",
            ErrorCode: errorCode.Trim(),
            ExceptionKind: "unknown");

        return TryEnqueueEvent(diagnosticEvent);
    }

    public bool Flush(TimeSpan timeout)
    {
        if (timeout < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }

        _signal.Set();
        return _drained.Wait(timeout);
    }

    public static bool WriteCrashEvent(Exception? exception, string? logRoot = null)
    {
        try
        {
            using var writer = new GuiDiagnosticWriter(logRoot, capacity: 1);
            bool written = writer.TryEnqueueCrash(exception)
                && writer.Flush(TimeSpan.FromMilliseconds(500));
            // The event stays content-free; the trace names what threw. It is written
            // synchronously because a fail-fast crash ends the process before the
            // background trace queue can flush.
            AppendTraceLineNow(DescribeCrash(exception), logRoot);
            return written;
        }
        catch
        {
            // Diagnostics must never replace the original crash path.
            return false;
        }
    }

    private const int MaxCrashFrames = 16;

    /// <summary>
    /// One trace line for a crash: the exception type, its HRESULT and the code frames
    /// it passed through, innermost first. Never the message, which can carry paths,
    /// prompts or tool output; type and method names are code identifiers.
    /// </summary>
    public static string DescribeCrash(Exception? exception)
    {
        if (exception is null) return "[Crash] no exception object";
        var line = new System.Text.StringBuilder("[Crash] ")
            .Append(exception.GetType().FullName)
            .Append(" hresult=0x").Append(exception.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
        int frames = 0;
        foreach (var frame in new System.Diagnostics.StackTrace(exception, fNeedFileInfo: false).GetFrames())
        {
            if (frame.GetMethod() is not { } method) continue;
            line.Append(" | ").Append(method.DeclaringType?.FullName ?? "?").Append('.').Append(method.Name);
            if (++frames >= MaxCrashFrames) break;
        }

        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            line.Append(" <- ").Append(inner.GetType().FullName);
        }

        return line.ToString();
    }

    private static void AppendTraceLineNow(string line, string? logRoot)
    {
        try
        {
            string root = ResolveLogRoot(logRoot);
            Directory.CreateDirectory(root);
            File.AppendAllText(
                Path.Combine(root, TraceFileName),
                (line.Length > MaxTraceLineChars ? line[..MaxTraceLineChars] : line) + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Interlocked.Increment(ref _traceWriteFailureCount);
        }
    }

    private static readonly object SharedWriterGate = new();
    private static GuiDiagnosticWriter? _sharedDefaultWriter;

    private static GuiDiagnosticWriter GetSharedDefaultWriter()
    {
        if (_sharedDefaultWriter is { } existing) return existing;
        lock (SharedWriterGate)
        {
            return _sharedDefaultWriter ??= new GuiDiagnosticWriter(logRoot: null, capacity: 256);
        }
    }

    public static bool WriteApiError(string method, string errorType, int? statusCode = null, string? logRoot = null)
    {
        try
        {
            if (logRoot is null)
            {
                return GetSharedDefaultWriter().TryEnqueueApiError(method, errorType, statusCode);
            }

            using var writer = new GuiDiagnosticWriter(logRoot, capacity: 4);
            return writer.TryEnqueueApiError(method, errorType, statusCode)
                && writer.Flush(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            return false;
        }
    }

    public static bool WriteGuiError(string component, string errorCode, string? logRoot = null)
    {
        try
        {
            if (logRoot is null)
            {
                return GetSharedDefaultWriter().TryEnqueueGuiError(component, errorCode);
            }

            using var writer = new GuiDiagnosticWriter(logRoot, capacity: 4);
            return writer.TryEnqueueGuiError(component, errorCode)
                && writer.Flush(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Disposes <paramref name="resource"/> without blocking the UI thread: the
    /// disposal runs to completion on its own, and a fault is only traced as
    /// "<paramref name="traceLabel"/> dispose failed".
    /// </summary>
    public static void DisposeInBackground(IAsyncDisposable resource, string traceLabel)
    {
        ArgumentNullException.ThrowIfNull(resource);
        _ = resource.DisposeAsync().AsTask().ContinueWith(
            faulted => AppendTraceLine(
                $"{traceLabel} dispose failed: {faulted.Exception!.GetBaseException().Message}"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Appends one bounded, pre-formatted diagnostic line to <c>gui-trace.jsonl</c>.
    /// </summary>
    /// <remarks>
    /// Two callers: measurements that need to be read off the machine where a problem
    /// reproduces but do not belong in the event stream, and the error trace lines for
    /// failures a control-flow path swallows (a rejected dispatcher enqueue, a failed
    /// catalog refresh, a clipboard paste). <c>Debug.WriteLine</c> is not a substitute:
    /// it is compiled out of Release, so those failures were invisible in a shipped
    /// build. The caller formats the line, so this never inspects the objects it
    /// describes and never serializes them. The line is queued for one bounded
    /// background writer: callers are on the UI thread, and opening a file on every
    /// trace line stalled the interaction it was measuring.
    /// </remarks>
    public static bool AppendTraceLine(string line, string? logRoot = null)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        try
        {
            lock (TraceGate)
            {
                // Bounded: a burst of failures must not grow the process's memory.
                if (TraceQueue.Count >= TraceQueueCapacity)
                {
                    TraceQueue.Dequeue();
                }

                TraceQueue.Enqueue((
                    line.Length > MaxTraceLineChars ? line[..MaxTraceLineChars] : line,
                    logRoot));
                if (!TraceWorkerStarted)
                {
                    TraceWorkerStarted = true;
                    _ = Task.Factory.StartNew(
                        TraceWorkerLoop,
                        CancellationToken.None,
                        TaskCreationOptions.LongRunning,
                        TaskScheduler.Default);
                }
            }

            TraceSignal.Set();
            return true;
        }
        catch
        {
            // A measurement is never worth failing a user action over.
            return false;
        }
    }

    private const int MaxTraceLineChars = 2_000;
    private const int TraceQueueCapacity = 256;
    private const string TraceFileName = "gui-trace.jsonl";
    private static readonly object TraceGate = new();
    private static readonly Queue<(string Line, string? LogRoot)> TraceQueue = new();
    private static readonly AutoResetEvent TraceSignal = new(false);
    private static bool TraceWorkerStarted;
    private static int _traceWriteFailureCount;

    /// <summary>Trace lines dropped by the background writer so far (tests and diagnostics).</summary>
    public static int TraceWriteFailureCount => Volatile.Read(ref _traceWriteFailureCount);

    private static void TraceWorkerLoop()
    {
        while (true)
        {
            TraceSignal.WaitOne();
            (string Line, string? LogRoot)[] batch;
            lock (TraceGate)
            {
                if (TraceQueue.Count == 0)
                {
                    continue;
                }

                batch = TraceQueue.ToArray();
                TraceQueue.Clear();
            }

            try
            {
                var grouped = new Dictionary<string, System.Text.StringBuilder>(StringComparer.OrdinalIgnoreCase);
                foreach (var (line, root) in batch)
                {
                    string path = Path.Combine(ResolveLogRoot(root), TraceFileName);
                    if (!grouped.TryGetValue(path, out var builder))
                    {
                        builder = new System.Text.StringBuilder();
                        grouped[path] = builder;
                    }
                    builder.AppendLine(line);
                }

                foreach (var (path, builder) in grouped)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.AppendAllText(path, builder.ToString());
                }
            }
            catch
            {
                // A trace that cannot be written is dropped rather than retried
                // hot: the failure counter is the diagnostic for it.
                Interlocked.Increment(ref _traceWriteFailureCount);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
        }

        Flush(TimeSpan.FromSeconds(2));
        _stop.Cancel();
        _signal.Set();
        try
        {
            _worker.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // A diagnostics shutdown failure must not affect app shutdown.
        }

        _signal.Dispose();
        _drained.Dispose();
        _stop.Dispose();
    }

    private void WorkerLoop()
    {
        while (true)
        {
            _signal.WaitOne();

            while (true)
            {
                var batch = DequeueBatch();
                if (batch.Count == 0)
                {
                    break;
                }

                if (!WriteBatch(batch))
                {
                    // Keep failures bounded and avoid a hot retry loop when the
                    // log directory or disk is temporarily unavailable.
                    Thread.Sleep(100);
                    break;
                }
            }

            bool shouldStop;
            lock (_gate)
            {
                if (_queue.Count == 0)
                {
                    _drained.Set();
                }

                shouldStop = _stop.IsCancellationRequested && _queue.Count == 0;
            }

            if (shouldStop)
            {
                return;
            }
        }
    }

    private List<GuiDiagnosticEvent> DequeueBatch()
    {
        lock (_gate)
        {
            if (_queue.Count == 0)
            {
                return [];
            }

            var batch = new List<GuiDiagnosticEvent>(Math.Min(MaxBatchSize, _queue.Count));
            while (batch.Count < MaxBatchSize && _queue.Count > 0)
            {
                batch.Add(_queue.Dequeue());
            }

            return batch;
        }
    }

    private bool TryEnqueueEvent(GuiDiagnosticEvent diagnosticEvent)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return false;
            }

            if (_queue.Count >= _capacity)
            {
                _queue.Dequeue();
                _droppedCount++;
            }

            _queue.Enqueue(diagnosticEvent);
            _drained.Reset();
        }

        _signal.Set();
        return true;
    }

    private bool WriteBatch(IReadOnlyList<GuiDiagnosticEvent> batch)
    {
        var written = 0;
        try
        {
            Directory.CreateDirectory(LogRoot);
            var grouped = new Dictionary<string, (System.Text.StringBuilder Buffer, int Count)>(StringComparer.OrdinalIgnoreCase);
            foreach (var diagnosticEvent in batch)
            {
                var date = DateTimeOffset.FromUnixTimeMilliseconds(
                    checked((long)(diagnosticEvent.Timestamp * 1000)))
                    .UtcDateTime
                    .ToString("yyyy-MM-dd");
                var path = Path.Combine(LogRoot, $"gui-{date}.jsonl");
                if (!grouped.TryGetValue(path, out var entry))
                {
                    entry = (new System.Text.StringBuilder(), 0);
                }
                entry.Buffer.AppendLine(JsonSerializer.Serialize(diagnosticEvent, _jsonOptions));
                grouped[path] = (entry.Buffer, entry.Count + 1);
            }

            foreach (var (path, entry) in grouped)
            {
                File.AppendAllText(path, entry.Buffer.ToString());
                written += entry.Count;
            }

            return true;
        }
        catch
        {
            lock (_gate)
            {
                _writeFailureCount++;
                for (var index = batch.Count - 1; index >= written; index--)
                {
                    if (_queue.Count >= _capacity)
                    {
                        _queue.Dequeue();
                        _droppedCount++;
                    }

                    var pending = batch[index];
                    var reordered = _queue.ToList();
                    _queue.Clear();
                    _queue.Enqueue(pending);
                    foreach (var queued in reordered)
                    {
                        _queue.Enqueue(queued);
                    }
                }

                _drained.Reset();
            }

            return false;
        }
    }

    private static string ResolveLogRoot(string? explicitRoot)
    {
        var configured = !string.IsNullOrWhiteSpace(explicitRoot)
            ? explicitRoot
            : Environment.GetEnvironmentVariable("RU_LOG_ROOT");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured.Trim());
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }

        return Path.Combine(localAppData, "Ru", "logs");
    }

    private static string ClassifyException(Exception? exception)
    {
        return exception switch
        {
            OperationCanceledException => "cancellation",
            TimeoutException => "timeout",
            UnauthorizedAccessException => "permission",
            // E_INVALIDARG from XAML surfaces as this (a layout handler's bad argument).
            ArgumentException => "argument",
            IOException => "io",
            InvalidCastException => "invalid_cast",
            System.Runtime.InteropServices.COMException => "com",
            System.Net.Http.HttpRequestException => "network",
            System.Net.WebSockets.WebSocketException => "network",
            _ => "unknown",
        };
    }

    private static string SanitizeCode(string value)
    {
        var builder = new System.Text.StringBuilder(value.Length);
        foreach (char ch in value.Trim().ToLowerInvariant())
        {
            builder.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        }

        string sanitized = builder.ToString().Trim('_');
        return string.IsNullOrEmpty(sanitized) ? "unknown" : sanitized;
    }

    private sealed record GuiDiagnosticEvent(
        [property: JsonPropertyName("event_id")] string EventId,
        [property: JsonPropertyName("ts")] double Timestamp,
        [property: JsonPropertyName("iso")] string Iso,
        [property: JsonPropertyName("level")] string Level,
        [property: JsonPropertyName("component")] string Component,
        [property: JsonPropertyName("event_code")] string EventCode,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("error_code")] string ErrorCode,
        [property: JsonPropertyName("exception_kind")] string ExceptionKind);
}
