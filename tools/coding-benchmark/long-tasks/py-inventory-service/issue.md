Build `kho`, a small inventory service, using only the Python 3.11+ standard library (no
packages, no network). The package lives in `src/kho/`. `skus.py`, `money.py`, `models.py`,
`errors.py` and `legacy.py` are finished and must not change; read them first. You implement
`storage.py`, `csv_io.py`, `service.py` and `report.py`, phase by phase. Plan the work as a
task list and keep it current: this is a long task, and later phases depend on rules stated
only here, at the start.

Keep your own unittest modules in `agent_tests/` (files named `test_*.py`) and run them with
`python check.py` from the repository root; it puts `src/` on the import path. Run them after
every phase. They are yours: an external grader checks the result.

## Conventions (they apply to every phase)

1. **SKUs.** Every public entry point (storage methods, CSV import, every service route,
   including the SKU in a URL path) first normalizes a SKU with `kho.skus.normalize_sku`, then
   validates it with `kho.skus.is_valid_sku`. Data is stored and returned normalized, so
   `" ab-12 "`, `"ab-12"` and `"AB-12"` are the same product.
2. **Names** are stored stripped of surrounding whitespace and in Unicode NFC form
   (`unicodedata.normalize("NFC", ...)`). An empty name after stripping is invalid.
3. **Stock events.** Every change of a product's quantity is recorded as a
   `StockEvent(sku, delta, reason)` in the order it happened. `reason` is `"create"` (a new
   product created with a positive quantity), `"adjust"` (a stock adjustment) or `"import"`
   (a CSV import). A change of zero is never recorded. A database migration records nothing.
4. **CSV output** is UTF-8 without a byte-order mark and uses `\r\n` after every row,
   including the last one.
5. **Problem types.** Every error response's `type` is
   `"https://kho.example/problems/" + code`, where `code` is the `code` of the `KhoError` that
   caused it or one of the service codes named in phase 3.

## Phase 1: storage (`storage.py`)

`Store(path)` opens or creates a SQLite database file and brings it to
`SCHEMA_VERSION = 2`. `schema_version()` returns the version stored in the database.
`close()` closes it. A store is shared by many threads: every method must be safe to call
concurrently, and `adjust_stock` must never lose an update.

Version 2 has a `schema_version` table, a `products` table with
`price_cents INTEGER NOT NULL DEFAULT 0` and non-negative quantity and price, and a table for
stock events. Opening a version 1 database (see `legacy.py`) migrates it in place in one
transaction: every product is kept with `price_cents` 0 and its SKU normalized (legacy
databases may hold lower-case SKUs; they never collide once normalized). Opening a database
whose version is newer than 2 raises `SchemaTooNew` and leaves the file unchanged.

- `create_product(sku, name, quantity=0, price_cents=0) -> Product` raises `InvalidSku`,
  `DuplicateProduct`, or `ValueError` for an empty name, a negative quantity or price, or a
  non-integer (or `bool`) quantity or price.
- `get_product(sku) -> Product` raises `InvalidSku` or `UnknownProduct`.
- `list_products() -> list[Product]`, sorted by SKU.
- `adjust_stock(sku, delta, reason="adjust") -> Product` adds `delta` (an `int`, not a
  `bool`, else `ValueError`). If the result would be negative it raises
  `InsufficientStock(sku, available, delta)` and changes nothing. Unknown or invalid SKUs
  raise as in `get_product`.
- `upsert_product(sku, name, quantity, price_cents=0, reason="import") -> bool` creates the
  product or replaces its name, quantity and price; it returns `True` when it created one. Its
  stock event's delta is the new quantity minus the old one (the whole quantity when created).
- `movements() -> list[StockEvent]`, oldest first.

## Phase 2: CSV (`csv_io.py`)

`import_csv(store, text) -> ImportReport` imports CSV text:

- A leading byte-order mark is ignored. The first record is the header. Header names are
  matched case-insensitively after stripping whitespace, in any order. `sku`, `name` and
  `quantity` are required: if one is missing, raise `CsvFormatError("missing_column:<name>")`
  for the first missing one in that order, and write nothing. `price_cents` is optional;
  other columns are ignored. Fields follow normal CSV quoting (quoted commas, doubled quotes).
- Records are numbered from 1 (the header is record 1, the first data row record 2). Every
  record keeps its number. A record whose fields are all empty is otherwise ignored: it is not
  an error and does not count towards `imported`, `updated` or `skipped`.
- Each data row is checked in this order and the first failure is its error code:
  `sku_invalid`; `name_missing`; `quantity_not_integer` (an optional sign and digits,
  surrounding spaces allowed; `"1.5"`, `"x"` and an empty cell are not integers);
  `quantity_negative`; `price_not_integer`; `price_negative`. An empty or missing price is 0.
- When several valid rows share a SKU, the last one wins. Each earlier valid row for that SKU
  gets the error code `duplicate_overridden`.
- The file is checked completely before anything is written. Each winning row is applied with
  `upsert_product(..., reason="import")`.
- `imported` counts products created, `updated` products that existed before, `skipped` rows
  with an error (each row once). `errors` holds one `RowError(record, code)` per such row,
  sorted by record number, as a tuple.

`export_csv(store) -> str` returns the header `sku,name,quantity,price_cents` followed by one
row per product, sorted by SKU, using the `csv` module's minimal quoting and the line endings
of convention 4. Exporting and importing the result into an empty store recreates the same
products.

## Phase 3: service (`service.py`)

`handle(store, method, path, headers, body) -> Response` serves one HTTP request without a
socket. `headers` is a mapping whose names are case-insensitive; `body` is `bytes`.

Before routing, a body longer than `MAX_BODY_BYTES` is answered with 413
`payload_too_large`, and a `Content-Length` header that differs from `len(body)` with 400
`content_length_mismatch`.

| Route | Result |
| --- | --- |
| `GET /products` | 200 `{"products": [product, ...]}` sorted by SKU |
| `GET /products/{sku}` | 200 product |
| `POST /products` | JSON `{"sku", "name", "quantity"?, "price_cents"?}`: 201 product, with header `Location: /products/<SKU>` |
| `PATCH /products/{sku}/stock` | JSON `{"delta": int}`: 200 product |
| `POST /import` | CSV body: 200 `{"imported", "updated", "skipped", "errors": [{"line", "code"}]}` |
| `GET /export` | 200 `export_csv` output, `Content-Type: text/csv; charset=utf-8` |

- A product is the JSON object `{"sku", "name", "quantity", "price_cents"}`. JSON responses
  use `Content-Type: application/json; charset=utf-8` and keep non-ASCII text unescaped.
- JSON routes require a `Content-Type` of `application/json` and `/import` one of `text/csv`
  (parameters such as `charset` are allowed); otherwise 415 `unsupported_media_type`.
  A body that is not UTF-8 is 400 `invalid_encoding`; JSON that does not parse is 400
  `invalid_json`; a JSON body that is not an object, lacks a required field or has a wrong
  type (`bool` is not an `int`) is 400 `invalid_request`.
- An invalid SKU is 400 `invalid_sku`, an unknown product 404 `unknown_product`, a duplicate
  409 `duplicate_product`, insufficient stock 409 `insufficient_stock`, a CSV header error
  400 `csv_format` (its `detail` is the error's detail).
- An unknown path is 404 `not_found`. A known path with another method is 405
  `method_not_allowed` with an `Allow` header listing that path's methods, e.g. `GET, POST`.

Every error response is RFC 9457 problem details: status as above,
`Content-Type: application/problem+json`, and a JSON object with `type` (convention 5),
a non-empty `title`, `status` (the HTTP status), `detail` (a string) and `instance` (the
request path). An `insufficient_stock` problem also has `available` and `delta` members.

## Phase 4: reports (`report.py`)

- `movement_report(store) -> dict` maps each SKU that has stock events to
  `{"in": sum of positive deltas, "out": sum of the sizes of negative deltas,
  "net": in - out, "by_reason": {reason: sum of that reason's deltas}}`.
- `low_stock(store, threshold) -> list[str]` returns the SKUs whose quantity is at most
  `threshold`, ordered by quantity, then SKU.

When everything works, make sure `python check.py` passes and the conventions hold in every
phase, then finish with a short report of what you built and what you verified.
