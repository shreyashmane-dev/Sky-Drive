"""The OpenCode plan plug (`opencode:`): the user's own OpenCode CLI, no key.

The CLI binary is faked with a script that speaks the same NDJSON events as
`opencode run --format json`, so no network or OpenCode install is needed.
"""

import asyncio
import os
import sys

import pytest

from freefall.config import Config
from freefall.providers import get_provider
from freefall.providers.base import Message, ProviderError
from freefall.providers.opencode import (
    NOT_FOUND,
    OpenCodeProvider,
    build_argv,
    build_input,
    child_env,
    event_error,
    event_text,
    event_tokens,
    find_opencode,
)

FAKE_CLI = r'''
import json, sys
data = sys.stdin.read()
assert "user: do it" in data and "SYS" in data, data
files = [sys.argv[i + 1] for i, a in enumerate(sys.argv) if a == "--file"]
for f in files:
    assert open(f, "rb").read() == b"\xff\xd8jpeg", f
print(json.dumps({"type": "step_start", "part": {"type": "step-start"}}))
print(json.dumps({"type": "text", "part": {"type": "text", "text": "plug "}}))
print(json.dumps({"type": "text", "part": {"type": "text", "text": "ok"}}))
print(json.dumps({"type": "step_finish", "part": {"tokens": {"input": 12, "output": 3, "reasoning": 2}}}))
'''

ERROR_CLI = r'''
import json, sys
sys.stdin.read()
print(json.dumps({"type": "error", "error": {"type": "provider.no-route", "data": {"message": "no route for model"}}}))
sys.exit(1)
'''


def _fake_cli(tmp_path, script_text, name="fake_opencode.py"):
    script = tmp_path / name
    script.write_text(script_text, encoding="utf-8")
    shim = tmp_path / ("opencode.cmd" if os.name == "nt" else "opencode")
    if os.name == "nt":
        shim.write_text(f'@echo off\r\n"{sys.executable}" "{script}" %*\r\n', encoding="utf-8")
    else:
        shim.write_text(f'#!/bin/sh\nexec "{sys.executable}" "{script}" "$@"\n', encoding="utf-8")
        shim.chmod(0o755)
    return str(shim)


class FakeFrame:
    mime = "image/jpeg"
    jpeg = b"\xff\xd8jpeg"

    def b64(self):
        return "QUJD"


def test_registry_builds_opencode_without_a_model_and_without_a_key():
    p = get_provider("opencode:", Config())
    assert isinstance(p, OpenCodeProvider)
    assert p.name == "opencode:default"
    p2 = get_provider("opencode:opencode/deepseek-v4.1-flash-free", Config())
    assert p2.name == "opencode:opencode/deepseek-v4.1-flash-free"


def test_custom_and_opencode_need_no_api_key():
    from freefall.cli import _vendor_has_key

    cfg = Config()
    assert _vendor_has_key(cfg, "opencode:")
    assert _vendor_has_key(cfg, "opencode:opencode/default-model")
    assert _vendor_has_key(cfg, "custom:my-model")


def test_argv_is_locked_down_and_model_is_optional():
    argv = build_argv("/x/opencode", "")
    assert argv[1:5] == ["run", "--format", "json", "--agent"] and argv[5] == "plan"
    assert "--model" not in argv
    assert "--model" not in build_argv("/x/opencode", "default")
    assert build_argv("/x/opencode", "m/one")[-2:] == ["--model", "m/one"]
    assert build_argv("/x/opencode", "", ["/tmp/f.jpg"])[-2:] == ["--file", "/tmp/f.jpg"]
    for bad in ('x & calc', 'x" --yolo', "a b", "x|y", "x;y", "x\ny"):
        with pytest.raises(ProviderError):
            build_argv("/x/opencode", bad)
    assert build_input([Message("system", "SYS"), Message("user", "do it")]).decode() == "SYS\n\nuser: do it\n"


def test_child_env_never_passes_api_keys():
    env = {"PATH": "/bin", "HOME": "/h", "GEMINI_API_KEY": "secret", "OPENAI_API_KEY": "secret",
           "OPENCODE_CONFIG": "/cfg.json", "OPENCODE_CONFIG_CONTENT": '{"key":"secret"}'}
    out = child_env(env)
    assert out == {"PATH": "/bin", "HOME": "/h", "OPENCODE_CONFIG": "/cfg.json"}


def test_find_opencode_honours_an_explicit_absolute_path(tmp_path):
    fake = _fake_cli(tmp_path, FAKE_CLI)
    assert find_opencode(Config(opencode_bin=fake)) == fake
    assert find_opencode(Config(opencode_bin="relative/opencode")) is None


def test_event_parsing():
    assert event_text({"type": "text", "part": {"text": "hi"}}) == "hi"
    assert event_text({"type": "step_finish"}) == ""
    assert event_tokens({"type": "step_finish", "part": {"tokens": {"input": 5, "output": 1, "reasoning": 2}}}) == (5, 3)
    assert event_tokens({"type": "text"}) == (None, None)
    err = event_error({"type": "error", "error": {"type": "x", "data": {"message": "bad model"}}})
    assert err == "bad model"


def test_stream_round_trips_through_a_fake_cli(tmp_path):
    fake = _fake_cli(tmp_path, FAKE_CLI)
    provider = OpenCodeProvider("", opencode_bin=fake)

    async def run():
        return [chunk async for chunk in provider.stream(
            [Message("system", "SYS"), Message("user", "do it")], images=[FakeFrame()]
        )]

    assert asyncio.run(run()) == ["plug ", "ok"]
    assert provider.timing.input_tokens == 12
    assert provider.timing.output_tokens == 5


def test_error_event_is_surfaced(tmp_path):
    fake = _fake_cli(tmp_path, ERROR_CLI, "fake_err.py")
    provider = OpenCodeProvider("bad/model", opencode_bin=fake)

    async def run():
        return [chunk async for chunk in provider.stream([Message("user", "hi")])]

    with pytest.raises(ProviderError, match="no route for model"):
        asyncio.run(run())


def test_stream_without_a_cli_says_how_to_fix_it():
    provider = OpenCodeProvider("", opencode_bin="")
    assert "OpenCode CLI" in NOT_FOUND

    async def run():
        return [chunk async for chunk in provider.stream([Message("user", "hi")])]

    with pytest.raises(ProviderError, match="OpenCode CLI"):
        asyncio.run(run())
