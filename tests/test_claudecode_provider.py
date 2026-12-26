"""The Claude plan plug (`claudecode:`) and the generic URL provider.

`claudecode:` plans through the Claude Desktop app's runtime (preferring the
runtime Desktop installs in its own data folder, falling back to a signed-in
`claude` runtime) with no API key, one locked-down `--print` process per
turn with no tools. `custom:` is any OpenAI-compatible server named by URL.
Neither needs a network or a real Claude sign-in here: the runtime binary is
faked with a script that speaks stream-json, like the real one.
"""

import asyncio
import json
import os
import sys

import pytest

from freefall.config import Config
from freefall.providers import get_provider
from freefall.providers.base import Message, ProviderError
from freefall.providers.claudecode import (
    CREATE_NO_WINDOW,
    ClaudeCodeProvider,
    build_argv,
    build_input,
    child_env,
    claude_desktop_installed,
    event_texts,
    find_claude,
    find_claude_desktop_data,
    find_claude_desktop_runtime,
    hidden_window_kwargs,
)
from freefall.providers.openai_compatible import OpenAICompatibleProvider

FAKE_CLI = r'''
import json, sys
data = sys.stdin.read()
req = json.loads(data.strip().splitlines()[-1])
text = req["message"]["content"][0]["text"]
assert "--tools" not in " ".join(sys.argv) or sys.argv[sys.argv.index("--tools") + 1] == "", sys.argv
print(json.dumps({"type": "system", "subtype": "init"}))
print(json.dumps({"type": "assistant", "message": {"content": [{"type": "text", "text": 'done "from fake claude"\n'}]}}))
print(json.dumps({"type": "result", "subtype": "success", "is_error": False, "result": "ignored duplicate"}))
'''


def _fake_claude(tmp_path):
    script = tmp_path / "fake_claude.py"
    script.write_text(FAKE_CLI, encoding="utf-8")
    # On Windows a .py cannot be exec'd directly; the tests point the
    # provider at the interpreter+script through a tiny .cmd shim is not
    # needed: create_subprocess_exec on a .py works via the assoc? No -
    # so the shim is a .bat that forwards to python.
    shim = tmp_path / ("claude.cmd" if os.name == "nt" else "claude")
    if os.name == "nt":
        shim.write_text(f'@echo off\r\n"{sys.executable}" "{script}" %*\r\n', encoding="utf-8")
    else:
        shim.write_text(f'#!/bin/sh\nexec "{sys.executable}" "{script}" "$@"\n', encoding="utf-8")
        shim.chmod(0o755)
    return str(shim)


def test_registry_builds_claudecode_without_a_model_and_without_a_key():
    p = get_provider("claudecode:", Config())
    assert isinstance(p, ClaudeCodeProvider)
    p2 = get_provider("claude-code:sonnet", Config())
    assert p2.name == "claudecode:sonnet"


def test_argv_is_locked_down_and_input_carries_frames():
    argv = build_argv("/x/claude", "")
    assert argv[1] == "-p"
    assert argv[argv.index("--tools") + 1] == ""
    assert "--strict-mcp-config" in argv and "--no-session-persistence" in argv
    assert "--model" not in argv
    assert build_argv("/x/claude", "opus")[-2:] == ["--model", "opus"]
    assert build_argv("/x/claude", "claude-sonnet-4-5")[-2:] == ["--model", "claude-sonnet-4-5"]
    for bad in ('x & calc', 'x" --yolo', "a b", "x|y", "x;y", "x\ny"):
        with pytest.raises(ProviderError):
            build_argv("/x/claude", bad)

    class Img:
        mime = "image/jpeg"

        def b64(self):
            return "QUJD"

    line = json.loads(build_input([Message("system", "SYS"), Message("user", "hi")], [Img()]))
    content = line["message"]["content"]
    assert "SYS" in content[0]["text"] and "user: hi" in content[0]["text"]
    assert content[1]["type"] == "image" and content[1]["source"]["data"] == "QUJD"

    assert event_texts({"message": {"content": [{"type": "text", "text": "a"}, {"type": "tool_use"}]}}) == ["a"]


def test_child_env_never_passes_api_keys(monkeypatch):
    monkeypatch.setenv("ANTHROPIC_API_KEY", "sk-secret")
    monkeypatch.setenv("OPENAI_API_KEY", "sk-secret")
    monkeypatch.setenv("CLAUDE_CODE_OAUTH_TOKEN", "sk-secret")
    env = child_env()
    assert "ANTHROPIC_API_KEY" not in env and "OPENAI_API_KEY" not in env
    assert "CLAUDE_CODE_OAUTH_TOKEN" not in env
    assert child_env(model="claude-sonnet-4-5")["ANTHROPIC_MODEL"] == "claude-sonnet-4-5"
    assert "ANTHROPIC_MODEL" not in child_env(model="sonnet")


def test_find_claude_honours_an_explicit_absolute_path(tmp_path):
    fake = _fake_claude(tmp_path)
    cfg = Config(claude_bin=fake)
    assert find_claude(cfg) == fake
    assert find_claude(Config(claude_bin="relative/claude")) is None


def _desktop_runtime(tmp_path):
    local = tmp_path / "LocalAppData"
    data = local / "Claude-Data" / "claude_pzs8sxrjxfjjc"
    (data / "claude-code-sessions").mkdir(parents=True)
    runtime = data / "claude-code" / "2.999.0" / ("claude.exe" if os.name == "nt" else "claude")
    runtime.parent.mkdir(parents=True, exist_ok=True)
    runtime.write_text("fake runtime", encoding="utf-8")
    return local, data, runtime


def test_find_claude_prefers_the_claude_desktop_app_runtime(tmp_path):
    local, data, runtime = _desktop_runtime(tmp_path)
    bin_dir = tmp_path / "bin"
    bin_dir.mkdir()
    terminal = bin_dir / ("claude.exe" if os.name == "nt" else "claude")
    terminal.write_text("terminal claude", encoding="utf-8")
    env = {
        "LOCALAPPDATA": str(local),
        "PATH": str(bin_dir),
        "USERPROFILE": str(tmp_path / "home"),
        "APPDATA": str(tmp_path / "Roaming"),
    }
    home = tmp_path / "home"
    assert find_claude_desktop_data(env, home) == data
    assert claude_desktop_installed(env, home)
    assert find_claude_desktop_runtime(env, home) == str(runtime)
    # The Desktop runtime wins over the terminal `claude` on PATH.
    assert find_claude(Config(), env=env, home=home) == str(runtime)


def test_find_claude_falls_back_to_a_signed_in_terminal_runtime(tmp_path):
    local = tmp_path / "LocalAppData"
    local.mkdir()
    bin_dir = tmp_path / "bin"
    bin_dir.mkdir()
    terminal = bin_dir / ("claude.exe" if os.name == "nt" else "claude")
    terminal.write_text("terminal claude", encoding="utf-8")
    env = {"LOCALAPPDATA": str(local), "PATH": str(bin_dir), "USERPROFILE": str(tmp_path / "home")}
    assert find_claude_desktop_runtime(env, tmp_path / "home") is None
    assert not claude_desktop_installed(env, tmp_path / "home")
    found = find_claude(Config(), env=env, home=tmp_path / "home")
    assert found and os.path.normcase(found) == os.path.normcase(str(terminal))


def test_explicit_claude_bin_wins_over_the_desktop_runtime(tmp_path):
    local, _, _ = _desktop_runtime(tmp_path)
    fake = _fake_claude(tmp_path)
    env = {"LOCALAPPDATA": str(local), "USERPROFILE": str(tmp_path / "home")}
    assert find_claude(Config(claude_bin=fake), env=env, home=tmp_path / "home") == fake


def test_claude_runtime_is_launched_without_a_console_window():
    assert hidden_window_kwargs("nt") == {"creationflags": CREATE_NO_WINDOW}
    assert hidden_window_kwargs("posix") == {}


def test_stream_round_trips_through_a_fake_cli(tmp_path):
    fake = _fake_claude(tmp_path)
    provider = ClaudeCodeProvider("", claude_bin=fake)

    async def run():
        return [chunk async for chunk in provider.stream([Message("user", "do it")])]

    assert asyncio.run(run()) == ['done "from fake claude"\n']


def test_stream_without_a_cli_says_how_to_fix_it():
    provider = ClaudeCodeProvider("", claude_bin="")

    async def run():
        return [chunk async for chunk in provider.stream([Message("user", "hi")])]

    with pytest.raises(Exception, match="Claude Desktop"):
        asyncio.run(run())


def test_custom_vendor_uses_the_configured_base_url(monkeypatch):
    monkeypatch.setenv("FREEFALL_CUSTOM_BASE_URL", "http://127.0.0.1:9999/v1")
    cfg = Config()
    p = get_provider("custom:my-model", cfg)
    assert isinstance(p, OpenAICompatibleProvider)
    assert p.base_url == "http://127.0.0.1:9999/v1"
    assert p.name == "custom:my-model"
