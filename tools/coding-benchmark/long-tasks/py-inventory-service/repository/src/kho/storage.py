SCHEMA_VERSION = 2


class Store:
    def __init__(self, path):
        raise NotImplementedError

    def close(self):
        raise NotImplementedError

    def schema_version(self):
        raise NotImplementedError

    def create_product(self, sku, name, quantity=0, price_cents=0):
        raise NotImplementedError

    def get_product(self, sku):
        raise NotImplementedError

    def list_products(self):
        raise NotImplementedError

    def adjust_stock(self, sku, delta, reason="adjust"):
        raise NotImplementedError

    def upsert_product(self, sku, name, quantity, price_cents=0, reason="import"):
        raise NotImplementedError

    def movements(self):
        raise NotImplementedError
