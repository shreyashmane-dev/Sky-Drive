"""The brain tells the client what a slow/retried model call is doing.

A 503/429/read timeout on the planner used to leave the app on "Thinking"
until the retry succeeded or the task hit max_seconds, so it looked stuck.
The session now sends `computer.progress` with a short status for a retry
and for a call that is still waiting on the model.
"""

import asyncio
import json

import httpx
import pytest
from brain_host import as_brain_host
from test_server import ack, client, send

from freefall.providers.base import ProviderError
from freefall.providers.fake import FakeProvider

REQ = httpx.Request("POST", "https://api.example.com/v1/chat")


@pytest.mark.parametrize(
    ("error", "expected"),
    [
        (ProviderError("HTTP 503 from api.example.com: high demand", status=503), "Model server is busy"),
        (ProviderError("HTTP 429 from api.example.com: rate limited", status=429), "Model is busy"),
        (httpx.ReadTimeout("timed out", request=REQ), "Model timed out"),
        (ProviderError("HTTP 500 from api.example.com: crashed", status=500), "Model server is busy"),
    ],
)
def test_a_model_retry_is_surfaced_to_the_client(monkeypatch, error, expected):
    as_brain_host(monkeypatch, "windows")
    monkeypatch.setenv("OPENROUTER_API_KEY", "test-key")  # stand-in: the task-start key check
    monkeypatch.setattr("freefall.providers.base.BLIP_WAIT_S", 0.01)
    monkeypatch.setattr("freefall.providers.base.BLIP_MAX_WAIT_S", 0.02)

    class Flaky(FakeProvider):
        def __init__(self):
            super().__init__()
            self.calls = 0

        async def stream(self, messages, *a, **kw):
            self.calls += 1
            if self.calls == 1:
                raise error
            yield 'done "ok"\n'

    provider = Flaky()
    monkeypatch.setattr("freefall.server.session.get_provider", lambda *_: provider)

    async def run():
        events = []
        async with client("dry-run") as (ws, s):
            s.cfg.provider = "openrouter:test/planner"
            await send(ws, "input.text.append", text="say hello")
            async with asyncio.timeout(3):
                while True:
                    ev = json.loads(await ws.recv())
                    events.append(ev)
                    if ev["type"] == "computer.commands":
                        await ack(ws, ev["data"]["cmds"][0])
                    elif ev["type"] == "task.updated" and ev["data"]["state"] == "done":
                        break
        return events

    events = asyncio.run(run())
    messages = [e["data"].get("message", "") for e in events if e["type"] == "computer.progress"]
    assert any(expected in m and "retrying in" in m for m in messages), messages


def test_a_plain_failure_does_not_announce_a_retry(monkeypatch):
    as_brain_host(monkeypatch, "windows")
    monkeypatch.setenv("OPENROUTER_API_KEY", "test-key")

    class Broken(FakeProvider):
        async def stream(self, messages, *a, **kw):
            if False:
                yield ""
            raise ProviderError("HTTP 401 from api.example.com: invalid key", status=401)

    provider = Broken()
    monkeypatch.setattr("freefall.server.session.get_provider", lambda *_: provider)

    async def run():
        events = []
        async with client("dry-run") as (ws, s):
            s.cfg.provider = "openrouter:test/planner"
            await send(ws, "input.text.append", text="say hello")
            async with asyncio.timeout(3):
                while True:
                    ev = json.loads(await ws.recv())
                    events.append(ev)
                    if ev["type"] == "error":
                        break
        return events

    events = asyncio.run(run())
    assert not any(e["type"] == "computer.progress" for e in events)
    assert any(e["type"] == "error" for e in events)
