#!/usr/bin/env python3
"""Build the Dutch SharpToyotaDashboard PDF manual.

Pipeline: Markdown -> styled HTML -> headless Chrome print -> page-number stamp -> PDF.

Requirements (already present on the development machine):
  * Python 3.10+
  * ``markdown``, ``pypdf`` and ``fpdf2`` (``pip install markdown pypdf fpdf2``)
  * Google Chrome or Microsoft Edge

Usage:
  python scripts/build-manual.py
  python scripts/build-manual.py --output docs/SharpToyotaDashboard-Manual.pdf --no-stamp
"""

from __future__ import annotations

import argparse
import datetime as dt
import html
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unicodedata
from pathlib import Path

import markdown
from fpdf import FPDF
from pypdf import PdfReader, PdfWriter

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_SOURCE = ROOT / "docs" / "MANUAL.md"
DEFAULT_CSS = ROOT / "docs" / "manual.css"
DEFAULT_HTML = ROOT / "docs" / "manual.html"
TITLE = "SharpToyotaDashboard"
SUBTITLE = "Installatie- en gebruikershandleiding"
AUTHOR = "MPCoreDeveloper"


def dashboard_version() -> str:
    csproj = ROOT / "src" / "SharpToyotaClient.Dashboard" / "SharpToyotaClient.Dashboard.csproj"
    match = re.search(r"<Version>([^<]+)</Version>", csproj.read_text(encoding="utf-8"))
    return match.group(1).strip() if match else "0.0.0"


def find_browser(explicit: str | None) -> Path:
    candidates = [
        explicit,
        os.environ.get("CHROME_PATH"),
        r"C:\Program Files\Google\Chrome\Application\chrome.exe",
        r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        os.environ.get("EDGE_PATH"),
        r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        shutil.which("chrome"),
        shutil.which("google-chrome"),
        shutil.which("msedge"),
    ]

    for candidate in candidates:
        if candidate and Path(candidate).is_file():
            return Path(candidate)

    raise SystemExit(
        "No Chrome/Edge executable found. Set CHROME_PATH or pass --browser <path>."
    )


def render_toc(tokens: list[dict], page_map: dict[str, int]) -> str:
    def render(nodes: list[dict]) -> str:
        items = []
        for node in nodes:
            level = int(node.get("level", 1))
            name = html.escape(node.get("name", ""))
            anchor = node.get("id", "")
            page = page_map.get(anchor)
            page_html = (
                f'<span class="toc-page-no">{page}</span>'
                if page
                else '<span class="toc-page-no"></span>'
            )
            children = node.get("children") or []
            sub = render(children) if children else ""
            items.append(
                f'<li class="toc-l{level}"><a href="#{anchor}">{name}</a>{page_html}{sub}</li>'
            )
        return "<ul>" + "".join(items) + "</ul>"

    return '<div class="toc">' + render(tokens) + "</div>"


def collect_toc_entries(tokens: list[dict]) -> list[dict]:
    entries: list[dict] = []

    def walk(nodes: list[dict]) -> None:
        for node in nodes:
            entries.append({"id": node.get("id", ""), "name": node.get("name", "")})
            walk(node.get("children") or [])

    walk(tokens)
    return entries


def normalize_key(text: str) -> str:
    folded = unicodedata.normalize("NFKD", text).encode("ascii", "ignore").decode("ascii")
    return re.sub(r"[^a-z0-9]+", "", folded.lower())


def page_map_from_pdf(pdf_path: Path, entries: list[dict], version: str) -> dict[str, int]:
    reader = PdfReader(str(pdf_path))
    pages = [normalize_key(page.extract_text() or "") for page in reader.pages]

    start = 0
    needle = normalize_key(f"Versie {version}")
    for index, page in enumerate(pages):
        if needle and needle in page and "gegenereerdop" in page:
            start = index
            break

    result: dict[str, int] = {}
    for entry in entries:
        key = normalize_key(entry.get("name", ""))
        if not key:
            continue
        for index in range(start, len(pages)):
            if key in pages[index]:
                result[entry["id"]] = index + 1
                break

    return result


def build_html(
    source: Path,
    css_path: Path,
    version: str,
    output: Path,
    page_map: dict[str, int] | None = None,
) -> list[dict]:
    text = source.read_text(encoding="utf-8")
    css = css_path.read_text(encoding="utf-8")
    generated = dt.date.today().strftime("%d-%m-%Y")

    body = markdown.Markdown(
        extensions=["extra", "tables", "toc", "sane_lists", "fenced_code"],
        extension_configs={"toc": {"toc_depth": "1-2", "permalink": False}},
    )
    content = body.convert(text)
    toc = render_toc(body.toc_tokens, page_map or {})

    document = f"""<!doctype html>
<html lang="nl">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>{html.escape(TITLE)} - {html.escape(SUBTITLE)} v{html.escape(version)}</title>
<meta name="author" content="{html.escape(AUTHOR)}">
<meta name="description" content="Installatie- en gebruikershandleiding voor SharpToyotaDashboard, een EV-first Toyota-dashboard met bZ4X-profiel, laadverliesanalyse en Home Assistant MQTT.">
<style>
{css}
</style>
</head>
<body>
<section class="cover">
  <div>
    <div class="kicker">EV-first Toyota dashboard</div>
    <h1>{html.escape(TITLE)}</h1>
    <div class="subtitle">{html.escape(SUBTITLE)}</div>
    <div class="version">v{html.escape(version)} &middot; {generated} &middot; Nederlands</div>
    <div class="chips">
      <span>Laadverlies</span>
      <span>kWh/100 km</span>
      <span>Energiebudget</span>
      <span>Laadcurve</span>
      <span>Home Assistant MQTT</span>
      <span>Toyota bZ4X</span>
    </div>
  </div>
  <div class="foot">
    <div class="rule"></div>
    <strong>Gemaakt voor EV-rijders die verder kijken dan SOC en range.</strong><br>
    Zelf gehost in &eacute;&eacute;n container, met een versleutelde SharpCoreDB-database.<br>
    Onofficieel communityproject, niet verbonden aan Toyota Motor Corporation.
  </div>
</section>

<section class="toc-page">
  <h2>Inhoud</h2>
  {toc}
</section>

<main>
<div class="manual-meta">Versie {html.escape(version)} &middot; gegenereerd op {generated} &middot; bZ4X als voorbeeldprofiel</div>
{content}
</main>
</body>
</html>
"""

    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(document, encoding="utf-8")
    return body.toc_tokens


def print_pdf(browser: Path, html_path: Path, pdf_path: Path, workdir: Path) -> None:
    profile = workdir / "chrome-profile"
    profile.mkdir(parents=True, exist_ok=True)

    command = [
        str(browser),
        "--headless=new",
        "--disable-gpu",
        "--no-pdf-header-footer",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--disable-background-networking",
        f"--user-data-dir={profile}",
        f"--print-to-pdf={pdf_path}",
        html_path.as_uri(),
    ]

    result = subprocess.run(
        command,
        capture_output=True,
        text=True,
        errors="replace",
        timeout=240,
        check=False,
    )

    if not pdf_path.is_file():
        details = (result.stderr or result.stdout or "").strip().splitlines()[-8:]
        raise SystemExit("Chrome did not produce a PDF:\n" + "\n".join(details))


def stamp_footer(source_pdf: Path, output_pdf: Path, version: str, workdir: Path) -> int:
    reader = PdfReader(str(source_pdf))
    total = len(reader.pages)
    if total == 0:
        raise SystemExit("The generated PDF has no pages.")

    overlay_pdf = FPDF(format="A4")
    overlay_pdf.set_auto_page_break(auto=False)
    overlay_pdf.set_margins(0, 0, 0)

    for page_number in range(2, total + 1):
        overlay_pdf.add_page()
        overlay_pdf.set_draw_color(190, 199, 212)
        overlay_pdf.set_line_width(0.2)
        overlay_pdf.line(15, 284, 195, 284)

        overlay_pdf.set_font("Helvetica", "", 8)
        overlay_pdf.set_text_color(115, 127, 145)
        overlay_pdf.text(15, 289, f"{TITLE} | {SUBTITLE} | v{version}")

        right = f"Pagina {page_number} van {total}"
        overlay_pdf.text(195 - overlay_pdf.get_string_width(right), 289, right)

    overlay_path = workdir / "footer.pdf"
    overlay_pdf.output(str(overlay_path))
    overlay_reader = PdfReader(str(overlay_path))

    writer = PdfWriter()
    for index, page in enumerate(reader.pages):
        if index > 0:
            page.merge_page(overlay_reader.pages[index - 1])
        writer.add_page(page)

    writer.add_metadata(
        {
            "/Title": f"{TITLE} - {SUBTITLE}",
            "/Author": AUTHOR,
            "/Subject": "EV-first Toyota dashboard: installatie, energieanalyse, laadverlies, MQTT en beheer",
            "/Keywords": "Toyota, bZ4X, EV, laadverlies, kWh, Home Assistant, MQTT, Docker, SharpCoreDB",
            "/Creator": "scripts/build-manual.py",
        }
    )

    with output_pdf.open("wb") as handle:
        writer.write(handle)

    return total


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=DEFAULT_SOURCE)
    parser.add_argument("--css", type=Path, default=DEFAULT_CSS)
    parser.add_argument("--html", type=Path, default=DEFAULT_HTML)
    parser.add_argument("--output", type=Path, default=None)
    parser.add_argument("--browser", type=str, default=None)
    parser.add_argument("--no-stamp", action="store_true", help="Skip page numbers/footer")
    args = parser.parse_args()

    version = dashboard_version()
    output = args.output or (ROOT / "docs" / f"SharpToyotaDashboard-Manual-{version}.pdf")

    if not args.source.is_file():
        raise SystemExit(f"Manual source not found: {args.source}")
    if not args.css.is_file():
        raise SystemExit(f"Stylesheet not found: {args.css}")

    args.html.parent.mkdir(parents=True, exist_ok=True)
    output.parent.mkdir(parents=True, exist_ok=True)

    browser = find_browser(args.browser)

    with tempfile.TemporaryDirectory(prefix="sharp-manual-") as temporary:
        workdir = Path(temporary)
        raw_pdf = workdir / "manual-raw.pdf"

        page_map: dict[str, int] = {}
        tokens: list[dict] = []
        for _ in range(4):
            tokens = build_html(args.source, args.css, version, args.html, page_map)
            print_pdf(browser, args.html, raw_pdf, workdir)
            new_map = page_map_from_pdf(raw_pdf, collect_toc_entries(tokens), version)
            if new_map == page_map:
                break
            page_map = new_map

        if args.no_stamp:
            shutil.copyfile(raw_pdf, output)
            pages = len(PdfReader(str(output)).pages)
        else:
            pages = stamp_footer(raw_pdf, output, version, workdir)

    size_mb = output.stat().st_size / (1024 * 1024)
    print(f"Manual written: {output}")
    print(f"HTML preview:   {args.html}")
    print(f"Pages:          {pages}")
    print(f"Size:           {size_mb:.2f} MB")
    print(f"Browser:        {browser}")
    print(f"TOC entries:    {len(page_map)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

