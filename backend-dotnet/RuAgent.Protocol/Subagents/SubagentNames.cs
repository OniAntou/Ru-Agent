using System.Text.RegularExpressions;

namespace RuAgent.Protocol.Subagents;

/// <summary>
/// Optional model-facing agent names (level 2). A name is a short lowercase label chosen by
/// the lead, unique within one chat session, immutable once stored and never authority:
/// the Host always resolves a name to an agent id and authorizes by that id. Names reserve
/// the lead/root tokens so a child can never impersonate the lead.
/// </summary>
public static class SubagentNames
{
    public const int MaxCharacters = 32;
    public const string LeadToken = "lead";
    public const string RootToken = "root";
    // "tasks" would shadow GET /agent/v1/runs/{runId}/subagents/tasks as a literal route segment.
    public const string TasksToken = "tasks";

    // \z, not $: .NET's $ also matches before a trailing newline, which would let
    // "tasks\n"/"lead\n" slip past the shape and reserved-name checks.
    private static readonly Regex Shape = new(@"^[a-z][a-z0-9-]{0,31}\z", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static bool IsValid(string? name) => name is not null && Shape.IsMatch(name);

    public static bool IsReserved(string? name) => name is LeadToken or RootToken or TasksToken;

    public static bool IsLeadTarget(string? token) => token is LeadToken or RootToken;

    /// <summary>The deterministic auto name used when the spawn omits <c>name</c>.</summary>
    public static string Auto(int ordinal) => "agent-" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
