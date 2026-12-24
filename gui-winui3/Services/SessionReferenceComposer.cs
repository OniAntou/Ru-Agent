using System.Globalization;
using System.IO;
using System.Text;
using RuApp.Models;

namespace RuApp.Services;

/// <summary>One row of the composer's @ picker.</summary>
public sealed record SessionReferenceCandidate(
    string SessionId,
    string Title,
    string ContextLine,
    string AutomationName,
    bool AlreadyReferenced,
    bool CanAdd,
    bool IsRunning)
{
    /// <summary>Rows that cannot be added yet stay readable but recede; the footer says why.</summary>
    public double RowOpacity => CanAdd || AlreadyReferenced ? 1.0 : 0.45;
}

/// <summary>One inline title span as the composer paints it: a link, a lookup, or a warning.</summary>
public sealed record SessionReferenceInlineView(
    string SessionId,
    int Start,
    int Length,
    bool CanOpen,
    bool HasWarning,
    string Title,
    string Tooltip)
{
    public string OpenAutomationName => $"Open referenced chat: {Title}";
}

/// <summary>
/// The @ picker's product rules, independent of WinUI: which sessions can be offered, how a
/// typed query narrows and orders them, and how inline titles become the canonical mentions
/// only in the prompt sent to the Host. The Host remains the authority on resolution, limits
/// and what a snapshot contains.
/// </summary>
public static class SessionReferenceComposer
{
    public const int MaximumSuggestions = 7;

    /// <summary>A reference needs at least one stored user/assistant exchange to carry any text.</summary>
    public const int MinimumMessages = 2;

    /// <summary>Whether choosing this chat now would have a completed exchange to snapshot.</summary>
    public static bool CanReference(SessionInfo? session) => session is not null
        && !string.IsNullOrWhiteSpace(session.Id)
        && session.MessageCount >= MinimumMessages;

    /// <summary>
    /// Chats the picker can offer, best match first. The current chat, drafts without a finished
    /// exchange and internal sessions (which the session listing never returns) are left out.
    /// With no query, recent chats from the current workspace lead.
    /// </summary>
    public static IReadOnlyList<SessionReferenceCandidate> Suggest(
        IReadOnlyList<SessionInfo>? sessions,
        string? currentSessionId,
        string? currentWorkspacePath,
        string? query,
        IReadOnlyList<string> existingIds,
        DateTimeOffset now,
        int maximum = MaximumSuggestions)
    {
        if (sessions is null || sessions.Count == 0 || maximum <= 0) return [];
        existingIds ??= [];
        var foldedQuery = Fold(query);
        var tokens = foldedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lead = tokens.Length > 0 ? tokens[0] : string.Empty;
        var wanted = new List<(SessionInfo Session, int Rank, int WorkspaceOrder, long Ticks)>();

        foreach (var session in sessions)
        {
            if (!CanReference(session)) continue;
            if (!string.IsNullOrWhiteSpace(currentSessionId)
                && string.Equals(session.Id, currentSessionId.Trim(), StringComparison.OrdinalIgnoreCase)) continue;

            var title = Fold(TitleOf(session));
            // Display placeholders such as "No workspace" are not search terms: every folderless
            // chat would otherwise answer queries like "k" through the word "workspace".
            var workspace = Fold(SearchableWorkspaceOf(session));
            if (tokens.Length > 0)
            {
                var haystack = workspace.Length > 0 ? title + " " + workspace : title;
                if (tokens.Any(token => !haystack.Contains(token, StringComparison.Ordinal))) continue;
            }

            var rank = foldedQuery.Length == 0 ? 0
                : title.StartsWith(foldedQuery, StringComparison.Ordinal) ? 0
                : title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(word => word.StartsWith(lead, StringComparison.Ordinal)) ? 1
                : title.Contains(lead, StringComparison.Ordinal) ? 2
                : workspace.Contains(lead, StringComparison.Ordinal) ? 3
                : 4;
            wanted.Add((session, rank, SameWorkspace(session, currentWorkspacePath) ? 0 : 1, UpdatedTicks(session)));
        }

        return wanted
            .OrderBy(item => item.Rank)
            .ThenBy(item => item.WorkspaceOrder)
            .ThenByDescending(item => item.Ticks)
            .ThenBy(item => TitleOf(item.Session), StringComparer.OrdinalIgnoreCase)
            .Take(maximum)
            .Select(item =>
            {
                var session = item.Session;
                var title = TitleOf(session);
                var context = ContextLine(session, now);
                var referenced = existingIds.Contains(session.Id, StringComparer.OrdinalIgnoreCase);
                var canAdd = !referenced && existingIds.Count < SessionReferenceText.MaximumReferences;
                var state = referenced ? ", already referenced" : !canAdd ? ", reference limit reached" : string.Empty;
                return new SessionReferenceCandidate(
                    session.Id,
                    title,
                    context,
                    $"{title}, {context}{state}",
                    referenced,
                    canAdd,
                    session.IsAgentRunning);
            })
            .ToArray();
    }

    /// <summary>
    /// What one inline title span means right now: a link that opens its chat, a title being
    /// looked up, or a warning painted in place. The span index is the rendered title already
    /// present in the draft; no session id is exposed to the UI.
    /// </summary>
    public static IReadOnlyList<SessionReferenceInlineView> InlineViews(
        IReadOnlyList<SessionReferenceSpan>? spans,
        string? currentSessionId,
        IReadOnlyList<SessionInfo>? sessions,
        bool loading)
    {
        if (spans is null || spans.Count == 0) return [];
        var known = sessions ?? [];
        var distinct = new List<string>();
        foreach (var span in spans.OrderBy(item => item.Start))
            if (SessionReferenceText.IsCanonicalId(span.SessionId) && !distinct.Contains(span.SessionId, StringComparer.Ordinal))
                distinct.Add(span.SessionId);

        var views = new List<SessionReferenceInlineView>(spans.Count);
        foreach (var span in spans.OrderBy(item => item.Start))
        {
            if (!SessionReferenceText.IsCanonicalId(span.SessionId) || span.Length <= 0 || span.Title.Length != span.Length) continue;
            if (!string.IsNullOrWhiteSpace(currentSessionId)
                && string.Equals(span.SessionId, currentSessionId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                views.Add(new SessionReferenceInlineView(span.SessionId, span.Start, span.Length, false, true,
                    "Can't reference this chat",
                    "A message can't reference the chat it is sent in. Backspace or Delete removes this link."));
                continue;
            }
            if (distinct.IndexOf(span.SessionId) >= SessionReferenceText.MaximumReferences)
            {
                views.Add(new SessionReferenceInlineView(span.SessionId, span.Start, span.Length, false, true,
                    "Over the 3-chat limit",
                    "Ru accepts at most 3 referenced chats per message. Backspace or Delete removes a link."));
                continue;
            }
            var session = known.FirstOrDefault(item => string.Equals(item.Id, span.SessionId, StringComparison.OrdinalIgnoreCase));
            if (session is not null)
            {
                var title = TitleOf(session);
                var workspace = WorkspaceOf(session);
                views.Add(new SessionReferenceInlineView(span.SessionId, span.Start, span.Length, true, false, title,
                    $"{title} · {workspace}\nClick to open this chat. Each message sends it a read-only copy of its latest Q&A. Backspace or Delete removes the link."));
                continue;
            }
            if (span.IsResolved && loading)
            {
                views.Add(new SessionReferenceInlineView(span.SessionId, span.Start, span.Length, true, false, span.Title,
                    $"{span.Title}\nClick to open this chat. Backspace or Delete removes the link."));
                continue;
            }
            if (!span.IsResolved && loading)
            {
                views.Add(new SessionReferenceInlineView(span.SessionId, span.Start, span.Length, false, false, "Checking chat…",
                    "Looking up this referenced chat."));
                continue;
            }
            views.Add(new SessionReferenceInlineView(span.SessionId, span.Start, span.Length, false, true, "Chat unavailable",
                "This chat is not available. Backspace or Delete removes the link before sending."));
        }
        return views;
    }

    /// <summary>
    /// The prompt the Host receives. The composer holds visible session titles inline in the
    /// sentence; here each valid title span is replaced in place by its canonical
    /// <c>@session:&lt;id&gt;</c>, so the Host resolves the same mention positions the user
    /// wrote. The composer and drafts never contain those ids. A span whose visible title no
    /// longer matches the text is left as plain words.
    /// </summary>
    public static string ComposeHostPrompt(string? typedText, IReadOnlyList<SessionReferenceSpan>? references)
    {
        var text = typedText ?? string.Empty;
        if (references is null || references.Count == 0) return text;
        var ordered = references
            .Where(span => SessionReferenceText.IsCanonicalId(span.SessionId)
                && span.Length > 0 && span.Start >= 0 && span.End <= text.Length
                && span.Title.Length == span.Length
                && string.CompareOrdinal(text, span.Start, span.Title, 0, span.Length) == 0)
            .OrderBy(span => span.Start)
            .ToArray();
        if (ordered.Length == 0) return text;

        StringBuilder? builder = null;
        var cursor = 0;
        foreach (var span in ordered)
        {
            if (span.Start < cursor) continue;
            builder ??= new StringBuilder(text.Length + 16);
            builder.Append(text, cursor, span.Start - cursor);
            builder.Append(SessionReferenceText.For(span.SessionId));
            cursor = span.End;
        }
        if (builder is null) return text;
        builder.Append(text, cursor, text.Length - cursor);
        return builder.ToString();
    }

    /// <summary>The typed query as one bounded line for the picker's empty state.</summary>
    public static string DisplayQuery(string? query)
    {
        var line = Collapse(query ?? string.Empty);
        return line.Length <= 40 ? line : line[..39] + "…";
    }

    public static string TitleOf(SessionInfo session) =>
        string.IsNullOrWhiteSpace(session.Title) ? "Untitled chat" : Collapse(session.Title);

    private static string SearchableWorkspaceOf(SessionInfo session)
    {
        if (!string.IsNullOrWhiteSpace(session.WorkspaceLabel)) return Collapse(session.WorkspaceLabel);
        if (string.IsNullOrWhiteSpace(session.WorkspacePath)) return string.Empty;
        var trimmed = session.WorkspacePath.Trim().TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        return !string.IsNullOrWhiteSpace(name) ? name : trimmed;
    }

    public static string WorkspaceOf(SessionInfo session)
    {
        if (!string.IsNullOrWhiteSpace(session.WorkspaceLabel)) return Collapse(session.WorkspaceLabel);
        if (!string.IsNullOrWhiteSpace(session.WorkspacePath))
        {
            var trimmed = session.WorkspacePath.Trim().TrimEnd('\\', '/');
            var name = Path.GetFileName(trimmed);
            if (!string.IsNullOrWhiteSpace(name)) return name;
            if (!string.IsNullOrWhiteSpace(trimmed)) return trimmed;
        }
        return session.WorkspaceKind == "scratch" ? "Scratch workspace" : "No workspace";
    }

    private static string ContextLine(SessionInfo session, DateTimeOffset now)
    {
        var parts = new List<string> { WorkspaceOf(session) };
        var time = SessionTimeFormatter.Format(session.DisplayTime, now);
        if (time.Length > 0) parts.Add(time);
        if (!string.IsNullOrWhiteSpace(session.AgentStatusText)) parts.Add(session.AgentStatusText);
        return string.Join(" · ", parts);
    }

    private static bool SameWorkspace(SessionInfo session, string? currentWorkspacePath)
    {
        if (string.IsNullOrWhiteSpace(currentWorkspacePath) || string.IsNullOrWhiteSpace(session.WorkspacePath)) return false;
        static string Normalize(string path) => path.Trim().TrimEnd('\\', '/');
        return string.Equals(Normalize(session.WorkspacePath), Normalize(currentWorkspacePath), StringComparison.OrdinalIgnoreCase);
    }

    private static long UpdatedTicks(SessionInfo session)
    {
        var display = session.DisplayTime;
        return DateTimeOffset.TryParse(display, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed.UtcDateTime.Ticks : 0;
    }

    /// <summary>Lowercase, diacritic-free text for matching, so 'ke hoach' finds 'Kế hoạch' and case never matters.</summary>
    internal static string Fold(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(character switch { 'đ' => 'd', 'Đ' => 'D', _ => char.ToLowerInvariant(character) });
        }
        return Collapse(builder.ToString().Normalize(NormalizationForm.FormC));
    }

    private static string Collapse(string value) =>
        string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
