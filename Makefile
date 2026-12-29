# Skydrop: Windows-first entry points. Everything stays inside this checkout.
PY := .venv/Scripts/python.exe
CLI := $(PY) -m skydrop.cli
CARGO_MANIFEST := clients/Cargo.toml

.PHONY: help venv app brain doctor demo test test-python test-clients test-windows build-clients ci clean

help:
	@echo "make venv          create .venv (Python 3.12) and install the brain with dev tools"
	@echo "make app           build the Windows companion, clients/windows-app/bin/Skydrop.exe"
	@echo "make brain         run the brain on ws://127.0.0.1:8765 (the app starts one itself)"
	@echo "make doctor        check permissions, keys and models"
	@echo "make demo          safe dry run in the terminal with the scripted demo model (no key)"
	@echo "make test          Python tests and Rust client tests"
	@echo "make test-python   Python brain and site checks only"
	@echo "make test-clients  every Rust workspace test"
	@echo "make build-clients release build of skydrop-windows.exe"
	@echo "make ci            the full local check: Python tests, Rust tests and the WPF build"
	@echo "make clean         remove .venv, build output and test scratch files"

venv:
	@if [ ! -x "$(PY)" ]; then python -m venv .venv; fi
	$(PY) -m pip install --quiet --disable-pip-version-check -e ".[dev]"

app:
	powershell -NoProfile -ExecutionPolicy Bypass -File clients/windows-app/build.ps1

brain: $(PY)
	$(CLI) serve

doctor: $(PY)
	$(CLI) doctor

demo: $(PY)
	$(CLI) run --provider fake:demo --decider local --text "show me a dry run"

$(PY):
	$(MAKE) venv

test: test-python test-clients

test-python: $(PY)
	$(PY) -m pytest -p no:cacheprovider

test-clients:
	cargo test --locked --manifest-path $(CARGO_MANIFEST)

test-windows:
	cargo test --locked --manifest-path $(CARGO_MANIFEST) -p skydrop-windows

build-clients:
	cargo build --locked --release --manifest-path $(CARGO_MANIFEST) -p skydrop-windows

ci: test-python test-clients app build-clients
	@echo "make ci: PASS"

clean:
	rm -rf .venv .scratch .pytest_cache clients/windows-app/bin clients/target
