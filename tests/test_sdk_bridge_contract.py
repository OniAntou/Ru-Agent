"""The TypeScript SDK and its test bridge must match the RPC methods the CLI bridge serves.

The SDK refuses a bridge that does not advertise every method it requires. When the
bridge dropped `run.reconcile`, the SDK kept requiring it and every `RuAgent.start()`
failed its handshake; nothing compared the two lists.
"""

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def _quoted(block: str) -> list[str]:
    return re.findall(r'"([a-z]+\.[a-z]+|initialize)"', block)


def _bridge_methods() -> list[str]:
    source = (ROOT / "backend-dotnet/RuAgent.Cli/Rpc/RpcDispatcher.cs").read_text(encoding="utf-8")
    block = re.search(r"MethodNames\s*=\s*\[(.*?)\];", source, re.S)
    assert block, "RpcDispatcher.MethodNames not found"
    return _quoted(block.group(1))


def _sdk_required() -> list[str]:
    source = (ROOT / "sdk/ru-agent/src/client.ts").read_text(encoding="utf-8")
    block = re.search(r"REQUIRED_BRIDGE_METHODS\s*=\s*\[(.*?)\]\s*as const", source, re.S)
    assert block, "REQUIRED_BRIDGE_METHODS not found"
    return _quoted(block.group(1))


def _sdk_optional() -> list[str]:
    source = (ROOT / "sdk/ru-agent/src/client.ts").read_text(encoding="utf-8")
    block = re.search(r"OPTIONAL_BRIDGE_METHODS\s*=\s*\[(.*?)\]\s*as const", source, re.S)
    assert block, "OPTIONAL_BRIDGE_METHODS not found"
    return _quoted(block.group(1))


def _fake_bridge_methods() -> list[str]:
    source = (ROOT / "sdk/ru-agent/test/fixtures/fake-bridge.mjs").read_text(encoding="utf-8")
    block = re.search(r"const METHODS\s*=\s*\[(.*?)\];", source, re.S)
    assert block, "fake bridge METHODS not found"
    return _quoted(block.group(1))


def test_every_method_the_sdk_requires_is_served_by_the_bridge() -> None:
    missing = sorted(set(_sdk_required()) - set(_bridge_methods()))
    assert not missing, f"SDK requires methods the bridge does not serve: {missing}"


def _sdk_calls() -> set[str]:
    calls: set[str] = set()
    for path in (ROOT / "sdk/ru-agent/src").glob("*.ts"):
        # `request<...>()` may carry nested generics such as `Record<string, unknown>`.
        calls.update(re.findall(r'request(?:<[^()]*>+)?\(\s*"([a-z]+\.[a-z]+)"', path.read_text(encoding="utf-8")))
    return calls


def test_every_transport_method_the_sdk_calls_is_served_by_the_bridge() -> None:
    calls = _sdk_calls()
    missing = sorted(calls - set(_bridge_methods()))
    assert calls and not missing, f"SDK calls methods the bridge does not serve: {missing}"


def test_every_method_the_sdk_calls_is_required_by_the_handshake() -> None:
    # A call the SDK can make without requiring its advertisement would fail only at the
    # call, after a handshake that should have rejected the bridge. The one exception is
    # a method the SDK names as optional, kept so older bridges still connect.
    calls = _sdk_calls()
    missing = sorted(calls - set(_sdk_required()) - set(_sdk_optional()))
    assert calls and not missing, f"SDK calls methods it does not require in the handshake: {missing}"


def test_optional_sdk_methods_are_called_served_and_not_also_required() -> None:
    optional = set(_sdk_optional())
    assert optional, "OPTIONAL_BRIDGE_METHODS must not be empty while it exists"
    assert not optional & set(_sdk_required())
    assert not optional - _sdk_calls(), "an optional method the SDK never calls is stale"
    assert not optional - set(_bridge_methods()), "an optional method the bridge does not serve"


def test_the_sdk_test_bridge_advertises_exactly_the_real_bridge_methods() -> None:
    assert _fake_bridge_methods() == _bridge_methods()
