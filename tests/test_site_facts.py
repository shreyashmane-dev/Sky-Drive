"""The public site in docs/ describes Skydrop, the Windows voice and screen agent.

The landing page is a self-contained static site served from GitHub Pages. These checks make
sure the copy stays honest, the metadata matches the canonical project URL, local assets
exist, fonts are self-hosted, and the page never loads third-party scripts or trackers.
"""

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SITE = ROOT / "docs"
REPO = "https://github.com/shreyashmane-dev/Sky-Drive"
PAGES_URL = "https://shreyashmane-dev.github.io/Sky-Drive/"
UPSTREAM_PATTERNS = [
    "freefall",
    "walidboulanouar",
    "looot",
    "geist",
    "roboto",
    "fonts.googleapis",
    "fonts.gstatic",
    "cdnjs",
    "unpkg",
    "jsdelivr",
]
TEXT_SUFFIXES = {".html", ".css", ".js", ".txt", ".xml", ".svg"}


def html_files():
    return sorted(SITE.rglob("*.html"))


def text_files():
    return sorted(p for p in SITE.rglob("*") if p.is_file() and p.suffix.lower() in TEXT_SUFFIXES)


def local_refs(text):
    """Return href/src references that point at local files, minus anchors and data URIs."""
    refs = re.findall(r'(?:href|src)\s*=\s*["\']([^"\']+)["\']', text, flags=re.I)
    return [r for r in refs if not r.startswith(("#", "http://", "https://", "mailto:", "data:"))]


def resolve_local(page, ref):
    target = ref.split("#", 1)[0].split("?", 1)[0]
    if not target:
        return None
    if target.startswith("/Sky-Drive/"):
        return SITE / target[len("/Sky-Drive/"):]
    assert not target.startswith("/"), f"{page.relative_to(SITE)} uses non-Pages absolute path {ref}"
    return page.parent / target


def test_site_pages_carry_no_upstream_branding_or_dead_references():
    for page in html_files():
        text = page.read_text(encoding="utf-8")
        for needle in UPSTREAM_PATTERNS:
            assert needle not in text.lower(), f"{page.relative_to(SITE)} still mentions {needle}"
        for ref in local_refs(text):
            target = resolve_local(page, ref)
            if target is None:
                continue
            assert target.exists(), f"{page.relative_to(SITE)} references missing {ref}"


def test_site_text_assets_carry_no_upstream_branding_or_remote_assets():
    for path in text_files():
        text = path.read_text(encoding="utf-8").lower()
        for needle in UPSTREAM_PATTERNS:
            assert needle not in text, f"{path.relative_to(SITE)} still mentions {needle}"
    css = (SITE / "styles.css").read_text(encoding="utf-8")
    assert "@import" not in css
    assert not re.search(r"url\(\s*['\"]?https?://", css, flags=re.I)
    assert not re.search(r"url\(\s*['\"]?//", css, flags=re.I)


def test_home_page_loads_only_self_hosted_scripts_and_styles():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    scripts = re.findall(r"<script\b[^>]*\bsrc\s*=\s*[\"']([^\"']+)[\"']", text, flags=re.I)
    assert scripts == ["app.js"]
    assert "<script>" not in text and "<script " not in text.replace('<script src="app.js" defer></script>', "")
    styles = re.findall(r"<link\b[^>]*\brel\s*=\s*[\"']stylesheet[\"'][^>]*>", text, flags=re.I)
    assert all('href="styles.css"' in tag for tag in styles) and len(styles) == 1
    assert not (SITE / "style.css").exists()
    assert not (SITE / "site.js").exists()


def test_site_script_makes_no_network_requests_or_dynamic_code():
    js = (SITE / "app.js").read_text(encoding="utf-8")
    for forbidden in [
        "fetch(",
        "XMLHttpRequest",
        "WebSocket",
        "EventSource",
        "sendBeacon",
        "eval(",
        "new Function",
        "import(",
        "document.write",
        "http://",
        "https://",
    ]:
        assert forbidden not in js, f"app.js must not use {forbidden}"


def test_home_page_metadata_matches_the_sky_drive_repository():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    assert f'<link rel="canonical" href="{PAGES_URL}">' in text
    assert f'property="og:url" content="{PAGES_URL}"' in text
    assert f'property="og:image" content="{PAGES_URL}og.png"' in text
    assert f'name="twitter:image" content="{PAGES_URL}og.png"' in text
    assert REPO in text
    assert re.search(r"<title>Skydrop\b", text)
    assert "noopener" in text
    # Every external link opening a new tab must drop the opener.
    for tag in re.findall(r"<a\b[^>]*target=[\"']_blank[\"'][^>]*>", text):
        assert "noopener" in tag, tag


def test_home_page_sections_are_present():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    for n in range(1, 16):
        assert f'data-section="S{n:02d}"' in text, f"missing section S{n:02d}"
    for anchor in [
        "how",
        "companion",
        "use-cases",
        "accessibility",
        "compare",
        "open-source",
        "make",
        "faq",
        "install",
        "stack",
    ]:
        assert f'id="{anchor}"' in text, anchor
    assert 'id="footer"' in text and 'id="topbar"' in text and 'id="nav"' in text
    assert "aria-expanded=" in text
    assert "prefers-reduced-motion" in (SITE / "styles.css").read_text(encoding="utf-8")
    assert "@media (max-width: 700px)" in (SITE / "styles.css").read_text(encoding="utf-8")


def test_home_page_describes_skydrop_without_invented_proof():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    lowered = text.lower()
    assert "Skydrop" in text
    assert "MIT" in text
    assert "No telemetry" in text
    assert "not affiliated with openai" in lowered
    assert "runs from source today" in lowered
    assert "signed installer is next" in lowered
    assert "Press Esc two times" in text
    assert "prices set by OpenAI" in text
    download = "https://github.com/shreyashmane-dev/Sky-Drive/releases/latest/download/Skydrop-Windows-x64.zip"
    assert text.count(download) >= 3
    assert "Portable ZIP" in text
    assert "SmartScreen" in text
    assert "unsigned" in lowered
    for stale in [
        "24,000+",
        "4,300+",
        "v0.3.0",
        "trusted by",
        "loved by",
        "5-star",
        "testimonials",
        "Download for Mac",
        "Python 46.1%",
        "Swift 26.4%",
    ]:
        assert stale.lower() not in lowered, stale
    assert "customers" not in lowered


def test_home_page_documents_settings_local_models_and_ai_plugs():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    lowered = text.lower()
    for needle in [
        "CURRENTLY USING",
        "AI PLUGS — NO API KEY NEEDED",
        "ChatGPT plan (desktop app / Codex CLI)",
        "Claude Desktop plan",
        "OpenCode",
        "Ollama (local, no key)",
        "LM Studio (local, no key)",
        "Any OpenAI-compatible URL (custom)",
        "ollama:qwen3-vl:8b",
        "lmstudio:qwen2.5-vl-7b",
        "custom:my-model",
        "http://127.0.0.1:11434/v1",
        "http://127.0.0.1:1234/v1",
        "http://127.0.0.1:8000/v1",
        "Quick presets — cloud API models",
        "Windows Credential Manager",
        "GEMINI_API_KEY",
        "OPENAI_API_KEY",
        "OPENROUTER_API_KEY",
        "ANTHROPIC_API_KEY",
        "config.toml",
        "%USERPROFILE%\\.config\\skydrop\\config.toml",
        "%USERPROFILE%\\.skydrop",
        "no separate third-party plug-in store",
    ]:
        assert needle.lower() in lowered, needle


def test_every_image_has_alt_text_and_fonts_are_self_hosted():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    for tag in re.findall(r"<img\b[^>]*>", text):
        assert re.search(r"\balt\s*=", tag), tag
    css = (SITE / "styles.css").read_text(encoding="utf-8")
    for family, file in [
        ("Manrope", "assets/fonts/manrope-latin.woff2"),
        ("JetBrains Mono", "assets/fonts/jetbrains-mono-latin.woff2"),
    ]:
        assert f"font-family: '{family}'" in css
        assert file in css
        font = SITE / file
        assert font.exists() and font.read_bytes()[:4] == b"wOF2"
    for asset in re.findall(r"url\(\s*['\"]?(assets/[^'\")]+)['\"]?\s*\)", css):
        assert (SITE / asset).exists(), asset
    for img in SITE.joinpath("assets", "img").glob("*.webp"):
        data = img.read_bytes()
        assert data[:4] == b"RIFF" and data[8:12] == b"WEBP", img.name


def test_theme_tokens_and_assets_exist():
    css = (SITE / "styles.css").read_text(encoding="utf-8")
    assert ":root" in css
    assert "--ink: #0a1a33;" in css
    assert "--grad: linear-gradient(115deg, #0b8ee6 0%, #5b6df0 52%, #8b5cf6 100%);" in css
    assert (SITE / "favicon.svg").exists()
    assert (SITE / "assets" / "favicon.svg").exists()
    assert (SITE / ".nojekyll").exists()
    og = (SITE / "og.png").read_bytes()
    assert og[:8] == b"\x89PNG\r\n\x1a\n"
    width = int.from_bytes(og[16:20], "big")
    height = int.from_bytes(og[20:24], "big")
    assert (width, height) == (1200, 630)


def test_robots_sitemap_and_404_point_at_the_project_pages_site():
    robots = (SITE / "robots.txt").read_text(encoding="utf-8")
    assert f"Sitemap: {PAGES_URL}sitemap.xml" in robots
    sitemap = (SITE / "sitemap.xml").read_text(encoding="utf-8")
    assert f"<loc>{PAGES_URL}</loc>" in sitemap
    not_found = (SITE / "404.html").read_text(encoding="utf-8")
    assert 'href="/Sky-Drive/"' in not_found
    assert "/Sky-Drive/assets/fonts/manrope-latin.woff2" in not_found
    assert REPO in not_found
    for tag in re.findall(r"<a\b[^>]*target=[\"']_blank[\"'][^>]*>", not_found):
        assert "noopener" in tag, tag


def test_llms_txt_describes_skydrop_honestly():
    text = (SITE / "llms.txt").read_text(encoding="utf-8")
    assert "Skydrop" in text
    assert REPO in text
    assert f"Website: {PAGES_URL}" in text
    assert "License: MIT" in text
    assert "not affiliated with OpenAI" in text
    assert "Windows 10" in text
    assert "No telemetry" in text
    assert "speech recognition" in text.lower()
    assert "Dry-run" in text
    assert "Skydive" in text
    for needle in [
        "CURRENTLY USING",
        "AI plugs",
        "Ollama",
        "LM Studio",
        "http://127.0.0.1:11434/v1",
        "http://127.0.0.1:1234/v1",
        "Windows Credential Manager",
        "config.toml",
    ]:
        assert needle in text, needle
    assert (
        "https://github.com/shreyashmane-dev/Sky-Drive/releases/latest/download/Skydrop-Windows-x64.zip"
        in text
    )
    assert "unsigned" in text.lower()


def test_appearance_customizer_is_wired_on_the_home_page():
    html = (SITE / "index.html").read_text(encoding="utf-8")
    assert 'data-theme="light"' in html and 'data-accent="sky"' in html
    assert 'id="lookBtn"' in html and 'id="lookPanel"' in html
    assert 'aria-controls="lookPanel"' in html
    panel_tag = html.split('id="lookPanel"', 1)[1].split(">", 1)[0]
    assert "hidden" in panel_tag, "the appearance panel should start hidden"
    for choice in ("light", "dark", "system"):
        assert f'data-set-theme="{choice}"' in html
    for name, swatch in [
        ("orange", "#F06A42"),
        ("sky", "#3B82F6"),
        ("green", "#22C55E"),
        ("purple", "#8B5CF6"),
        ("pink", "#EC4899"),
    ]:
        assert f'data-set-accent="{name}"' in html
        assert f'--sw:{swatch}' in html
    assert "Settings → Appearance" in html


def test_theme_customizer_script_and_styles_support_dark_and_accents():
    js = (SITE / "app.js").read_text(encoding="utf-8")
    assert "localStorage" in js
    for needle in [
        "skydrop-theme",
        "skydrop-accent",
        "prefers-color-scheme: dark",
        "data-set-theme",
        "data-set-accent",
    ]:
        assert needle in js, needle
    css = (SITE / "styles.css").read_text(encoding="utf-8")
    assert 'html[data-theme="dark"]' in css
    assert 'html[data-theme="dark"] .topbar' in css
    for accent in ("orange", "sky", "green", "purple", "pink"):
        assert f'html[data-accent="{accent}"]' in css
        assert f'html[data-theme="dark"][data-accent="{accent}"]' in css
    for token in ["--bg: #07121f;", "--ink: #eef4ff;", "--card: #0d1c31;"]:
        assert token in css, token


def test_readme_is_skydrop_with_animated_svg_and_no_upstream_leftovers():
    readme = (ROOT / "README.md").read_text(encoding="utf-8")
    lowered = readme.lower()
    assert "Skydrop" in readme
    assert "Speak. It finishes." in readme
    assert "assets/skydrop-banner.svg" in readme
    assert "Windows 10" in readme and ("Windows 11" in readme or "Windows 10 or 11" in readme)
    assert "MIT" in readme
    assert "not affiliated with openai" in lowered
    assert (
        "https://github.com/shreyashmane-dev/Sky-Drive/releases/latest/download/Skydrop-Windows-x64.zip"
        in readme
    )
    assert "portable" in lowered and "unsigned" in lowered and "smartscreen" in lowered
    for needle in [
        "AI plugs and local models",
        "ChatGPT plan (desktop app / Codex CLI)",
        "Ollama (local, no key)",
        "LM Studio (local, no key)",
        "http://127.0.0.1:11434/v1",
        "http://127.0.0.1:1234/v1",
        "Windows Credential Manager",
    ]:
        assert needle.lower() in lowered, needle
    for banned in ["walidboulanouar", "looot", "homebrew", "install.sh", "download for mac", "macos"]:
        assert banned not in lowered, banned
    for old_asset in ["freefall-readme", "freefall-logo", "freefall-feature", "freefall-app", "freefall-hook"]:
        assert old_asset not in lowered
    for svg in ["assets/skydrop-banner.svg", "assets/skydrop-flow.svg", "assets/skydrop-agent.svg"]:
        path = ROOT / svg
        assert path.exists(), svg
        text = path.read_text(encoding="utf-8")
        assert "<animate" in text, svg
        assert "<image" not in text and "@import" not in text, svg
        assert 'href="http' not in text and "href='http" not in text, svg
    leftovers = [
        p.name
        for p in (ROOT / "assets").rglob("*")
        if p.is_file() and ("freefall" in p.name.lower() or "looot" in p.name.lower())
    ]
    assert leftovers == []
    license_text = (ROOT / "LICENSE").read_text(encoding="utf-8")
    assert "Copyright (c) 2026 AnoS" in license_text
    assert "Copyright (c) 2026 Freefall contributors" in license_text
    owners = (ROOT / ".github" / "CODEOWNERS").read_text(encoding="utf-8")
    assert "@shreyashmane-dev" in owners and "@walidboulanouar" not in owners
