# Skydrop for Windows (WPF companion)

The native C# / WPF tray app for Skydrop on Windows 10 and 11. It provides the
`Ctrl+Space` popover, voice input, Dry-run / Background / Drive / Guide modes,
the floating companion cursor, appearance settings, history and settings, and
starts the local Python brain and the `skydrop-windows` Rust client.

![Skydrop icon](skydrop.png)

## Build

No Visual Studio or NuGet packages are needed. The build uses the .NET Framework
compiler included in Windows:

```powershell
powershell -ExecutionPolicy Bypass -File clients\windows-app\build.ps1
```

That writes `clients\windows-app\bin\Skydrop.exe` and copies the icon files next
to it.

## Run

Build the Rust Windows client and install the Python brain (or use the portable
release ZIP, which already contains everything):

```powershell
cargo build --locked --release --manifest-path clients\Cargo.toml -p skydrop-windows
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -e .
clients\windows-app\bin\Skydrop.exe
```

At startup the companion finds the repository root, starts the brain on a free
loopback port, and talks to the Rust client over the local protocol. Settings
and app data live under `%USERPROFILE%\.config\skydrop` and
`%USERPROFILE%\.skydrop`. API keys stay in Windows Credential Manager or the
environment, never in the app folder.

Useful checks:

```powershell
clients\windows-app\bin\Skydrop.exe --self-test
```

The build is unsigned for now, so Windows SmartScreen may ask you to confirm
before running a downloaded release.
