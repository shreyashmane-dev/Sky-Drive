# Security

Skydrop can see your screen and control your mouse and keyboard while a task runs. Treat it like any tool with those powers.

## Reporting a vulnerability

Please report vulnerabilities privately through GitHub's private vulnerability reporting on this repository (**Security → Report a vulnerability**). Do not open a public issue for a vulnerability. We aim to reply within 7 days.

## What Skydrop guarantees

- **The safety gate runs locally.** Before sending a message or email, deleting, making a purchase or payment, or entering credentials, Skydrop stops or pauses and shows a short timer with **Now** and **Cancel**. No answer within the timer means no. Quitting an app or closing a window or tab asks even when confirmations are off.
- **Kill switch.** Press `Esc` twice to halt everything and release held keys. In Drive mode, touching the mouse or keyboard cancels the task. Guide mode points at controls and explains them aloud; it never clicks.
- **Passwords stay out.** Password and secure field values are never read or sent.
- **No remote telemetry.** Nothing leaves your PC except the model and decision providers you configure. Local run logs redact typed text.
- **Keys stay out of logs and files.** API keys are read from environment variables or local configuration at call time. Config files name the variable, never the value, and provider errors are reduced to the error text.
- **Pinned dependencies.** Exact versions are pinned in `pyproject.toml`.

## What you should know

- Screen frames and your voice go to the model provider you choose while a task runs. Frames may also go to the safety decision provider for risk and verification checks. Use a local model through Ollama, LM Studio or vLLM if sending data to a hosted provider is not acceptable.
- Local run logs can contain prompts, typed text and model output. Keep them private.
- **Dry-run** is the safest way to try a task: it shows each planned step without clicking or typing.
- Download Skydrop only from the official repository or its GitHub Releases: <https://github.com/shreyashmane-dev/Sky-Drive/releases>. The portable ZIP is unsigned for now, so Windows SmartScreen may ask you to confirm before running `Skydrop.exe`. Verify downloads come from that release page; the source build remains available in the repository.
