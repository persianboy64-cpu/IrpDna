#!/usr/bin/env python3
"""Download Persian UI stylesheets and all referenced font files for offline use."""
from __future__ import annotations

import hashlib
import re
import sys
import urllib.parse
import urllib.request
from pathlib import Path

TARGET = Path(sys.argv[1] if len(sys.argv) > 1 else "src/IRP.Api/wwwroot/fonts")
STYLESHEETS = {
    "vazirmatn.css": "https://cdn.jsdelivr.net/npm/vazirmatn@33.0.3/Vazirmatn-font-face.min.css",
    "sahel.css": "https://cdn.jsdelivr.net/gh/rastikerdar/sahel-font@v3.4.0/dist/font-face.css",
    "shabnam.css": "https://cdn.jsdelivr.net/gh/rastikerdar/shabnam-font@v5.0.1/dist/font-face.css",
    "samim.css": "https://cdn.jsdelivr.net/gh/rastikerdar/samim-font@v4.0.5/dist/font-face.css",
    "gandom.css": "https://cdn.jsdelivr.net/npm/gandom-font@0.8.0/dist/font-face.min.css",
}
URL_PATTERN = re.compile(r"url\(\s*(['\"]?)(.*?)\1\s*\)", re.IGNORECASE)
TARGET.mkdir(parents=True, exist_ok=True)

def fetch(url: str) -> bytes:
    request = urllib.request.Request(url, headers={"User-Agent": "Arya-Font-Bundler/1.0"})
    with urllib.request.urlopen(request, timeout=45) as response:
        return response.read()

for css_name, css_url in STYLESHEETS.items():
    css = fetch(css_url).decode("utf-8")
    def localize(match: re.Match[str]) -> str:
        raw = match.group(2).strip()
        if not raw or raw.startswith(("data:", "#")):
            return match.group(0)
        asset_url = urllib.parse.urljoin(css_url, raw)
        filename = Path(urllib.parse.urlparse(asset_url).path).name or "font.bin"
        digest = hashlib.sha256(asset_url.encode("utf-8")).hexdigest()[:12]
        local_name = f"{digest}-{filename}"
        destination = TARGET / local_name
        if not destination.exists():
            destination.write_bytes(fetch(asset_url))
        return f"url('/fonts/{local_name}')"
    (TARGET / css_name).write_text(URL_PATTERN.sub(localize, css), encoding="utf-8")
    print(f"Bundled {css_name}")
import json
manifest_files = sorted(
    path.name for path in TARGET.iterdir()
    if path.is_file() and path.suffix.lower() in {".css", ".woff", ".woff2", ".ttf", ".otf", ".eot", ".svg"}
)
(TARGET / "manifest.json").write_text(
    json.dumps([f"/fonts/{name}" for name in manifest_files], ensure_ascii=False),
    encoding="utf-8"
)
print(f"Fonts ready: {TARGET} ({len(manifest_files)} cached assets)")
