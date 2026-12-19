import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools/coding-benchmark"))
from trajectory_metrics import measure_events


def test_counts_observed_durable_events_and_deduplicates_replay():
    events = [{"sequence": 1, "event_type": "model.step_started"},
              {"sequence": 2, "event_type": "tool.execution_requested"},
              {"sequence": 3, "event_type": "tool.execution_completed"}]
    measured = measure_events(events + events, complete=True)
    assert measured["complete"] is True
    assert measured["observed_model_steps"] == 1
    assert measured["observed_tool_dispatches"] == 1
    assert measured["observed_tool_receipts"] == 1
    assert measured["nested_tool_calls"] is None
    assert measured["malformed_tool_calls"] is None


def test_incomplete_or_conflicting_events_cannot_be_labeled_complete():
    assert measure_events([], complete=False)["complete"] is False
    assert measure_events([{"event_type": "model.step_started"}], complete=True)["complete"] is False
    assert measure_events([{"sequence": 1, "event_type": "a"}, {"sequence": 1, "event_type": "b"}], complete=True)["complete"] is False


def test_long_horizon_counts_step_endings_tool_codes_and_request_prompts():
    events = [
        {"sequence": 1, "event_type": "model.usage_recorded", "input_tokens": 100},
        {"sequence": 2, "event_type": "model.step_completed", "safe_summary": "completion_review_held"},
        {"sequence": 3, "event_type": "tool.execution_completed", "safe_summary": "process_exit_nonzero"},
        {"sequence": 4, "event_type": "model.usage_recorded", "input_tokens": 250},
        {"sequence": 5, "event_type": "context.compacted", "safe_summary": "automatic"},
        {"sequence": 6, "event_type": "model.usage_recorded", "input_tokens": 310},
        {"sequence": 7, "event_type": "model.step_completed", "safe_summary": "3"},
        {"sequence": 8, "event_type": "model.step_completed", "safe_summary": "model.step_completed"},
    ]
    long_horizon = measure_events(events, complete=True)["long_horizon"]
    assert long_horizon["held_steps"] == 1
    assert long_horizon["step_codes"] == {"completion_review_held": 1, "tool_calls": 1, "uncoded": 1}
    assert long_horizon["tool_codes"] == {"process_exit_nonzero": 1}
    assert long_horizon["compaction_codes"] == {"automatic": 1}
    # Usage events carry cumulative totals: each request's prompt is the difference.
    assert long_horizon["request_input_tokens"] == [100, 150, 60]
    assert long_horizon["peak_request_input_tokens"] == 150


def test_long_horizon_keeps_observed_counts_of_an_incomplete_run_and_says_so():
    events = [{"sequence": 1, "event_type": "model.step_completed", "safe_summary": "completion_review_held"}]
    long_horizon = measure_events(events, complete=False)["long_horizon"]
    assert long_horizon["complete"] is False
    assert long_horizon["held_steps"] == 1
    assert measure_events(events, complete=True)["long_horizon"]["complete"] is True
