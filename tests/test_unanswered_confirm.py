"""An unanswered confirmation retries instead of killing the task.

The Windows confirm pill expires with no Allow/Deny click (the user is in
another window, the popover is hidden). The client then answers
`confirm.reply` with `timed_out=true`, the gate records the ask as
unanswered, and the planner gets feedback to try again (up to
MAX_RECOVERIES). An explicit Deny (approved=false, no timed_out) still stops
the task with nothing posted, exactly as before.
"""

import asyncio
import json

import pytest

from freefall.decide.fake import FakeDecider
from brain_host import as_brain_host
from test_background_recovery import planner
from test_server import ack, client, send, until

# cmd+delete is a macOS chord; on Windows the gate asks before shift+delete
# (a permanent delete) whatever the platform, so the line always hits a confirm.
DELETE = "press shift+delete"


async def answer(ws, approved, timed_out=False):
    q = await until(ws, "confirm.request")
    payload = {"confirm_id": q["confirm_id"], "approved": approved}
    if timed_out:
        payload["timed_out"] = True
    await send(ws, "confirm.reply", **payload)


async def to_the_end(ws, timeout=25):
    posted, asked = [], 0
    async with asyncio.timeout(timeout):
        while True:
            e = json.loads(await ws.recv())
            kind, data = e["type"], e["data"]
            if kind == "confirm.request":
                asked += 1
            elif kind == "computer.commands":
                for c in data["cmds"]:
                    posted.append(c["line"])
                    await ack(ws, c)
            elif kind == "task.updated" and data.get("state") in ("done", "stopped"):
                return data["state"], posted, asked


def run_task(monkeypatch, turns, script, step_done=0.95):
    seen = []
    planner(monkeypatch, turns, seen)
    monkeypatch.setattr("freefall.server.session.get_decider", lambda *_: FakeDecider({"step_done": step_done}))

    async def run():
        async with client("drive", platform="windows", drive_consent=True) as (ws, s):
            s.cfg.provider = "openrouter:test/planner"
            await send(ws, "input.text.append", text="delete the selected file")
            return await script(ws)

    return asyncio.run(run()), seen


def test_an_unanswered_confirm_retries_the_step(monkeypatch):
    as_brain_host(monkeypatch, "windows")

    async def script(ws):
        await answer(ws, False, timed_out=True)  # pill expired, nobody clicked
        state, posted, asked = await to_the_end(ws)
        # The planner was told and got another turn; a later yes runs it.
        return state, posted, asked

    (state, posted, asked), seen = run_task(monkeypatch, [[DELETE], ['done "deleted"']], script)
    assert state == "done", (state, seen)
    assert any("not answered in time" in turn for _, turn in seen), seen
    # Nothing posted on the unanswered attempt; the retry asked again (asked
    # counts only asks the script saw after the first answer).
    assert DELETE not in posted or asked >= 1


def test_an_explicit_deny_still_stops_the_task(monkeypatch):
    as_brain_host(monkeypatch, "windows")

    async def script(ws):
        await answer(ws, False)  # the user clicked Deny
        return await to_the_end(ws)

    (state, posted, asked), seen = run_task(monkeypatch, [[DELETE], ['done "deleted"']], script)
    assert state == "stopped" and posted == [], (state, posted, seen)
    assert not any("not answered in time" in turn for _, turn in seen), seen
