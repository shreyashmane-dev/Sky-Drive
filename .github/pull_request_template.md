## What and why

<!-- One or two sentences. Link the issue it closes (Fixes #NNN). -->

## Related work

<!-- Link any related issues or PRs, especially overlapping ones.
     If another PR does part of this, say so here so it is not duplicated. -->

## How it was tested

<!-- What you ran on Windows. Note anything you could not test. CI runs the same checks. -->

## Checklist

- [ ] Offline tests pass: `.\.venv\Scripts\python.exe -m pytest` (fake provider, synthetic frames, no network, no real input).
- [ ] `clients\windows-app\build.ps1` builds `Skydrop.exe`, and `cargo build --locked --release --manifest-path clients\Cargo.toml -p skydrop-windows` succeeds when Rust code changed.
- [ ] No new dependency, or it is pinned to an exact version and the reason is in the PR.
- [ ] No new network endpoint, telemetry or hosted service; anything local listens on loopback only.
- [ ] Safety rules hold: dry run by default, Esc twice stops everything, secure text fields are never read,
      sends, deletes, purchases, payments and credentials still ask first.
- [ ] Docs updated for anything a user or contributor will notice.
