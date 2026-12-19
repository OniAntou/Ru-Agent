def format_cents(cents: int) -> str:
    """Formats an integer amount of cents as a decimal string: 123450 -> '1234.50'."""
    sign = "-" if cents < 0 else ""
    whole, rest = divmod(abs(cents), 100)
    return f"{sign}{whole}.{rest:02d}"
