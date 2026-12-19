import csv
import io
import re
import unicodedata

from kho.errors import CsvFormatError
from kho.models import ImportReport, RowError
from kho.skus import is_valid_sku, normalize_sku

REQUIRED = ("sku", "name", "quantity")
INTEGER = re.compile(r"\s*[+-]?\d+\s*\Z")


def _integer(cell):
    return int(cell) if INTEGER.match(cell) else None


def _check(row, columns):
    def cell(name):
        index = columns.get(name)
        return row[index] if index is not None and index < len(row) else ""

    sku = normalize_sku(cell("sku"))
    if not is_valid_sku(sku):
        return "sku_invalid", None
    name = unicodedata.normalize("NFC", cell("name").strip())
    if not name:
        return "name_missing", None
    quantity = _integer(cell("quantity"))
    if quantity is None:
        return "quantity_not_integer", None
    if quantity < 0:
        return "quantity_negative", None
    price_cell = cell("price_cents")
    price = 0
    if price_cell.strip():
        price = _integer(price_cell)
        if price is None:
            return "price_not_integer", None
        if price < 0:
            return "price_negative", None
    return None, (sku, name, quantity, price)


def import_csv(store, text):
    if text.startswith("\ufeff"):
        text = text[1:]
    records = list(csv.reader(io.StringIO(text, newline="")))
    if not records:
        raise CsvFormatError("missing_column:sku")
    columns = {}
    for index, name in enumerate(records[0]):
        columns.setdefault(name.strip().lower(), index)
    for name in REQUIRED:
        if name not in columns:
            raise CsvFormatError("missing_column:" + name)

    errors, winners = {}, {}
    for number, row in enumerate(records[1:], start=2):
        if all(not field.strip() for field in row):
            continue
        code, values = _check(row, columns)
        if code is not None:
            errors[number] = code
            continue
        sku = values[0]
        if sku in winners:
            errors[winners[sku][0]] = "duplicate_overridden"
        winners[sku] = (number, values)

    imported = updated = 0
    for _, (sku, name, quantity, price) in sorted(winners.values()):
        if store.upsert_product(sku, name, quantity, price, reason="import"):
            imported += 1
        else:
            updated += 1
    report_errors = tuple(RowError(line, code) for line, code in sorted(errors.items()))
    return ImportReport(imported, updated, len(report_errors), report_errors)


def export_csv(store):
    output = io.StringIO(newline="")
    writer = csv.writer(output, lineterminator="\r\n")
    writer.writerow(["sku", "name", "quantity", "price_cents"])
    for product in store.list_products():
        writer.writerow([product.sku, product.name, product.quantity, product.price_cents])
    return output.getvalue()
