using System.Text.Json.Nodes;

namespace RuAgent.Protocol.Harness;

public enum AgentPolicySubject
{
    WorkspaceRead,
    Web,
    WorkspaceMutation,
    WorkspaceTerminal,
    ExternalStructuredRead,
    ExternalStructuredFile,
    ExternalTerminal,
    StructuredProtectedPath,
    HardInvalid,
}

public enum AgentPolicyDecision
{
    Allow,
    Ask,
    Deny,
}

public enum PresetTerminalAuthority
{
    Denied,
    WorkspaceCurrentUser,
    WindowsCurrentUser,
}

public sealed record AgentPolicyRule(
    AgentPolicySubject Subject,
    AgentPolicyDecision Decision);

public sealed record AgentPolicyProfile
{
    private static readonly AgentPolicySubject[] OrderedSubjects =
    [
        AgentPolicySubject.WorkspaceRead,
        AgentPolicySubject.Web,
        AgentPolicySubject.WorkspaceMutation,
        AgentPolicySubject.WorkspaceTerminal,
        AgentPolicySubject.ExternalStructuredRead,
        AgentPolicySubject.ExternalStructuredFile,
        AgentPolicySubject.ExternalTerminal,
        AgentPolicySubject.StructuredProtectedPath,
        AgentPolicySubject.HardInvalid,
    ];

    public AgentPolicyProfile(
        string version,
        string preset,
        PresetTerminalAuthority terminalAuthority,
        IReadOnlyList<AgentPolicyRule> rules)
    {
        ValidateHeader(version, preset, terminalAuthority);
        Version = version;
        Preset = preset;
        TerminalAuthority = terminalAuthority;
        Rules = CopyRules(preset, rules);
    }

    public string Version { get; }
    public string Preset { get; }
    public PresetTerminalAuthority TerminalAuthority { get; }
    public IReadOnlyList<AgentPolicyRule> Rules { get; }

    public AgentPolicyDecision DecisionFor(AgentPolicySubject subject)
    {
        if (!IsDefined(subject))
        {
            throw new AgentProtocolException("invalid_subject");
        }

        foreach (var rule in Rules)
        {
            if (rule.Subject == subject)
            {
                return rule.Decision;
            }
        }

        throw new AgentProtocolException("invalid_profile");
    }

    public bool HasSameSemanticsAs(AgentPolicyProfile other)
    {
        if (other is null
            || !string.Equals(Version, other.Version, StringComparison.Ordinal)
            || !string.Equals(Preset, other.Preset, StringComparison.Ordinal)
            || TerminalAuthority != other.TerminalAuthority
            || Rules.Count != other.Rules.Count)
        {
            return false;
        }

        foreach (var rule in Rules)
        {
            if (other.DecisionFor(rule.Subject) != rule.Decision)
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<AgentPolicyRule> CopyRules(
        string preset,
        IReadOnlyList<AgentPolicyRule> rules)
    {
        if (rules is null || rules.Count != OrderedSubjects.Length)
        {
            throw InvalidProfile();
        }

        var seen = new HashSet<AgentPolicySubject>();
        var copy = new List<AgentPolicyRule>(rules.Count);
        foreach (var rule in rules)
        {
            if (rule is null
                || !IsDefined(rule.Subject)
                || !IsDefined(rule.Decision)
                || !AgentPolicyProfileCatalog.IsCanonicalDecision(preset, rule.Subject, rule.Decision)
                || !seen.Add(rule.Subject))
            {
                throw InvalidProfile();
            }

            copy.Add(rule);
        }

        foreach (var subject in OrderedSubjects)
        {
            if (!seen.Contains(subject))
            {
                throw InvalidProfile();
            }
        }

        return Array.AsReadOnly(copy.OrderBy(rule => (int)rule.Subject).ToArray());
    }

    private static void ValidateHeader(
        string version,
        string preset,
        PresetTerminalAuthority terminalAuthority)
    {
        AgentPolicyProfileCatalog.ValidatePreset(preset);
        if (version != AgentPolicyProfileCatalog.Version
            || terminalAuthority != AgentPolicyProfileCatalog.CanonicalTerminalAuthority(preset))
        {
            throw InvalidProfile();
        }
    }

    private static bool IsDefined(AgentPolicySubject subject) =>
        subject is AgentPolicySubject.WorkspaceRead
            or AgentPolicySubject.Web
            or AgentPolicySubject.WorkspaceMutation
            or AgentPolicySubject.WorkspaceTerminal
            or AgentPolicySubject.ExternalStructuredRead
            or AgentPolicySubject.ExternalStructuredFile
            or AgentPolicySubject.ExternalTerminal
            or AgentPolicySubject.StructuredProtectedPath
            or AgentPolicySubject.HardInvalid;

    private static bool IsDefined(AgentPolicyDecision decision) =>
        decision is AgentPolicyDecision.Allow
            or AgentPolicyDecision.Ask
            or AgentPolicyDecision.Deny;

    private static AgentProtocolException InvalidProfile() => new("invalid_profile");
}

public static class AgentPolicyProfileCatalog
{
    // Also the persisted session permission_profile_version (through
    // AgentPermissionPresetMapper), and existing sessions only upgrade from 1 to
    // current; additive subject extensions therefore keep this version so an
    // upgrade never strands a saved Standard/Plan/Full Access selection.
    public const string Version = "2";
    public const string PlanPresetWireValue = BrokerPolicyContracts.PlanPresetWireValue;
    public const string StandardPresetWireValue = BrokerPolicyContracts.StandardPresetWireValue;
    public const string FullAccessPresetWireValue = BrokerPolicyContracts.FullAccessPresetWireValue;

    internal static void ValidatePreset(string preset)
    {
        if (!IsKnownPreset(preset))
        {
            throw new AgentProtocolException("invalid_preset");
        }
    }

    internal static PresetTerminalAuthority CanonicalTerminalAuthority(string preset) => preset switch
    {
        PlanPresetWireValue => PresetTerminalAuthority.Denied,
        StandardPresetWireValue => PresetTerminalAuthority.WorkspaceCurrentUser,
        FullAccessPresetWireValue => PresetTerminalAuthority.WindowsCurrentUser,
        _ => throw new AgentProtocolException("invalid_preset"),
    };

    internal static bool IsCanonicalDecision(
        string preset,
        AgentPolicySubject subject,
        AgentPolicyDecision decision) =>
        CanonicalDecision(preset, subject) == decision;

    /// <summary>
    /// Whether <paramref name="preset"/> is an exact canonical wire value
    /// (plan / standard / full_access). Wire-facing payloads validate with
    /// this: no trim, no case folding, no alias — only the values the
    /// protocol carries between Host and runtime.
    /// </summary>
    public static bool IsKnownPreset(string? preset) =>
        preset is PlanPresetWireValue or StandardPresetWireValue or FullAccessPresetWireValue;

    /// <summary>
    /// Normalizes a locally-typed preset selection from a CLI flag, RPC
    /// parameter or Host request body to its canonical wire value: surrounding
    /// whitespace trimmed, case folded, the historical "full" alias resolved
    /// to full_access. Unknown or blank input fails with an empty out value.
    /// </summary>
    public static bool TryNormalizePresetInput(string? raw, out string preset)
    {
        preset = raw is null
            ? string.Empty
            : raw.Trim().ToLowerInvariant();
        preset = preset switch
        {
            PlanPresetWireValue => PlanPresetWireValue,
            StandardPresetWireValue => StandardPresetWireValue,
            FullAccessPresetWireValue => FullAccessPresetWireValue,
            BrokerPolicyContracts.FullAccessInputAlias => FullAccessPresetWireValue,
            _ => string.Empty,
        };
        return preset.Length != 0;
    }

    private static AgentPolicyDecision? CanonicalDecision(
        string preset,
        AgentPolicySubject subject) => (preset, subject) switch
    {
        (PlanPresetWireValue, AgentPolicySubject.WorkspaceRead) => AgentPolicyDecision.Allow,
        (PlanPresetWireValue, AgentPolicySubject.Web) => AgentPolicyDecision.Allow,
        (PlanPresetWireValue, AgentPolicySubject.WorkspaceMutation) => AgentPolicyDecision.Deny,
        (PlanPresetWireValue, AgentPolicySubject.WorkspaceTerminal) => AgentPolicyDecision.Deny,
        (PlanPresetWireValue, AgentPolicySubject.ExternalStructuredRead) => AgentPolicyDecision.Ask,
        (PlanPresetWireValue, AgentPolicySubject.ExternalStructuredFile) => AgentPolicyDecision.Ask,
        (PlanPresetWireValue, AgentPolicySubject.ExternalTerminal) => AgentPolicyDecision.Deny,
        (PlanPresetWireValue, AgentPolicySubject.StructuredProtectedPath) => AgentPolicyDecision.Deny,
        (PlanPresetWireValue, AgentPolicySubject.HardInvalid) => AgentPolicyDecision.Deny,
        (StandardPresetWireValue, AgentPolicySubject.WorkspaceRead) => AgentPolicyDecision.Allow,
        (StandardPresetWireValue, AgentPolicySubject.Web) => AgentPolicyDecision.Allow,
        (StandardPresetWireValue, AgentPolicySubject.WorkspaceMutation) => AgentPolicyDecision.Allow,
        (StandardPresetWireValue, AgentPolicySubject.WorkspaceTerminal) => AgentPolicyDecision.Allow,
        (StandardPresetWireValue, AgentPolicySubject.ExternalStructuredRead) => AgentPolicyDecision.Allow,
        (StandardPresetWireValue, AgentPolicySubject.ExternalStructuredFile) => AgentPolicyDecision.Ask,
        (StandardPresetWireValue, AgentPolicySubject.ExternalTerminal) => AgentPolicyDecision.Ask,
        (StandardPresetWireValue, AgentPolicySubject.StructuredProtectedPath) => AgentPolicyDecision.Deny,
        (StandardPresetWireValue, AgentPolicySubject.HardInvalid) => AgentPolicyDecision.Deny,
        (FullAccessPresetWireValue, AgentPolicySubject.WorkspaceRead) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.Web) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.WorkspaceMutation) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.WorkspaceTerminal) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.ExternalStructuredRead) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.ExternalStructuredFile) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.ExternalTerminal) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.StructuredProtectedPath) => AgentPolicyDecision.Allow,
        (FullAccessPresetWireValue, AgentPolicySubject.HardInvalid) => AgentPolicyDecision.Deny,
        _ => null,
    };

    private static readonly IReadOnlyList<AgentPolicyProfile> CatalogProfiles = BuildProfiles();
    private static readonly IReadOnlyDictionary<string, AgentPolicyProfile> ProfilesByPreset =
        CatalogProfiles.ToDictionary(profile => profile.Preset, StringComparer.Ordinal);

    public static IReadOnlyList<AgentPolicyProfile> Profiles => CatalogProfiles;

    public static AgentPolicyProfile Get(string presetWire)
    {
        if (TryGet(presetWire, out var profile) && profile is not null)
        {
            return profile;
        }

        throw new AgentProtocolException("invalid_preset");
    }

    public static bool TryGet(string presetWire, out AgentPolicyProfile? profile)
    {
        if (presetWire is null)
        {
            profile = null;
            return false;
        }

        return ProfilesByPreset.TryGetValue(presetWire, out profile);
    }

    /// <summary>
    /// Whether this profile treats catalog-protected paths (harness key/database
    /// files, runtime descriptors, and RU_PROTECTED_PATHS entries) as ordinary
    /// targets. True only for <c>full_access</c>: the skip-all preset is
    /// literally full, while plan and standard keep the structured
    /// protected-path denial.
    /// </summary>
    public static bool OpensProtectedPaths(AgentPolicyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.DecisionFor(AgentPolicySubject.StructuredProtectedPath) == AgentPolicyDecision.Allow;
    }

    public static string Describe(AgentPolicySubject subject) => subject switch
    {
        AgentPolicySubject.WorkspaceRead => "workspace_read",
        AgentPolicySubject.Web => "web",
        AgentPolicySubject.WorkspaceMutation => "workspace_mutation",
        AgentPolicySubject.WorkspaceTerminal => "workspace_terminal",
        AgentPolicySubject.ExternalStructuredRead => "external_structured_read",
        AgentPolicySubject.ExternalStructuredFile => "external_structured_file",
        AgentPolicySubject.ExternalTerminal => "external_terminal",
        AgentPolicySubject.StructuredProtectedPath => "structured_protected_path",
        AgentPolicySubject.HardInvalid => "hard_invalid",
        _ => throw new AgentProtocolException("invalid_subject"),
    };

    public static string DescribeTerminalAuthority(PresetTerminalAuthority authority) => authority switch
    {
        PresetTerminalAuthority.Denied => "denied",
        PresetTerminalAuthority.WorkspaceCurrentUser => "workspace_current_user",
        PresetTerminalAuthority.WindowsCurrentUser => "windows_current_user",
        _ => throw new AgentProtocolException("invalid_terminal_authority"),
    };

    public static JsonObject WriteProfile(AgentPolicyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var rules = new JsonArray();
        foreach (var rule in profile.Rules.OrderBy(rule => (int)rule.Subject))
        {
            rules.Add(new JsonObject
            {
                ["subject"] = Describe(rule.Subject),
                ["decision"] = DescribeDecision(rule.Decision),
            });
        }

        return new JsonObject
        {
            ["version"] = profile.Version,
            ["preset"] = profile.Preset,
            ["terminal_authority"] = DescribeTerminalAuthority(profile.TerminalAuthority),
            ["rules"] = rules,
        };
    }

    public static AgentPolicyProfile ReadProfile(JsonObject node)
    {
        ArgumentNullException.ThrowIfNull(node);
        RequireExactKeys(node, ["version", "preset", "terminal_authority", "rules"]);

        var preset = RequiredString(node, "preset");
        ValidatePreset(preset);
        var version = RequiredString(node, "version");
        var authority = RequiredString(node, "terminal_authority");
        if (!TryParseTerminalAuthority(authority, out var terminalAuthority)
            || node["rules"] is not JsonArray rulesNode)
        {
            throw InvalidProfile();
        }

        var rules = new List<AgentPolicyRule>(rulesNode.Count);
        foreach (var item in rulesNode)
        {
            if (item is not JsonObject rule
                || !HasExactKeys(rule, ["subject", "decision"])
                || !TryParseSubject(RequiredString(rule, "subject"), out var subject)
                || !TryParseDecision(RequiredString(rule, "decision"), out var decision))
            {
                throw InvalidProfile();
            }

            rules.Add(new AgentPolicyRule(subject, decision));
        }

        return new AgentPolicyProfile(version, preset, terminalAuthority, rules);
    }

    private static IReadOnlyList<AgentPolicyProfile> BuildProfiles()
    {
        var profiles = new AgentPolicyProfile[]
        {
            new(
                Version,
                PlanPresetWireValue,
                PresetTerminalAuthority.Denied,
                [
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceRead, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.Web, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceMutation, AgentPolicyDecision.Deny),
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceTerminal, AgentPolicyDecision.Deny),
                    new AgentPolicyRule(AgentPolicySubject.ExternalStructuredRead, AgentPolicyDecision.Ask),
                    new AgentPolicyRule(AgentPolicySubject.ExternalStructuredFile, AgentPolicyDecision.Ask),
                    new AgentPolicyRule(AgentPolicySubject.ExternalTerminal, AgentPolicyDecision.Deny),
                    new AgentPolicyRule(AgentPolicySubject.StructuredProtectedPath, AgentPolicyDecision.Deny),
                    new AgentPolicyRule(AgentPolicySubject.HardInvalid, AgentPolicyDecision.Deny),
                ]),
            new(
                Version,
                StandardPresetWireValue,
                PresetTerminalAuthority.WorkspaceCurrentUser,
                [
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceRead, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.Web, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceMutation, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceTerminal, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.ExternalStructuredRead, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.ExternalStructuredFile, AgentPolicyDecision.Ask),
                    new AgentPolicyRule(AgentPolicySubject.ExternalTerminal, AgentPolicyDecision.Ask),
                    new AgentPolicyRule(AgentPolicySubject.StructuredProtectedPath, AgentPolicyDecision.Deny),
                    new AgentPolicyRule(AgentPolicySubject.HardInvalid, AgentPolicyDecision.Deny),
                ]),
            new(
                Version,
                FullAccessPresetWireValue,
                PresetTerminalAuthority.WindowsCurrentUser,
                [
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceRead, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.Web, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceMutation, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.WorkspaceTerminal, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.ExternalStructuredRead, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.ExternalStructuredFile, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.ExternalTerminal, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.StructuredProtectedPath, AgentPolicyDecision.Allow),
                    new AgentPolicyRule(AgentPolicySubject.HardInvalid, AgentPolicyDecision.Deny),
                ]),
        };

        return Array.AsReadOnly(profiles);
    }

    private static string DescribeDecision(AgentPolicyDecision decision) => decision switch
    {
        AgentPolicyDecision.Allow => BrokerPolicyContracts.AllowWireValue,
        AgentPolicyDecision.Ask => BrokerPolicyContracts.AskWireValue,
        AgentPolicyDecision.Deny => BrokerPolicyContracts.DenyWireValue,
        _ => throw new AgentProtocolException("invalid_decision"),
    };

    private static bool TryParseSubject(string value, out AgentPolicySubject subject)
    {
        switch (value)
        {
            case "workspace_read": subject = AgentPolicySubject.WorkspaceRead; return true;
            case "web": subject = AgentPolicySubject.Web; return true;
            case "workspace_mutation": subject = AgentPolicySubject.WorkspaceMutation; return true;
            case "workspace_terminal": subject = AgentPolicySubject.WorkspaceTerminal; return true;
            case "external_structured_read": subject = AgentPolicySubject.ExternalStructuredRead; return true;
            case "external_structured_file": subject = AgentPolicySubject.ExternalStructuredFile; return true;
            case "external_terminal": subject = AgentPolicySubject.ExternalTerminal; return true;
            case "structured_protected_path": subject = AgentPolicySubject.StructuredProtectedPath; return true;
            case "hard_invalid": subject = AgentPolicySubject.HardInvalid; return true;
            default: subject = default; return false;
        }
    }

    private static bool TryParseDecision(string value, out AgentPolicyDecision decision)
    {
        switch (value)
        {
            case BrokerPolicyContracts.AllowWireValue: decision = AgentPolicyDecision.Allow; return true;
            case BrokerPolicyContracts.AskWireValue: decision = AgentPolicyDecision.Ask; return true;
            case BrokerPolicyContracts.DenyWireValue: decision = AgentPolicyDecision.Deny; return true;
            default: decision = default; return false;
        }
    }

    private static bool TryParseTerminalAuthority(string value, out PresetTerminalAuthority authority)
    {
        switch (value)
        {
            case "denied": authority = PresetTerminalAuthority.Denied; return true;
            case "workspace_current_user": authority = PresetTerminalAuthority.WorkspaceCurrentUser; return true;
            case "windows_current_user": authority = PresetTerminalAuthority.WindowsCurrentUser; return true;
            default: authority = default; return false;
        }
    }

    private static string RequiredString(JsonObject node, string property) =>
        node[property] is JsonValue value && value.TryGetValue<string>(out var result)
            ? result
            : throw InvalidProfile();

    private static void RequireExactKeys(JsonObject node, IReadOnlyList<string> expected)
    {
        if (!HasExactKeys(node, expected))
        {
            throw InvalidProfile();
        }
    }

    private static bool HasExactKeys(JsonObject node, IReadOnlyList<string> expected) =>
        node.Count == expected.Count && expected.All(node.ContainsKey);

    private static AgentProtocolException InvalidProfile() => new("invalid_profile");
}
