"""Shared pytest fixtures: make the package importable and run the CLI as a subprocess."""

from __future__ import annotations

import json
import os
import subprocess
import sys
from pathlib import Path

import pytest

SIDECAR_ROOT = Path(__file__).resolve().parents[1]
if str(SIDECAR_ROOT) not in sys.path:
    sys.path.insert(0, str(SIDECAR_ROOT))


@pytest.fixture
def run_cli():
    """Invoke ``python -m cad_convert`` as a child process and parse its NDJSON stdout."""

    def _run(*args, cwd=None, timeout=300):
        env = dict(os.environ)
        env["PYTHONPATH"] = str(SIDECAR_ROOT) + os.pathsep + env.get("PYTHONPATH", "")
        env["PYTHONIOENCODING"] = "utf-8"
        env["PYTHONDONTWRITEBYTECODE"] = "1"
        proc = subprocess.run(
            [sys.executable, "-m", "cad_convert", *[str(a) for a in args]],
            cwd=str(cwd or SIDECAR_ROOT),
            env=env,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=timeout,
        )
        events = []
        for line in proc.stdout.splitlines():
            line = line.strip()
            if line.startswith("{"):
                events.append(json.loads(line))
        return proc, events

    return _run
