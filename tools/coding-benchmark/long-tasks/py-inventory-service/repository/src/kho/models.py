from dataclasses import dataclass, field


@dataclass(frozen=True)
class Product:
    sku: str
    name: str
    quantity: int
    price_cents: int


@dataclass(frozen=True)
class StockEvent:
    sku: str
    delta: int
    reason: str  # "create", "adjust" or "import"


@dataclass(frozen=True)
class RowError:
    line: int
    code: str


@dataclass(frozen=True)
class ImportReport:
    imported: int
    updated: int
    skipped: int
    errors: tuple = ()  # RowError values, sorted by line


@dataclass(frozen=True)
class Response:
    status: int
    headers: dict = field(default_factory=dict)
    body: bytes = b""
