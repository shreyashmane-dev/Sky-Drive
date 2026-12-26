"""Claude plan provider: plans through the Claude Desktop app's runtime.

`claudecode:` uses the Claude runtime installed by the Claude Desktop app
(its Code / local-agent view downloads it into its own data folder), falling
back to a signed-in `claude` runtime installed elsewhere. One locked-down
`--print` process per planner turn, in stream-json mode. Like the ChatGPT
plan provider (chatgpt.py):

- It only ever looks for the runtime. It never installs or downloads
  anything, and never reads or copies credential files: Freefall never opens
  Claude Desktop's config/token store or the CLI's credentials. The runtime
  keeps its own sign-in.
- An explicit `claude_bin` / FREEFALL_CLAUDE_BIN must be an absolute path to
  an existing file and wins over discovery.
- The child gets a trimmed environment: no ANTHROPIC_API_KEY or other
  Freefall keys, so it uses its own subscription sign-in.
- On Windows the child is created with CREATE_NO_WINDOW, so no terminal
  window flashes open for a planner turn.
- No built-in tools (`--tools ""`), no MCP servers (`--strict-mcp-config`),
  no session saved to disk (`--no-session-persistence`), and an empty
  scratch folder as the working directory, so it can only answer with text:
  the command lines Freefall's loop then gates and dispatches.
- One fresh process per turn, as the ChatGPT provider does: no conversation
  history is kept inside the runtime between turns.

The model is optional: `claudecode:` (or `claudecode:default`) uses whatever
the signed-in runtime's settings pick; `claudecode:<model>` passes `--model`.
"""

from __future__ import annotations

import asyncio
import json
import os
import re
import shutil
import subprocess
import tempfile
from contextlib import suppress
from pathlib import Path
from typing import AsyncIterator, Iterator, Sequence

from ..redact import redact_provider_text
from .base import Frame, Message, ProviderError, StreamTiming, ToolSpec

CREATE_NO_WINDOW = 0x08000000

SIGN_IN_HINT = (
    "Open the Claude Desktop app and sign in (or run `claude auth login` once) "
    "with your Claude plan."
)
NOT_FOUND = (
    "Freefall could not find the Claude Desktop app's Claude runtime or an installed "
    "`claude` runtime. Sign in to the Claude Desktop app and open its Code view once "
    "so it installs its runtime, or install the Claude CLI and set "
    "claude_bin / FREEFALL_CLAUDE_BIN to its absolute path."
)

# Environment the runtime needs to find its own sign-in and reach the network.
# Deliberately excludes every API key Freefall knows: this plug runs on the
# subscription sign-in, never on a billed ANTHROPIC_API_KEY.
_ENV_KEEP = (
    "PATH", "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "SystemRoot",
    "TEMP", "TMP", "CLAUDE_CONFIG_DIR",
    "SSL_CERT_FILE", "REQUESTS_CA_BUNDLE",
    # Windows: the profile and system folders the runtime needs to run.
    "SYSTEMDRIVE", "COMSPEC", "PATHEXT", "HOMEDRIVE", "HOMEPATH",
    "USERNAME", "USERDOMAIN", "WINDIR", "PROGRAMDATA", "PROGRAMFILES",
    "PROGRAMFILES(X86)", "COMMONPROGRAMFILES",
    "HTTPS_PROXY", "HTTP_PROXY", "NO_PROXY",
)


def _lookup(env: dict[str, str], name: str) -> str:
    """Case-insensitive environment lookup (Windows keys are insensitive)."""
    direct = env.get(name)
    if direct:
        return direct
    upper = name.upper()
    for key, value in env.items():
        if key.upper() == upper and value:
            return value
    return ""


def hidden_window_kwargs(platform_os: str | None = None) -> dict[str, int]:
    """Keep console runtimes from flashing a terminal window on Windows."""
    if (platform_os or os.name) == "nt":
        return {"creationflags": CREATE_NO_WINDOW}
    return {}


def _claude_desktop_data_roots(
    env: dict[str, str] | None = None, home: Path | None = None
) -> list[Path]:
    """Existing folders the Claude Desktop app keeps its own data in."""
    env = os.environ if env is None else env
    home = home or Path.home()
    roots: list[Path] = []

    def add(path: Path) -> None:
        if path not in roots:
            roots.append(path)

    local = _lookup(env, "LOCALAPPDATA")
    appdata = _lookup(env, "APPDATA")
    if local:
        base = Path(local) / "Claude-Data"
        if base.is_dir():
            try:
                for child in sorted(base.iterdir()):
                    if child.is_dir() and child.name.lower().startswith("claude_"):
                        add(child)
            except OSError:
                pass
            add(base)
        add(Path(local) / "Claude")
    if appdata:
        add(Path(appdata) / "Claude")
    if not local and not appdata and os.name != "nt":
        add(home / "Library" / "Application Support" / "Claude")
        add(home / ".config" / "Claude")
    return [root for root in roots if root.is_dir()]


def _runtime_files(folder: Path) -> Iterator[Path]:
    """Executables inside a Desktop-managed Claude runtime folder."""
    wanted = {"claude.exe", "claude"}
    for dirpath, dirnames, filenames in os.walk(folder):
        depth = len(Path(dirpath).relative_to(folder).parts)
        if depth >= 3:
            dirnames[:] = []
        for name in filenames:
            if name.lower() in wanted:
                cand = Path(dirpath) / name
                if cand.is_file():
                    yield cand


def find_claude_desktop_data(
    env: dict[str, str] | None = None, home: Path | None = None
) -> Path | None:
    """The Claude Desktop app's user-data folder, if the app is present."""
    roots = _claude_desktop_data_roots(env, home)
    markers = (
        "claude-code-sessions",
        "local-agent-mode-sessions",
        "claude_desktop_config.json",
        "config.json",
    )
    for root in roots:
        if any((root / marker).exists() for marker in markers):
            return root
    return roots[0] if roots else None


def claude_desktop_installed(
    env: dict[str, str] | None = None, home: Path | None = None
) -> bool:
    """Whether the Claude Desktop app looks installed (data or package)."""
    if _claude_desktop_data_roots(env, home):
        return True
    program_files = _lookup(os.environ if env is None else env, "ProgramFiles")
    if not program_files:
        return False
    try:
        for child in (Path(program_files) / "WindowsApps").glob("Claude_*"):
            if (child / "app").is_dir():
                return True
    except OSError:
        pass
    return False


def find_claude_desktop_runtime(
    env: dict[str, str] | None = None, home: Path | None = None
) -> str | None:
    """Claude desktop's own downloaded Claude runtime, or None.

    Claude Desktop keeps its runtime under its user-data folder (for example
    claude-code/<version>/claude.exe). The newest one found wins. Looks only.
    """
    roots = _claude_desktop_data_roots(env, home)
    bases: list[Path] = []
    for root in roots:
        if root not in bases:
            bases.append(root)
        if root.name.lower().startswith("claude_") and root.parent not in bases:
            bases.append(root.parent)
    found: list[Path] = []
    seen: set[Path] = set()
    for base in bases:
        if base in seen:
            continue
        seen.add(base)
        try:
            children = list(base.iterdir())
        except OSError:
            continue
        for child in children:
            if not child.is_dir():
                continue
            name = child.name.lower()
            if name == "claude-code" or name == "claude-code-vm" or (
                name.startswith("claude-code") and "session" not in name
            ):
                found.extend(_runtime_files(child))
    if not found:
        return None
    unique = {str(path) for path in found}
    return max(unique, key=lambda path: Path(path).stat().st_mtime)


_MODEL_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._:/@+-]{0,119}$")
_ALIASES = {"", "default", "sonnet", "opus", "haiku"}


def checked_model(model: str) -> str:
    """The model name, or ProviderError. A CLI installed as a Windows batch
    file (npm's `claude.cmd`) parses its command line through cmd.exe, so a
    model from config must never carry spaces, quotes or shell characters."""
    m = (model or "").strip()
    if m and not _MODEL_RE.match(m):
        raise ProviderError(
            "model name has unsupported characters (use letters, digits and . _ : / @ + - only)"
        )
    return m


def child_env(env: dict[str, str] | None = None, model: str = "") -> dict[str, str]:
    src = os.environ if env is None else env
    upper = {key.upper(): value for key, value in src.items()}
    out = {key: upper[key.upper()] for key in _ENV_KEEP if upper.get(key.upper())}
    out.setdefault("CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC", "1")
    # An explicit full model id in the spec (`claudecode:claude-sonnet-4-5`)
    # wins over a gateway model pinned in the runtime's own settings; aliases
    # (sonnet/opus/haiku) stay the runtime's business.
    m = (model or "").strip()
    if m.lower() not in _ALIASES and _MODEL_RE.match(m):
        out["ANTHROPIC_MODEL"] = m
    return out


def find_claude(config=None, env: dict[str, str] | None = None, home: Path | None = None) -> str | None:
    """Absolute path to the Claude Desktop runtime (preferred) or a `claude`
    runtime, or None. Looks only; never installs or reads credentials."""
    env = os.environ if env is None else env
    explicit = (getattr(config, "claude_bin", "") or env.get("FREEFALL_CLAUDE_BIN") or "").strip()
    if explicit:
        p = Path(explicit)
        return str(p) if p.is_absolute() and p.is_file() else None
    desktop = find_claude_desktop_runtime(env, home)
    if desktop:
        return desktop
    path_env = _lookup(env, "PATH")
    if path_env:
        found = shutil.which("claude", path=path_env)
        if found and Path(found).is_absolute():
            return found
    home = home or Path.home()
    names = ("claude.exe", "claude") if os.name == "nt" else ("claude",)
    for folder in (home / ".local" / "bin", home / ".claude" / "local", home / "bin"):
        for name in names:
            cand = folder / name
            if cand.is_file():
                return str(cand)
    return None


def login_status(claude: str, run=subprocess.run) -> str:
    """"signed-in", "signed-out" or "unknown". Runs `claude auth status`."""
    try:
        r = run(
            [claude, "auth", "status"],
            capture_output=True,
            text=True,
            timeout=10,
            env=child_env(),
            cwd=str(Path.home()),
            **hidden_window_kwargs(),
        )
        text = r.stdout or ""
        start, end = text.find("{"), text.rfind("}")
        data = json.loads(text[start:end + 1]) if start >= 0 < end else None
        if isinstance(data, dict) and isinstance(data.get("loggedIn"), bool):
            return "signed-in" if data["loggedIn"] else "signed-out"
    except Exception:
        pass
    return "unknown"


def _batch_path_safe(path: str) -> bool:
    """On Windows a .cmd/.bat runtime is parsed by cmd.exe, which expands
    %VAR% even inside quotes: refuse a path that could be reinterpreted."""
    if os.name != "nt" or not path.lower().endswith((".cmd", ".bat")):
        return True
    return not any(ch in path for ch in '%"\r\n')


def build_argv(claude: str, model: str) -> list[str]:
    model = checked_model(model)
    if not _batch_path_safe(claude):
        raise ProviderError("the Claude runtime path has unsupported characters")
    argv = [
        claude, "-p",
        "--input-format", "stream-json",
        "--output-format", "stream-json",
        "--verbose",
        "--no-session-persistence",
        "--strict-mcp-config",
        "--tools", "",
        "--disable-slash-commands",
    ]
    if model and model != "default":
        argv += ["--model", model]
    return argv


def build_input(messages: Sequence[Message], images: Sequence[Frame]) -> bytes:
    """One stream-json user line: the flattened conversation plus frames."""
    parts: list[str] = []
    for m in messages:
        text = (m.content or "").strip()
        if not text:
            continue
        parts.append(text if m.role == "system" else f"{m.role}: {text}")
    content: list[dict] = [{"type": "text", "text": "\n\n".join(parts)}]
    for f in images:
        content.append({
            "type": "image",
            "source": {"type": "base64", "media_type": f.mime, "data": f.b64()},
        })
    line = {"type": "user", "message": {"role": "user", "content": content}}
    return (json.dumps(line) + "\n").encode("utf-8")


def event_texts(event: dict) -> list[str]:
    """Text blocks of one stream-json event (assistant messages, result)."""
    out: list[str] = []
    msg = event.get("message")
    if isinstance(msg, dict):
        for block in msg.get("content") or []:
            if isinstance(block, dict) and block.get("type") == "text" and block.get("text"):
                out.append(block["text"])
    return out


class ClaudeCodeProvider:
    supports_images = True
    supports_audio_in = False

    def __init__(self, model: str = "", claude_bin: str | None = None, config=None):
        self.model = (model or "").strip()
        self.name = f"claudecode:{self.model or 'default'}"
        self.timing = StreamTiming()
        self.coordinate_space = "norm1000"
        self._bin = claude_bin if claude_bin is not None else find_claude(config)
        self._config = config

    async def warm(self) -> None:
        """Fail early (and quietly) when the runtime is missing, so the first
        request does not wait for a spawn that cannot happen."""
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
        argv = build_argv(self._bin, self.model)
        # Private per-turn scratch folder (mkdtemp is owner-only on POSIX):
        # no predictable shared path another local user could pre-create.
        scratch = Path(tempfile.mkdtemp(prefix="freefall-claudecode-"))
        try:
            proc = await asyncio.create_subprocess_exec(
                *argv,
                stdin=asyncio.subprocess.PIPE,
                stdout=asyncio.subprocess.PIPE,
                stderr=asyncio.subprocess.PIPE,
                env=child_env(model=self.model),
                cwd=str(scratch),
                **hidden_window_kwargs(),
            )
        except OSError as exc:
            shutil.rmtree(scratch, ignore_errors=True)
            raise ProviderError(f"could not start the Claude runtime ({exc.strerror or exc})") from exc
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
        result_text = ""
        try:
            proc.stdin.write(build_input(messages, images))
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
                usage = event.get("usage") if isinstance(event.get("usage"), dict) else None
                if usage is None and isinstance(event.get("message"), dict):
                    mu = event["message"].get("usage")
                    usage = mu if isinstance(mu, dict) else None
                if usage:
                    self.timing.input_tokens = usage.get("input_tokens", self.timing.input_tokens)
                    self.timing.output_tokens = usage.get("output_tokens", self.timing.output_tokens)
                if event.get("type") == "result":
                    result_text = event.get("result") or ""
                    if event.get("is_error"):
                        detail = redact_provider_text(result_text)[:300] or "the Claude runtime reported an error"
                        raise ProviderError(f"Claude runtime error: {detail}")
                    break
                for text in event_texts(event):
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
            shutil.rmtree(scratch, ignore_errors=True)
        self.timing.mark_done()
        if yielded:
            return
        if result_text:
            self.timing.mark_token()
            yield result_text
            return
        tail = redact_provider_text("".join(stderr_tail)[-400:]).strip()
        if login_status(self._bin) == "signed-out":
            raise ProviderError(f"the Claude runtime is not signed in. {SIGN_IN_HINT}")
        raise ProviderError(
            "the Claude runtime returned no text"
            + (f" ({tail})" if tail else "")
            + f". {SIGN_IN_HINT}"
        )


def create(model: str, config) -> ClaudeCodeProvider:
    return ClaudeCodeProvider(model, config=config)
