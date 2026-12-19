import importlib.util
import shutil
import sys
import tempfile
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1] / "tools" / "coding-benchmark"
sys.path.insert(0, str(ROOT))
spec = importlib.util.spec_from_file_location("ru_coding_long_benchmark", ROOT / "benchmark.py")
benchmark = importlib.util.module_from_spec(spec)
spec.loader.exec_module(benchmark)
task_io = sys.modules["task_io"]


def test_long_suite_is_opt_in_and_gives_runs_an_hour():
    long_tasks = benchmark.tasks("long")
    included_by_default = benchmark.tasks("terminal") + benchmark.tasks("swe") + benchmark.tasks("everyday")
    assert [task.id for task in long_tasks] == ["py-inventory-service"]
    assert not ({task.id for task in long_tasks} & {task.id for task in included_by_default})
    assert all(task.agent_seconds >= 3600 for task in long_tasks)


def test_long_task_seed_fails_every_phase_and_reference_passes():
    task = benchmark.find_task("long", "py-inventory-service")
    seed = benchmark.grade(task, task.seed)
    assert seed["status"] == "failed"
    assert not any(seed["FAIL_TO_PASS"].values())
    assert all(seed["PASS_TO_PASS"].values())
    with tempfile.TemporaryDirectory(prefix="long-oracle-") as temporary:
        workspace = Path(temporary) / "workspace"
        shutil.copytree(task.seed, workspace)
        benchmark.apply_reference(task, workspace)
        reference = benchmark.grade(task, workspace)
    assert reference["status"] == "passed", reference


def test_long_task_admits_the_agents_own_tests_and_rejects_other_files(tmp_path):
    task = benchmark.find_task("long", "py-inventory-service")
    workspace = Path(benchmark.prepare(task, tmp_path / "trial")["workspace"])
    (workspace / "agent_tests").mkdir()
    (workspace / "agent_tests" / "test_storage.py").write_text("import unittest\n", encoding="utf-8")
    task_io.check_integrity(task, workspace)
    patch = tmp_path / "own-tests.patch"
    benchmark.export_patch(task, workspace, patch)
    assert "agent_tests/test_storage.py" in patch.read_text(encoding="utf-8")

    (workspace / "scratch.py").write_text("print(1)\n", encoding="utf-8")
    with pytest.raises(ValueError, match="unexpected candidate file"):
        task_io.check_integrity(task, workspace)
    (workspace / "scratch.py").unlink()
    (workspace / "check.py").write_text("raise SystemExit(0)\n", encoding="utf-8")
    with pytest.raises(ValueError, match="immutable file changed"):
        task_io.check_integrity(task, workspace)


def test_a_workspace_without_agent_tests_still_exports_a_patch(tmp_path):
    task = benchmark.find_task("long", "py-inventory-service")
    workspace = Path(benchmark.prepare(task, tmp_path / "trial")["workspace"])
    storage = workspace / "src" / "kho" / "storage.py"
    storage.write_text(storage.read_text(encoding="utf-8") + "\n# edited\n", encoding="utf-8")
    patch = tmp_path / "no-tests.patch"
    benchmark.export_patch(task, workspace, patch)
    assert "src/kho/storage.py" in patch.read_text(encoding="utf-8")


def test_a_stray_file_keeps_the_run_invalid_but_reports_its_groups(tmp_path):
    task = benchmark.find_task("long", "py-inventory-service")
    workspace = Path(benchmark.prepare(task, tmp_path / "trial")["workspace"])
    benchmark.apply_reference(task, workspace)
    (workspace / "_probe.db").write_bytes(b"scratch")
    (workspace / "check.py").write_text("raise SystemExit(0)\n", encoding="utf-8")
    result = benchmark.grade(task, workspace)
    assert (result["status"], result["reward"], result["groups"]) == ("invalid", 0, [])
    assert result["diagnostic"]["status"] == "passed"
    assert all(result["diagnostic"]["FAIL_TO_PASS"].values())


def test_a_patch_larger_than_the_command_output_cap_still_exports(tmp_path):
    # A finished long task adds whole modules and tests: its patch passed the 64 KiB cap
    # that ordinary commands keep, and export failed after an hour-long run.
    task = benchmark.find_task("long", "py-inventory-service")
    workspace = Path(benchmark.prepare(task, tmp_path / "trial")["workspace"])
    (workspace / "agent_tests").mkdir()
    lines = "".join(f"VALUE_{index} = {index}\n" for index in range(8000))
    (workspace / "agent_tests" / "test_large.py").write_text(lines, encoding="utf-8")
    patch = tmp_path / "large.patch"
    benchmark.export_patch(task, workspace, patch)
    assert patch.stat().st_size > 64 * 1024
