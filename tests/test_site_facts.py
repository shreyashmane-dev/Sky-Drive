"""The public site in docs/ describes Skydrop, the Windows voice and screen agent.

The landing page is a self-contained static site served from GitHub Pages. These checks make
sure the copy stays honest, the metadata matches the canonical project URL, local assets
exist, and the page never loads third-party scripts.
"""

import re
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[1]
SITE = ROOT / "docs"
REPO = "https://github.com/shreyashmane-dev/Sky-Drive"
PAGES_URL = "https://shreyashmane-dev.github.io/Sky-Drive/"
UPSTREAM_PATTERNS = [
    "walidboulanouar",
    "freefall.run",
    "Freefall-windows-x64",
    "install.sh",
]


def html_files():
    return sorted(SITE.rglob("*.html"))


def local_refs(text):
    """Return href/src references that point at local files, minus anchors and data URIs."""
    refs = re.findall(r'(?:href|src)\s*=\s*["\']([^"\']+)["\']', text, flags=re.I)
    return [r for r in refs if not r.startswith(("#", "http://", "https://", "mailto:", "data:", "/"))]


def test_site_pages_carry_no_upstream_branding_or_dead_references():
    for page in html_files():
        text = page.read_text(encoding="utf-8")
        for needle in UPSTREAM_PATTERNS:
            assert needle not in text, f"{page.relative_to(SITE)} still mentions {needle}"
        for ref in local_refs(text):
            target = ref.split("#", 1)[0].split("?", 1)[0]
            if not target:
                continue
            assert (page.parent / target).exists(), f"{page.relative_to(SITE)} references missing {ref}"


def test_home_page_loads_only_self_hosted_scripts_and_styles():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    scripts = re.findall(r"<script\b[^>]*\bsrc\s*=\s*[\"']([^\"']+)[\"']", text, flags=re.I)
    assert scripts == ["site.js"]
    styles = re.findall(r"<link\b[^>]*\brel\s*=\s*[\"']stylesheet[\"'][^>]*>", text, flags=re.I)
    assert all('href="style.css"' in tag for tag in styles)
    assert "@import" not in (SITE / "style.css").read_text(encoding="utf-8")


def test_site_script_makes_no_network_requests_or_dynamic_code():
    js = (SITE / "site.js").read_text(encoding="utf-8")
    for forbidden in ["fetch(", "XMLHttpRequest", "WebSocket", "EventSource", "sendBeacon", "eval(", "new Function", "import(", "document.write"]:
        assert forbidden not in js, f"site.js must not use {forbidden}"


def test_home_page_metadata_matches_the_sky_drive_repository():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    assert f'<link rel="canonical" href="{PAGES_URL}">' in text
    assert f'property="og:url" content="{PAGES_URL}"' in text
    assert f'property="og:image" content="{PAGES_URL}og.png"' in text
    assert REPO in text
    assert re.search(r"<title>Skydrop\b", text)
    assert "noopener noreferrer" in text
    # Every external link opening a new tab must drop the opener.
    for tag in re.findall(r"<a\b[^>]*target=[\"']_blank[\"'][^>]*>", text):
        assert "noopener" in tag, tag


def test_home_page_sections_and_presets_are_present():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    for anchor in ["how", "companion", "models", "intelligence", "safety", "use-cases", "install", "faq"]:
        assert f'id="{anchor}"' in text, anchor
    for preset in ["fast", "balanced", "smart", "max"]:
        assert f'data-preset="{preset}"' in text
    # The Smart defaults shown on the page must match the app's intelligence mapping.
    assert 'data-preset="smart" aria-pressed="true"' in text
    js = (SITE / "site.js").read_text(encoding="utf-8")
    assert 'turns: "14", tokens: "800"' in js
    assert 'turns: "20", tokens: "1200"' in js


def test_home_page_does_not_claim_an_installer_or_untested_features():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    assert "No installer download is published yet" in text
    assert "independent project" in text.lower()
    for stale in ["24,000+", "4,300+", "v0.3.0", "Skydive alternative", "full-duplex", "MCP server"]:
        assert stale not in text, stale


def test_robots_sitemap_and_404_point_at_the_project_pages_site():
    robots = (SITE / "robots.txt").read_text(encoding="utf-8")
    assert f"Sitemap: {PAGES_URL}sitemap.xml" in robots
    sitemap = (SITE / "sitemap.xml").read_text(encoding="utf-8")
    assert f"<loc>{PAGES_URL}</loc>" in sitemap
    assert "walidboulanouar" not in sitemap
    not_found = (SITE / "404.html").read_text(encoding="utf-8")
    assert 'href="/Sky-Drive/"' in not_found
    assert 'href="/Sky-Drive/style.css"' in not_found


def test_llms_txt_describes_skydrop_honestly():
    text = (SITE / "llms.txt").read_text(encoding="utf-8")
    head = text.split("\n\n", 2)[1]
    assert "Skydrop" in head
    assert REPO in text
    assert f"Website: {PAGES_URL}" in text
    assert "MIT" in text
    assert "not affiliated with OpenAI" in text
    # The offline Windows voice mode and the confirmation gate are core product facts.
    assert "Windows Speech Recognition" in text
    assert "Windows Credential Manager" in text
    assert "Esc twice" in text
    assert "walidboulanouar" not in text


def test_theme_toggle_script_and_og_image_exist():
    text = (SITE / "index.html").read_text(encoding="utf-8")
    assert 'id="themeToggle"' in text
    assert 'id="navToggle"' in text
    assert (SITE / "favicon.svg").exists()
    og = (SITE / "og.png").read_bytes()
    assert og[:8] == b"\x89PNG\r\n\x1a\n"
    width = int.from_bytes(og[16:20], "big")
    height = int.from_bytes(og[20:24], "big")
    assert (width, height) == (1200, 630)
    assert (SITE / ".nojekyll").exists()


def test_favicon_has_no_upstream_colours():
    svg = (SITE / "favicon.svg").read_text(encoding="utf-8")
    assert "#79edff" in svg
    assert "ff9a6a" not in svg
