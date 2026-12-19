class KhoError(Exception):
    """Base error. code is the stable machine-readable name used in problem types."""

    code = "kho_error"


class InvalidSku(KhoError):
    code = "invalid_sku"

    def __init__(self, sku):
        super().__init__(f"invalid SKU: {sku!r}")
        self.sku = sku


class UnknownProduct(KhoError):
    code = "unknown_product"

    def __init__(self, sku):
        super().__init__(f"unknown product: {sku}")
        self.sku = sku


class DuplicateProduct(KhoError):
    code = "duplicate_product"

    def __init__(self, sku):
        super().__init__(f"product already exists: {sku}")
        self.sku = sku


class InsufficientStock(KhoError):
    code = "insufficient_stock"

    def __init__(self, sku, available, delta):
        super().__init__(f"{sku}: {available} available, change {delta}")
        self.sku = sku
        self.available = available
        self.delta = delta


class CsvFormatError(KhoError):
    code = "csv_format"

    def __init__(self, detail):
        super().__init__(detail)
        self.detail = detail


class SchemaTooNew(KhoError):
    code = "schema_too_new"

    def __init__(self, version):
        super().__init__(f"database schema version {version} is newer than this build")
        self.version = version
