using System.Text.Json.Nodes;
using RuAgent.Protocol.Harness;

namespace RuAgent.Broker.Tests;

internal static class EnvelopeTestSnapshots
{
    public const string WorkspaceId = "ws_11111111111111111111111111111111";
    public const string VolumeSerial = "VOL-1234";
    public const string RootFileId = "fid-1234";
    public const string DisplayHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    public const string CreatedAt = "2026-08-24T12:00:00.0000000+00:00";

    public static BrokerPolicySnapshotWire StandardEmpty(long version = 1) =>
        Snapshot(version, "standard", []);

    public static BrokerPolicySnapshotWire StandardWithRules(params BrokerPolicyRuleWire[] rules) =>
        Snapshot(1, "standard", rules);

    public static BrokerPolicySnapshotWire FullAccessEmpty(long version = 1) =>
        Snapshot(version, "full_access", []);

    public static BrokerPolicySnapshotWire Snapshot(long version, string preset, BrokerPolicyRuleWire[] rules) =>
        new(
            version,
            preset,
            new BrokerPolicyWorkspaceIdentityWire(WorkspaceId, VolumeSerial, RootFileId, DisplayHash),
            rules,
            CreatedAt);

    public static string HashOf(BrokerPolicySnapshotWire snapshot) =>
        RuAgent.Protocol.Harness.BrokerPolicyContracts.ComputeCanonicalSnapshotHash(snapshot);

    public static JsonObject RunOpenPayload(string runId, string sessionId, string canonicalRoot, BrokerPolicySnapshotWire snapshot) =>
        new()
        {
            ["run_id"] = runId,
            ["session_id"] = sessionId,
            ["workspace_id"] = snapshot.Workspace.WorkspaceId,
            ["canonical_root"] = canonicalRoot,
            ["volume_serial"] = snapshot.Workspace.VolumeSerialNumber,
            ["root_file_id"] = snapshot.Workspace.RootFileId,
            ["display_hash"] = snapshot.Workspace.DisplayIdentityHash,
            ["preset"] = snapshot.Preset,
            ["snapshot_version"] = snapshot.Version,
            ["snapshot_hash"] = HashOf(snapshot),
            ["expires_at"] = DateTimeOffset.UtcNow.AddMinutes(5).ToString("O"),
            ["snapshot"] = RuAgent.Protocol.Harness.BrokerPolicyContracts.WriteSnapshot(snapshot),
        };
}
