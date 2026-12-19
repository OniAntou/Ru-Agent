import re

SKU_PATTERN = re.compile(r"[A-Z0-9-]{3,32}")


def normalize_sku(raw: str) -> str:
    """The one canonical form of a SKU: surrounding whitespace removed, upper case."""
    return raw.strip().upper()


def is_valid_sku(sku: str) -> bool:
    """True for an already normalized SKU of 3 to 32 characters from A-Z, 0-9 and '-'."""
    return SKU_PATTERN.fullmatch(sku) is not None
