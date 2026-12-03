"""The package versions must agree and follow semantic versioning."""

from __future__ import annotations

import json
import re
from pathlib import Path

from unity_ui_agent_mcp import __version__

REPO_ROOT = Path(__file__).resolve().parents[2]
SEMVER = re.compile(
    r"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)"
    r"(?:-[0-9A-Za-z.-]+)?(?:\+[0-9A-Za-z.-]+)?$"
)


def _pyproject_version() -> str:
    text = (REPO_ROOT / "Server~" / "pyproject.toml").read_text(encoding="utf-8")
    match = re.search(r'^version = "([^"]+)"', text, re.MULTILINE)
    assert match, "pyproject.toml has no version"
    return match.group(1)


def _unity_package_version() -> str:
    data = json.loads((REPO_ROOT / "package.json").read_text(encoding="utf-8"))
    return data["version"]


def test_versions_are_semver() -> None:
    assert SEMVER.match(__version__), __version__
    assert SEMVER.match(_pyproject_version()), _pyproject_version()
    assert SEMVER.match(_unity_package_version()), _unity_package_version()


def test_versions_match_across_unity_package_and_pypi_package() -> None:
    assert __version__ == _pyproject_version() == _unity_package_version()
