namespace RuAgent.Cli.Acp;

/// <summary>One ACP session: a Ru session, its workspace, and at most one prompt in flight.</summary>
internal sealed class AcpSession(string id, string cwd)
{
    private readonly object _gate = new();
    private readonly List<Action> _onCancel = [];
    private bool _busy;
    private string? _runId;

    public string Id { get; } = id;

    public string Cwd { get; } = cwd;

    public bool CancelRequested { get; private set; }

    public bool TryBegin()
    {
        lock (_gate)
        {
            if (_busy) return false;
            _busy = true;
            CancelRequested = false;
            _runId = null;
            return true;
        }
    }

    public void End()
    {
        lock (_gate)
        {
            _busy = false;
            _runId = null;
            _onCancel.Clear();
        }
    }

    /// <summary>Records the prompt's run; true when a cancel arrived first, in which case the run is cancelled.</summary>
    public async Task<bool> AttachRunAsync(string runId, IAcpHost host)
    {
        bool cancelled;
        lock (_gate)
        {
            _runId = runId;
            cancelled = CancelRequested;
        }
        if (cancelled) await CancelRunAsync(host, runId).ConfigureAwait(false);
        return cancelled;
    }

    /// <summary><c>session/cancel</c>: stops the prompt's run and releases an open permission question.</summary>
    public async Task CancelAsync(IAcpHost host)
    {
        string? runId;
        Action[] callbacks;
        lock (_gate)
        {
            if (!_busy) return;
            CancelRequested = true;
            runId = _runId;
            callbacks = [.. _onCancel];
        }
        foreach (var callback in callbacks) callback();
        if (runId is not null) await CancelRunAsync(host, runId).ConfigureAwait(false);
    }

    public IDisposable OnCancel(Action callback)
    {
        lock (_gate)
        {
            if (CancelRequested) callback();
            else _onCancel.Add(callback);
        }
        return new Registration(this, callback);
    }

    private static async Task CancelRunAsync(IAcpHost host, string runId)
    {
        try { await host.CancelRunAsync(runId, CancellationToken.None).ConfigureAwait(false); }
        // A run that already ended cannot be cancelled; the prompt settles from its state.
        catch (Exception ex) when (ex is RuAgent.Client.AgentApiException or HttpRequestException or AcpException) { }
    }

    private sealed class Registration(AcpSession session, Action callback) : IDisposable
    {
        public void Dispose()
        {
            lock (session._gate) session._onCancel.Remove(callback);
        }
    }
}
