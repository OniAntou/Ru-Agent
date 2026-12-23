# Documentation site

The site is built from the Markdown that already lives in the repository (the root README,
`docs/`, and a few package READMEs). `build.py` stages a copy that keeps the repository layout, so
relative links between documents keep working, and rewrites any link that leaves that set
(source files, for example) into the matching page on GitHub.

```powershell
python -m venv .venv-docs
.venv-docs\Scripts\python.exe -m pip install -r docs-site/requirements.txt
.venv-docs\Scripts\python.exe docs-site/build.py --out site
```

The cover's interactive parts (permission prompt, mode switch) come from a small Vite
bundle. Build it first with `npm ci && npm run build` in `docs-site/web` (Node 22); without it the site
still builds and the cover shows its static fallback. With the bundle present, `home.html` keeps that
static fallback until an island is near the viewport (or receives keyboard focus), then imports the
bundle. The hero replay is local DOM and does not wait for React.

- The menu is generated from the sections listed in `build.py`. Decision records (`docs/adr`) are left
  out of the menu; their pages are still built, linkable and listed in `llms.txt`.
- `docs/blog/` holds the blog, the last section of the menu. Each post needs `date:`, `description:` and
  `seo_title:` front matter and a line in `docs/blog/README.md`; posts are ordered newest first. Add
  `updated: YYYY-MM-DD` when the visible article changes materially, so structured data and the shared
  metadata report the right modification date. A post states only what the repository can back up about
  Ru, links a primary source for facts about anything else, and keeps the stated scope of any measured
  number.
- `docs/guide/` holds the task-oriented user guides (install, first task, permissions, terminal UI,
  teaching Ru, subagents, troubleshooting). They are written for users and must stay short and true to the
  behaviour documented in `docs/operations/` and the CLI README; the reference chapters keep the detail.
- GitHub alert blockquotes (`> [!WARNING]`) are converted to the site's hazard plates while staging
  (`NOTE`/`TIP` become a note plate, `IMPORTANT` a caution plate, `WARNING` a warning plate and `CAUTION` a
  danger plate), so the same Markdown reads correctly on GitHub and on the site.
- `download.md` is generated at build time from the newest GitHub release (assets, sizes, SHA-256 from
  `SHA256SUMS.txt`); links to the repository's Releases page are rewritten to it. If GitHub is unreachable the
  page falls back to a link to Releases. Set `GITHUB_TOKEN` to avoid API rate limits in CI.
- After the build, `llms.txt`, `llms-full.txt`, `robots.txt` and a Markdown mirror (`<page>/index.md`) of every
  page are written into the output. The sitemap is reduced to indexable pages (see below), and `_headers`
  gives Cloudflare Pages a one-year immutable cache for the content-hashed Material assets only.
- `docs/plans` and `docs/superpowers` are never published (open drafts).
- MkDocs and its theme are pinned in `docs-site/requirements.txt`. They belong to this site only
  and are not part of the project's Python tooling set.
- `.github/workflows/docs.yml` runs on a push to `dev` that touches a published document. The site lives on
  Cloudflare Pages; GitHub Pages, its old address, gets only redirect pages (`--redirect-out`).
- The workflow deploys to Cloudflare Pages (production branch `dev`) once the repository variables
  `CLOUDFLARE_PAGES_PROJECT` and `CLOUDFLARE_SITE_URL` and the secrets `CLOUDFLARE_API_TOKEN` and
  `CLOUDFLARE_ACCOUNT_ID` are set. `RU_SITE_URL` overrides `site_url` for that build.
- Ads are off by default. `RU_ADSENSE_CLIENT` (repository variable `ADSENSE_CLIENT`) adds the AdSense account tag,
  `ads.txt` and the AdSense script on blog posts; `RU_ADSENSE_SLOT` (`ADSENSE_SLOT`) adds one ad unit below each
  post. Only the Cloudflare build reads them.
- `--work` must point to a dedicated scratch directory. The builder refuses the repository root,
  the source `docs/` tree and an existing staged `docs/` directory it does not own; it records
  ownership in `.ru-docs-work`. The default `docs-site/.build` remains supported.
- `--out` must point to a new or empty directory, the default gitignored `site`, or a directory
  the builder already owns; ownership is recorded in `.ru-docs-out`. Because MkDocs deletes
  every non-hidden entry of the output directory, the builder checks `--out` before staging and
  refuses the repository root, any parent of it, the source `docs/` tree, `docs-site/`, a file,
  and any other non-empty directory it does not own. A legacy `site` directory from an older
  checkout is adopted as the default output; any other existing output directory must be emptied
  or marked once with `.ru-docs-out` before it can be reused. `--stage-only` never reads or
  validates `--out`.

## Search, indexing and verification

Search engines index public landing pages, not the whole engineering manual. `INDEXABLE_PAGES` and
`INDEXABLE_PREFIXES` in `build.py` allowlist the cover, overview, download, documentation hub,
privacy policy, architecture overview, user guides, blog posts and index, terminal UI reference and
TypeScript SDK. Every other built page (ADRs, contributor guidance, operator references and component
implementation chapters) carries `<meta name="robots" content="noindex, follow">`: it stays reachable,
searchable on the site and listed in `llms.txt` for agents. After MkDocs builds, `build.py` reads the
rendered robots meta of each sitemap entry, drops noindex pages, and rewrites `sitemap.xml.gz` from
the filtered XML. Adding a new public guide or blog post under those folders makes it indexable; any
other new document stays out of search until it is deliberately added to the allowlist.

- Indexable documents shared with GitHub carry their search metadata in `seo.yml`, keyed by source path.
  The build merges it into the staged copy only, so the source keeps its GitHub layout. Website-only
  pages carry it in their own front matter: `home.md`, the generated download page and blog posts.
- Keys are `seo_title` (`<title>` and social title), `description` (meta and social description),
  optional `seo_schema` (schema.org type) and optional `seo_name` (short structured-data name). Titles
  should stay unique and concise; descriptions read best around 120-160 characters. The build refuses
  an indexable page without `seo_title` and `description`, or a blog post without a valid `date`.
- `seo.html` writes Open Graph, Twitter cards and JSON-LD. The cover gets `SoftwareApplication` with the
  version from the newest GitHub release; blog posts get `BlogPosting` with published/modified dates;
  the blog index gets `Blog`; reference pages get `TechArticle` or the type named in their metadata;
  indexable pages also get a `BreadcrumbList` for Home, Docs or Blog, and the page. Do not invent
  ratings, reviews, authors or measurements to fill schema fields.
- Optional public identifiers come from the deploy environment and render nothing when empty:
  `RU_GOOGLE_SITE_VERIFICATION` (Google Search Console HTML verification content),
  `RU_BING_SITE_VERIFICATION` (Bing `msvalidate.01`) and `RU_CF_ANALYTICS_TOKEN` (Cloudflare Web
  Analytics beacon token). The Cloudflare job in `.github/workflows/docs.yml` reads them from the
  repository variables `GSC_VERIFICATION`, `BING_VERIFICATION` and `CLOUDFLARE_ANALYTICS_TOKEN`.
- `_headers` is generated from the files present in the build. `assets/` files with a content hash and
  the cover's versioned self-hosted woff2 fonts (`*-vNN-wght.woff2`) are cached for a year. Unhashed
  files such as the cover bundle, site search index, favicon and other `_manual/` assets revalidate.

## Look and feel

The site is "The Service Manual": numbered chapters (the rail, each page's plate line and the
contents list share the same `2-4` numbers), procedures with tick-off steps, a hazard hierarchy for
NOTE / CAUTION / WARNING plates, Ru green as the only brand ink, dark by default with a daylight mode.

| File | Role |
| --- | --- |
| `PRODUCT.md`, `DESIGN.md` | Product truth and the visual system (tokens, rules). Read them before changing the look. |
| `theme/assets/manual.css` | The whole stylesheet; the direction contract is at its top. |
| `theme/assets/manual.js` | Tick-off steps (state kept in localStorage). |
| `theme/overrides/main.html` | The search title and the per-page plate line with the chapter and section number. |
| `theme/overrides/seo.html`, `seo.yml` | Robots, social cards, JSON-LD, breadcrumbs, optional verification/analytics tags and website-only metadata for shared documents. |
| `theme/overrides/home.html`, `home.md` | The cover ("plain") is a standalone document that does not extend Material's base template, so it loads none of Material's CSS or bundle. It has its own header and footer, with `home.md` holding the landing markup. The chapter list lives in the site navigation, not on the cover. |
| `theme/assets/fonts.css`, `fonts/` | Self-hosted Inter and JetBrains Mono variable fonts (latin subset, versioned filenames) for the cover, with their SIL OFL licence texts. Other pages use the Google Fonts families configured in `build.py`. |
| `web/` | Vite and React source for the cover's islands; builds to `web/dist` (ignored), which `build.py` copies to `_manual/cover`. |
| `theme/assets/landing.css`, `landing.js` | The cover's stylesheet and behaviour (replay beats, reveals, copy button); the manual pages never load them. |
| `theme/assets/ru-app.css`, `ru-app.js` | The HTML rebuild of the desktop window that the cover shows and plays, measured against real captures of the app. The replay scripts are deferred. Autoscroll waits for the next frame and writes a clamped offset only once steps exist, and `landing.js` measures the scrolled header in an animation frame; reading layout during startup forced a synchronous layout of the rebuilt window. |
| `theme/assets/shots/` | Real captures of the desktop app: the no-script fallback and the social preview image. |

The cover repeats the install command, the permission modes and facts from the README, so keep `home.md`
in step when those change. When the desktop app's look changes, re-measure `ru-app.css` against a fresh
capture. The cover self-hosts only the Inter and JetBrains Mono latin variable fonts it uses and preloads
Inter for the hero headline. Manual pages load their full family set (Barlow Condensed, Atkinson
Hyperlegible, Inter, JetBrains Mono) from Google Fonts at view time.
