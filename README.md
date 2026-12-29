<p align="center">
  <img src="assets/skydrop-banner.svg" alt="Skydrop — Speak. It finishes. Open-source voice and screen agent for Windows 10 and 11." width="100%">
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-34d399?style=flat-square" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-38a6ff?style=flat-square" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/Python-3.12%2B-8b5cf6?style=flat-square" alt="Python 3.12+">
  <img src="https://img.shields.io/badge/companion-C%23%20WPF-a78bfa?style=flat-square" alt="C# WPF companion">
  <a href="https://github.com/shreyashmane-dev/Sky-Drive/actions"><img src="https://img.shields.io/badge/CI-GitHub%20Actions-64748b?style=flat-square" alt="GitHub Actions"></a>
</p>

<p align="center">
  <a href="https://shreyashmane-dev.github.io/Sky-Drive/"><b>Website</b></a>
  &nbsp;·&nbsp;
  <a href="#install"><b>Install</b></a>
  &nbsp;·&nbsp;
  <a href="#features"><b>Features</b></a>
  &nbsp;·&nbsp;
  <a href="#how-it-works"><b>How it works</b></a>
  &nbsp;·&nbsp;
  <a href="#architecture"><b>Architecture</b></a>
  &nbsp;·&nbsp;
  <a href="#contributing"><b>Contributing</b></a>
</p>

**Skydrop is an open-source voice and screen agent for Windows.** Hold `Ctrl+Space`, say what you need, and Skydrop looks at the screen, clicks, types and verifies the work until it is finished. It is MIT licensed, has no telemetry and works with the AI plan or model you already use.

> **Status:** A portable Windows download is available now, and Skydrop also runs from source today on Windows 10 and 11. A signed installer is next.

---

## Features

| | |
| --- | --- |
| **Voice-first** | Hold `Ctrl+Space` and speak, or type in the popover. Turn on **Continuous listening** to keep the mic open between sentences and **Speak replies** to hear answers aloud. |
| **Works in real apps** | Skydrop acts inside your browser, mail, calendar, docs and other desktop apps. It reads the screen only while a task runs and only sends frames to the model you choose. |
| **Three acting modes** | **Dry-run** shows every step without clicking or typing. **Background** works inside the chosen window while your pointer stays put. **Drive** moves the pointer and drives apps directly. **Guide mode** points to the control and explains it aloud — it never clicks. |
| **Bring your own model** | Use a ChatGPT plan, a Claude plan, OpenCode, API keys for OpenAI, Anthropic, Gemini, OpenRouter or any OpenAI-compatible endpoint, or a local model with Ollama, LM Studio or vLLM. Offline Windows speech recognition and Dry-run work without a key. |
| **Safety gate** | Before sending, deleting, paying or entering a password, Skydrop pauses with a short timer and **Now / Cancel**. Press `Esc` twice to halt everything. In Drive mode, touching the mouse or keyboard cancels the task. Password fields are never read or sent. |
| **Make it yours** | Open **Settings** for **Dark** or **White** themes, five accent colours — **Orange, Sky, Green, Purple, Pink** — Intelligence levels, capture and safety controls, voice timing, companion drop size, built-in AI plugs and cloud API presets. |
| **Private by design** | No telemetry, no analytics, no accounts. Frames and voice go only to the provider you choose while a task runs; local logs redact typed text. |
| **Native Windows companion** | A C# WPF tray app with a Python brain behind it. Builds with the .NET Framework compiler included in Windows — no Visual Studio required. |

## How it works

<p align="center">
  <img src="assets/skydrop-flow.svg" alt="How Skydrop works: speak a task, Skydrop sees the screen, acts step by step, verifies the result and stops." width="100%">
</p>

1. **Speak** — Hold `Ctrl+Space` and say what you want. You can also type the task in the popover.
2. **See** — Skydrop takes a fresh screen snapshot only when something changes, and sends it only to the model you picked.
3. **Act** — The model writes one command at a time. Each click, key press and scroll passes the same local safety gate before it reaches your desktop.
4. **Verify** — Skydrop checks the result after each step and keeps going until the task is done.

<p align="center">
  <img src="assets/skydrop-agent.svg" alt="Skydrop task loop: observe the screen, ask the planner, run the safety gate, act, verify, and repeat until done." width="100%">
</p>

### Modes at a glance

| Mode | What it does |
| --- | --- |
| **Dry-run** | Plans the task and shows each step. Nothing is clicked or typed. |
| **Background** | Acts inside the chosen window; your mouse pointer stays where you left it. |
| **Drive** | Moves the pointer and works across apps directly. Touch the mouse or keyboard and it yields. |
| **Guide** | Points at the right control and explains it aloud. It never clicks. |

### Safety and privacy

- The **safety gate runs locally** on your PC. It asks before sending a message or email, deleting, making a purchase or payment, or entering credentials, with a short timer and **Now** and **Cancel**. No answer means no.
- **`Esc` twice** halts everything and releases held keys. In Drive mode, any real mouse or keyboard input pauses the agent.
- **Password fields** are never read or sent. Local logs redact typed text.
- **No telemetry.** Nothing leaves your PC except the model and decision providers you configure. With a local model, nothing leaves at all.
- Read more in [SECURITY.md](SECURITY.md).

## Install

### Download for Windows (portable)

<p>
  <a href="https://github.com/shreyashmane-dev/Sky-Drive/releases/latest/download/Skydrop-Windows-x64.zip"><b>Download Skydrop-Windows-x64.zip</b></a>
</p>

1. Download **[Skydrop-Windows-x64.zip](https://github.com/shreyashmane-dev/Sky-Drive/releases/latest/download/Skydrop-Windows-x64.zip)**.
2. Unzip it to a folder you can write to.
3. Open the folder and run **Skydrop.exe**.

The ZIP includes `Skydrop.exe`, the Python brain and the Windows client (`skydrop-windows.exe`), so you do **not** need a separate Python install or admin rights. It is **unsigned for now**, so Windows SmartScreen may ask you to confirm. A signed installer is next.

### Run from source

Skydrop runs from source today on **Windows 10 or 11**. You need **Python 3.12+** and Git (or download the repository ZIP). No admin rights are needed for the source build.

```powershell
git clone https://github.com/shreyashmane-dev/Sky-Drive.git
cd Sky-Drive
python -m venv .venv
.venv\Scripts\python -m pip install -e .
powershell -File clients\windows-app\build.ps1
clients\windows-app\bin\Skydrop.exe
```

On first launch, open **Settings** to pick a planner (your ChatGPT or Claude plan, an API key, or a local model). No key yet? Start with **Dry-run** and offline Windows speech recognition, or point Skydrop at a local model in Ollama.

- Website and quick start: **https://shreyashmane-dev.github.io/Sky-Drive/**
- All downloads: **[GitHub Releases](https://github.com/shreyashmane-dev/Sky-Drive/releases)**
- Step-by-step FAQ: [Install and run](https://shreyashmane-dev.github.io/Sky-Drive/#install)

## Architecture

```text
┌─────────────────────────────┐        local protocol        ┌──────────────────────────────┐
│  Skydrop.exe (C# / WPF)     │  ◀────────────────────────▶  │  Python brain                │
│  Tray, popover, modes,      │                              │  Planner loop, providers,    │
│  voice UI, pointer & input  │                              │  safety decider, speech,     │
└──────────────┬──────────────┘                              └───────────────┬──────────────┘
               │ every click, key and scroll                                │ screen frames
               ▼                                                            ▼
        Local safety gate  ──▶  Your desktop / apps                    Model you choose
```

- **Python brain** — planner loop, provider adapters, safety decisions, local speech and action execution. Model calls go directly to the provider you configure; no vendor SDKs and no proxy service.
- **Windows companion** (`clients/windows-app/`) — native C# WPF tray app for the popover, voice capture, modes, appearance settings and input dispatch.
- **Shared protocol** (`protocol/`) — versioned schema for messages between the companion and the brain.
- **Tests** (`tests/`) — offline by default: fake providers, synthetic frames and loopback-only servers. No real mouse or keyboard input is needed.

## Make it yours

Open **Settings** from the gear in the popover and click **Save Settings** to apply changes. The **CURRENTLY USING** banner shows the active provider and intelligence level; a gold note warns when a new card is selected but not yet saved.

### Appearance and behavior

- **Appearance** — Choose **Dark** or **White**, then one of five accent colours: **Orange, Sky, Green, Purple, Pink**. Theme and accent apply the moment you save — Skydrop restarts itself. The website's **Look** button previews the same themes and accent colours and remembers your choice on that device.
- **Intelligence** — **How hard Skydrop thinks before acting**: **Fast**, **Balanced**, **Smart (recommended)** or **Maximum**. Higher levels get a larger reasoning and turn budget for multi-step work.
- **Capture & safety** — Set **Max edge (px)**, **FPS**, **JPEG quality** and **Risk check** (`mutating` or `off`), and toggle **Ask for confirmation before risky actions** and **Speak replies aloud (Windows voice, on by default)**.
- **Voice input (cloud speech-to-text)** — Tune **Pause after speaking (ms)** and **Transcribe timeout (ms)**. Voice records the whole sentence and sends it after you pause; without a valid Gemini key it falls back to offline Windows Speech Recognition.
- **Companion drop** — Pick **Small (0.8x)**, **Normal (1.0x)**, **Large (1.25x)** or **Extra large (1.5x)**, and turn the at-rest **Breathing animation** on or off.

### AI plugs and local models

Skydrop ships with six built-in plug cards under **AI PLUGS — NO API KEY NEEDED**. Click **Use** on a card, then **Save Settings**.

- **ChatGPT plan (desktop app / Codex CLI)** — Uses your ChatGPT plan through the ChatGPT desktop app's Codex or the Codex CLI. Sign in first; the card checks the runtime and sign-in status.
- **Claude Desktop plan** — Uses your Claude plan through the Claude Desktop app's runtime (falling back to a signed-in runtime with no terminal window).
- **OpenCode** — Uses OpenCode's configured default model, or its free no-key model.
- **Ollama (local, no key)** — Stays on this PC. Start Ollama and pull the model with `ollama pull qwen3-vl:8b`; defaults to `ollama:qwen3-vl:8b` at `http://127.0.0.1:11434/v1`.
- **LM Studio (local, no key)** — Stays on this PC. Start the LM Studio local server on port 1234; defaults to `lmstudio:qwen2.5-vl-7b` at `http://127.0.0.1:1234/v1`.
- **Any OpenAI-compatible URL (custom)** — For vLLM or your own server. Defaults to `custom:my-model` at `http://127.0.0.1:8000/v1`; edit **Provider base URL** and the model name under **MODEL** after clicking Use.

**Quick presets — cloud API models** (Gemini Flash, Gemini Lite, OpenAI Luna, OpenRouter Haiku, Claude API and Offline Demo) fill in provider, base URL and safety decider in one click, plus intelligence for the Gemini presets; click **Save Settings** to switch. **Offline Demo** (`fake:demo`) needs no key. Cloud API keys go under **API KEYS (WINDOWS CREDENTIAL MANAGER, NEVER CONFIG.TOML)** and are stored in Windows Credential Manager, never in `config.toml`.

The config file lives at `%USERPROFILE%\.config\skydrop\config.toml`; local app data, preferences, notes and history live under `%USERPROFILE%\.skydrop`. The built-in plugs above are part of the app — there is no separate third-party plug-in store. The code is MIT licensed: fork it and add your own provider, tools or interface.

## Testing

```powershell
.venv\Scripts\python.exe -m pip install -e ".[dev]"
.venv\Scripts\python.exe -m pytest
```

The full offline suite and lint/security checks run through `make ci` (see [CONTRIBUTING.md](CONTRIBUTING.md)). Site checks live in `tests/test_site_facts.py`.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.

- Keep tests offline: fake providers, synthetic frames, loopback servers.
- Keep Dry-run the default and route every input action through the safety gate.
- Never put secrets, keys or real user data in code, tests or issues.
- No telemetry, analytics or sponsored placement, ever.

Found a vulnerability? Report it privately as described in [SECURITY.md](SECURITY.md).

## License

Skydrop is released under the [MIT License](LICENSE) and is © 2026 AnoS.

Skydrop is an independent project and is not affiliated with OpenAI, Anthropic or Google. Product names are used only to describe compatibility or compare publicly listed plans and prices.

<p align="center"><sub>Speak. It finishes.</sub></p>
