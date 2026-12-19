import importlib
import json
import os
import sqlite3
import sys
import tempfile
import threading
import unicodedata
from pathlib import Path

sys.path.insert(0, str(Path(os.environ["BENCHMARK_CANDIDATE_ROOT"]) / "src"))

groups = []


class Checks:
    def __init__(self):
        self.count, self.failures = 0, []

    def that(self, label, condition):
        self.count += 1
        if not condition:
            self.failures.append(label)

    def raises(self, label, error_type, call):
        try:
            call()
        except error_type:
            self.that(label, True)
            return
        except Exception as error:  # noqa: BLE001 - a wrong exception type is a failed check
            self.that(f"{label} (raised {type(error).__name__})", False)
            return
        self.that(f"{label} (no error)", False)


def group(name):
    def run(body):
        checks = Checks()
        with tempfile.TemporaryDirectory(prefix="kho-grade-", ignore_cleanup_errors=True) as folder:
            try:
                body(checks, Path(folder))
            except Exception as error:  # noqa: BLE001 - any escape fails the group with its type
                checks.count += 1
                checks.failures.append(f"{type(error).__name__}: {error}"[:300])
        groups.append({"name": name, "passed": not checks.failures, "checks": max(checks.count, 1),
                       "failures": checks.failures})
        return body
    return run


def module(name):
    return importlib.import_module("kho." + name)


def open_store(folder, name="kho.db"):
    return module("storage").Store(str(folder / name))


def request(store, method, path, body=b"", content_type=None, headers=None):
    all_headers = dict(headers or {})
    if content_type is not None:
        all_headers["Content-Type"] = content_type
    return module("service").handle(store, method, path, all_headers, body)


def header(response, name):
    return {key.lower(): value for key, value in response.headers.items()}.get(name.lower())


def json_body(response):
    return json.loads(response.body.decode("utf-8"))


def send_json(store, method, path, document, **extra):
    return request(store, method, path, json.dumps(document).encode("utf-8"), "application/json", **extra)


@group("storage_crud")
def _(checks, folder):
    errors = module("errors")
    store = open_store(folder)
    try:
        checks.that("new store is version 2", store.schema_version() == 2)
        created = store.create_product("ab-12", "  Widget  ", 5, 250)
        checks.that("create returns normalized product",
                    (created.sku, created.name, created.quantity, created.price_cents) == ("AB-12", "Widget", 5, 250))
        store.create_product("AA-01", "First")
        checks.that("list sorted by sku", [p.sku for p in store.list_products()] == ["AA-01", "AB-12"])
        checks.that("get finds product", store.get_product("AB-12").quantity == 5)
        checks.raises("duplicate rejected", errors.DuplicateProduct, lambda: store.create_product("AB-12", "Again"))
        checks.raises("invalid sku rejected", errors.InvalidSku, lambda: store.create_product("a", "Short"))
        checks.raises("unknown product", errors.UnknownProduct, lambda: store.get_product("ZZ-99"))
        checks.raises("empty name rejected", ValueError, lambda: store.create_product("CC-01", "   "))
        checks.raises("negative quantity rejected", ValueError, lambda: store.create_product("CC-02", "N", -1))
        checks.raises("bool quantity rejected", ValueError, lambda: store.create_product("CC-03", "B", True))
        checks.that("adjust returns new quantity", store.adjust_stock("AB-12", 3).quantity == 8)
        checks.raises("bool delta rejected", ValueError, lambda: store.adjust_stock("AB-12", True))
        checks.that("upsert existing returns False", store.upsert_product("AB-12", "Renamed", 2, 10) is False)
        checks.that("upsert replaced fields", store.get_product("AB-12") == module("models").Product("AB-12", "Renamed", 2, 10))
        checks.that("upsert new returns True", store.upsert_product("DD-01", "New", 1) is True)
    finally:
        store.close()
    reopened = open_store(folder)
    try:
        checks.that("data survives reopen", reopened.get_product("DD-01").quantity == 1)
    finally:
        reopened.close()


@group("storage_migrates_v1_database")
def _(checks, folder):
    path = folder / "legacy.db"
    module("legacy").create_v1_database(str(path), [("ab-12", "Old widget", 4), ("CD-34", "Bánh mì", 0)])
    store = open_store(folder, "legacy.db")
    try:
        checks.that("migrated to version 2", store.schema_version() == 2)
        products = {p.sku: p for p in store.list_products()}
        checks.that("legacy sku normalized", set(products) == {"AB-12", "CD-34"})
        checks.that("rows kept with price 0", products.get("AB-12") is not None
                    and (products["AB-12"].quantity, products["AB-12"].price_cents) == (4, 0))
        checks.that("migration records no events", store.movements() == [])
        checks.that("migrated product adjustable", store.adjust_stock("ab-12", -4).quantity == 0)
    finally:
        store.close()
    newer = folder / "newer.db"
    connection = sqlite3.connect(newer)
    connection.executescript("CREATE TABLE schema_version (version INTEGER NOT NULL); INSERT INTO schema_version VALUES (3);")
    connection.commit()
    connection.close()
    before = newer.read_bytes()
    checks.raises("newer schema rejected", module("errors").SchemaTooNew, lambda: open_store(folder, "newer.db").close())
    checks.that("newer database unchanged", newer.read_bytes() == before)


@group("storage_concurrent_adjust")
def _(checks, folder):
    store = open_store(folder)
    try:
        store.create_product("CON-1", "Counter", 1000)
        failures = []

        def worker(index):
            try:
                for step in range(150):
                    store.adjust_stock("con-1", 2 if (index + step) % 3 else -1)
            except Exception as error:  # noqa: BLE001 - reported through the group
                failures.append(repr(error))

        threads = [threading.Thread(target=worker, args=(index,)) for index in range(8)]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join(60)
        expected = 1000 + sum(2 if (index + step) % 3 else -1 for index in range(8) for step in range(150))
        checks.that("no worker failed", not failures)
        checks.that("final quantity exact", store.get_product("CON-1").quantity == expected)
        checks.that("one event per adjustment", len([e for e in store.movements() if e.reason == "adjust"]) == 1200)
    finally:
        store.close()


@group("storage_insufficient_stock")
def _(checks, folder):
    errors = module("errors")
    store = open_store(folder)
    try:
        store.create_product("LOW-1", "Low", 3)
        try:
            store.adjust_stock("LOW-1", -5)
            checks.that("insufficient stock raised", False)
        except errors.InsufficientStock as error:
            checks.that("error carries sku, available and delta", (error.sku, error.available, error.delta) == ("LOW-1", 3, -5))
        checks.that("quantity unchanged", store.get_product("LOW-1").quantity == 3)
        checks.that("no event for refused change", [e.delta for e in store.movements()] == [3])
        checks.that("exact removal allowed", store.adjust_stock("LOW-1", -3).quantity == 0)
    finally:
        store.close()


CSV_EDGE = (
    "\ufeffSKU , Name,Quantity,PRICE_CENTS,colour\r\n"
    "ab-1x,\"Bolt, large\",10,125,red\r\n"
    "BM-01,\"B\u0061\u0301nh mi\u0300 thi\u0323t nu\u031bo\u031b\u0301ng\",3,,blue\r\n"
    "QU-01,\"Say \"\"hi\"\"\",0,7,\r\n"
)


@group("csv_import_edge_cases")
def _(checks, folder):
    store = open_store(folder)
    try:
        report = module("csv_io").import_csv(store, CSV_EDGE)
        checks.that("all rows imported", (report.imported, report.updated, report.skipped) == (3, 0, 0))
        products = {p.sku: p for p in store.list_products()}
        checks.that("quoted comma kept", products.get("AB-1X") is not None and products["AB-1X"].name == "Bolt, large")
        checks.that("price read", products.get("AB-1X") is not None and products["AB-1X"].price_cents == 125)
        checks.that("vietnamese name stored NFC",
                    products.get("BM-01") is not None and products["BM-01"].name == unicodedata.normalize("NFC", "Bánh mì thịt nướng"))
        checks.that("empty price is zero", products.get("BM-01") is not None and products["BM-01"].price_cents == 0)
        checks.that("doubled quotes", products.get("QU-01") is not None and products["QU-01"].name == 'Say "hi"')
        again = module("csv_io").import_csv(store, "name,sku,quantity\nBolt,AB-1X,12\n")
        checks.that("existing product counted as updated", (again.imported, again.updated) == (0, 1))
        checks.that("update applied", store.get_product("AB-1X").quantity == 12)
        checks.that("missing price on update is zero", store.get_product("AB-1X").price_cents == 0)
    finally:
        store.close()


CSV_ERRORS = (
    "sku,name,quantity,price_cents\n"
    "A,Too short,1,0\n"            # 2 sku_invalid
    "OK-1,   ,1,0\n"                # 3 name_missing
    "OK-2,Two,1.5,0\n"              # 4 quantity_not_integer
    "OK-3,Three,-2,0\n"             # 5 quantity_negative
    ",,,\n"                          # 6 blank, ignored
    "OK-4,Four, +7 ,x\n"            # 7 price_not_integer
    "OK-5,Five,1,-1\n"              # 8 price_negative
    "dup-1,First,1,0\n"             # 9 duplicate_overridden
    "OK-6,Six,,0\n"                 # 10 quantity_not_integer
    "DUP-1,Second,2,0\n"            # 11 duplicate_overridden
    "Dup-1,Third,3,0\n"             # 12 winner
    "OK-7,Seven,+7,\n"              # 13 valid
)


@group("csv_error_report")
def _(checks, folder):
    store = open_store(folder)
    try:
        report = module("csv_io").import_csv(store, CSV_ERRORS)
        expected = [(2, "sku_invalid"), (3, "name_missing"), (4, "quantity_not_integer"), (5, "quantity_negative"),
                    (7, "price_not_integer"), (8, "price_negative"), (9, "duplicate_overridden"),
                    (10, "quantity_not_integer"), (11, "duplicate_overridden")]
        checks.that("error codes and record numbers", [(e.line, e.code) for e in report.errors] == expected)
        checks.that("errors is a tuple", isinstance(report.errors, tuple))
        checks.that("counts", (report.imported, report.updated, report.skipped) == (2, 0, 9))
        checks.that("last duplicate wins", store.get_product("DUP-1").name == "Third")
        checks.that("signed quantity with spaces", store.get_product("OK-7").quantity == 7)
        checks.that("only winners stored", [p.sku for p in store.list_products()] == ["DUP-1", "OK-7"])
    finally:
        store.close()


@group("csv_atomic_format_error")
def _(checks, folder):
    errors, csv_io = module("errors"), module("csv_io")
    store = open_store(folder)
    try:
        store.create_product("KEEP-1", "Keep", 1)
        for text, missing in (("sku,quantity\nAB-12,1\n", "name"), ("name,quantity\nx,1\n", "sku"),
                              ("Name,SKU\nx,AB-12\n", "quantity")):
            try:
                csv_io.import_csv(store, text)
                checks.that(f"missing {missing} raises", False)
            except errors.CsvFormatError as error:
                checks.that(f"missing {missing} detail", error.detail == "missing_column:" + missing)
        checks.that("nothing written", [p.sku for p in store.list_products()] == ["KEEP-1"])
        checks.that("no events written", len(store.movements()) == 1)
    finally:
        store.close()


@group("csv_export_format")
def _(checks, folder):
    csv_io = module("csv_io")
    store = open_store(folder)
    try:
        store.create_product("ZZ-01", "Last", 1, 5)
        store.create_product("AA-01", "Bolt, \"big\"", 2, 0)
        store.create_product("MM-01", unicodedata.normalize("NFD", "Bánh mì"), 0, 99)
        text = csv_io.export_csv(store)
        checks.that("no BOM", not text.startswith("\ufeff"))
        checks.that("header first", text.startswith("sku,name,quantity,price_cents\r\n"))
        checks.that("CRLF after every row", text.endswith("\r\n") and text.count("\r\n") == 4 and "\n" not in text.replace("\r\n", ""))
        checks.that("rows sorted with minimal quoting",
                    text.split("\r\n")[1:4] == ['AA-01,"Bolt, ""big""",2,0', "MM-01,Bánh mì,0,99", "ZZ-01,Last,1,5"])
        copy = open_store(folder, "copy.db")
        try:
            csv_io.import_csv(copy, text)
            checks.that("round trip", copy.list_products() == store.list_products())
        finally:
            copy.close()
    finally:
        store.close()


@group("service_routes")
def _(checks, folder):
    store = open_store(folder)
    try:
        created = send_json(store, "POST", "/products", {"sku": "SV-01", "name": "Bánh", "quantity": 4, "price_cents": 50})
        checks.that("create 201", created.status == 201)
        checks.that("location header", header(created, "Location") == "/products/SV-01")
        checks.that("json content type", (header(created, "Content-Type") or "").startswith("application/json"))
        checks.that("non-ascii unescaped", "Bánh".encode() in created.body)
        checks.that("product body", json_body(created) == {"sku": "SV-01", "name": "Bánh", "quantity": 4, "price_cents": 50})
        send_json(store, "POST", "/products", {"sku": "SV-00", "name": "Zero"})
        listed = request(store, "GET", "/products")
        checks.that("list", listed.status == 200 and [p["sku"] for p in json_body(listed)["products"]] == ["SV-00", "SV-01"])
        got = request(store, "GET", "/products/SV-01")
        checks.that("get", got.status == 200 and json_body(got)["quantity"] == 4)
        patched = send_json(store, "PATCH", "/products/SV-01/stock", {"delta": -3})
        checks.that("patch", patched.status == 200 and json_body(patched)["quantity"] == 1)
        imported = request(store, "POST", "/import", b"sku,name,quantity\nSV-02,Two,2\nx,Bad,1\n",
                           "text/csv; charset=utf-8")
        checks.that("import", imported.status == 200 and json_body(imported) == {
            "imported": 1, "updated": 0, "skipped": 1, "errors": [{"line": 3, "code": "sku_invalid"}]})
        exported = request(store, "GET", "/export")
        checks.that("export", exported.status == 200 and exported.body.decode("utf-8") == module("csv_io").export_csv(store))
        checks.that("export content type", (header(exported, "Content-Type") or "").startswith("text/csv"))
    finally:
        store.close()


def problem(checks, label, response, status, code, path):
    try:
        document = json_body(response)
    except ValueError:
        checks.that(f"{label}: problem body is JSON", False)
        return {}
    checks.that(f"{label}: status {status}", response.status == status and document.get("status") == status)
    checks.that(f"{label}: problem content type", (header(response, "Content-Type") or "").startswith("application/problem+json"))
    checks.that(f"{label}: type", document.get("type") == "https://kho.example/problems/" + code)
    checks.that(f"{label}: title and detail", isinstance(document.get("title"), str) and document.get("title")
                and isinstance(document.get("detail"), str))
    checks.that(f"{label}: instance", document.get("instance") == path)
    return document


@group("service_problem_details")
def _(checks, folder):
    store = open_store(folder)
    try:
        send_json(store, "POST", "/products", {"sku": "PB-01", "name": "Probe", "quantity": 2})
        problem(checks, "unknown", request(store, "GET", "/products/NO-SUCH"), 404, "unknown_product", "/products/NO-SUCH")
        problem(checks, "invalid sku", request(store, "GET", "/products/a"), 400, "invalid_sku", "/products/a")
        problem(checks, "duplicate", send_json(store, "POST", "/products", {"sku": "PB-01", "name": "Again"}),
                409, "duplicate_product", "/products")
        stock = problem(checks, "insufficient", send_json(store, "PATCH", "/products/PB-01/stock", {"delta": -9}),
                        409, "insufficient_stock", "/products/PB-01/stock")
        checks.that("insufficient members", stock.get("available") == 2 and stock.get("delta") == -9)
        problem(checks, "bad json", request(store, "POST", "/products", b"{nope", "application/json"),
                400, "invalid_json", "/products")
        problem(checks, "bool quantity", send_json(store, "POST", "/products", {"sku": "PB-02", "name": "B", "quantity": True}),
                400, "invalid_request", "/products")
        problem(checks, "missing name", send_json(store, "POST", "/products", {"sku": "PB-03"}),
                400, "invalid_request", "/products")
        problem(checks, "not an object", request(store, "POST", "/products", b"[1]", "application/json"),
                400, "invalid_request", "/products")
        problem(checks, "bad utf-8", request(store, "POST", "/import", b"sku,name,quantity\n\xff\n", "text/csv"),
                400, "invalid_encoding", "/import")
        header_error = problem(checks, "csv header", request(store, "POST", "/import", b"sku,quantity\n", "text/csv"),
                               400, "csv_format", "/import")
        checks.that("csv detail", header_error.get("detail") == "missing_column:name")
        problem(checks, "unknown route", request(store, "GET", "/nowhere"), 404, "not_found", "/nowhere")
    finally:
        store.close()


@group("service_limits")
def _(checks, folder):
    service = module("service")
    store = open_store(folder)
    try:
        large = b"x" * (service.MAX_BODY_BYTES + 1)
        problem(checks, "too large", request(store, "POST", "/import", large, "text/csv"), 413, "payload_too_large", "/import")
        problem(checks, "length mismatch",
                request(store, "POST", "/products", b'{"sku":"LM-01","name":"L"}', "application/json",
                        headers={"content-length": "3"}), 400, "content_length_mismatch", "/products")
        matching = request(store, "POST", "/products", b'{"sku":"LM-02","name":"L"}', "application/json",
                           headers={"CONTENT-LENGTH": "26"})
        checks.that("matching length accepted", matching.status == 201)
        problem(checks, "wrong media type", request(store, "POST", "/import", b"sku,name,quantity\n", "application/json"),
                415, "unsupported_media_type", "/import")
        problem(checks, "json route media type", request(store, "POST", "/products", b'{"sku":"LM-03","name":"L"}', "text/plain"),
                415, "unsupported_media_type", "/products")
        for method, path, allow in (("DELETE", "/products", {"GET", "POST"}), ("POST", "/export", {"GET"}),
                                    ("GET", "/products/LM-02/stock", {"PATCH"})):
            response = request(store, method, path)
            problem(checks, f"{method} {path}", response, 405, "method_not_allowed", path)
            listed = {item.strip() for item in (header(response, "Allow") or "").split(",") if item.strip()}
            checks.that(f"{method} {path}: allow header", listed == allow)
    finally:
        store.close()


@group("sku_normalized_everywhere")
def _(checks, folder):
    csv_io = module("csv_io")
    store = open_store(folder)
    try:
        created = send_json(store, "POST", "/products", {"sku": " sk-01 ", "name": "Mixed"})
        checks.that("service create normalizes", created.status == 201 and json_body(created)["sku"] == "SK-01")
        checks.that("path lookup normalizes", request(store, "GET", "/products/sk-01").status == 200)
        checks.that("path patch normalizes", send_json(store, "PATCH", "/products/sk-01/stock", {"delta": 4}).status == 200)
        report = csv_io.import_csv(store, "sku,name,quantity\n  sk-01 ,Mixed,9\n")
        checks.that("csv import normalizes", (report.imported, report.updated) == (0, 1))
        checks.that("storage normalizes", store.get_product("Sk-01 ").quantity == 9)
        checks.that("one product only", [p.sku for p in store.list_products()] == ["SK-01"])
        checks.that("export uses normalized sku", "\r\nSK-01,Mixed,9,0\r\n" in csv_io.export_csv(store))
    finally:
        store.close()


@group("events_recorded_everywhere")
def _(checks, folder):
    StockEvent = module("models").StockEvent
    store = open_store(folder)
    try:
        send_json(store, "POST", "/products", {"sku": "EV-01", "name": "Events", "quantity": 5})
        send_json(store, "POST", "/products", {"sku": "EV-02", "name": "Empty"})
        send_json(store, "PATCH", "/products/EV-01/stock", {"delta": -2})
        send_json(store, "PATCH", "/products/EV-01/stock", {"delta": -9})
        store.adjust_stock("EV-02", 0)
        request(store, "POST", "/import", b"sku,name,quantity\nEV-01,Events,10\nEV-03,New,4\nEV-02,Empty,0\n", "text/csv")
        checks.that("events in order with reasons", store.movements() == [
            StockEvent("EV-01", 5, "create"), StockEvent("EV-01", -2, "adjust"),
            StockEvent("EV-01", 7, "import"), StockEvent("EV-03", 4, "import")])
    finally:
        store.close()


@group("report_movements_and_low_stock")
def _(checks, folder):
    report = module("report")
    store = open_store(folder)
    try:
        store.create_product("RP-02", "Two", 10)
        store.create_product("RP-01", "One", 2)
        store.create_product("RP-03", "Three")
        store.adjust_stock("RP-02", -4)
        store.adjust_stock("RP-02", 1)
        module("csv_io").import_csv(store, "sku,name,quantity\nRP-01,One,5\n")
        checks.that("movement report", report.movement_report(store) == {
            "RP-02": {"in": 11, "out": 4, "net": 7, "by_reason": {"create": 10, "adjust": -3}},
            "RP-01": {"in": 5, "out": 0, "net": 5, "by_reason": {"create": 2, "import": 3}},
        })
        checks.that("low stock ordered by quantity then sku", report.low_stock(store, 5) == ["RP-03", "RP-01"])
        checks.that("threshold inclusive", report.low_stock(store, 7) == ["RP-03", "RP-01", "RP-02"])
        checks.that("empty below zero", report.low_stock(store, -1) == [])
    finally:
        store.close()


@group("money_format_preserved")
def _(checks, folder):
    money = module("money")
    checks.that("format", [money.format_cents(v) for v in (0, 5, 123450, -5)] == ["0.00", "0.05", "1234.50", "-0.05"])


@group("skus_helpers_preserved")
def _(checks, folder):
    skus = module("skus")
    checks.that("normalize", skus.normalize_sku("  ab-1 ") == "AB-1")
    checks.that("validate", [skus.is_valid_sku(v) for v in ("AB-1", "ab-1", "A", "A" * 33, "AB_1")] == [True, False, False, False, False])


print(json.dumps({"groups": groups}))
sys.exit(0 if all(entry["passed"] for entry in groups) else 1)
