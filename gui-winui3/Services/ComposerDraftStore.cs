using RuApp.Models;
using System.Text;

namespace RuApp.Services;

/// <summary>
/// The unsent composer content per conversation.
///
/// Switching sessions used to keep the draft in a private dictionary inside
/// ChatView with the save/restore interleaved into the session-switch path, so the
/// only way to know whether a draft survived a switch was to try it by hand. The
/// per-session rule lives here now.
///
/// The retained session count and the shared byte budget are cache bounds, not
/// refusal reasons: a save over either evicts the least-recently-used *other* drafts,
/// never the session being saved and never the destination session being switched
/// to. Only one draft exceeding its own per-session limits (text, attachment count or
/// attachment bytes) is refused, with <see cref="RetentionLimitStatus"/>.
/// </summary>
public sealed class ComposerDraftStore
{
    public const int MaxRetainedSessions = 32;
    public const int MaxRetainedBytes = 256 * 1024 * 1024;
    public const int MaxTextBytesPerSession = 4 * 1024 * 1024;

    /// <summary>A full turn of images plus as many files again, so a draft never refuses what a turn may send.</summary>
    public const int MaxAttachmentsPerSession = RuAgent.Protocol.Harness.AgentRunLimits.MaxImages + 8;
    public const int MaxAttachmentBytesPerSession = 32 * 1024 * 1024;
    public const string RetentionLimitStatus = "This draft is over the per-chat limit (18 attachments, 4 MiB of text, 32 MiB of attachments). Remove some text or attachments to keep it when switching sessions.";
    private const int AttachmentMetadataAllowanceBytes = 512;

    private const int ReferenceMetadataAllowanceBytes = 96;

    private readonly Dictionary<string, string> _drafts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ImageAttachmentItem>> _attachments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<SessionReferenceSpan>> _references = new(StringComparer.Ordinal);
    // Least-recently-used order: saving or restoring a draft makes it the newest entry.
    private readonly Dictionary<string, long> _lastUsed = new(StringComparer.Ordinal);
    private long _useCounter;
    private readonly int _maxRetainedSessions;
    private readonly long _maxRetainedBytes;

    public ComposerDraftStore() : this(MaxRetainedSessions, MaxRetainedBytes)
    {
    }

    /// <summary>Test seam: the same LRU rules under a smaller budget than the shipped limits.</summary>
    internal ComposerDraftStore(int maxRetainedSessions, long maxRetainedBytes)
    {
        if (maxRetainedSessions < 1) throw new ArgumentOutOfRangeException(nameof(maxRetainedSessions));
        if (maxRetainedBytes < 0) throw new ArgumentOutOfRangeException(nameof(maxRetainedBytes));
        _maxRetainedSessions = maxRetainedSessions;
        _maxRetainedBytes = maxRetainedBytes;
    }

    /// <summary>Number of sessions currently holding draft text, attachments or referenced chats.</summary>
    public int Count => _drafts.Keys.Concat(_attachments.Keys).Concat(_references.Keys).Distinct(StringComparer.Ordinal).Count();

    /// <summary>
    /// Records what the user has typed for a session. A blank value drops the entry
    /// instead of storing it: an empty box is the absence of a draft, and keeping it
    /// would let a cleared box overwrite a draft held for the same session later.
    /// </summary>
    public bool Save(string? sessionId, string? text)
    {
        if (!IsUsableSessionId(sessionId))
        {
            return true;
        }

        return TrySave(sessionId, text, RestoreAttachments(sessionId), RestoreReferences(sessionId));
    }

    /// <summary>The draft for a session, or empty when the user has typed nothing.</summary>
    public string Restore(string? sessionId)
    {
        if (!IsUsableSessionId(sessionId))
        {
            return string.Empty;
        }

        Touch(sessionId!);
        return _drafts.TryGetValue(sessionId!, out var draft) ? draft : string.Empty;
    }

    public bool HasDraft(string? sessionId) =>
        IsUsableSessionId(sessionId)
        && (_drafts.ContainsKey(sessionId!) || _attachments.ContainsKey(sessionId!) || _references.ContainsKey(sessionId!));

    /// <summary>
    /// Whether a draft fits the store. The retained-session and retained-byte limits
    /// never refuse it because <see cref="TrySave"/> evicts other drafts to make room;
    /// only the draft's own per-session limits (or a draft too large for the whole
    /// byte budget on its own) refuse.
    /// </summary>
    /// <param name="protectedSessionId">The session being switched to: its saved draft is never evicted to make room.</param>
    public bool CanSave(string? sessionId, string? text, IEnumerable<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan>? references = null, string? protectedSessionId = null)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        if (!IsUsableSessionId(sessionId))
        {
            return true;
        }

        var snapshot = attachments.Take(MaxAttachmentsPerSession + 1).ToList();
        var referenced = CloneReferences(references);
        return CanRetain(sessionId!, text, snapshot, referenced, protectedSessionId);
    }

    /// <param name="protectedSessionId">The session being switched to: its saved draft is never evicted to make room.</param>
    public bool TrySave(string? sessionId, string? text, IEnumerable<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan>? references = null, string? protectedSessionId = null)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        if (!IsUsableSessionId(sessionId))
        {
            return true;
        }

        string sessionKey = sessionId!;
        var candidates = attachments.Take(MaxAttachmentsPerSession + 1).ToList();
        var referenced = CloneReferences(references);
        if (!CanRetain(sessionKey, text, candidates, referenced, protectedSessionId)
            || !EvictFor(sessionKey, text, candidates, referenced, protectedSessionId))
        {
            return false;
        }

        var snapshot = candidates.Select(CloneAttachment).ToList();
        SaveText(sessionKey, text);
        if (snapshot.Count == 0)
        {
            _attachments.Remove(sessionKey);
        }
        else
        {
            _attachments[sessionKey] = snapshot;
        }
        if (referenced.Count == 0)
        {
            _references.Remove(sessionKey);
        }
        else
        {
            _references[sessionKey] = referenced;
        }

        Touch(sessionKey);
        return true;
    }

    public IReadOnlyList<ImageAttachmentItem> RestoreAttachments(string? sessionId)
    {
        if (!IsUsableSessionId(sessionId))
        {
            return Array.Empty<ImageAttachmentItem>();
        }

        Touch(sessionId!);
        return _attachments.TryGetValue(sessionId!, out var attachments)
            ? attachments.Select(CloneAttachment).ToList()
            : Array.Empty<ImageAttachmentItem>();
    }

    /// <summary>The chats attached to a session's unsent draft, in attachment order.</summary>
    public IReadOnlyList<SessionReferenceSpan> RestoreReferences(string? sessionId)
    {
        if (!IsUsableSessionId(sessionId))
        {
            return Array.Empty<SessionReferenceSpan>();
        }

        Touch(sessionId!);
        return _references.TryGetValue(sessionId!, out var references)
            ? references.Select(CloneReference).ToList()
            : Array.Empty<SessionReferenceSpan>();
    }

    /// <summary>Drops a session's draft, for example once the message has been sent.</summary>
    public void Clear(string? sessionId)
    {
        if (!IsUsableSessionId(sessionId))
        {
            return;
        }

        _drafts.Remove(sessionId!);
        _attachments.Remove(sessionId!);
        _references.Remove(sessionId!);
        _lastUsed.Remove(sessionId!);
    }

    /// <summary>Moves all unsent composer content to a replacement session.</summary>
    public bool Move(string? fromSessionId, string? toSessionId)
    {
        if (string.IsNullOrEmpty(fromSessionId)
            || string.IsNullOrEmpty(toSessionId)
            || string.Equals(fromSessionId, toSessionId, StringComparison.Ordinal))
        {
            return true;
        }

        string draft = Restore(fromSessionId);
        var attachments = RestoreAttachments(fromSessionId);
        var references = RestoreReferences(fromSessionId);
        if (!TrySave(toSessionId, draft, attachments, references))
        {
            return false;
        }

        Clear(fromSessionId);
        return true;
    }

    /// <summary>
    /// Whether the draft fits its own per-session caps and can be made to fit the
    /// shared cache bounds by evicting every other evictable draft. Never mutates.
    /// </summary>
    private bool CanRetain(string sessionId, string? text, IReadOnlyList<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan> references, string? protectedSessionId)
    {
        long textBytes = GetTextBytes(text);
        long attachmentBytes = attachments.Sum(GetAttachmentBytes);
        if (textBytes > MaxTextBytesPerSession
            || attachments.Count > MaxAttachmentsPerSession
            || attachmentBytes > MaxAttachmentBytesPerSession)
        {
            return false;
        }

        if (!HasContent(text, attachments, references))
        {
            // A blank box drops the draft; nothing is stored and nothing needs evicting.
            return true;
        }

        // Make room by evicting every other draft except the destination. When the
        // session being saved and the destination are the only survivors, both fit
        // each own's per-session caps, so the default budgets always admit them; the
        // check still refuses a single draft too large for the whole byte budget.
        bool keepsProtected = !string.Equals(protectedSessionId, sessionId, StringComparison.Ordinal)
            && IsUsableSessionId(protectedSessionId)
            && HasDraft(protectedSessionId);
        int minimumRetained = 1 + (keepsProtected ? 1 : 0);
        long fixedBytes = OwnBytes(text, attachments, references)
            + (keepsProtected ? GetSessionBytes(protectedSessionId!) : 0);
        return minimumRetained <= _maxRetainedSessions && fixedBytes <= _maxRetainedBytes;
    }

    /// <summary>
    /// Evicts least-recently-used drafts other than the session being saved and the
    /// destination until the new session count and total bytes fit the cache bounds.
    /// </summary>
    private bool EvictFor(string sessionId, string? text, IReadOnlyList<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan> references, string? protectedSessionId)
    {
        if (!HasContent(text, attachments, references))
        {
            return true;
        }

        while (!HasDraft(sessionId) && Count >= _maxRetainedSessions)
        {
            if (!TryEvictLeastRecentlyUsed(sessionId, protectedSessionId, out _))
            {
                return false;
            }
        }

        long retained = GetRetainedBytes() - GetSessionBytes(sessionId) + OwnBytes(text, attachments, references);
        while (retained > _maxRetainedBytes)
        {
            if (!TryEvictLeastRecentlyUsed(sessionId, protectedSessionId, out long freed))
            {
                return false;
            }

            retained -= freed;
        }

        return true;
    }

    /// <summary>Removes the least-recently-used draft other than the kept sessions.</summary>
    private bool TryEvictLeastRecentlyUsed(string keepSessionId, string? keepProtectedSessionId, out long freedBytes)
    {
        freedBytes = 0;
        string? victim = null;
        long victimUsed = long.MaxValue;
        foreach (string key in AllSessionKeys())
        {
            if (string.Equals(key, keepSessionId, StringComparison.Ordinal)
                || string.Equals(key, keepProtectedSessionId, StringComparison.Ordinal))
            {
                continue;
            }

            long used = _lastUsed.TryGetValue(key, out long value) ? value : 0;
            if (used < victimUsed || (used == victimUsed && victim is not null && string.CompareOrdinal(key, victim) < 0))
            {
                victimUsed = used;
                victim = key;
            }
        }

        if (victim is null)
        {
            return false;
        }

        freedBytes = GetSessionBytes(victim);
        _drafts.Remove(victim);
        _attachments.Remove(victim);
        _references.Remove(victim);
        _lastUsed.Remove(victim);
        return true;
    }

    /// <summary>Marks a stored draft as the most recently used; an absent session is not tracked.</summary>
    private void Touch(string sessionId)
    {
        if (HasDraft(sessionId))
        {
            _lastUsed[sessionId] = ++_useCounter;
        }
        else
        {
            _lastUsed.Remove(sessionId);
        }
    }

    private IEnumerable<string> AllSessionKeys() =>
        _drafts.Keys.Concat(_attachments.Keys).Concat(_references.Keys).Distinct(StringComparer.Ordinal);

    private long GetRetainedBytes() => AllSessionKeys().Sum(GetSessionBytes);

    private long GetSessionBytes(string sessionId)
    {
        long textBytes = _drafts.TryGetValue(sessionId, out var text) ? GetTextBytes(text) : 0;
        long attachmentBytes = _attachments.TryGetValue(sessionId, out var attachments)
            ? attachments.Sum(GetAttachmentBytes)
            : 0;
        long referenceBytes = _references.TryGetValue(sessionId, out var references)
            ? references.Sum(GetReferenceBytes)
            : 0;
        return textBytes + attachmentBytes + referenceBytes;
    }

    private static bool HasContent(string? text, IReadOnlyList<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan> references) =>
        !string.IsNullOrEmpty(text) || attachments.Count > 0 || references.Count > 0;

    private static long OwnBytes(string? text, IReadOnlyList<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan> references) =>
        GetTextBytes(text) + attachments.Sum(GetAttachmentBytes) + references.Sum(GetReferenceBytes);

    private static long GetTextBytes(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);

    private static long GetReferenceBytes(SessionReferenceSpan reference) =>
        ReferenceMetadataAllowanceBytes
        + Encoding.UTF8.GetByteCount(reference.SessionId)
        + GetTextBytes(reference.Title);

    private static List<SessionReferenceSpan> CloneReferences(IReadOnlyList<SessionReferenceSpan>? references)
    {
        if (references is null) return [];
        var copies = new List<SessionReferenceSpan>();
        var lastEnd = 0;
        foreach (var reference in references.OrderBy(item => item.Start))
        {
            var id = reference.SessionId?.Trim();
            var title = reference.Title ?? string.Empty;
            if (!SessionReferenceText.IsCanonicalId(id)
                || reference.Start < lastEnd || reference.Length <= 0 || title.Length != reference.Length) continue;
            copies.Add(new SessionReferenceSpan(id!, title, reference.Start, reference.Length, reference.IsResolved));
            lastEnd = reference.End;
        }
        return copies;
    }

    private static SessionReferenceSpan CloneReference(SessionReferenceSpan reference) =>
        new(reference.SessionId, reference.Title, reference.Start, reference.Length, reference.IsResolved);

    private static long GetAttachmentBytes(ImageAttachmentItem attachment) =>
        AttachmentMetadataAllowanceBytes
        + Encoding.UTF8.GetByteCount(attachment.FileName)
        + Encoding.UTF8.GetByteCount(attachment.FilePath ?? string.Empty)
        + Encoding.UTF8.GetByteCount(attachment.MimeType)
        + (attachment.Base64Data?.Length ?? 0)
        + GetTextBytes(attachment.TextContent);

    private static ImageAttachmentItem CloneAttachment(ImageAttachmentItem attachment)
    {
        var clone = new ImageAttachmentItem { IsImage = false };
        clone.Id = attachment.Id;
        clone.FileName = attachment.FileName;
        clone.FilePath = attachment.FilePath;
        clone.MimeType = attachment.MimeType;
        clone.ByteSize = attachment.ByteSize;
        clone.Base64Data = attachment.Base64Data;
        clone.TextContent = attachment.TextContent;
        clone.ReferencePath = attachment.ReferencePath;
        // Removing a restored chip must still delete the copy staged for it.
        clone.IsStagedCopy = attachment.IsStagedCopy;
        clone.IsImage = attachment.IsImage;
        return clone;
    }

    private void SaveText(string sessionId, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            _drafts.Remove(sessionId);
            return;
        }

        _drafts[sessionId] = text;
    }

    /// <summary>
    /// A session id has to be a real id; ChatView treats a missing or blank one as
    /// "no session yet", so keying a draft on it would strand the text.
    /// </summary>
    private static bool IsUsableSessionId(string? sessionId) =>
        !string.IsNullOrWhiteSpace(sessionId);
}
