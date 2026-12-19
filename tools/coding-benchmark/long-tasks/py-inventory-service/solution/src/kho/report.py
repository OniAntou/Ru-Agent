def movement_report(store):
    report = {}
    for event in store.movements():
        entry = report.setdefault(event.sku, {"in": 0, "out": 0, "net": 0, "by_reason": {}})
        if event.delta > 0:
            entry["in"] += event.delta
        else:
            entry["out"] -= event.delta
        entry["net"] = entry["in"] - entry["out"]
        entry["by_reason"][event.reason] = entry["by_reason"].get(event.reason, 0) + event.delta
    return report


def low_stock(store, threshold):
    products = [product for product in store.list_products() if product.quantity <= threshold]
    return [product.sku for product in sorted(products, key=lambda product: (product.quantity, product.sku))]
