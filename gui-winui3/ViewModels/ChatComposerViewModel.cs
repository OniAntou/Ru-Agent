using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RuAgent.Protocol.Harness;
using RuApp.Models;
using RuApp.Services;

namespace RuApp.ViewModels;

/// <summary>What the composer held when a send began.</summary>
public sealed record ComposerSnapshot(
    string RawText,
    IReadOnlyList<ImageAttachmentItem> Attachments,
    IReadOnlyList<SessionReferenceSpan> References)
{
    public string Text => RawText.Trim();

    public bool IsEmpty => Text.Length == 0 && Attachments.Count == 0 && References.Count == 0;

    public bool HasReferences => References.Count > 0;

    public int ImageCount => Attachments.Count(static attachment => attachment.IsImage);
}

/// <summary>
/// The composer's unsent content: attachments, the per-session draft, and the queue of
/// turns typed while a run is in hand.
/// </summary>
/// <remarks>
/// The text box stays the live source of the typed text. WinUI raises
/// <c>TextChanged</c> after the edit, so a copy held here could lag a keystroke made
/// while a send is awaiting the Host; every method that compares or saves text takes
/// the box's current value from the view. Text flows the other way only through
/// <see cref="TextReplaced"/>, raised on restore and clear, so typing never round-trips
/// through a binding and the caret and IME composition are left alone.
/// </remarks>
public sealed partial class ChatComposerViewModel : ObservableObject
{
    private readonly AgentRunPanelViewModel _runPanel;
    private readonly ComposerDraftStore _drafts;
    private bool _isRunInHand;

    public ChatComposerViewModel(
        AgentRunPanelViewModel runPanel,
        ComposerDraftStore? drafts = null,
        AgentTurnQueue? queue = null)
    {
        _runPanel = runPanel ?? throw new ArgumentNullException(nameof(runPanel));
        _drafts = drafts ?? new ComposerDraftStore();
        Queue = queue ?? new AgentTurnQueue();
        Attachments.CollectionChanged += (_, _) => HasAttachments = Attachments.Count > 0;
        References.CollectionChanged += (_, _) =>
        {
            HasReferences = References.Count > 0;
            ReferencesChanged?.Invoke();
        };
        Queue.Items.CollectionChanged += (_, _) => RefreshQueue();
        RefreshQueue();
    }

    /// <summary>The composer text must become this value (a restored draft, or empty after a send).</summary>
    internal event Action<string>? TextReplaced;

    /// <summary>Inline chat references changed: a title was placed, moved, detached, restored or cleared.</summary>
    internal event Action? ReferencesChanged;

    public ObservableCollection<ImageAttachmentItem> Attachments { get; } = new();

    /// <summary>
    /// Chats referenced by this draft as title runs inside the visible text. Each span maps
    /// its inline title to a chat id; canonical @session mentions exist only in the Host prompt.
    /// </summary>
    public ObservableCollection<SessionReferenceSpan> References { get; } = new();

    [ObservableProperty] public partial bool HasAttachments { get; private set; }

    [ObservableProperty] public partial bool HasReferences { get; private set; }

    public int ImageCount => Attachments.Count(static attachment => attachment.IsImage);

    public AgentTurnQueue Queue { get; }

    [ObservableProperty] public partial bool HasQueuedTurns { get; private set; }

    [ObservableProperty] public partial string QueueHeaderText { get; private set; } = string.Empty;

    /// <summary>
    /// While a run is in hand the queue drains on its own, so offering to send it by
    /// hand would promise a turn boundary the user cannot have yet.
    /// </summary>
    [ObservableProperty] public partial bool CanSendQueueNow { get; private set; }

    /// <summary>Whether a run is in hand, which decides whether the queue may be sent by hand.</summary>
    internal void SetRunInHand(bool isRunInHand)
    {
        _isRunInHand = isRunInHand;
        RefreshQueue();
    }

    private void RefreshQueue()
    {
        int count = Queue.Items.Count;
        HasQueuedTurns = count > 0;
        QueueHeaderText = count == 1 ? "1 message queued" : $"{count} messages queued";
        CanSendQueueNow = count > 0 && !_isRunInHand;
    }

    /// <summary>Typing: keeps the session's draft in step with the box.</summary>
    internal void EditDraft(string? sessionId, string text) =>
        ReportRetention(_drafts.TrySave(sessionId, text, Attachments, References.ToList()));

    /// <summary>
    /// Follows an ordinary edit: spans shift with text around them, and a reference detaches
    /// when its visible title is edited through. Returns whether the reference set changed.
    /// </summary>
    internal bool AdjustReferences(string oldText, string newText)
    {
        var adjusted = SessionReferenceSpans.Adjust(References.ToList(), oldText, newText);
        if (adjusted.SequenceEqual(References)) return false;
        ReplaceReferences(adjusted);
        return true;
    }

    /// <summary>Records an inline title placement or raw-mention adoption as the new reference set.</summary>
    internal void ApplyInlineEdit(string oldText, InlineReferenceEdit edit)
    {
        var next = SessionReferenceSpans.Adjust(References.ToList(), oldText, edit.Text).ToList();
        next.RemoveAll(span => span.Start == edit.Span.Start && span.Length == edit.Span.Length);
        next.Add(edit.Span);
        ReplaceReferences(next);
    }

    /// <summary>Backspace or Delete at a title boundary detaches that whole inline reference.</summary>
    internal void ApplyInlineRemoval(string oldText, InlineReferenceRemoval removal) =>
        ReplaceReferences(SessionReferenceSpans.Adjust(References.ToList(), oldText, removal.Text));

    internal void ReplaceReferences(IReadOnlyList<SessionReferenceSpan> references)
    {
        var ordered = references.OrderBy(item => item.Start).ToArray();
        if (ordered.SequenceEqual(References)) return;
        References.Clear();
        foreach (var reference in ordered) References.Add(reference);
    }

    /// <summary>Puts a session's unsent text, referenced chats and attachments back in the composer.</summary>
    /// <remarks>The view prepares previews for the restored attachments; decoding them needs WinUI.</remarks>
    internal void RestoreDraft(string sessionId)
    {
        var text = _drafts.Restore(sessionId);
        var attachments = _drafts.RestoreAttachments(sessionId);
        var references = _drafts.RestoreReferences(sessionId);
        TextReplaced?.Invoke(text);
        Attachments.Clear();
        foreach (var attachment in attachments)
        {
            Attachments.Add(attachment);
        }
        ReplaceReferences(references);
    }

    /// <summary>
    /// Keeps the composer content for the session being left. False (with the limit
    /// shown) when it is over the retention bound, so the switch can be refused
    /// instead of silently dropping the draft.
    /// </summary>
    /// <param name="destinationSessionId">
    /// The session being switched to: its saved draft is never evicted to make room
    /// for the outgoing one.
    /// </param>
    internal bool RetainDraft(string? sessionId, string text, bool checkOnly, string? destinationSessionId = null)
    {
        var references = References.ToList();
        bool retained = checkOnly
            ? _drafts.CanSave(sessionId, text, Attachments.ToList(), references, destinationSessionId)
            : _drafts.TrySave(sessionId, text, Attachments, references, destinationSessionId);
        if (!retained) _runPanel.ShowLocalStatus(ComposerDraftStore.RetentionLimitStatus);
        return retained;
    }

    internal void ClearDraft(string? sessionId) => _drafts.Clear(sessionId);

    /// <summary>Whether another image fits the turn; says so on the run panel when it does not.</summary>
    internal bool CanAcceptImage()
    {
        if (ChatAttachmentIntakePresenter.CanAddImage(ImageCount)) return true;
        _runPanel.ShowLocalStatus(ChatAttachmentPolicy.TooManyImagesStatus);
        return false;
    }

    /// <summary>
    /// Adds an attachment once it fits the draft bound. <paramref name="sessionId"/> is the
    /// session the intake started for; the caller has already checked it is still open.
    /// </summary>
    internal bool TryAddAttachment(string? sessionId, string text, ImageAttachmentItem attachment)
    {
        if (IsAlreadyAttached(attachment))
        {
            _runPanel.ShowLocalStatus($"'{attachment.FileName}' is already attached.");
            return false;
        }

        if (attachment.IsImage && !CanAcceptImage()) return false;

        var next = Attachments.Append(attachment).ToList();
        if (!_drafts.TrySave(sessionId, text, next, References.ToList()))
        {
            _runPanel.ShowLocalStatus(ComposerDraftStore.RetentionLimitStatus);
            return false;
        }

        Attachments.Add(attachment);
        return true;
    }

    /// <summary>
    /// A picked or dropped file that is already in the composer adds nothing: the same
    /// bytes would be inlined twice, and the chip would appear as a second attachment.
    /// Clipboard images have no path and are never matched.
    /// </summary>
    private bool IsAlreadyAttached(ImageAttachmentItem attachment)
    {
        if (string.IsNullOrEmpty(attachment.FilePath)) return false;
        return Attachments.Any(existing => !string.IsNullOrEmpty(existing.FilePath)
            && string.Equals(existing.FilePath, attachment.FilePath, StringComparison.OrdinalIgnoreCase));
    }

    internal void RemoveAttachment(string? sessionId, string text, string attachmentId)
    {
        var attachment = Attachments.FirstOrDefault(item => item.Id == attachmentId);
        if (attachment is null) return;
        Attachments.Remove(attachment);
        ReportRetention(_drafts.TrySave(sessionId, text, Attachments, References.ToList()));
    }

    internal ComposerSnapshot TakeSnapshot(string text) =>
        new(text, Attachments.ToList(), References.ToList());

    /// <summary>
    /// Whether the composer still holds exactly what was sent. A send that is accepted
    /// clears the composer only then, so content typed or linked while it awaited the Host survives.
    /// </summary>
    internal bool IsUnchangedSince(ComposerSnapshot snapshot, string liveText) =>
        string.Equals(liveText, snapshot.RawText, StringComparison.Ordinal)
        && Attachments.SequenceEqual(snapshot.Attachments)
        && References.SequenceEqual(snapshot.References);

    /// <summary>The turn was accepted: the composer and the session's draft are emptied.</summary>
    internal void ClearAfterSend(string? sessionId)
    {
        TextReplaced?.Invoke(string.Empty);
        Attachments.Clear();
        References.Clear();
        _drafts.Clear(sessionId);
    }

    /// <summary>
    /// Clears after an accepted send and keeps what was sent until the run starts. The
    /// Host accepts a run before asking for workspace trust, so declining that prompt
    /// used to lose the message: it had already left the composer and the run never
    /// started (B7).
    /// </summary>
    internal void ClearAfterSend(string sessionId, ComposerSnapshot sent)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ClearAfterSend(sessionId);
        _acceptedSends[sessionId] = sent;
    }

    /// <summary>The run for this session started; its message no longer needs keeping.</summary>
    internal void ForgetAcceptedSend(string? sessionId)
    {
        if (sessionId is not null) _acceptedSends.Remove(sessionId);
    }

    /// <summary>
    /// Puts a send whose run was declined back in the composer. Text typed since is
    /// never overwritten: the accepted send returns ahead of it, with its files and
    /// inline links. Returns whether the message came back.
    /// </summary>
    internal bool RestoreDeclinedSend(string sessionId, string liveText)
    {
        if (!_acceptedSends.Remove(sessionId, out var sent)) return false;

        var liveAttachments = Attachments.ToList();
        var liveReferences = References.ToList();
        if (string.IsNullOrWhiteSpace(liveText) && liveAttachments.Count == 0 && liveReferences.Count == 0)
        {
            TextReplaced?.Invoke(sent.RawText);
            foreach (var attachment in sent.Attachments) Attachments.Add(attachment);
            ReplaceReferences(sent.References);
            _drafts.TrySave(sessionId, sent.RawText, Attachments, References.ToList());
            return true;
        }

        // The accepted send goes back in front of whatever was added while the trust
        // prompt was up, the same order ReturnAttachments and ReturnToDraft keep.
        string mergedText = sent.RawText.Length == 0 || liveText.Length == 0
            ? sent.RawText + liveText
            : sent.RawText + Environment.NewLine + liveText;
        TextReplaced?.Invoke(mergedText);

        var mergedAttachments = new List<ImageAttachmentItem>();
        foreach (var attachment in sent.Attachments) AddDraftAttachment(mergedAttachments, attachment);
        foreach (var attachment in liveAttachments) AddDraftAttachment(mergedAttachments, attachment);
        Attachments.Clear();
        foreach (var attachment in mergedAttachments) Attachments.Add(attachment);

        // Live spans were measured against liveText, which is the suffix of mergedText.
        int liveOffset = mergedText.Length - liveText.Length;
        var mergedReferences = new List<SessionReferenceSpan>(sent.References);
        foreach (var reference in liveReferences)
            mergedReferences.Add(reference with { Start = reference.Start + liveOffset });
        ReplaceReferences(mergedReferences);

        _drafts.TrySave(sessionId, mergedText, Attachments, References.ToList());
        return true;
    }

    private readonly Dictionary<string, ComposerSnapshot> _acceptedSends = new(StringComparer.Ordinal);

    /// <summary>
    /// Puts back the files of a message that did not leave (a steer the Host refused), ahead
    /// of any attached since. Files already in the composer are not added twice.
    /// </summary>
    internal void ReturnAttachments(string? sessionId, string liveText, IEnumerable<ImageAttachmentItem> attachments)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        var index = 0;
        foreach (var attachment in attachments)
        {
            if (Attachments.Contains(attachment) || IsAlreadyAttached(attachment)) continue;
            Attachments.Insert(index++, attachment);
        }

        if (index > 0) ReportRetention(_drafts.TrySave(sessionId, liveText, Attachments, References.ToList()));
    }

    /// <summary>
    /// Keeps a message whose send outlived its chat in that session's draft. The live
    /// composer belongs to whichever chat is on screen now, so neither the text box, its
    /// attachments nor the queue are touched. Text and files the session kept when it was
    /// left stay after this message, as <see cref="ReturnAttachments"/> keeps that order
    /// for the live composer.
    /// </summary>
    /// <returns>False when the draft store refused the content at its retention bound.</returns>
    internal bool ReturnToDraft(string sessionId, string text, IEnumerable<ImageAttachmentItem> attachments,
        IReadOnlyList<SessionReferenceSpan>? references = null)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        var merged = new List<ImageAttachmentItem>();
        foreach (var attachment in attachments) AddDraftAttachment(merged, attachment);
        foreach (var attachment in _drafts.RestoreAttachments(sessionId)) AddDraftAttachment(merged, attachment);
        var mergedReferences = new List<SessionReferenceSpan>();
        if (references is not null) mergedReferences.AddRange(references);
        string retained = _drafts.Restore(sessionId);
        string mergedText = string.IsNullOrEmpty(retained) ? text : text + Environment.NewLine + retained;
        if (!string.IsNullOrEmpty(retained))
        {
            // The retained draft sits after the returned message, so its inline title spans move too.
            var offset = text.Length + Environment.NewLine.Length;
            foreach (var span in _drafts.RestoreReferences(sessionId))
                mergedReferences.Add(span with { Start = span.Start + offset });
        }
        return _drafts.TrySave(sessionId, mergedText, merged, mergedReferences);
    }

    /// <summary>A draft attachment is the same chip when the id or the file matches.</summary>
    private static void AddDraftAttachment(List<ImageAttachmentItem> attachments, ImageAttachmentItem attachment)
    {
        if (attachments.Any(existing => IsSameDraftAttachment(existing, attachment))) return;
        attachments.Add(attachment);
    }

    private static bool IsSameDraftAttachment(ImageAttachmentItem left, ImageAttachmentItem right) =>
        string.Equals(left.Id, right.Id, StringComparison.Ordinal)
        || (!string.IsNullOrEmpty(left.FilePath)
            && !string.IsNullOrEmpty(right.FilePath)
            && string.Equals(left.FilePath, right.FilePath, StringComparison.OrdinalIgnoreCase));

    /// <summary>Empties the text only, as when typed "Continue" resumes a run.</summary>
    internal void ClearText() => TextReplaced?.Invoke(string.Empty);

    /// <summary>
    /// Puts what the composer holds behind the run in hand. False means the content
    /// stayed where it was: nothing to queue, or the queue is full.
    /// </summary>
    internal bool QueueCurrent(string? sessionId, string text, CreateRunProviderSelection providerSelection)
    {
        ArgumentNullException.ThrowIfNull(providerSelection);
        var snapshot = TakeSnapshot(text);
        if (snapshot.IsEmpty) return false;
        // The queued turn becomes a new run after this one ends, so the Host resolves the
        // mentions there. Its label still comes from the typed text and chat titles, never ids.
        var prompt = SessionReferenceComposer.ComposeHostPrompt(snapshot.RawText, snapshot.References).Trim();
        if (!Queue.TryEnqueue(prompt, snapshot.Text, snapshot.Attachments, providerSelection,
                snapshot.References.Select(reference => reference.Title).ToArray(),
                SessionReferenceDisplay.FromComposerSpans(snapshot.References)))
        {
            _runPanel.ShowLocalStatus(AgentComposerPresentation.QueueFullStatus);
            return false;
        }

        ClearAfterSend(sessionId);
        _runPanel.ShowLocalStatus(AgentComposerPresentation.QueuedStatus);
        return true;
    }

    /// <summary>
    /// The text a sent user bubble shows. <paramref name="displayUserText"/> is what the
    /// user typed, which is empty for an attachment-only turn (the bubble stays hidden);
    /// null means the caller has no typed view and the composed prompt is the only text.
    /// </summary>
    public static string UserMessageContent(string? displayUserText, string composedText) =>
        displayUserText ?? composedText;

    /// <summary>
    /// The create-run image payloads for one turn, one data URL per image. Returns false
    /// when an image has no normalized bytes: the Host accepts only data URLs, and a raw
    /// file path would fail the whole create call, so the turn is refused locally instead.
    /// </summary>
    public static bool TryBuildImagePayloads(
        IReadOnlyList<ImageAttachmentItem>? attachments,
        out IReadOnlyList<string>? payloads)
    {
        payloads = null;
        if (attachments is null || attachments.Count == 0) return true;

        var urls = new List<string>();
        foreach (var attachment in attachments)
        {
            if (!attachment.IsImage) continue;
            if (string.IsNullOrEmpty(attachment.Base64Data)) return false;
            urls.Add($"data:{attachment.MimeType};base64,{attachment.Base64Data}");
        }

        payloads = urls;
        return true;
    }

    /// <summary>
    /// The prompt the Agent actually receives: the typed text with every attached
    /// document inlined above it as labelled fenced blocks. The send path and the
    /// queue drain share it, so a turn is inlined the same way however it left
    /// the composer.
    /// </summary>
    public static string BuildEffectivePrompt(string text, IReadOnlyList<ImageAttachmentItem> attachments)
    {
        var documents = attachments
            .Where(attachment => !attachment.IsImage
                && (attachment.IsReference || !string.IsNullOrWhiteSpace(attachment.TextContent)))
            .ToList();
        if (documents.Count == 0)
        {
            return text;
        }

        var builder = new System.Text.StringBuilder();
        foreach (var document in documents)
        {
            if (document.IsReference)
            {
                builder.AppendLine($"[Attached workspace file: {document.ReferencePath} ({document.FormattedSize})]");
                builder.AppendLine("The file contents are not inlined. Read it from the workspace with the file-reading tool when needed.");
                builder.AppendLine();
                continue;
            }

            string language = document.FileExtension.TrimStart('.');
            builder.AppendLine($"[Attached file: {document.FileName} ({document.FormattedSize})]");
            builder.AppendLine($"```{language}");
            builder.AppendLine(document.TextContent);
            builder.AppendLine("```");
            builder.AppendLine();
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            builder.AppendLine(text);
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// The error shown when the composed prompt would exceed either Host bound. The
    /// Host rejects the whole create call, so the GUI must refuse before sending
    /// rather than let a 5 MiB text attachment turn into a failed turn. Both bounds
    /// are checked: the character bound is the outer UI bound, and the UTF-8 byte
    /// bound is what the Host stores, so one non-ASCII text file can pass the first
    /// and still overflow the second.
    /// </summary>
    public static string? PromptLimitStatus(string effectivePrompt)
    {
        int characters = effectivePrompt.Length;
        int bytes = System.Text.Encoding.UTF8.GetByteCount(effectivePrompt);
        return characters <= AgentRunLimits.MaxPromptChars && bytes <= AgentRunLimits.MaxPromptBytes
            ? null
            : $"Prompt is {characters.ToString("N0", CultureInfo.InvariantCulture)} / {AgentRunLimits.MaxPromptChars.ToString("N0", CultureInfo.InvariantCulture)} characters and {bytes.ToString("N0", CultureInfo.InvariantCulture)} / {AgentRunLimits.MaxPromptBytes.ToString("N0", CultureInfo.InvariantCulture)} UTF-8 bytes. Shorten the message or attach a smaller file.";
    }

    /// <summary>
    /// A draft over the bound says so; once it fits again that message is withdrawn.
    /// Any other composer message (a queue notice, a rejected file) is left alone.
    /// </summary>
    private void ReportRetention(bool saved)
    {
        if (!saved)
        {
            _runPanel.ShowLocalStatus(ComposerDraftStore.RetentionLimitStatus);
        }
        else if (_runPanel.LocalStatus == ComposerDraftStore.RetentionLimitStatus)
        {
            _runPanel.ClearLocalStatus();
        }
    }
}
