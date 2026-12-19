"""Counts observed durable events; incomplete telemetry never becomes a success claim."""
from collections import Counter

# Event types whose safe code says how a step, a tool call or a compaction ended. The safe
# summary of a durable event is its safe code (or count), never model or tool text.
CODED_EVENT_TYPES = ("model.step_completed", "tool.execution_completed", "context.compacted")
HELD_STEP_SUFFIX = "_held"


def measure_events(events, *, complete):
    unique = {}
    invalid = False
    for event in events:
        sequence = event.get("sequence")
        if type(sequence) is not int or sequence < 1:
            invalid = True
            continue
        if sequence in unique and unique[sequence] != event:
            invalid = True
        unique[sequence] = event
    counts = Counter(event.get("event_type") for event in unique.values())
    trusted = complete is True and not invalid
    return {
        "complete": trusted,
        "observed_model_steps": counts["model.step_started"],
        "observed_tool_dispatches": counts["tool.execution_requested"],
        "observed_tool_receipts": counts["tool.execution_completed"],
        "observed_compactions": counts["context.compacted"] if trusted else None,
        # Durable safe events do not identify repeated paths or reliably expose
        # tool failures/recovery notes as structured counters.
        "tool_errors": None,
        "repair_attempts": None,
        "repeated_reads": None,
        "recovery_attempts": None,
        "observed_approvals": counts["approval.requested"],
        # RPC durable event summaries do not expose an authoritative nested PTC
        # count, error taxonomy, provider latency or token streaming timestamps.
        "nested_tool_calls": None,
        "malformed_tool_calls": None,
        "provider_latency_seconds": None,
        "event_counts": dict(sorted((key, value) for key, value in counts.items() if isinstance(key, str))),
        # A long trial most often ends on its deadline, before the record is complete, so these
        # counts are kept as observed; "complete" says whether they cover the whole run.
        "long_horizon": {"complete": trusted, **_long_horizon(unique)},
    }


def _long_horizon(unique):
    """What a long run spent its steps on: step endings, tool outcomes and prompt growth."""
    ordered = [unique[sequence] for sequence in sorted(unique)]
    codes = {event_type: Counter() for event_type in CODED_EVENT_TYPES}
    for event in ordered:
        code, event_type = event.get("safe_summary"), event.get("event_type")
        if event_type not in codes or not isinstance(code, str):
            continue
        # A step with no safe code summarizes its tool-call count, and a step with neither
        # its own event type: bucket those so only real endings are listed by name.
        if event_type == "model.step_completed" and code.isdigit():
            code = "tool_calls"
        elif code == event_type:
            code = "uncoded"
        codes[event_type][code] += 1
    # Usage events carry the run's cumulative input tokens, so each difference is one
    # request's prompt: it grows with history and drops when a compaction lands.
    prompts, previous = [], 0
    for event in ordered:
        total = event.get("input_tokens")
        if event.get("event_type") == "model.usage_recorded" and type(total) is int and total >= previous:
            prompts.append(total - previous)
            previous = total
    step_codes = codes["model.step_completed"]
    return {
        "step_codes": dict(sorted(step_codes.items())),
        "tool_codes": dict(sorted(codes["tool.execution_completed"].items())),
        "compaction_codes": dict(sorted(codes["context.compacted"].items())),
        "held_steps": sum(count for code, count in step_codes.items() if code.endswith(HELD_STEP_SUFFIX)),
        "request_input_tokens": prompts,
        "peak_request_input_tokens": max(prompts, default=None),
    }
