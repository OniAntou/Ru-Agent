using RuAgent.Protocol.Harness;

namespace RuApp.Services;

/// <summary>Owns submission snapshot and accepted-draft commit rules.</summary>
internal static class ChatSubmissionPresenter
{
    /// <summary>
    /// The draft a submission accepted, bound to the session the turn actually started in.
    /// A recovery can replace the stale session id while the create is retried, so the
    /// acceptance guard reads the rebound identity instead of the one captured up front.
    /// </summary>
    internal sealed class SubmissionDraft
    {
        private readonly Func<bool> _turnIsCurrent;
        private readonly Func<string?> _readActiveSessionId;
        private readonly Func<bool> _composerUnchanged;
        private readonly Action<string> _clearDraft;
        private readonly Action<string>? _onSessionRebound;
        private string _sessionId;
        private bool _handled;

        internal SubmissionDraft(
            string sessionId,
            Func<bool> turnIsCurrent,
            Func<string?> readActiveSessionId,
            Func<bool> composerUnchanged,
            Action<string> clearDraft,
            Action<string>? onSessionRebound = null)
        {
            ArgumentException.ThrowIfNullOrEmpty(sessionId);
            _turnIsCurrent = turnIsCurrent ?? throw new ArgumentNullException(nameof(turnIsCurrent));
            _readActiveSessionId = readActiveSessionId ?? throw new ArgumentNullException(nameof(readActiveSessionId));
            _composerUnchanged = composerUnchanged ?? throw new ArgumentNullException(nameof(composerUnchanged));
            _clearDraft = clearDraft ?? throw new ArgumentNullException(nameof(clearDraft));
            _onSessionRebound = onSessionRebound;
            _sessionId = sessionId;
        }

        internal string SessionId => _sessionId;

        /// <summary>
        /// A recovery activated a replacement session for this send. The accepted turn now
        /// belongs to that session; before acceptance it is the identity the guard checks and
        /// the draft is cleared under.
        /// </summary>
        internal void RebindSession(string sessionId)
        {
            if (_handled || string.IsNullOrWhiteSpace(sessionId)) return;
            _sessionId = sessionId;
            _onSessionRebound?.Invoke(sessionId);
        }

        /// <summary>
        /// Evaluates the one acceptance: clears the draft only while the send still owns the
        /// open view and the composer still holds exactly what was sent. Returns whether the
        /// draft was cleared.
        /// </summary>
        internal bool TryAccept()
        {
            if (_handled) return false;
            _handled = true;
            if (!_turnIsCurrent()
                || !string.Equals(_sessionId, _readActiveSessionId(), StringComparison.Ordinal)
                || !_composerUnchanged())
            {
                return false;
            }

            _clearDraft(_sessionId);
            return true;
        }
    }

    internal sealed record RunSubmissionSnapshot(
        string SessionId,
        long SessionGeneration,
        CreateRunProviderSelection ProviderSelection);

    /// <summary>Snapshots run intent before session admission can yield to other UI work.</summary>
    internal static async Task<RunSubmissionSnapshot?> CaptureRunSubmissionAsync(
        Func<CreateRunProviderSelection?> captureProviderSelection,
        Func<Task> ensureSession,
        Func<string> readSession,
        Func<long>? readSessionGeneration = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captureProviderSelection);
        ArgumentNullException.ThrowIfNull(ensureSession);
        ArgumentNullException.ThrowIfNull(readSession);
        cancellationToken.ThrowIfCancellationRequested();
        var providerSelection = captureProviderSelection();
        if (providerSelection is null) return null;
        await ensureSession().ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return new RunSubmissionSnapshot(readSession(), readSessionGeneration?.Invoke() ?? 0, providerSelection);
    }

    internal static bool OwnsAdmission(
        RunSubmissionSnapshot snapshot,
        Func<string> readSession,
        Func<long> readSessionGeneration) =>
        string.Equals(snapshot.SessionId, readSession(), StringComparison.Ordinal)
        && snapshot.SessionGeneration == readSessionGeneration();

    /// <summary>
    /// Submits a turn and clears the draft the moment the Host accepts it.
    /// </summary>
    /// <remarks>
    /// <paramref name="submit"/> receives the acceptance callback and completes only
    /// when the run ends or parks, so clearing on its return would leave the sent text
    /// in the composer for the whole run, where Enter would queue it again. A send that
    /// is never accepted (declined Full Access, a run already in hand, a failure) never
    /// invokes the callback and keeps the draft. The snapshot guard is evaluated at
    /// acceptance, so text typed while the send awaited the Host survives. The clear is
    /// one-shot because a session-recovery retry reuses the same callback.
    /// </remarks>
    internal static async Task<bool> SubmitAsync(
        Func<Action, Task<bool>> submit,
        Func<bool> snapshotIsCurrent,
        Action clearDraft)
    {
        ArgumentNullException.ThrowIfNull(snapshotIsCurrent);
        ArgumentNullException.ThrowIfNull(clearDraft);
        return await SubmitAsync(submit, accept: () =>
        {
            if (!snapshotIsCurrent()) return false;
            clearDraft();
            return true;
        }).ConfigureAwait(true);
    }

    /// <summary>
    /// Submits a turn and lets the acceptance itself decide whether the draft is cleared.
    /// The acceptance runs at most once, at the moment the Host accepts the run.
    /// </summary>
    internal static async Task<bool> SubmitAsync(
        Func<Action, Task<bool>> submit,
        Func<bool> accept)
    {
        ArgumentNullException.ThrowIfNull(submit);
        ArgumentNullException.ThrowIfNull(accept);
        bool acceptanceHandled = false;
        return await submit(() =>
        {
            if (acceptanceHandled) return;
            acceptanceHandled = true;
            accept();
        }).ConfigureAwait(true);
    }
}
