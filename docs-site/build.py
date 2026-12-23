"""Builds the Ru documentation site.

The Markdown lives where the code lives (README, ``docs/``, a few package READMEs), so the site
is assembled from a staged copy that keeps the repository layout: every relative link between
the documents keeps working. A link that leaves the staged set, such as a link to source code,
is rewritten to the matching page on GitHub instead of breaking.

    python docs-site/build.py --out site          # stage, then build with MkDocs
    python docs-site/build.py --stage-only        # stage and write the config, no MkDocs

MkDocs and its theme are installed from ``docs-site/requirements.txt``; they are not part of the
project's Python tooling set.
"""

from __future__ import annotations

import argparse
import datetime
import gzip
import html
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.request
import xml.etree.ElementTree as ET
from pathlib import Path

import yaml

ROOT = Path(__file__).resolve().parents[1]
HERE = Path(__file__).resolve().parent
REPOSITORY = "https://github.com/OniAntou/Ru-Agent"
BRANCH = "dev"

# Documents the site publishes. Open plans and design drafts stay out: they are work in progress.
SINGLE_FILES = [
    "README.md",
    "CONTRIBUTING.md",
    "CONTEXT.md",
    "AGENTS.md",
    "backend-dotnet/RuAgent.Cli/README.md",
    "sdk/ru-agent/README.md",
    "tools/coding-benchmark/README.md",
]
DOC_TREES = ["docs"]
EXCLUDED_PREFIXES = ("docs/plans/", "docs/superpowers/", "docs/operations/fixtures/")
# Referenced by the documents but not Markdown: copied so images and data links resolve.
EXTRA_FILES = ["backend-dotnet/public-route-contract.json"]

THEME = HERE / "theme"
WEB_DIST = HERE / "web" / "dist"
# MkDocs drops README.md from a folder that also has index.md, and the cover is the index, so the
# root README is published as the "Overview" page under another name.
ALIASES = {"README.md": "overview.md"}
FONTS = (
    "https://fonts.googleapis.com/css2?family=Barlow+Condensed:wght@500;600;700;800"
    "&family=Atkinson+Hyperlegible:ital,wght@0,400;0,700;1,400"
    "&family=Inter:wght@400;500;600;700&family=JetBrains+Mono:wght@400;600&display=swap"
)
WORK_MARKER = ".ru-docs-work"
OUT_MARKER = ".ru-docs-out"
SEO_FILE = HERE / "seo.yml"

# Public search landing pages. Everything else stays crawlable and linkable but is noindex,follow:
# ADRs, contributor and operator references, and implementation chapters are for people already
# working on Ru, not for search results. Add a source path here only together with real metadata.
INDEXABLE_PAGES = frozenset({
    "README.md",
    "docs/README.md",
    "docs/privacy.md",
    "docs/architecture.md",
    "backend-dotnet/RuAgent.Cli/README.md",
    "sdk/ru-agent/README.md",
})
INDEXABLE_PREFIXES = ("docs/guide/", "docs/blog/")
NOINDEX_ROBOTS = "noindex, follow"
SEO_KEYS = frozenset({"seo_title", "seo_name", "description", "seo_schema"})
SITEMAP_NS = "http://www.sitemaps.org/schemas/sitemap/0.9"
HASHED_ASSET = re.compile(r"^assets/.*\.[0-9a-f]{8}\.min\.(?:css|js)$")
VERSIONED_FONT = re.compile(r"^(?:inter|jetbrains-mono)-latin-v\d+-wght\.woff2$")
TRACKING_ENV = {
    "google_site_verification": ("RU_GOOGLE_SITE_VERIFICATION", r"[A-Za-z0-9_-]{8,128}"),
    "bing_site_verification": ("RU_BING_SITE_VERIFICATION", r"[A-Za-z0-9_-]{8,128}"),
    "cloudflare_analytics_token": ("RU_CF_ANALYTICS_TOKEN", r"[A-Za-z0-9_-]{16,128}"),
}

LINK = re.compile(r"(?<!\!)\]\(([^)\s]+?)(\s+\"[^\"]*\")?\)")
IMAGE = re.compile(r"\!\[[^\]]*\]\(([^)\s]+?)\)")


def collect() -> list[Path]:
    files: list[Path] = []
    for name in SINGLE_FILES + EXTRA_FILES:
        path = ROOT / name
        if path.is_file():
            files.append(path)
    for tree in DOC_TREES:
        for path in sorted((ROOT / tree).rglob("*")):
            relative = path.relative_to(ROOT).as_posix()
            if path.is_file() and not relative.startswith(EXCLUDED_PREFIXES):
                files.append(path)
    return files


def github_url(relative: str, is_directory: bool) -> str:
    kind = "tree" if is_directory else "blob"
    return f"{REPOSITORY}/{kind}/{BRANCH}/{relative}"


def rewrite_links(text: str, source: Path, staged: set[str], report: dict[str, int]) -> str:
    def fix(target: str) -> str:
        if re.match(r"^[a-z][a-z0-9+.-]*:", target, flags=re.IGNORECASE) or target.startswith(("#", "/")):
            return target
        path_part, hash_sep, fragment = target.partition("#")
        if not path_part:
            return target
        resolved = (source.parent / path_part).resolve()
        try:
            relative = resolved.relative_to(ROOT).as_posix()
        except ValueError:
            report["outside"] += 1
            return target
        if relative in ALIASES:
            start = source.parent.relative_to(ROOT).as_posix() or "."
            moved = os.path.relpath(ALIASES[relative], start=start).replace("\\", "/")
            return moved + (hash_sep + fragment if fragment else "")
        if relative in staged or relative == "download.md":  # download.md is generated, not in the repository
            return target
        if resolved.exists():
            report["to_github"] += 1
            return github_url(relative, resolved.is_dir()) + (hash_sep + fragment if fragment else "")
        report["missing"] += 1
        return target

    def link(match: re.Match[str]) -> str:
        return "](" + fix(match.group(1)) + (match.group(2) or "") + ")"

    return LINK.sub(link, text)


ALERT = re.compile(r"^> \[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$")
ALERT_KINDS = {
    "NOTE": ("note", "Note"),
    "TIP": ("tip", "Tip"),
    "IMPORTANT": ("caution", "Caution"),
    "WARNING": ("warning", "Warning"),
    "CAUTION": ("danger", "Danger"),
}


def convert_alerts(text: str) -> str:
    """GitHub alert blockquotes (> [!WARNING]) become MkDocs admonitions, which the site styles as plates."""
    lines = text.split("\n")
    out: list[str] = []
    index = 0
    while index < len(lines):
        match = ALERT.match(lines[index])
        if not match:
            out.append(lines[index])
            index += 1
            continue
        kind, title = ALERT_KINDS[match.group(1)]
        out.append(f'!!! {kind} "{title}"')
        index += 1
        while index < len(lines) and lines[index].startswith(">"):
            body = lines[index][1:]
            body = body[1:] if body.startswith(" ") else body
            out.append(("    " + body) if body.strip() else "")
            index += 1
    return "\n".join(out)


def prepare_work_directory(work: Path) -> Path:
    work = work.resolve()
    destination = (work / "docs").resolve()
    source_docs = (ROOT / "docs").resolve()
    repository = ROOT.resolve()
    script_directory = HERE.resolve()

    if work in (repository, script_directory) or work in repository.parents or work in script_directory.parents:
        raise ValueError("--work must name a dedicated scratch work directory, not the repository or its parent")
    if destination == source_docs or source_docs in destination.parents:
        raise ValueError("--work would replace the source documentation tree")

    marker = work / WORK_MARKER
    if destination.exists() and work != (script_directory / ".build").resolve() and not marker.is_file():
        raise ValueError(f"work directory {work} does not own {destination}; choose a new --work directory")

    work.mkdir(parents=True, exist_ok=True)
    marker.write_text("ru-docs-site\n", encoding="utf-8")
    return destination


def prepare_output_directory(out: Path) -> Path:
    """Refuse an output directory the builder does not own before MkDocs can clean it.

    MkDocs deletes every non-hidden entry of its ``site_dir`` on a non-dirty build, so an
    ``--out`` that points at an existing directory by mistake (``--out docs``) would lose its
    contents. Ownership is recorded in ``OUT_MARKER``; the default gitignored ``site`` is
    adopted as-is so an ordinary rebuild keeps working.
    """
    out = out.resolve()
    repository = ROOT.resolve()
    source_docs = (ROOT / "docs").resolve()
    script_directory = HERE.resolve()
    default_site = (repository / "site").resolve()

    if out in repository.parents:
        raise ValueError(
            "--out must not name a parent of the repository; MkDocs deletes the contents of its site directory"
        )
    if out == repository:
        raise ValueError("--out must name a dedicated site directory, not the repository root")
    if out == source_docs or source_docs in out.parents:
        raise ValueError("--out must not be the source documentation tree or a directory inside it")
    if out == script_directory or script_directory in out.parents:
        raise ValueError("--out must be outside docs-site/, the builder never cleans its own tree")
    if out.exists() and not out.is_dir():
        raise ValueError(f"--out {out} exists and is not a directory; choose a site directory")

    marker = out / OUT_MARKER
    if out.is_dir() and any(out.iterdir()) and out != default_site and not marker.is_file():
        raise ValueError(
            f"--out {out} is a non-empty directory this builder does not own; MkDocs deletes every "
            f"non-hidden entry in it. Choose a new or empty directory, or add {OUT_MARKER} to the "
            "directory after clearing its existing contents"
        )

    out.mkdir(parents=True, exist_ok=True)
    marker.write_text("ru-docs-site\n", encoding="utf-8")
    return out


def stage(destination: Path) -> dict[str, int]:
    if destination.exists():
        shutil.rmtree(destination)
    files = collect()
    seo = load_seo_pages()
    applied: set[str] = set()
    staged = {path.relative_to(ROOT).as_posix() for path in files}
    report = {"files": len(files), "to_github": 0, "missing": 0, "outside": 0}
    for path in files:
        relative = path.relative_to(ROOT)
        source_name = relative.as_posix()
        target = destination / ALIASES.get(source_name, source_name)
        target.parent.mkdir(parents=True, exist_ok=True)
        if path.suffix.lower() == ".md":
            text = path.read_text(encoding="utf-8")
            # GitHub renders Markdown inside a centred <div>; Python-Markdown needs the opt-in.
            text = text.replace('<div align="center">', '<div align="center" markdown="1">')
            # The site has its own download page; point release links there instead of at GitHub.
            to_download = os.path.relpath("download.md", start=path.relative_to(ROOT).parent.as_posix() or ".")
            text = text.replace(f"]({REPOSITORY}/releases)", "](" + to_download.replace("\\", "/") + ")")
            text = convert_alerts(text)
            if source_name in seo:
                applied.add(source_name)
            target.write_text(
                with_metadata(rewrite_links(text, path, staged, report), source_name, seo),
                encoding="utf-8",
                newline="\n",
            )
        else:
            shutil.copy2(path, target)
    unused = sorted(set(seo) - applied)
    if unused:
        raise ValueError("docs-site/seo.yml names pages that are not staged: " + ", ".join(unused))
    manual = destination / "_manual"
    shutil.copytree(THEME / "assets", manual)
    shutil.copy2(ROOT / "docs" / "assets" / "wordmark-clean.svg", manual / "wordmark.svg")
    # The tab icon is the desktop app's own icon, so the site and the app share one mark.
    shutil.copy2(ROOT / "gui-winui3" / "Assets" / "AppIcon.ico", manual / "favicon.ico")
    # The cover's interactive parts (docs-site/web, built with `npm run build`); the site works without them.
    if (WEB_DIST / "cover.js").is_file():
        shutil.copytree(WEB_DIST, manual / "cover")
    return report


def revision() -> tuple[str, str]:
    try:
        short = subprocess.run(
            ["git", "rev-parse", "--short", "HEAD"], cwd=ROOT, capture_output=True, text=True, check=True
        ).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        short = "local"
    return short, datetime.datetime.now(datetime.UTC).strftime("%Y-%m-%d")


def page_url(relative: str) -> str:
    """The directory-style URL MkDocs gives a staged page, relative to the site root."""
    if relative.endswith("/README.md"):
        return relative[: -len("README.md")]
    return relative[: -len(".md")] + "/"


def contents_html(nav: list) -> str:
    chapters = []
    number = 0
    for entry in nav:
        (title, value), = entry.items()
        if not isinstance(value, list):
            continue
        number += 1
        rows = []
        for index, child in enumerate(value, start=1):
            (page_title, page_path), = child.items()
            rows.append(
                f'<li><a href="{html.escape(page_url(page_path))}"><span class="contents__title">{html.escape(page_title)}'
                f'</span><span class="contents__leader"></span><span class="contents__num">{number}-{index}</span></a></li>'
            )
        wide = " contents__chapter--wide" if len(value) > 8 else ""
        chapters.append(
            '<section class="contents__chapter{wide}"><h3><span>CH {n}</span>{title}</h3><ol>{rows}</ol></section>'.format(
                wide=wide, n=number, title=html.escape(title), rows="".join(rows)
            )
        )
    return '<div class="contents">' + "".join(chapters) + "</div>"


def write_cover(staged_root: Path, nav: list) -> None:
    short, today = revision()
    text = (HERE / "home.md").read_text(encoding="utf-8")
    text = text.replace("{{REV}}", short).replace("{{DATE}}", today).replace("{{CONTENTS}}", contents_html(nav))
    (staged_root / "index.md").write_text(text, encoding="utf-8", newline="\n")


def title_of(path: Path) -> str:
    for line in path.read_text(encoding="utf-8").splitlines():
        if line.startswith("# "):
            return line[2:].strip()
    return path.stem


def adr_navigation(staged_root: Path) -> list[dict[str, str]]:
    entries = []
    for path in sorted((staged_root / "docs" / "adr").glob("*.md")):
        entries.append({title_of(path): path.relative_to(staged_root).as_posix()})
    return entries


def blog_navigation(staged_root: Path) -> list[dict[str, str]]:
    """The blog index, then every post under ``docs/blog``, newest first by its ``date`` front matter."""
    folder = staged_root / "docs" / "blog"
    posts = []
    for path in sorted(folder.glob("*.md")):
        if path.name == "README.md":
            continue
        text = path.read_text(encoding="utf-8")
        match = re.search(r"^date:\s*(\d{4}-\d{2}-\d{2})\s*$", text, flags=re.MULTILINE)
        if not match or not re.search(r"^description:\s*\S", text, flags=re.MULTILINE):
            raise ValueError(f"blog post {path.name} needs 'date: YYYY-MM-DD' and 'description:' front matter")
        posts.append((match.group(1), path))
    posts.sort(key=lambda post: post[0], reverse=True)
    entries = [{title_of(path): path.relative_to(staged_root).as_posix()} for _date, path in posts]
    index = folder / "README.md"
    if index.is_file():
        entries.insert(0, {"All posts": index.relative_to(staged_root).as_posix()})
    return entries


def navigation(staged_root: Path) -> list:
    def page(title: str, relative: str):
        return {title: relative} if (staged_root / relative).exists() else None

    sections = [
        ("Get started", [
            page("Install Ru", "docs/guide/install.md"),
            page("First task", "docs/guide/first-task.md"),
        ]),
        ("Use Ru", [
            page("Permissions and approvals", "docs/guide/permissions.md"),
            page("Using the terminal UI", "docs/guide/terminal-ui.md"),
            page("Teach Ru your project", "docs/guide/teach-ru.md"),
            page("Subagents", "docs/guide/subagents.md"),
            page("Troubleshooting", "docs/guide/troubleshooting.md"),
        ]),
        ("Reference", [
            page("Agent tools and policy", "docs/operations/agent-tools.md"),
            page("Terminal UI reference", "backend-dotnet/RuAgent.Cli/README.md"),
            page("Subagents in depth", "docs/operations/subagents.md"),
            page("Providers and models", "docs/operations/provider-catalog.md"),
            page("Runtime behavior", "docs/operations/runtime-behavior.md"),
            page("Long runs and ceilings", "docs/operations/long-runs.md"),
            page("Agent performance", "docs/operations/agent-performance.md"),
            page("Installing and updating", "docs/operations/distribution-and-updates.md"),
            page("stdio RPC bridge", "docs/operations/rpc.md"),
            page("TypeScript SDK", "sdk/ru-agent/README.md"),
            page("Driving Ru without a provider", "docs/operations/scripted-model.md"),
            page("TUI known limitations", "docs/operations/tui-known-limitations.md"),
        ]),
        ("How it works", [
            page("Architecture", "docs/architecture.md"),
            page("Host implementation", "docs/architecture/host.md"),
            page("Harness implementation", "docs/architecture/harness.md"),
            page("Context management", "docs/architecture/context-management.md"),
            page("Broker implementation", "docs/architecture/broker.md"),
            page("GUI implementation", "docs/architecture/gui.md"),
            page("TUI implementation", "docs/architecture/tui.md"),
            page("Provider implementation", "docs/architecture/providers.md"),
            page("Domain language", "CONTEXT.md"),
            page("Public route contract", "docs/aspnetcore-route-matrix.md"),
            page("Shared workspace coordination", "docs/operations/shared-workspace-coordination.md"),
            page("Logging and diagnostics", "docs/operations/logging.md"),
        ]),
        ("Quality", [
            page("Coding benchmark", "tools/coding-benchmark/README.md"),
            page("Current verification", "docs/operations/verification.md"),
        ]),
        ("Contributing", [
            page("Contributing", "CONTRIBUTING.md"),
            page("Agent guidance", "AGENTS.md"),
            page("Python runtime boundary", "docs/operations/python-runtime-boundary.md"),
        ]),
    ]
    # The overview is a plain page above the numbered chapters.
    nav: list = [{"Overview": "overview.md"}, {"Download": "download.md"}]
    for title, pages in sections:
        entries = [entry for entry in pages if entry]
        if entries:
            nav.append({title: entries})
    # Last, so that adding the blog leaves the manual's chapter numbers as they were.
    posts = blog_navigation(staged_root)
    if posts:
        nav.append({"Blog": posts})
    return nav


def tracking_settings() -> dict[str, str]:
    """Public verification and analytics ids from the deploy environment; empty when not configured."""
    settings: dict[str, str] = {}
    for key, (env_name, pattern) in TRACKING_ENV.items():
        value = os.environ.get(env_name, "").strip()
        if value and not re.fullmatch(pattern, value):
            raise ValueError(f"{env_name} has an unexpected format")
        settings[key] = value
    return settings


def write_config(staged_root: Path, config_path: Path, nav: list, release: dict | None = None) -> None:
    base = yaml.safe_load((HERE / "mkdocs.yml").read_text(encoding="utf-8"))
    base["docs_dir"] = str(staged_root)
    base["nav"] = nav
    base["theme"]["custom_dir"] = str(THEME / "overrides")
    base["theme"]["logo"] = "_manual/wordmark.svg"
    base["theme"]["favicon"] = "_manual/favicon.ico"
    base["extra_css"] = [FONTS, "_manual/manual.css"]
    base["extra_javascript"] = ["_manual/manual.js"]
    base["site_url"] = SITE_ORIGIN
    client, slot = adsense_settings()
    base["extra"] = {
        "cover_bundle": (WEB_DIST / "cover.js").is_file(),
        "adsense_client": client,
        "adsense_slot": slot,
        "software_version": release["tag"] if release else "",
        **tracking_settings(),
    }
    config_path.write_text(yaml.safe_dump(base, sort_keys=False, allow_unicode=True), encoding="utf-8")


FRONT_MATTER = re.compile(r"\A---\r?\n.*?\r?\n---\r?\n", re.DOTALL)
MD_NOISE = [
    (re.compile(r"!\[[^\]]*\]\([^)]*\)"), ""),
    (re.compile(r"\[([^\]]+)\]\([^)]*\)"), r"\1"),
    (re.compile(r"[`*_]"), ""),
    (re.compile(r"<[^>]+>"), ""),
]
def site_origin() -> str:
    """The public root URL: ``RU_SITE_URL`` for a deploy to another host, otherwise mkdocs.yml's ``site_url``."""
    configured = os.environ.get("RU_SITE_URL", "").strip()
    if not configured:
        match = re.search(r"^site_url:\s*(\S+)", (HERE / "mkdocs.yml").read_text(encoding="utf-8"), flags=re.MULTILINE)
        if not match:
            raise ValueError("docs-site/mkdocs.yml needs a site_url")
        configured = match.group(1)
    return configured.rstrip("/") + "/"


SITE_ORIGIN = site_origin()


def adsense_settings() -> tuple[str, str]:
    """(publisher id, ad unit id) for blog ads; both empty unless the deploy opts in through the environment."""
    client = os.environ.get("RU_ADSENSE_CLIENT", "").strip()
    slot = os.environ.get("RU_ADSENSE_SLOT", "").strip()
    if client and not re.fullmatch(r"ca-pub-\d{16}", client):
        raise ValueError("RU_ADSENSE_CLIENT must look like ca-pub-0000000000000000")
    if slot and not re.fullmatch(r"\d+", slot):
        raise ValueError("RU_ADSENSE_SLOT must be the numeric ad unit id")
    return client, slot if client else ""


def describe(text: str, limit: int = 160) -> str:
    """First prose paragraph after the title, flattened to plain text and cut at a word boundary."""
    body = FRONT_MATTER.sub("", text, count=1)
    title = re.search(r"^# .+$", body, flags=re.MULTILINE)
    if title:
        body = body[title.end():]
    paragraph: list[str] = []
    in_fence = False
    for line in body.splitlines():
        stripped = line.strip()
        if stripped.startswith("```"):
            in_fence = not in_fence
            continue
        if in_fence:
            continue
        if not stripped:
            if paragraph:
                break
            continue
        if not paragraph and (stripped.startswith(("#", ">", "|", "- ", "* ", "!!!", "<", "[!", "1.")) or line.startswith("    ")):
            continue
        paragraph.append(stripped)
    flat = " ".join(paragraph)
    for pattern, replacement in MD_NOISE:
        flat = pattern.sub(replacement, flat)
    flat = re.sub(r"\s+", " ", flat).strip()
    if len(flat) > limit:
        flat = flat[: limit - 1].rsplit(" ", 1)[0].rstrip(",;:.") + "\u2026"
    return flat


def is_indexable(relative: str) -> bool:
    """Whether a source document is a public search landing page (see INDEXABLE_PAGES)."""
    if not relative.endswith(".md"):
        return False
    return relative in INDEXABLE_PAGES or relative.startswith(INDEXABLE_PREFIXES)


def load_seo_pages() -> dict[str, dict[str, str]]:
    """Search overrides from docs-site/seo.yml, keyed by repository-relative source path."""
    document = yaml.safe_load(SEO_FILE.read_text(encoding="utf-8"))
    if not isinstance(document, dict) or not document:
        raise ValueError("docs-site/seo.yml must map source paths to metadata")
    pages: dict[str, dict[str, str]] = {}
    for relative, values in document.items():
        if not isinstance(relative, str) or not isinstance(values, dict):
            raise ValueError("docs-site/seo.yml must map source paths to metadata mappings")
        unknown = set(values) - SEO_KEYS
        if unknown:
            raise ValueError(f"docs-site/seo.yml: {relative} has unsupported keys {sorted(unknown)}")
        cleaned: dict[str, str] = {}
        for key, value in values.items():
            if not isinstance(value, str) or not value.strip():
                raise ValueError(f"docs-site/seo.yml: {relative}.{key} must be a non-empty string")
            cleaned[key] = value.strip()
        pages[relative] = cleaned
    return pages


def iso_date(value: object, relative: str, key: str) -> str:
    """Normalise a YAML date or ISO string for JSON-LD and Open Graph."""
    if isinstance(value, datetime.datetime):
        value = value.date()
    if isinstance(value, datetime.date):
        return value.isoformat()
    if isinstance(value, str) and re.fullmatch(r"\d{4}-\d{2}-\d{2}", value):
        return value
    raise ValueError(f"{relative}: '{key}' must be a YYYY-MM-DD date")


def with_metadata(text: str, relative: str, seo: dict[str, dict[str, str]]) -> str:
    """Merge search metadata into the staged copy's front matter; the repository source stays untouched."""
    match = FRONT_MATTER.match(text)
    meta: dict = {}
    if match:
        front_matter = match.group(0).splitlines()[1:-1]
        loaded = yaml.safe_load("\n".join(front_matter))
        if loaded is not None and not isinstance(loaded, dict):
            raise ValueError(f"{relative}: front matter must be a mapping")
        meta.update(loaded or {})
        body = text[match.end():]
    else:
        body = text
        summary = describe(text)
        if summary:
            meta["description"] = summary
    meta.update(seo.get(relative, {}))
    if is_indexable(relative):
        if not meta.get("seo_title") or not meta.get("description"):
            raise ValueError(f"{relative}: an indexable page needs seo_title and description")
        blog_post = relative.startswith("docs/blog/") and relative != "docs/blog/README.md"
        if blog_post:
            if not meta.get("date"):
                raise ValueError(f"{relative}: a blog post needs a date for structured data")
            published = iso_date(meta["date"], relative, "date")
            modified = iso_date(meta.get("updated", published), relative, "updated")
            meta["seo_date_published"] = published
            meta["seo_date_modified"] = modified
        meta.setdefault("seo_schema", "BlogPosting" if blog_post else "TechArticle")
    else:
        meta["seo_robots"] = NOINDEX_ROBOTS
    dumped = yaml.safe_dump(meta, sort_keys=False, allow_unicode=True, width=10000).strip()
    return f"---\n{dumped}\n---\n\n{body.lstrip(chr(10))}"


def strip_front_matter(text: str) -> str:
    return FRONT_MATTER.sub("", text, count=1).lstrip("\n")


def flatten_nav(nav: list) -> list[tuple[str, str, str]]:
    """(section, title, staged path) for every page in navigation order."""
    pages = []
    for entry in nav:
        (title, value), = entry.items()
        if isinstance(value, list):
            for child in value:
                (page_title, page_path), = child.items()
                pages.append((title, page_title, page_path))
        else:
            pages.append(("", title, value))
    return pages


def write_agent_files(staged_root: Path, out: Path, nav: list) -> int:
    """Publish what agents and crawlers read: Markdown mirrors, llms.txt, llms-full.txt, robots.txt."""
    pages = flatten_nav(nav)
    index_lines = [
        "# Ru Agent",
        "",
        "> Local-first coding agent for Windows: a native desktop app and a terminal UI that read your project, "
        "edit files and run your checks. Bring your own model provider and API keys; no Ru account.",
        "",
        "Every page below is also served as plain Markdown at the same URL with `index.md` instead of the HTML "
        "page. `llms-full.txt` concatenates all of them. Machine-readable contract: "
        f"[public route contract]({SITE_ORIGIN}backend-dotnet/public-route-contract.json).",
        "",
        f"- [Source repository]({REPOSITORY})",
        f"- [Releases (Windows x64 preview)]({REPOSITORY}/releases)",
    ]
    full: list[str] = ["# Ru Agent documentation (full text)\n"]
    section = None
    for group, title, relative in pages:
        source = staged_root / relative
        if not source.is_file():
            continue
        url = page_url(relative)
        raw = source.read_text(encoding="utf-8")
        match = re.search(r"^description:\s*(.+)$", raw, flags=re.MULTILINE)
        summary = yaml.safe_load(match.group(1)) if match else describe(raw)
        if group != section:
            section = group
            index_lines += ["", f"## {group or 'Docs'}", ""]
        entry = f"- [{title}]({SITE_ORIGIN}{url}index.md)"
        index_lines.append(entry + (f": {summary}" if summary else ""))
        mirror = out / url / "index.md"
        mirror.parent.mkdir(parents=True, exist_ok=True)
        body = strip_front_matter(raw)
        mirror.write_text(body, encoding="utf-8", newline="\n")
        full.append(f"\n\n---\n\nSource: {SITE_ORIGIN}{url}\n\n{body}")
    (out / "llms.txt").write_text("\n".join(index_lines) + "\n", encoding="utf-8", newline="\n")
    (out / "llms-full.txt").write_text("".join(full), encoding="utf-8", newline="\n")
    # Crawlers read robots.txt only at the host root; on a custom domain this file serves there.
    (out / "robots.txt").write_text(
        f"User-agent: *\nAllow: /\n\nSitemap: {SITE_ORIGIN}sitemap.xml\n", encoding="utf-8", newline="\n"
    )
    client, _slot = adsense_settings()
    if client:
        # f08c47fec0942fa0 is Google's published certification authority id, the same for every publisher.
        (out / "ads.txt").write_text(
            f"google.com, {client.removeprefix('ca-')}, DIRECT, f08c47fec0942fa0\n", encoding="utf-8", newline="\n"
        )
    return len(pages)


def redirect_page(target: str, script: str) -> str:
    link = html.escape(target)
    return (
        '<!DOCTYPE html>\n<html lang="en">\n<meta charset="utf-8">\n<title>Ru Agent has moved</title>\n'
        f'<link rel="canonical" href="{link}">\n<script>{script}</script>\n'
        f'<meta http-equiv="refresh" content="0; url={link}">\n'
        f'<p>This page has moved to <a href="{link}">{link}</a>.</p>\n</html>\n'
    )


def write_redirects(site: Path, out: Path) -> int:
    """A page at the path of every built page that sends the browser to the same page under ``SITE_ORIGIN``.

    For a host that has been left behind and can only serve static files, such as GitHub Pages.
    """
    out.mkdir(parents=True)
    count = 0
    for page in sorted(site.rglob("*.html")):
        relative = page.relative_to(site).as_posix()
        if relative == "404.html":
            continue
        path = relative[: -len("index.html")] if relative.split("/")[-1] == "index.html" else relative
        target = SITE_ORIGIN + path
        stub = out / relative
        stub.parent.mkdir(parents=True, exist_ok=True)
        script = f"location.replace({json.dumps(target)} + location.search + location.hash)"
        stub.write_text(redirect_page(target, script), encoding="utf-8", newline="\n")
        count += 1
    # Served for any other path. The first segment of a project site's path is the repository name.
    repository = json.dumps("/" + REPOSITORY.rsplit("/", 1)[-1])
    script = (
        f"var p = location.pathname, r = {repository}; "
        "if (p === r || p.indexOf(r + '/') === 0) p = p.slice(r.length); "
        f"location.replace({json.dumps(SITE_ORIGIN)} + p.replace(/^\\/+/, '') + location.search + location.hash)"
    )
    (out / "404.html").write_text(redirect_page(SITE_ORIGIN, script), encoding="utf-8", newline="\n")
    return count


API_LATEST = "https://api.github.com/repos/OniAntou/Ru-Agent/releases?per_page=1"
INSTALL_COMMAND = (
    "powershell -NoProfile -ExecutionPolicy Bypass -Command \"& ([scriptblock]::Create((irm "
    "'https://raw.githubusercontent.com/OniAntou/Ru-Agent/dev/scripts/install.ps1'))) -Channel Preview\""
)


def fetch(url: str, token: str | None = None) -> bytes:
    request = urllib.request.Request(url, headers={"User-Agent": "ru-docs-build", "Accept": "application/vnd.github+json"})
    if token:
        request.add_header("Authorization", f"Bearer {token}")
    with urllib.request.urlopen(request, timeout=20) as response:
        return response.read()


def latest_release() -> dict | None:
    """The newest published release (Preview included) with its SHA-256 sums, or None when GitHub is unreachable."""
    try:
        release = json.loads(fetch(API_LATEST, os.environ.get("GITHUB_TOKEN")))[0]
        assets = {asset["name"]: asset for asset in release["assets"]}
        sums: dict[str, str] = {}
        if "SHA256SUMS.txt" in assets:
            for line in fetch(assets["SHA256SUMS.txt"]["browser_download_url"]).decode("utf-8").splitlines():
                parts = line.split()
                if len(parts) == 2:
                    sums[parts[1].lstrip("*")] = parts[0]
        return {"tag": release["tag_name"], "date": release["published_at"][:10], "url": release["html_url"],
                "prerelease": release["prerelease"], "assets": assets, "sums": sums}
    except (OSError, ValueError, KeyError, IndexError) as error:
        print(f"warning: release metadata unavailable ({error}); the download page links to the Releases page")
        return None


def megabytes(size: int) -> str:
    return f"{size / 1_048_576:.0f} MB"


def write_download(staged_root: Path) -> dict | None:
    release = latest_release()
    head = (
        "---\ntitle: Download Ru Agent for Windows\n"
        "seo_title: Download Ru Agent for Windows — Desktop App & Terminal UI\n"
        "seo_schema: WebPage\n"
        'description: "Download Ru Agent for Windows x64: the native desktop app or terminal UI, with SHA-256 checksums and a one-line CLI installer."\n'
        "---\n\n# Download Ru Agent for Windows\n\n"
    )
    notice = (
        '!!! warning "Preview, unsigned installers"\n'
        "    Ru is a Preview and the installers are unsigned, so Windows SmartScreen may warn before you run one. "
        "Check the SHA-256 below if you want to verify the file.\n\n"
    )
    if release is None:
        body = f"Releases are published on [GitHub]({REPOSITORY}/releases).\n\n"
    else:
        def card(title: str, prefix: str, blurb: str) -> str:
            setup = next((a for n, a in release["assets"].items() if n.startswith(prefix) and n.endswith("-Setup.exe")), None)
            zipped = next((a for n, a in release["assets"].items() if n.startswith(prefix) and n.endswith(".zip")), None)
            if not setup:
                return ""
            out = f"## {title}\n\n{blurb}\n\n"
            out += (f'<a class="md-button md-button--primary" href="{setup["browser_download_url"]}">'
                    f'Download installer ({megabytes(setup["size"])})</a>\n\n')
            if zipped:
                out += f'Portable: [{zipped["name"]}]({zipped["browser_download_url"]}) ({megabytes(zipped["size"])})\n\n'
            return out

        label = release["tag"] + (" (Preview)" if release["prerelease"] else "")
        body = f"Latest: **{label}**, released {release['date']}. [Release notes]({release['url']})\n\n{notice}"
        body += card("Desktop app", "Ru-Desktop-",
                     "Per-user installer with its own backend. No .NET install needed; Windows 10 (build 17763) or newer, x64.")
        body += card("Terminal UI", "Ru-CLI-", "The full-screen terminal UI, started with `ru`.")
        body += (
            "### Or install the terminal UI with one command\n\n"
            "Run it in Command Prompt. It downloads the release, checks its SHA-256 digest and adds `ru` to your `PATH`.\n\n"
            f"```cmd\n{INSTALL_COMMAND}\n```\n\n"
        )
        if release["sums"]:
            rows = "".join(f"| `{name}` | `{digest}` |\n" for name, digest in sorted(release["sums"].items()))
            body += "## Verify the download\n\n| File | SHA-256 |\n|---|---|\n" + rows + "\n"
            body += "```powershell\nGet-FileHash .\\Ru-Desktop-*-Setup.exe -Algorithm SHA256\n```\n\n"
    if release is None:
        body += notice
    body += "Setup steps and first run: [Install Ru](docs/guide/install.md). Older versions: " \
            f"[all releases on GitHub]({REPOSITORY}/releases).\n"
    (staged_root / "download.md").write_text(head + body, encoding="utf-8", newline="\n")
    return release


def write_sitemap(out: Path) -> int:
    """Drop noindex pages from MkDocs' sitemap and refresh the gzipped copy next to it."""
    sitemap = out / "sitemap.xml"
    if not sitemap.is_file():
        raise FileNotFoundError(f"MkDocs did not write {sitemap}")
    ET.register_namespace("", SITEMAP_NS)
    tree = ET.parse(sitemap)
    root = tree.getroot()
    entries = root.findall(f"{{{SITEMAP_NS}}}url")
    kept = 0
    for entry in entries:
        loc = (entry.findtext(f"{{{SITEMAP_NS}}}loc") or "").strip()
        if not loc.startswith(SITE_ORIGIN):
            raise ValueError(f"sitemap entry is not under {SITE_ORIGIN}: {loc}")
        relative = loc[len(SITE_ORIGIN):]
        page = out / relative / "index.html" if relative == "" or relative.endswith("/") else out / relative
        if not page.is_file():
            raise FileNotFoundError(f"sitemap entry has no built page: {loc}")
        page_html = page.read_text(encoding="utf-8")
        if re.search(r'<meta\s+name="robots"\s+content="[^"]*\bnoindex\b', page_html):
            root.remove(entry)
        else:
            kept += 1
    ET.indent(root, space="    ")
    tree.write(sitemap, encoding="utf-8", xml_declaration=True)
    (out / "sitemap.xml.gz").write_bytes(gzip.compress(sitemap.read_bytes(), mtime=0))
    return kept


def write_host_headers(out: Path) -> int:
    """Cache content-hashed Material assets and versioned self-hosted fonts for a year; the rest revalidates."""
    hashed = sorted(
        path.relative_to(out).as_posix()
        for path in (out / "assets").rglob("*")
        if path.is_file() and HASHED_ASSET.match(path.relative_to(out).as_posix())
    )
    # The cover's woff2 files carry their upstream font version in the name (v21, v24). A font
    # upgrade renames the file, so a year-long immutable cache cannot serve stale bytes.
    fonts = sorted(
        path.relative_to(out).as_posix()
        for path in (out / "_manual" / "fonts").glob("*.woff2")
        if VERSIONED_FONT.match(path.name)
    )
    policy = [*hashed, *fonts]
    if not policy:
        return 0
    lines: list[str] = []
    for relative in policy:
        lines += [f"/{relative}", "  Cache-Control: public, max-age=31536000, immutable", ""]
    (out / "_headers").write_text("\n".join(lines), encoding="utf-8", newline="\n")
    return len(policy)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", default="site", help="directory MkDocs writes the finished site to")
    parser.add_argument("--work", default=str(HERE / ".build"), help="scratch directory for the staged copy")
    parser.add_argument("--redirect-out", help="also write redirects to SITE_ORIGIN for every page into this new directory")
    parser.add_argument("--stage-only", action="store_true", help="stage the documents and write the config only")
    args = parser.parse_args(argv)

    # Check the output directory first: MkDocs deletes non-hidden entries, so a mistaken --out must
    # fail before staging work starts. --stage-only never builds a site and never validates --out.
    out: Path | None = None if args.stage_only else prepare_output_directory(Path(args.out))
    work = Path(args.work).resolve()
    staged_root = prepare_work_directory(work)
    report = stage(staged_root)
    release = write_download(staged_root)
    nav = navigation(staged_root)
    write_cover(staged_root, nav)
    config_path = work / "mkdocs.yml"
    write_config(staged_root, config_path, nav, release)
    print(
        f"staged {report['files']} files; {report['to_github']} links point at GitHub, "
        f"{report['missing']} links target a missing file, {report['outside']} leave the repository"
    )
    if args.stage_only:
        return 0
    assert out is not None  # --stage-only returned above
    result = subprocess.run(
        [sys.executable, "-m", "mkdocs", "build", "--config-file", str(config_path), "--site-dir", str(out)],
        check=False,
    )
    if result.returncode != 0:
        return result.returncode
    count = write_agent_files(staged_root, out, nav + [{"Decisions": adr_navigation(staged_root)}])
    indexed = write_sitemap(out)
    cached = write_host_headers(out)
    print(f"wrote llms.txt, llms-full.txt, robots.txt and {count} Markdown mirrors; "
          f"sitemap.xml lists {indexed} indexable URLs; _headers caches {cached} hashed assets")
    if args.redirect_out:
        print(f"wrote {write_redirects(out, Path(args.redirect_out))} redirect pages")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
