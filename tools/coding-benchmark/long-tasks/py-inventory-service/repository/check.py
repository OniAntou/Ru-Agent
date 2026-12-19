"""Runs the unittest modules in agent_tests/ with src/ importable. Usage: python check.py"""
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT / "src"))
tests = ROOT / "agent_tests"
if not tests.is_dir():
    print("no agent_tests/ directory yet")
    raise SystemExit(0)
suite = unittest.defaultTestLoader.discover(str(tests), top_level_dir=str(ROOT))
result = unittest.TextTestRunner(verbosity=2).run(suite)
raise SystemExit(0 if result.wasSuccessful() else 1)
