"""OpenCode plan provider: plans through the user's own OpenCode CLI.

`opencode:` runs the `opencode` binary the user already installed and
configured, one locked-down `opencode run --format json --agent plan`
process per planner turn:

- It only ever looks for the binary (usual install folders, then PATH); an
  explicit `opencode_bin` / FREEFALL_OPENCODE_BIN must be an absolute path
  to an existing file. It never installs or downloads anything.
- The child gets a trimmed environment: no API keys of Freefall's or the
  shell's, so the CLI only uses its own config/sign-in. Freefall never reads
  or copies the CLI's credential files.
- The read-only `plan` agent runs in an empty scratch folder so it can only
  answer with text: the command lines Freefall's loop then gates and
  dispatches. Attached screen frames are written next to it for the turn
  and removed afterwards.
- One fresh process per turn: no conversation history is kept inside
  OpenCode between turns.

The model is optional: `opencode:` (or `opencode:default`) uses the CLI's
configured default model; `opencode:<provider/model>` passes `--model`.
"""

from __future__ import annotations

import asyncio
import json
import os
import re
import shutil
import tempfile
from contextlib import suppress
from pathlib import Path
from typing import AsyncIterator, Sequence

from ..redact import redact_provider_text
from .base import Frame, Message, ProviderError, StreamTiming, ToolSpec

SIGN_IN_HINT = "If your chosen model needs an account, run `opencode auth login` once."
NOT_FOUND = (
    "Freefall could not find the OpenCode CLI (`opencode`). Install it yourself "
    "(see opencode.ai), or set opencode_bin / FREEFALL_OPENCODE_BIN to its "
    "absolute path."
)

# Environment the CLI needs to start and find its own config/sign-in. It
# deliberately excludes every API key Freefall or the shell knows.
_ENV_KEEP = (
    "PATH", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "SystemRoot",
    "SystemDrive", "ComSpec", "PATHEXT", "TEMP", "TMP",
    "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "XDG_STATE_HOME",
    "OPENCODE_CONFIG_DIR", "OPENCODE_CONFIG",
    "SSL_CERT_FILE", "REQUESTS_CA_BUNDLE",
)


def child_env(env: dict[str, str] | None = None) -> dict[str, str]:
    src = os.environ if env is None else env
    return {k: src[k] for k in _ENV_KEEP if src.get(k)}


def find_opencode(config=None, env: dict[str, str] | None = None, home: Path | None = None) -> str | None:
    """Absolute path to the user's `opencode` binary, or None. Looks only."""
    env = os.environ if env is None else env
    explicit = (getattr(config, "opencode_bin", "") or env.get("FREEFALL_OPENCODE_BIN") or "").strip()
    if explicit:
        p = Path(explicit)
        return str(p) if p.is_absolute() and p.is_file() else None
    found = shutil.which("opencode", path=env.get("PATH"))
    if found and Path(found).is_absolute() and Path(found).is_file():
        return found
    if os.name == "nt":
        home = home or Path.home()
        dirs = [
            Path(env.get("APPDATA", "")) / "npm" if env.get("APPDATA") else None,
            home / "AppData" / "Roaming" / "npm",
            home / ".local" / "bin",
            home / ".opencode" / "bin",
            home / "bin",
            home / ".bun" / "bin",
        ]
        names = ("opencode.cmd", "opencode.exe", "opencode")
    else:
        dirs = [
            Path.home() / ".local" / "bin",
            Path.home() / ".opencode" / "bin",
            Path.home() / ".bun" / "bin",
            Path("/usr/local/bin"),
            Path("/opt/homebrew/bin"),
        ]
        names = ("opencode",)
    for folder in dirs:
        if folder is None:
            continue
        for name in names:
            cand = folder / name
            if cand.is_file() and os.access(str(cand), os.X_OK):
                return str(cand)
    return None


_MODEL_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._:/@+-]{0,119}$")


def checked_model(model: str) -> str:
    """The model name, or ProviderError. On Windows the npm install is an
    `opencode.cmd` batch file, so cmd.exe parses the command line: a model
    from config must never carry spaces, quotes or shell characters."""
    m = (model or "").strip()
    if m and not _MODEL_RE.match(m):
        raise ProviderError(
            "model name has unsupported characters (use letters, digits and . _ : / @ + - only)"
        )
    return m


def _batch_path_safe(path: str) -> bool:
    """On Windows a .cmd/.bat CLI is parsed by cmd.exe, which expands %VAR%
    even inside quotes: refuse a path that could be reinterpreted."""
    if os.name != "nt" or not path.lower().endswith((".cmd", ".bat")):
        return True
    return not any(ch in path for ch in '%"\r\n')


def build_argv(opencode: str, model: str, files: Sequence[str] = ()) -> list[str]:
    argv = [opencode, "run", "--format", "json", "--agent", "plan"]
    m = checked_model(model)
    if not _batch_path_safe(opencode):
        raise ProviderError("the OpenCode CLI path has unsupported characters")
    if m and m.lower() != "default":
        argv += ["--model", m]
    for f in files:
        argv += ["--file", f]
    return argv


def build_input(messages: Sequence[Message]) -> bytes:
    """The flattened conversation as one prompt on stdin."""
    parts: list[str] = []
    for m in messages:
        text = (m.content or "").strip()
        if not text:
            continue
        parts.append(text if m.role == "system" else f"{m.role}: {text}")
    return ("\n\n".join(parts) + "\n").encode("utf-8")


def event_text(event: dict) -> str:
    if event.get("type") != "text":
        return ""
    part = event.get("part")
    if isinstance(part, dict) and isinstance(part.get("text"), str):
        return part["text"]
    return ""


def event_error(event: dict) -> str:
    if event.get("type") != "error":
        return ""
    err = event.get("error")
    if isinstance(err, dict):
        data = err.get("data")
        if isinstance(data, dict) and isinstance(data.get("message"), str) and data["message"].strip():
            return data["message"].strip()
        for key in ("message", "name"):
            val = err.get(key)
            if isinstance(val, str) and val.strip():
                return val.strip()
        return json.dumps(err, ensure_ascii=False)[:300]
    return str(err or "unknown error")


def event_tokens(event: dict) -> tuple[int | None, int | None]:
    if event.get("type") != "step_finish":
        return None, None
    part = event.get("part")
    tok = part.get("tokens") if isinstance(part, dict) else None
    tok = tok if isinstance(tok, dict) else event.get("tokens")
    if not isinstance(tok, dict):
        return None, None
    inp = tok.get("input")
    out = tok.get("output")
    inp = inp if isinstance(inp, int) else None
    if isinstance(out, int) and isinstance(tok.get("reasoning"), int):
        out += tok["reasoning"]
    out = out if isinstance(out, int) else None
    return inp, out


class OpenCodeProvider:
    supports_images = True
    supports_audio_in = False

    def __init__(self, model: str = "", opencode_bin: str | None = None, config=None):
        self.model = (model or "").strip()
        self.name = f"opencode:{self.model or 'default'}"
        self.timing = StreamTiming()
        self.coordinate_space = "norm1000"
        self._bin = opencode_bin if opencode_bin is not None else find_opencode(config)
        self._config = config

    async def warm(self) -> None:
        """Fail early (and quietly) when the CLI is missing."""
        if not self._bin:
            raise ProviderError(NOT_FOUND) from None

    async def stream(
        self,
        messages: list[Message],
        *,
        images: Sequence[Frame] = (),
        tools: Sequence[ToolSpec] = (),
        max_tokens: int = 800,
    ) -> AsyncIterator[str]:
        if not self._bin:
            raise ProviderError(NOT_FOUND)
        self.timing = StreamTiming()
        scratch = Path(tempfile.mkdtemp(prefix="freefall-opencode-"))
        files: list[str] = []
        try:
            for i, frame in enumerate(images):
                path = scratch / f"frame-{i}.jpg"
                path.write_bytes(frame.jpeg)
                files.append(str(path))
            argv = build_argv(self._bin, self.model, files)
            try:
                extra: dict[str, object] = (
                    {"creationflags": 0x08000000} if os.name == "nt" else {}
                )
                proc = await asyncio.create_subprocess_exec(
                    *argv,
                    stdin=asyncio.subprocess.PIPE,
                    stdout=asyncio.subprocess.PIPE,
                    stderr=asyncio.subprocess.PIPE,
                    env=child_env(),
                    cwd=str(scratch),
                    **extra,
                )
            except OSError as exc:
                raise ProviderError(f"could not start the OpenCode CLI ({exc.strerror or exc})") from exc

            stderr_tail: list[str] = []

            async def drain_stderr() -> None:
                try:
                    while True:
                        chunk = await proc.stderr.readline()
                        if not chunk:
                            return
                        stderr_tail.append(chunk.decode("utf-8", "replace"))
                        del stderr_tail[:-20]
                except Exception:
                    return

            err_task = asyncio.create_task(drain_stderr())
            yielded = False
            error_detail = ""
            try:
                proc.stdin.write(build_input(messages))
                await proc.stdin.drain()
                proc.stdin.close()
                while True:
                    line = await proc.stdout.readline()
                    if not line:
                        break
                    text_line = line.decode("utf-8", "replace").strip()
                    if not text_line.startswith("{"):
                        continue
                    try:
                        event = json.loads(text_line)
                    except ValueError:
                        continue
                    if not isinstance(event, dict):
                        continue
                    err = event_error(event)
                    if err:
                        error_detail = err
                        continue
                    inp, out = event_tokens(event)
                    if inp is not None:
                        self.timing.input_tokens = inp
                    if out is not None:
                        self.timing.output_tokens = out
                    text = event_text(event)
                    if text:
                        self.timing.mark_token()
                        yielded = True
                        yield text
                await proc.wait()
            finally:
                if proc.returncode is None:
                    try:
                        proc.kill()
                    except ProcessLookupError:
                        pass
                    try:
                        await proc.wait()
                    except Exception:
                        pass
                err_task.cancel()
                with suppress(asyncio.CancelledError, Exception):
                    await err_task
            self.timing.mark_done()
            if error_detail:
                raise ProviderError(f"OpenCode error: {redact_provider_text(error_detail)[:300]}")
            if yielded:
                return
            tail = redact_provider_text("".join(stderr_tail)[-400:]).strip()
            detail = tail or (f"exit code {proc.returncode}" if proc.returncode else "")
            raise ProviderError(
                "the OpenCode CLI returned no text" + (f" ({detail})" if detail else "") + f". {SIGN_IN_HINT}"
            )
        finally:
            shutil.rmtree(scratch, ignore_errors=True)


def create(model: str, config) -> OpenCodeProvider:
    return OpenCodeProvider(model, config=config)
