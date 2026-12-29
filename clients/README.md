# Skydrop clients

The Windows product has two local pieces that speak the same versioned protocol:

- **`windows-app/`** — the native C# / WPF tray companion (`Skydrop.exe`): popover,
  voice, modes, appearance settings and input dispatch. Build it with
  `powershell -File clients\windows-app\build.ps1`.
- **`windows/`** — the Rust Windows backend binary (`skydrop-windows.exe`): screen
  capture, UI Automation and background/drive input. It shares its OS-neutral
  session and safety logic with `core/` and the JSON wire contract in `protocol/`.

The Rust workspace also carries the gate and line-parser parity crates under
`brain/`, which are checked against the Python brain in `src/skydrop/`.

```powershell
cargo test --locked --manifest-path clients/Cargo.toml
cargo build --locked --release --manifest-path clients/Cargo.toml -p skydrop-windows
```

`core` exposes OS seams (capture, accessibility, input, process identity) with
test fakes, so most Rust tests run without touching your real screen, pointer or
keyboard. The real Windows backends and end-to-end tests build on Windows. See
`windows/README.md` for flags, modes and Windows build notes.
