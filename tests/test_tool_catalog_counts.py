from __future__ import annotations

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DESCRIPTOR = ROOT / "backend-dotnet/RuAgent.Protocol/Tools/AgentToolDescriptorTable.cs"
PROFILES = ROOT / "backend-dotnet/RuAgent.Protocol/AgentToolProfiles.cs"
TASK_CONTRACTS = ROOT / "backend-dotnet/RuAgent.Protocol/Subagents/SubagentTaskContracts.cs"
TOOL_DOC = ROOT / "docs/operations/agent-tools.md"
BROKER_DOC = ROOT / "docs/architecture/broker.md"


def _task_constants() -> dict[str, str]:
    source = TASK_CONTRACTS.read_text(encoding="utf-8")
    return dict(re.findall(r'public const string (CreateTool|ListTool|GetTool|UpdateTool) = "([^"]+)";', source))


def _descriptor_ids(descriptor: str, constants: dict[str, str]) -> list[str]:
    resolved = re.sub(
        r"Id = SubagentTaskLimits\.(\w+)",
        lambda match: f'Id = "{constants[match.group(1)]}"',
        descriptor,
    )
    return re.findall(r'Ordinal = \d+, Id = "([^"]+)"', resolved)


def _profile_counts() -> tuple[int, int, int, int]:
    """Inventory sizes derived from the pinned profile sets, not copied from prose."""
    constants = _task_constants()
    profiles = PROFILES.read_text(encoding="utf-8")
    common_raw = re.search(r"Common = new HashSet<string>\(\s*\[(.*?)\]", profiles, re.S)[1]
    common = set(re.findall(r'"([^"]+)"', common_raw))
    common |= {constants[name] for name in re.findall(r"SubagentTaskLimits\.(\w+)", common_raw)}
    coding = set(re.findall(r'"([^"]+)"', re.search(r"Coding = new HashSet<string>\(\s*\[(.*?)\]", profiles, re.S)[1]))
    team_tasks = set(constants.values())
    # v2: no collaboration additions (task board, agent_list, extra coding tools).
    v2 = (common | coding) - team_tasks - {"agent_list"}
    # v3 adds run_code and apply_patch; v4 adds task tools for the root; v5 adds agent_list.
    v3 = v2 | {"run_code", "apply_patch"}
    v4 = (common | coding | {"run_code", "apply_patch"}) - {"agent_list"}
    v5 = common | coding | {"run_code", "apply_patch"}
    return len(v2), len(v3), len(v4), len(v5)


def test_current_tool_documentation_matches_the_catalog_and_profiles():
    constants = _task_constants()
    descriptor = DESCRIPTOR.read_text(encoding="utf-8")
    ids = _descriptor_ids(descriptor, constants)
    definitions = len(ids)
    host_intercepted = len(re.findall(r"Adapter = AgentToolAdapter\.HostIntercepted", descriptor))
    bindings = definitions - host_intercepted
    v2, v3, v4, v5 = _profile_counts()
    tool_doc = " ".join(TOOL_DOC.read_text(encoding="utf-8").split())
    broker_doc = " ".join(BROKER_DOC.read_text(encoding="utf-8").split())

    # Sanity: the catalog and the documented profile inventories agree with each other.
    assert len(ids) == len(set(ids)) == definitions
    assert v5 == definitions and v4 == definitions - 1

    assert f"`coding_v5` ({v5} definitions)" in tool_doc
    assert f"`coding_v4` ({v4}) is the previous supported profile" in tool_doc
    assert f"`coding_v3` ({v3}) and the minimal `coding_v2` ({v2}) stay supported" in tool_doc
    assert f"Protocol catalog contains {definitions} definitions; the Broker has {bindings} executable" in tool_doc
    assert f"contain {v5} definitions in `coding_v5`, {v4} in `coding_v4`, {v3} in `coding_v3` and {v2} in `coding_v2`" in tool_doc
    assert f"catalog has {definitions} definitions and the Broker {bindings} bindings" in broker_doc


def test_tool_reference_table_lists_every_catalog_definition_in_model_order():
    constants = _task_constants()
    descriptor = DESCRIPTOR.read_text(encoding="utf-8")
    expected = _descriptor_ids(descriptor, constants)
    tool_doc = TOOL_DOC.read_text(encoding="utf-8")
    reference = tool_doc.split("## Tool reference", 1)[1].split("## Coding profiles", 1)[0]
    listed = re.findall(r"^\| `([^`]+)` \|", reference, re.MULTILINE)

    assert listed == expected
