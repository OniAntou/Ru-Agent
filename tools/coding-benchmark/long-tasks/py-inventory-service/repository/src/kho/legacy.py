"""The version 1 database layout, kept so older stores can be created and migrated."""
import sqlite3

V1_SCHEMA_SQL = """
CREATE TABLE schema_version (version INTEGER NOT NULL);
INSERT INTO schema_version (version) VALUES (1);
CREATE TABLE products (
    sku TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    quantity INTEGER NOT NULL
);
"""


def create_v1_database(path, rows):
    """Creates a version 1 database at path holding (sku, name, quantity) rows as given."""
    connection = sqlite3.connect(path)
    try:
        connection.executescript(V1_SCHEMA_SQL)
        connection.executemany("INSERT INTO products (sku, name, quantity) VALUES (?, ?, ?)", rows)
        connection.commit()
    finally:
        connection.close()
