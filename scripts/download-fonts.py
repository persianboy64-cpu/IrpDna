#!/usr/bin/env python3
"""Download the Persian UI font stylesheets and every referenced font file locally."""
from __future__ import annotations

import hashlib
import re
import sys
import urllib.parse
import urllib.request
from pathlib import Path

TARGET = Path(sys.argv[1] if len(sys.argv) > 1 else "IRP-V1/src/IRP.Api/wwwroot/fonts")
STYLESHEETS = {
    "vazirmatn.css": "https://cdn.jsdelivr.net/npm/vazirmatn@33.0.3/Vazirmatn-font-face.min.css",
    "sahel.css": "https://cdn.jsdelivr.net/gh/rastikerdar/sahel-font@v3.4.0/dist/font-face.css",
    "shabnam.css": "https://cdn.jsdelivr.net/gh/rastikerdar/shabnam-font@v5.0.1/dist/font-face.css",
    "samim.css": "https://cdn.jsdelivr.net/gh/rastikerdar/samim-font@v4.0.5/dist/font-face.css",
    "gandom.css": "https://cdn.jsdelivr.net/npm/gandom-font@0.8.0/dist/font-face.min.css",
}
URL_PATTERN = re.compile(r"url\(\s*(['\"]?)(.*?)\1\s*\)", re.IGNORECASE)

TARGET.mkdir(parents=True, exist_ok=True)
headers = {"User-Agent": "Arya-Font-Bundler/1.0"}

def fetch(url: str) -> bytes:
    request = urllib.request.Request(url, headers=headers)
    with urllib.request.urlopen(request, timeout=45) as response:
        return response.read()

for css_name, css_url in STYLESHEETS.items():
    css = fetch(css_url).decode("utf-8")
    downloaded = 0

    def localize(match: re.Match[str]) -> str:
        nonlocal_dummy = None
        raw = match.group(2).strip()
        if not raw or raw.startswith("data:") or raw.startswith("#"):
            return match.group(0)
        asset_url = urllib.parse.urljoin(css_url, raw)
        parsed = urllib.parse.urlparse(asset_url)
        filename = Path(parsed.path).name or "font.bin"
        digest = hashlib.sha256(asset_url.encode("utf-8")).hexdigest()[:12]
        local_name = f"{digest}-{filename}"
        destination = TARGET / local_name
        if not destination.exists():
            destination.write_bytes(fetch(asset_url))
        return f"url('/fonts/{local_name}')"

    localized = URL_PATTERN.sub(localize, css)
    (TARGET / css_name).write_text(localized, encoding="utf-8")
    print(f"Bundled {css_name}")

print(f"Fonts ready: {TARGET}")
