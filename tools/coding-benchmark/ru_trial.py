import json
import os
import re
import shutil
import time
from contextlib import suppress
from pathlib import Path

from rpc_process import (
    CANCEL_TIMEOUT_SECONDS,
    MAX_EVENTS,
    RPC_TIMEOUT_SECONDS,
    TOKEN_FIELDS,
    JsonRpcProcess,
    RpcTrialError,
    safe_event,
    valid_token_count,
)
from tool_calls import collect_tool_calls, tool_payload_ref
from trajectory_metrics import measure_events

MAX_PROVIDER_LABEL_CHARS = 256
TOOL_PROFILES = ("coding_v2", "coding_v3", "coding_v4", "coding_v5")
STARTUP_TIMEOUT_SECONDS = 30
POLL_INTERVAL_SECONDS = 1
TERMINAL_STATUSES = {"completed", "failed", "cancelled", "interrupted"}
ACTIVE_STATUSES = {"running", "waiting_history", "waiting_history_user", "waiting_history_final"}
INTERVENTION_STATUSES = {
    "waiting_workspace_trust",
    "waiting_approval", "waiting_user", "reconciliation_required",
}
RUN_ID_PATTERN = re.compile(r"run_[0-9a-f]{32}\Z")
TOOL_CALL_COLLECTION_SECONDS = 180


def build_agent_command(executable):
    if executable is None:
        raise ValueError("--ru-executable is required for live trials")
    try:
        path = Path(executable).expanduser().resolve(strict=True)
    except OSError as error:
        raise ValueError("Ru executable does not exist") from error
    if not path.is_file():
        raise ValueError("Ru executable must be a file")
    if path.suffix.lower() == ".dll":
        return [shutil.which("dotnet") or "dotnet", str(path), "agent", "rpc"]
    if os.name != "nt" and not os.access(path, os.X_OK):
        raise ValueError("Ru executable is not executable")
    return [str(path), "agent", "rpc"]


def _consume_notifications(bridge, subscription_id, state):
    batch = bridge.drain_notifications()
    has_totals = isinstance(batch, dict)
    if has_totals:
        state["events_seen"] = max(state["events_seen"], _nonnegative_int(batch.get("event_count"), 0))
        state["events_truncated"] |= batch.get("events_truncated") is True
        state["last_sequence_seen"] = _maximum_sequence(
            state["last_sequence_seen"], batch.get("last_sequence_seen")
        )
        usage = batch.get("token_usage")
        if isinstance(usage, dict):
            for name in TOKEN_FIELDS:
                value = valid_token_count(usage.get(name))
                if value is not None:
                    state["token_usage"][name] = value
        events = batch.get("events", [])
        refs = batch.get("tool_payload_refs")
        if isinstance(refs, list):
            state["tool_payload_refs"].extend(ref for ref in refs if isinstance(ref, tuple) and len(ref) == 2)
    else:
        events = batch
    if not isinstance(events, (list, tuple)):
        return
    for notification in events:
        if not isinstance(notification, dict):
            continue
        params = notification.get("params", notification)
        if not isinstance(params, dict) or params.get("subscription_id") != subscription_id:
            continue
        if not has_totals:
            state["events_seen"] += 1
            ref = tool_payload_ref(params)
            if ref is not None:
                state["tool_payload_refs"].append(ref)
        state["last_sequence_seen"] = _maximum_sequence(
            state["last_sequence_seen"], params.get("sequence")
        )
        for name in TOKEN_FIELDS:
            value = valid_token_count(params.get(name))
            if value is not None:
                state["token_usage"][name] = value
        if len(state["events"]) < MAX_EVENTS:
            state["events"].append(safe_event(params))
        else:
            state["events_truncated"] = True


def _status_value(response):
    status = response.get("status") if isinstance(response, dict) else None
    if not isinstance(status, str) or not status:
        raise RpcTrialError("run_status_invalid")
    return status[:80].lower()


def _best_effort_cancel(bridge, run_id, subscription_id):
    cancel_error = None
    try:
        bridge.request("run.cancel", {"runId": run_id}, timeout=CANCEL_TIMEOUT_SECONDS)
    except Exception as error:
        cancel_error = getattr(error, "ru_code", None) or getattr(error, "code", None) or "cancel_failed"
        cancel_error = _bounded_optional_string(cancel_error, 128)
    _best_effort_detach(bridge, subscription_id)
    return cancel_error


def _best_effort_detach(bridge, subscription_id):
    if not subscription_id:
        return
    with suppress(Exception):
        bridge.request("run.detach", {"subscriptionId": subscription_id}, timeout=CANCEL_TIMEOUT_SECONDS)


def _context_window(run, previous):
    tokens = run.get("context_window_tokens")
    reserve = run.get("output_token_reserve")
    return {
        "tokens": tokens if type(tokens) is int and tokens > 0 else previous["tokens"],
        "source": _bounded_optional_string(run.get("context_window_source"), 64) or previous["source"],
        "output_token_reserve": reserve if type(reserve) is int and reserve >= 0 else previous["output_token_reserve"],
    }


def _bounded_optional_string(value, maximum):
    return value[:maximum] if isinstance(value, str) else None


def _optional_sequence(value):
    return value if type(value) is int and 0 <= value <= 2**63 - 1 else None


def _nonnegative_int(value, fallback):
    return value if type(value) is int and value >= 0 else fallback


def _maximum_sequence(current, candidate):
    if type(candidate) is not int or not 0 <= candidate <= 2**63 - 1:
        return current
    return candidate if current is None or candidate > current else current


def _sequence_complete(state):
    expected = state["expected_sequence"]
    seen = state["last_sequence_seen"]
    return None if expected is None else expected == 0 or (seen is not None and seen >= expected)


def _catch_up_terminal_events(bridge, subscription_id, state, deadline):
    if _sequence_complete(state) is not False:
        return
    stop_at = min(deadline, time.monotonic() + 1)
    while time.monotonic() < stop_at:
        _consume_notifications(bridge, subscription_id, state)
        if _sequence_complete(state) is not False:
            return
        time.sleep(min(0.05, max(0, stop_at - time.monotonic())))


def prompt_cache_summary(usage, protocol):
    """Run-level provider cache reads against prompt tokens, in the protocol's own accounting.

    Chat Completions and Responses report input_tokens inclusive of cached tokens; Anthropic
    Messages reports input, cache reads and cache writes as separate buckets. An unknown
    protocol or a missing count leaves the ratio unknown rather than guessed.
    """
    read = usage.get("cache_read_input_tokens")
    write = usage.get("cache_write_input_tokens")
    prompt = usage.get("input_tokens")
    if protocol == "anthropic_messages":
        prompt = None if prompt is None and read is None and write is None else (prompt or 0) + (read or 0) + (write or 0)
    elif protocol not in ("chat_completions", "openai_responses"):
        prompt = None
    ratio = round(read / prompt, 4) if read is not None and prompt else None
    return {"prompt_tokens": prompt, "cache_read_input_tokens": read,
            "cache_write_input_tokens": write, "cache_hit_ratio": ratio}


def _write_trajectory(trial_dir, result):
    path = Path(trial_dir)
    path.mkdir(parents=True, exist_ok=True)
    (path / "trajectory.json").write_text(
        json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


def run_ru(
    executable,
    task,
    workspace,
    trial_dir,
    *,
    trust_workspace=False,
    timeout_seconds=None,
    bridge_factory=JsonRpcProcess,
    tool_profile=None,
    expected_context_window=None,
):
    if trust_workspace is not True:
        raise ValueError("live trials require explicit --trust-workspace consent")
    if tool_profile is not None and tool_profile not in TOOL_PROFILES:
        raise ValueError("unknown tool profile")
    if expected_context_window is not None and (type(expected_context_window) is not int or expected_context_window <= 0):
        raise ValueError("expected context window must be a positive token count")
    requested_profile = tool_profile
    command = build_agent_command(executable)
    candidate = Path(workspace).resolve(strict=True)
    if not candidate.is_dir():
        raise ValueError("candidate workspace must be a directory")
    limit = timeout_seconds if timeout_seconds is not None else task.agent_seconds
    if type(limit) not in (int, float) or limit <= 0:
        raise ValueError("agent timeout must be positive")

    started = time.monotonic()
    deadline = started + limit
    state = {"events": [], "events_seen": 0, "events_truncated": False,
             "token_usage": dict.fromkeys(TOKEN_FIELDS), "last_sequence_seen": None,
             "expected_sequence": None, "tool_payload_refs": []}
    tool_calls = None
    terminal_elapsed = None
    bridge = None
    run_id = None
    session_id = None
    subscription_id = None
    status = "failed"
    run_status = None
    cancel_error = None
    provider_backend = None
    provider_model = None
    provider_protocol = None
    tool_profile = None
    context_window = {"tokens": None, "source": None, "output_token_reserve": None}
    terminal_error_code = None
    try:
        bridge = bridge_factory(command, candidate) if requested_profile is None else bridge_factory(
            command, candidate, environment={"RU_AGENT_TOOL_PROFILE": requested_profile})
        handshake = bridge.request("initialize", {"protocolVersion": 1, "clientInfo": {"name": "ru-benchmark", "version": "1"}}, timeout=min(STARTUP_TIMEOUT_SECONDS, limit))
        methods = handshake.get("methods")
        required_methods = {"run.start", "run.attach", "run.status", "run.cancel"}
        if handshake.get("protocolVersion") != 1 or not isinstance(methods, list) or not required_methods.issubset(methods):
            raise RpcTrialError("rpc_handshake_invalid")
        start_result = bridge.request("run.start", {
            "workspace": str(candidate), "prompt": task.instruction, "preset": "standard",
            "trustWorkspace": True,
        }, timeout=min(STARTUP_TIMEOUT_SECONDS, max(0.01, deadline - time.monotonic())))
        run_id = start_result.get("run_id")
        session_id = _bounded_optional_string(start_result.get("session_id"), 128)
        if not isinstance(run_id, str) or RUN_ID_PATTERN.fullmatch(run_id) is None:
            raise RpcTrialError("run_start_invalid")
        attached = bridge.request("run.attach", {
            "runId": run_id, "afterSequence": 0, "includeTransient": False,
        }, timeout=min(RPC_TIMEOUT_SECONDS, max(0.01, deadline - time.monotonic())))
        subscription_id = attached.get("subscription_id")
        if not isinstance(subscription_id, str) or not subscription_id:
            raise RpcTrialError("run_attach_invalid")

        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                status = "timed_out"
                cancel_error = _best_effort_cancel(bridge, run_id, subscription_id)
                _consume_notifications(bridge, subscription_id, state)
                subscription_id = None
                break
            try:
                run = bridge.request("run.status", {"runId": run_id}, timeout=min(RPC_TIMEOUT_SECONDS, remaining))
            except TimeoutError:
                status = "timed_out"
                cancel_error = _best_effort_cancel(bridge, run_id, subscription_id)
                _consume_notifications(bridge, subscription_id, state)
                subscription_id = None
                break
            _consume_notifications(bridge, subscription_id, state)
            if run.get("run_id") != run_id:
                raise RpcTrialError("run_status_identity_mismatch")
            run_status = _status_value(run)
            state["expected_sequence"] = _optional_sequence(run.get("last_sequence"))
            provider_backend = _bounded_optional_string(run.get("provider_backend"), 128)
            provider_model = _bounded_optional_string(run.get("provider_model"), MAX_PROVIDER_LABEL_CHARS)
            provider_protocol = _bounded_optional_string(run.get("provider_protocol"), 64)
            tool_profile = _bounded_optional_string(run.get("tool_profile"), 32)
            # Selection is pinned lazily before the first provider step. A new
            # running run may legitimately have no profile metadata yet.
            if requested_profile is not None and tool_profile is not None and tool_profile != requested_profile:
                raise RpcTrialError("tool_profile_mismatch")
            if requested_profile is not None and run_status == "completed" and tool_profile is None:
                raise RpcTrialError("tool_profile_unverified")
            context_window = _context_window(run, context_window)
            # A trial meant to exercise compaction measures nothing if the run pinned another
            # window, so a mismatch fails like a tool-profile mismatch instead of completing.
            window_tokens = context_window["tokens"]
            if expected_context_window is not None and window_tokens is not None and window_tokens != expected_context_window:
                raise RpcTrialError("context_window_mismatch")
            if expected_context_window is not None and run_status == "completed" and window_tokens is None:
                raise RpcTrialError("context_window_unverified")
            terminal_error_code = _bounded_optional_string(run.get("terminal_error_code"), 128)
            if run_status in TERMINAL_STATUSES:
                status = "completed" if run_status == "completed" else run_status
                _catch_up_terminal_events(bridge, subscription_id, state, deadline)
                # Agent time stops at the terminal run; reading back tool identities is
                # post-run bookkeeping with its own bound, outside the task deadline.
                terminal_elapsed = round(time.monotonic() - started, 3)
                tool_calls = collect_tool_calls(
                    bridge, run_id, state["tool_payload_refs"], state["events"],
                    deadline=time.monotonic() + TOOL_CALL_COLLECTION_SECONDS,
                    request_timeout=RPC_TIMEOUT_SECONDS)
                break
            if run_status in INTERVENTION_STATUSES or run_status not in ACTIVE_STATUSES:
                status = "intervention_required"
                cancel_error = _best_effort_cancel(bridge, run_id, subscription_id)
                _consume_notifications(bridge, subscription_id, state)
                subscription_id = None
                break
            time.sleep(min(POLL_INTERVAL_SECONDS, max(0, deadline - time.monotonic())))
    except KeyboardInterrupt:
        status = "interrupted"
        if bridge is not None and run_id is not None:
            cancel_error = _best_effort_cancel(bridge, run_id, subscription_id)
            _consume_notifications(bridge, subscription_id, state)
            subscription_id = None
    except (RpcTrialError, OSError, TimeoutError) as error:
        if run_id is not None and bridge is not None:
            cancel_error = _best_effort_cancel(bridge, run_id, subscription_id)
            subscription_id = None
        status = "unavailable" if isinstance(error, FileNotFoundError) else "timed_out" if isinstance(error, TimeoutError) else "failed"
        run_status = getattr(error, "ru_code", None) or getattr(error, "code", None) or "rpc_failed"
        run_status = _bounded_optional_string(run_status, 128)
    finally:
        if bridge is not None:
            _best_effort_detach(bridge, subscription_id)
            bridge.close()

    if bridge is not None and subscription_id:
        _consume_notifications(bridge, subscription_id, state)
    # A cursor sampled before cancellation is not the run's terminal cursor.
    completeness = _sequence_complete(state) if run_status in TERMINAL_STATUSES else None
    result = {
        "status": status,
        "run_status": run_status,
        "run_id": run_id,
        "session_id": session_id,
        "elapsed_seconds": terminal_elapsed if terminal_elapsed is not None else round(time.monotonic() - started, 3),
        "exit_code": getattr(getattr(bridge, "process", None), "returncode", None),
        "provider_backend": provider_backend,
        "provider_model": provider_model,
        "provider_protocol": provider_protocol,
        "tool_profile": tool_profile,
        "requested_tool_profile": requested_profile,
        "context_window": context_window,
        "expected_context_window": expected_context_window,
        "terminal_error_code": terminal_error_code,
        "events": state["events"][:MAX_EVENTS],
        "events_seen": state["events_seen"],
        "events_truncated": state["events_truncated"],
        "last_sequence_seen": state["last_sequence_seen"],
        "expected_sequence": state["expected_sequence"],
        "events_complete": completeness,
        "usage_complete": completeness,
        "token_usage": state["token_usage"],
        "prompt_cache": prompt_cache_summary(state["token_usage"], provider_protocol),
        "tool_metrics": measure_events(state["events"], complete=completeness is True and not state["events_truncated"]),
    }
    if tool_calls is not None:
        result["tool_calls"] = tool_calls
    if cancel_error is not None:
        result["cancel_error"] = cancel_error
    _write_trajectory(trial_dir, result)
    return result
