# Contributing

Thanks for helping. A few rules keep this project safe to run on people's machines.

## Setup

Skydrop is developed and tested on **Windows 10 and 11** with Python 3.12 and Rust.

From the checkout in PowerShell:

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -e ".[dev]"
.\.venv\Scripts\python.exe -m pytest
powershell -File clients\windows-app\build.ps1
```

Build the Windows Rust client with:

```powershell
cargo build --locked --release --manifest-path clients\Cargo.toml -p skydrop-windows
```

Keep Win32 calls behind platform checks. Test event encoding with a fake dispatcher, use synthetic frames, and bind local test servers to loopback only.

## What CI checks

Every pull request runs two jobs on `windows-latest` (`.github/workflows/ci.yml`):

| Job | What it checks |
| --- | --- |
| `windows-tests` | installs the Python brain with dev tools and runs `pytest`: brain, site checks and parity fixtures |
| `windows-build` | builds `Skydrop.exe` with the built-in .NET Framework compiler and builds the release `skydrop-windows.exe` |

The workflow policy is checked by `python scripts/ci/gate.py workflows`, and the offline
leak/conflict scans live in `scripts/ci/gate.py`. Actions are pinned by full commit SHA,
the token is read-only, and every job has a timeout. A test that cannot pass on Windows
yet is skipped by name in `tests/conftest.py` with its reason, never the whole job.

To run the local checks:

```powershell
.\.venv\Scripts\python.exe -m pytest
cargo test --locked --manifest-path clients\Cargo.toml
powershell -File clients\windows-app\build.ps1
```

## How contributions are reviewed

Skydrop can see your screen and act in your apps, so every change goes through the same steps:

- **Read by the maintainer.** Every change is reviewed by the maintainer before it lands (`.github/CODEOWNERS`).
- **Tests first.** Add or update an offline test for anything you change.
- **Safety gate holds.** It asks before sending a message or email, deleting, purchases and payments, and entering credentials. No answer within 60 s means no, a client with no screen answers no unless told otherwise, and Space or Return asks when Skydrop cannot tell what it would press. Quitting an app or closing a window or tab asks even with confirmations off. Details: [SECURITY.md](SECURITY.md).

## Rules

1. **Tests stay offline.** No network, no real screen injection. Use `providers/fake.py`, `decide/fake.py`, `httpx.MockTransport` and synthetic frames.
2. **Dry-run stays the default.** Anything that injects input must go through `act/executor.py`, the safety gate and the kill switch.
3. **No vendor SDKs.** Provider adapters use httpx directly and follow `providers/base.py` (`create(model, config)`, set `self.timing`, never put keys in errors).
4. **No remote telemetry or analytics,** ever. Local JSONL only.
5. **Pin exact versions** for any new dependency and explain why it is needed.
6. **No secrets in code, tests, fixtures or git history.**

## Adding a provider

1. Add `src/skydrop/providers/<vendor>.py` with `create(model, config) -> Provider`.
2. Register the vendor alias in `providers/__init__.py` (`VENDORS`).
3. Add a key env var default in `config.py` (`DEFAULT_KEY_ENVS`) and a base URL if needed.
4. Add a mocked streaming test in `tests/test_providers.py`.

## Adding a decider

Implement `decide/base.py`'s `Decider` protocol in `decide/<name>.py` with `create(spec_rest, config)`, register it in `decide/__init__.py`, and test it with a mocked transport.

## Windows clients

The product ships the native C# / WPF companion in `clients/windows-app/` and the Rust Windows client in `clients/windows/` (shared core in `clients/core/`, protocol in `clients/protocol/`). The wire protocol is `protocol/skydrop-protocol.v1.json`; change it first, then the brain and the clients. Layout and build notes are in `clients/README.md`.

## Style

Python 3.11+, type hints, small modules, plain docstrings that say why. Run the checks above before sending a change.
