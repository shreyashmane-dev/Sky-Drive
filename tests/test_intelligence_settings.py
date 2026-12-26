"""Intelligence setting: configurable reasoning effort for the planner."""

from __future__ import annotations

import pytest

from freefall.config import ConfigError, load_config
from freefall.providers import get_provider
from freefall.providers.gemini import (
    THINKING_HEADROOM,
    output_budget,
    thinking_config,
)
from freefall.providers.openai_responses import OpenAIResponses
from freefall.providers.base import Message


def write(tmp_path, text: str):
    path = tmp_path / "freefall.toml"
    path.write_text(text, encoding="utf-8")
    return path


def test_gemini_thinking_config_levels():
    assert thinking_config("gemini-3.5-flash-lite", "auto") == {"thinkingLevel": "minimal"}
    assert thinking_config("gemini-3-flash-preview", "off") == {"thinkingLevel": "minimal"}
    assert thinking_config("gemini-3-flash-preview", "low") == {"thinkingLevel": "low"}
    assert thinking_config("gemini-3-flash-preview", "medium") == {"thinkingLevel": "medium"}
    assert thinking_config("gemini-3-flash-preview", "high") == {"thinkingLevel": "high"}
    assert thinking_config("gemini-2.5-flash", "off") == {"thinkingBudget": 0}
    assert thinking_config("gemini-2.5-flash", "low") == {"thinkingBudget": 1024}
    assert thinking_config("gemini-2.5-flash", "high") == {"thinkingBudget": 24576}


def test_thinking_headroom_grows_with_reasoning_level():
    assert output_budget(600, {"thinkingLevel": "minimal"}) == 600
    assert output_budget(600, {"thinkingBudget": 0}) == 600
    assert output_budget(600, {"thinkingLevel": "low"}) == 600 + THINKING_HEADROOM
    assert output_budget(600, {"thinkingLevel": "medium"}) == 600 + 4096
    assert output_budget(600, {"thinkingLevel": "high"}) == 600 + 8192


def test_gemini_thinking_from_config_and_env(tmp_path, monkeypatch):
    path = write(tmp_path, 'provider = "gemini:gemini-3-flash-preview"\ngemini_thinking = "HIGH"\n')
    monkeypatch.delenv("FREEFALL_GEMINI_THINKING", raising=False)
    cfg = load_config(path)
    assert cfg.gemini_thinking == "high"

    monkeypatch.setenv("FREEFALL_GEMINI_THINKING", "medium")
    cfg = load_config(path)
    assert cfg.gemini_thinking == "medium"


def test_gemini_thinking_rejects_unknown_level(tmp_path):
    path = write(tmp_path, 'gemini_thinking = "turbo"\n')
    with pytest.raises(ConfigError, match="gemini_thinking"):
        load_config(path)


def test_gemini_provider_uses_configured_thinking(tmp_path, monkeypatch):
    monkeypatch.setenv("GEMINI_API_KEY", "test-key")
    cfg = load_config(write(tmp_path, 'provider = "gemini:gemini-3-flash-preview"\ngemini_thinking = "high"\n'))
    provider = get_provider(cfg.provider, cfg)
    assert provider.thinking == {"thinkingLevel": "high"}

    cfg = load_config(write(tmp_path, 'provider = "gemini:gemini-3-flash-preview"\ngemini_thinking = "auto"\n'))
    assert get_provider(cfg.provider, cfg).thinking == {"thinkingLevel": "minimal"}


def test_openai_responses_reasoning_effort_and_headroom():
    msgs = [Message("user", "go")]
    body = OpenAIResponses("gpt-6-luna", reasoning_effort="high").body(msgs, (), (), 600)
    assert body["reasoning"] == {"effort": "high"}
    assert body["max_output_tokens"] == 600 + OpenAIResponses.REASONING_HEADROOM

    body = OpenAIResponses("gpt-6-luna", reasoning_effort="none").body(msgs, (), (), 600)
    assert body["reasoning"] == {"effort": "none"}
    assert body["max_output_tokens"] == 600

    body = OpenAIResponses("gpt-6-luna").body(msgs, (), (), 600)
    assert "reasoning" not in body
    assert body["max_output_tokens"] == 600
