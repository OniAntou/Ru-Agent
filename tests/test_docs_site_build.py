from __future__ import annotations

import datetime
import gzip
import importlib.util
import sys
import types
from pathlib import Path
from unittest.mock import patch

import pytest

ROOT = Path(__file__).resolve().parents[1]
BUILD_PATH = ROOT / "docs-site" / "build.py"


def _load_build():
    spec = importlib.util.spec_from_file_location("ru_docs_site_build", BUILD_PATH)
    assert spec is not None and spec.loader is not None
    module = importlib.util.module_from_spec(spec)
    with patch.dict(sys.modules, {"yaml": types.ModuleType("yaml")}):
        spec.loader.exec_module(module)
    return module


def test_main_refuses_repository_root_as_work_directory(monkeypatch):
    build = _load_build()
    monkeypatch.setattr(
        build,
        "stage",
        lambda _destination: pytest.fail("stage must not run for a dangerous work directory"),
    )

    with pytest.raises(ValueError, match="work directory"):
        build.main(["--work", str(ROOT), "--stage-only"])


def test_prepare_refuses_an_existing_unowned_destination(tmp_path):
    build = _load_build()
    work = tmp_path / "work"
    destination = work / "docs"
    destination.mkdir(parents=True)
    sentinel = destination / "keep.txt"
    sentinel.write_text("do not delete", encoding="utf-8")

    with pytest.raises(ValueError, match="does not own"):
        build.prepare_work_directory(work)

    assert sentinel.read_text(encoding="utf-8") == "do not delete"


def test_prepare_accepts_an_owned_destination_and_marks_it(tmp_path):
    build = _load_build()
    work = tmp_path / "work"
    destination = work / "docs"
    destination.mkdir(parents=True)
    (work / ".ru-docs-work").write_text("ru-docs-site\n", encoding="utf-8")

    prepared = build.prepare_work_directory(work)

    assert prepared == destination.resolve()
    assert (work / ".ru-docs-work").exists()


def test_prepare_refuses_a_destination_inside_the_source_docs(tmp_path, monkeypatch):
    build = _load_build()
    repository = tmp_path / "repo"
    source_docs = repository / "docs"
    source_docs.mkdir(parents=True)
    monkeypatch.setattr(build, "ROOT", repository)
    monkeypatch.setattr(build, "HERE", repository / "docs-site")

    with pytest.raises(ValueError, match="source documentation"):
        build.prepare_work_directory(source_docs / "scratch")


def test_prepare_output_refuses_an_unowned_nonempty_directory(tmp_path):
    build = _load_build()
    victim = tmp_path / "victim"
    victim.mkdir()
    sentinel = victim / "keep.txt"
    sentinel.write_text("do not delete", encoding="utf-8")

    with pytest.raises(ValueError, match="does not own"):
        build.prepare_output_directory(victim)

    assert sentinel.read_text(encoding="utf-8") == "do not delete"
    assert not (victim / build.OUT_MARKER).exists()


def test_prepare_output_accepts_a_directory_that_carries_the_ownership_marker(tmp_path):
    build = _load_build()
    owned = tmp_path / "owned"
    (owned / "old-page").mkdir(parents=True)
    marker = owned / build.OUT_MARKER
    marker.write_text("stale marker\n", encoding="utf-8")

    prepared = build.prepare_output_directory(owned)

    assert prepared == owned.resolve()
    assert marker.read_text(encoding="utf-8") == "ru-docs-site\n"
    assert (owned / "old-page").is_dir()


def test_prepare_output_accepts_and_marks_an_empty_or_missing_directory(tmp_path):
    build = _load_build()
    empty = tmp_path / "empty"
    empty.mkdir()
    missing = tmp_path / "missing"

    assert build.prepare_output_directory(empty) == empty.resolve()
    assert build.prepare_output_directory(missing) == missing.resolve()
    assert (empty / build.OUT_MARKER).read_text(encoding="utf-8") == "ru-docs-site\n"
    assert (missing / build.OUT_MARKER).read_text(encoding="utf-8") == "ru-docs-site\n"


def test_prepare_output_adopts_the_default_site_directory(tmp_path, monkeypatch):
    build = _load_build()
    repository = tmp_path / "repo"
    (repository / "docs").mkdir(parents=True)
    (repository / "docs-site").mkdir()
    monkeypatch.setattr(build, "ROOT", repository)
    monkeypatch.setattr(build, "HERE", repository / "docs-site")
    site = repository / "site"
    site.mkdir()
    previous = site / "index.html"
    previous.write_text("previous build", encoding="utf-8")

    prepared = build.prepare_output_directory(site)

    assert prepared == site.resolve()
    assert previous.read_text(encoding="utf-8") == "previous build"
    assert (site / build.OUT_MARKER).is_file()


@pytest.mark.parametrize(
    ("relative", "message"),
    [
        ("docs", "source documentation"),
        ("docs/guide", "source documentation"),
        ("docs-site", "docs-site"),
        ("docs-site/.build", "docs-site"),
    ],
)
def test_prepare_output_refuses_the_source_tree_and_the_builder_directory(tmp_path, monkeypatch, relative, message):
    build = _load_build()
    repository = tmp_path / "repo"
    (repository / "docs" / "guide").mkdir(parents=True)
    (repository / "docs-site").mkdir()
    monkeypatch.setattr(build, "ROOT", repository)
    monkeypatch.setattr(build, "HERE", repository / "docs-site")

    with pytest.raises(ValueError, match=message):
        build.prepare_output_directory(repository / relative)


def test_prepare_output_refuses_a_file_target(tmp_path):
    build = _load_build()
    target = tmp_path / "out.txt"
    target.write_text("not a directory", encoding="utf-8")

    with pytest.raises(ValueError, match="not a directory"):
        build.prepare_output_directory(target)


def test_main_refuses_an_unowned_out_directory_before_staging(tmp_path, monkeypatch):
    build = _load_build()
    victim = tmp_path / "victim"
    victim.mkdir()
    sentinel = victim / "keep.txt"
    sentinel.write_text("do not delete", encoding="utf-8")
    monkeypatch.setattr(build, "stage", lambda _destination: pytest.fail("stage must not run for an unowned --out"))

    with pytest.raises(ValueError, match="does not own"):
        build.main(["--work", str(tmp_path / "work"), "--out", str(victim)])

    assert sentinel.read_text(encoding="utf-8") == "do not delete"
    assert not (tmp_path / "work").exists()


def test_main_refuses_the_repository_or_an_ancestor_as_out(tmp_path, monkeypatch):
    build = _load_build()
    monkeypatch.setattr(build, "stage", lambda _destination: pytest.fail("stage must not run for a dangerous --out"))

    with pytest.raises(ValueError, match="repository root"):
        build.main(["--work", str(tmp_path / "work"), "--out", str(build.ROOT)])
    with pytest.raises(ValueError, match="parent of the repository"):
        build.main(["--work", str(tmp_path / "work"), "--out", str(build.ROOT.parent)])
    assert not (tmp_path / "work").exists()


def test_stage_only_does_not_validate_or_touch_out(tmp_path, monkeypatch):
    build = _load_build()
    victim = tmp_path / "victim"
    victim.mkdir()
    sentinel = victim / "keep.txt"
    sentinel.write_text("do not delete", encoding="utf-8")
    monkeypatch.setattr(
        build, "stage", lambda _destination: {"files": 0, "to_github": 0, "missing": 0, "outside": 0}
    )
    # write_download asks GitHub for the latest release; keep the test offline.
    monkeypatch.setattr(build, "write_download", lambda _staged_root: None)
    monkeypatch.setattr(build, "navigation", lambda _staged_root: [])
    monkeypatch.setattr(build, "write_cover", lambda _staged_root, _nav: None)
    monkeypatch.setattr(build, "write_config", lambda _staged_root, _config_path, _nav, _release=None: None)

    assert build.main(["--work", str(tmp_path / "work"), "--out", str(victim), "--stage-only"]) == 0

    assert sentinel.read_text(encoding="utf-8") == "do not delete"
    assert [entry.name for entry in victim.iterdir()] == ["keep.txt"]


def test_blog_navigation_lists_the_index_then_posts_newest_first(tmp_path):
    build = _load_build()
    blog = tmp_path / "docs" / "blog"
    blog.mkdir(parents=True)
    (blog / "README.md").write_text("# Ru blog\n", encoding="utf-8")
    (blog / "a-older.md").write_text("---\ndate: 2026-01-02\ndescription: Old.\n---\n\n# Older\n", encoding="utf-8")
    (blog / "b-newer.md").write_text("---\ndate: 2026-03-04\ndescription: New.\n---\n\n# Newer\n", encoding="utf-8")

    assert build.blog_navigation(tmp_path) == [
        {"All posts": "docs/blog/README.md"},
        {"Newer": "docs/blog/b-newer.md"},
        {"Older": "docs/blog/a-older.md"},
    ]


def test_blog_navigation_refuses_a_post_without_front_matter(tmp_path):
    build = _load_build()
    blog = tmp_path / "docs" / "blog"
    blog.mkdir(parents=True)
    (blog / "undated.md").write_text("# Undated\n", encoding="utf-8")

    with pytest.raises(ValueError, match="undated.md"):
        build.blog_navigation(tmp_path)


def test_every_blog_post_is_listed_on_the_blog_index():
    blog = ROOT / "docs" / "blog"
    index = (blog / "README.md").read_text(encoding="utf-8")

    missing = [path.name for path in blog.glob("*.md") if path.name != "README.md" and f"]({path.name})" not in index]

    assert missing == []


def test_site_origin_comes_from_mkdocs_unless_the_deploy_overrides_it(monkeypatch):
    monkeypatch.delenv("RU_SITE_URL", raising=False)
    assert _load_build().SITE_ORIGIN == "https://ruagent.pages.dev/"

    monkeypatch.setenv("RU_SITE_URL", "https://ru.example")
    assert _load_build().SITE_ORIGIN == "https://ru.example/"


@pytest.mark.parametrize(("client", "expected"), [("", None), ("ca-pub-1234567890123456", "pub-1234567890123456")])
def test_ads_txt_is_written_only_when_a_publisher_is_configured(tmp_path, monkeypatch, client, expected):
    build = _load_build()
    monkeypatch.setenv("RU_ADSENSE_CLIENT", client)
    monkeypatch.delenv("RU_ADSENSE_SLOT", raising=False)

    build.write_agent_files(tmp_path, tmp_path, [])

    ads = tmp_path / "ads.txt"
    if expected is None:
        assert not ads.exists()
    else:
        assert ads.read_text(encoding="utf-8") == f"google.com, {expected}, DIRECT, f08c47fec0942fa0\n"


@pytest.mark.parametrize(
    ("client", "slot"), [('"><script>', ""), ("ca-pub-1234567890123456", "not-a-number")]
)
def test_adsense_settings_refuse_malformed_ids(monkeypatch, client, slot):
    build = _load_build()
    monkeypatch.setenv("RU_ADSENSE_CLIENT", client)
    monkeypatch.setenv("RU_ADSENSE_SLOT", slot)

    with pytest.raises(ValueError, match="RU_ADSENSE"):
        build.adsense_settings()


def test_redirects_send_every_built_page_to_the_same_path_on_the_new_host(tmp_path, monkeypatch):
    monkeypatch.setenv("RU_SITE_URL", "https://ru.example")
    build = _load_build()
    site = tmp_path / "site"
    for name in ["index.html", "docs/blog/post/index.html", "404.html", "llms.txt"]:
        (site / name).parent.mkdir(parents=True, exist_ok=True)
        (site / name).write_text("old", encoding="utf-8")
    out = tmp_path / "out"

    assert build.write_redirects(site, out) == 2

    assert sorted(path.relative_to(out).as_posix() for path in out.rglob("*") if path.is_file()) == [
        "404.html",
        "docs/blog/post/index.html",
        "index.html",
    ]
    post = (out / "docs/blog/post/index.html").read_text(encoding="utf-8")
    assert '<link rel="canonical" href="https://ru.example/docs/blog/post/">' in post
    assert 'location.replace("https://ru.example/docs/blog/post/" + location.search + location.hash)' in post
    assert "noindex" not in post
    assert 'r = "/Ru-Agent"' in (out / "404.html").read_text(encoding="utf-8")


def test_only_public_landing_pages_are_indexable():
    build = _load_build()

    for relative in [
        "README.md",
        "docs/README.md",
        "docs/privacy.md",
        "docs/architecture.md",
        "docs/guide/install.md",
        "docs/blog/what-is-mcp.md",
        "docs/blog/README.md",
        "backend-dotnet/RuAgent.Cli/README.md",
        "sdk/ru-agent/README.md",
    ]:
        assert build.is_indexable(relative), relative

    for relative in [
        "AGENTS.md",
        "CONTEXT.md",
        "CONTRIBUTING.md",
        "docs/assets/README.md",
        "docs/adr/0001-aspnet-core-public-host.md",
        "docs/architecture/broker.md",
        "docs/operations/agent-tools.md",
        "tools/coding-benchmark/README.md",
        "docs/blog/images/first-prompt.png",
    ]:
        assert not build.is_indexable(relative), relative


def test_sitemap_drops_noindex_pages_and_refreshes_the_gzip(tmp_path, monkeypatch):
    monkeypatch.setenv("RU_SITE_URL", "https://ru.example")
    build = _load_build()
    out = tmp_path / "site"
    pages = {
        "index.html": "<title>Home</title>",
        "docs/guide/install/index.html": "<title>Install</title>",
        "docs/adr/0001-example/index.html": '<meta name="robots" content="noindex, follow">',
    }
    for relative, html in pages.items():
        target = out / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(html, encoding="utf-8")
    locations = ["https://ru.example/", "https://ru.example/docs/guide/install/", "https://ru.example/docs/adr/0001-example/"]
    urls = "".join(f"<url><loc>{loc}</loc></url>" for loc in locations)
    (out / "sitemap.xml").write_text(f'<urlset xmlns="{build.SITEMAP_NS}">{urls}</urlset>', encoding="utf-8")
    (out / "sitemap.xml.gz").write_bytes(b"stale")

    assert build.write_sitemap(out) == 2

    sitemap = (out / "sitemap.xml").read_text(encoding="utf-8")
    assert "https://ru.example/" in sitemap
    assert "https://ru.example/docs/guide/install/" in sitemap
    assert "0001-example" not in sitemap
    assert gzip.decompress((out / "sitemap.xml.gz").read_bytes()) == (out / "sitemap.xml").read_bytes()


def test_sitemap_refuses_an_entry_without_a_built_page(tmp_path, monkeypatch):
    monkeypatch.setenv("RU_SITE_URL", "https://ru.example")
    build = _load_build()
    out = tmp_path / "site"
    out.mkdir()
    (out / "sitemap.xml").write_text(
        f'<urlset xmlns="{build.SITEMAP_NS}"><url><loc>https://ru.example/missing/</loc></url></urlset>', encoding="utf-8"
    )

    with pytest.raises(FileNotFoundError, match="no built page"):
        build.write_sitemap(out)


def test_host_headers_cache_only_content_hashed_assets_and_versioned_fonts(tmp_path):
    build = _load_build()
    out = tmp_path / "site"
    for relative in [
        "assets/stylesheets/main.ec1eaa64.min.css",
        "assets/javascripts/bundle.d7400e89.min.js",
        "assets/images/favicon.png",
        "assets/javascripts/lunr/lunr.vi.min.js",
        "assets/javascripts/bundle.d7400e89.min.js.map",
        "_manual/cover/cover.js",
        "_manual/fonts/inter-latin-v21-wght.woff2",
        "_manual/fonts/jetbrains-mono-latin-v24-wght.woff2",
        "_manual/fonts/unversioned.woff2",
        "_manual/fonts/Inter-OFL.txt",
    ]:
        target = out / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text("x", encoding="utf-8")

    assert build.write_host_headers(out) == 4

    headers = (out / "_headers").read_text(encoding="utf-8")
    assert headers.count("Cache-Control: public, max-age=31536000, immutable") == 4
    assert "/assets/stylesheets/main.ec1eaa64.min.css" in headers
    assert "/assets/javascripts/bundle.d7400e89.min.js" in headers
    assert "/_manual/fonts/inter-latin-v21-wght.woff2" in headers
    assert "/_manual/fonts/jetbrains-mono-latin-v24-wght.woff2" in headers
    assert "favicon" not in headers
    assert "lunr" not in headers
    assert ".map" not in headers
    assert "cover.js" not in headers
    assert "unversioned" not in headers
    assert "OFL" not in headers


def test_cover_is_a_standalone_lightweight_document_with_lazy_islands():
    template = (ROOT / "docs-site" / "theme" / "overrides" / "home.html").read_text(encoding="utf-8")

    assert "{% extends" not in template
    assert "super()" not in template
    for own in ["fonts.css", "ru-app.css", "landing.css", "ru-app.js", "landing.js"]:
        assert own in template
    assert "assets/stylesheets/main." not in template
    assert "bundle." not in template
    assert template.count("defer src=") == 2
    assert "IntersectionObserver" in template
    assert "new URL(" in template and "import(src)" in template


def test_cover_fonts_are_self_hosted_and_versioned():
    assets = ROOT / "docs-site" / "theme" / "assets"
    css = (assets / "fonts.css").read_text(encoding="utf-8")

    for name in ["inter-latin-v21-wght.woff2", "jetbrains-mono-latin-v24-wght.woff2"]:
        assert f'url("fonts/{name}")' in css
        font = assets / "fonts" / name
        assert font.is_file()
        assert font.read_bytes()[:4] == b"wOF2"
    assert "fonts.googleapis.com" not in css
    assert (assets / "fonts" / "Inter-OFL.txt").is_file()
    assert (assets / "fonts" / "JetBrainsMono-OFL.txt").is_file()


def test_tracking_settings_are_optional_and_validate_their_format(monkeypatch):
    build = _load_build()
    for env_name, _pattern in build.TRACKING_ENV.values():
        monkeypatch.delenv(env_name, raising=False)
    assert build.tracking_settings() == dict.fromkeys(build.TRACKING_ENV, "")

    monkeypatch.setenv("RU_GOOGLE_SITE_VERIFICATION", "gsc_token-1234")
    monkeypatch.setenv("RU_BING_SITE_VERIFICATION", "A1B2C3D4E5F60718293A4B5C6D7E8F90")
    monkeypatch.setenv("RU_CF_ANALYTICS_TOKEN", "0123456789abcdef0123456789abcdef")
    assert build.tracking_settings() == {
        "google_site_verification": "gsc_token-1234",
        "bing_site_verification": "A1B2C3D4E5F60718293A4B5C6D7E8F90",
        "cloudflare_analytics_token": "0123456789abcdef0123456789abcdef",
    }

    monkeypatch.setenv("RU_CF_ANALYTICS_TOKEN", '"><script>alert(1)</script>')
    with pytest.raises(ValueError, match="RU_CF_ANALYTICS_TOKEN"):
        build.tracking_settings()


def test_iso_date_normalises_yaml_dates_and_refuses_other_values():
    build = _load_build()
    assert build.iso_date(datetime.date(2026, 12, 18), "post.md", "date") == "2026-12-18"
    assert build.iso_date("2026-12-24", "post.md", "updated") == "2026-12-24"
    with pytest.raises(ValueError, match="YYYY-MM-DD"):
        build.iso_date("18 December 2026", "post.md", "date")
