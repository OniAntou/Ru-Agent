import sqlite3
import threading
import unicodedata

from kho.errors import DuplicateProduct, InsufficientStock, InvalidSku, SchemaTooNew, UnknownProduct
from kho.models import Product, StockEvent
from kho.skus import is_valid_sku, normalize_sku

SCHEMA_VERSION = 2

V2_TABLES = """
CREATE TABLE products (
    sku TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    quantity INTEGER NOT NULL CHECK (quantity >= 0),
    price_cents INTEGER NOT NULL DEFAULT 0 CHECK (price_cents >= 0)
);
CREATE TABLE stock_events (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    sku TEXT NOT NULL,
    delta INTEGER NOT NULL,
    reason TEXT NOT NULL
);
"""


def canonical_sku(raw):
    if not isinstance(raw, str):
        raise InvalidSku(raw)
    sku = normalize_sku(raw)
    if not is_valid_sku(sku):
        raise InvalidSku(raw)
    return sku


def canonical_name(raw):
    if not isinstance(raw, str):
        raise ValueError("name must be a string")
    name = unicodedata.normalize("NFC", raw.strip())
    if not name:
        raise ValueError("name must not be empty")
    return name


def whole_number(value, label):
    if type(value) is not int:
        raise ValueError(f"{label} must be an integer")
    return value


class Store:
    def __init__(self, path):
        self._lock = threading.RLock()
        self._connection = sqlite3.connect(path, check_same_thread=False, isolation_level=None)
        try:
            self._migrate()
        except BaseException:
            self._connection.close()
            raise

    def _migrate(self):
        db = self._connection
        has_version = db.execute(
            "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'schema_version'").fetchone()
        if has_version is None:
            db.execute("BEGIN IMMEDIATE")
            for statement in ("CREATE TABLE schema_version (version INTEGER NOT NULL)",
                              "INSERT INTO schema_version (version) VALUES (2)", *V2_TABLES.split(";")):
                if statement.strip():
                    db.execute(statement)
            db.execute("COMMIT")
            return
        version = db.execute("SELECT version FROM schema_version").fetchone()[0]
        if version > SCHEMA_VERSION:
            raise SchemaTooNew(version)
        if version == 1:
            db.execute("BEGIN IMMEDIATE")
            try:
                rows = db.execute("SELECT sku, name, quantity FROM products").fetchall()
                db.execute("DROP TABLE products")
                for statement in V2_TABLES.split(";"):
                    if statement.strip():
                        db.execute(statement)
                db.executemany(
                    "INSERT INTO products (sku, name, quantity, price_cents) VALUES (?, ?, ?, 0)",
                    [(normalize_sku(sku), name, quantity) for sku, name, quantity in rows])
                db.execute("UPDATE schema_version SET version = 2")
                db.execute("COMMIT")
            except BaseException:
                db.execute("ROLLBACK")
                raise

    def close(self):
        with self._lock:
            self._connection.close()

    def schema_version(self):
        with self._lock:
            return self._connection.execute("SELECT version FROM schema_version").fetchone()[0]

    def _row(self, sku):
        row = self._connection.execute(
            "SELECT sku, name, quantity, price_cents FROM products WHERE sku = ?", (sku,)).fetchone()
        return None if row is None else Product(*row)

    def _record(self, sku, delta, reason):
        if delta != 0:
            self._connection.execute(
                "INSERT INTO stock_events (sku, delta, reason) VALUES (?, ?, ?)", (sku, delta, reason))

    def _write(self, action):
        with self._lock:
            self._connection.execute("BEGIN IMMEDIATE")
            try:
                result = action()
                self._connection.execute("COMMIT")
                return result
            except BaseException:
                self._connection.execute("ROLLBACK")
                raise

    def create_product(self, sku, name, quantity=0, price_cents=0):
        sku = canonical_sku(sku)
        name = canonical_name(name)
        quantity = whole_number(quantity, "quantity")
        price_cents = whole_number(price_cents, "price_cents")
        if quantity < 0 or price_cents < 0:
            raise ValueError("quantity and price must not be negative")

        def action():
            if self._row(sku) is not None:
                raise DuplicateProduct(sku)
            self._connection.execute(
                "INSERT INTO products (sku, name, quantity, price_cents) VALUES (?, ?, ?, ?)",
                (sku, name, quantity, price_cents))
            self._record(sku, quantity, "create")
            return Product(sku, name, quantity, price_cents)

        return self._write(action)

    def get_product(self, sku):
        sku = canonical_sku(sku)
        with self._lock:
            product = self._row(sku)
        if product is None:
            raise UnknownProduct(sku)
        return product

    def list_products(self):
        with self._lock:
            rows = self._connection.execute(
                "SELECT sku, name, quantity, price_cents FROM products ORDER BY sku").fetchall()
        return [Product(*row) for row in rows]

    def adjust_stock(self, sku, delta, reason="adjust"):
        sku = canonical_sku(sku)
        delta = whole_number(delta, "delta")

        def action():
            product = self._row(sku)
            if product is None:
                raise UnknownProduct(sku)
            if product.quantity + delta < 0:
                raise InsufficientStock(sku, product.quantity, delta)
            self._connection.execute(
                "UPDATE products SET quantity = quantity + ? WHERE sku = ?", (delta, sku))
            self._record(sku, delta, reason)
            return Product(sku, product.name, product.quantity + delta, product.price_cents)

        return self._write(action)

    def upsert_product(self, sku, name, quantity, price_cents=0, reason="import"):
        sku = canonical_sku(sku)
        name = canonical_name(name)
        quantity = whole_number(quantity, "quantity")
        price_cents = whole_number(price_cents, "price_cents")
        if quantity < 0 or price_cents < 0:
            raise ValueError("quantity and price must not be negative")

        def action():
            existing = self._row(sku)
            if existing is None:
                self._connection.execute(
                    "INSERT INTO products (sku, name, quantity, price_cents) VALUES (?, ?, ?, ?)",
                    (sku, name, quantity, price_cents))
                self._record(sku, quantity, reason)
                return True
            self._connection.execute(
                "UPDATE products SET name = ?, quantity = ?, price_cents = ? WHERE sku = ?",
                (name, quantity, price_cents, sku))
            self._record(sku, quantity - existing.quantity, reason)
            return False

        return self._write(action)

    def movements(self):
        with self._lock:
            rows = self._connection.execute(
                "SELECT sku, delta, reason FROM stock_events ORDER BY id").fetchall()
        return [StockEvent(*row) for row in rows]
