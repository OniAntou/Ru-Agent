using System.Text;
using RuBackend.Business.Settings;

namespace RuBackend.Harness.Prompting;

/// <summary>
/// Bounded prompt reference advertising the host-configured child model allowlist to the
/// root model. Only settings supply routes; workspace content never appears here.
/// </summary>
internal static class SubagentModelAllowlistPrompt
{
    internal static string Describe(IReadOnlyList<SubagentModelRoute> routes)
    {
        if (routes.Count == 0) return string.Empty;
        var builder = new StringBuilder();
        builder.AppendLine("User-configured child model allowlist from settings. Call agent_spawn with model=<model> and provider_id=<backend> to use one of these routes; an allowlisted route needs no mention in the user's request. Omitting model and provider_id inherits your exact pinned model. Any other route still requires the user to name its model in their own prompt, and a failure never falls back to another route.");
        foreach (var route in routes.Take(SubagentModelAllowlist.MaximumEntries))
        {
            builder.Append("- backend=").Append(route.Backend).Append(" | model=").Append(route.Model);
            if (route.ReasoningEffort is { } effort) builder.Append(" | reasoning_effort=").Append(effort);
            builder.AppendLine();
        }

        return builder.ToString().TrimEnd();
    }
}