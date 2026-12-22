namespace RuApp.Models;

/// <summary>
/// One original activity line inside an expanded read/list group. The source row
/// supplies its display icon; the visible words are the ungrouped fields the row
/// already renders, never raw payload or arguments.
/// </summary>
public sealed record AgentActivityFeedGroupDetail(
    AgentActivityItem Source,
    string Verb,
    string Subject,
    string Meta)
{
    public string DisplayText
    {
        get
        {
            string text = string.IsNullOrEmpty(Subject) ? Verb : $"{Verb} {Subject}";
            return Meta.Length == 0 ? text : $"{text} · {Meta}";
        }
    }

    public override string ToString() => DisplayText;
}
