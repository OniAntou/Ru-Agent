import json
import re

from kho.csv_io import export_csv, import_csv
from kho.errors import CsvFormatError, InsufficientStock, KhoError
from kho.models import Response

MAX_BODY_BYTES = 1_048_576
PROBLEM_TYPE_BASE = "https://kho.example/problems/"

STATUS = {
    "invalid_sku": 400, "unknown_product": 404, "duplicate_product": 409, "insufficient_stock": 409,
    "csv_format": 400, "schema_too_new": 500,
}
TITLES = {
    "payload_too_large": "Payload too large", "content_length_mismatch": "Content-Length mismatch",
    "unsupported_media_type": "Unsupported media type", "invalid_encoding": "Body is not UTF-8",
    "invalid_json": "Body is not valid JSON", "invalid_request": "Invalid request",
    "invalid_sku": "Invalid SKU", "unknown_product": "Unknown product",
    "duplicate_product": "Product already exists", "insufficient_stock": "Insufficient stock",
    "csv_format": "Malformed CSV", "not_found": "Not found", "method_not_allowed": "Method not allowed",
    "schema_too_new": "Database too new",
}
ROUTES = (
    (re.compile(r"/products\Z"), ("GET", "POST")),
    (re.compile(r"/products/([^/]+)\Z"), ("GET",)),
    (re.compile(r"/products/([^/]+)/stock\Z"), ("PATCH",)),
    (re.compile(r"/import\Z"), ("POST",)),
    (re.compile(r"/export\Z"), ("GET",)),
)


class Problem(Exception):
    def __init__(self, status, code, detail="", headers=None, extra=None):
        super().__init__(code)
        self.status, self.code, self.detail = status, code, detail
        self.headers, self.extra = headers or {}, extra or {}


def _json(status, document, headers=None):
    body = json.dumps(document, ensure_ascii=False).encode("utf-8")
    return _response(status, {"Content-Type": "application/json; charset=utf-8", **(headers or {})}, body)


def _response(status, headers, body):
    return Response(status, headers, body)


def _problem(problem, path):
    document = {"type": PROBLEM_TYPE_BASE + problem.code, "title": TITLES.get(problem.code, problem.code),
                "status": problem.status, "detail": problem.detail, "instance": path, **problem.extra}
    body = json.dumps(document, ensure_ascii=False).encode("utf-8")
    return _response(problem.status, {"Content-Type": "application/problem+json", **problem.headers}, body)


def _product(product):
    return {"sku": product.sku, "name": product.name, "quantity": product.quantity,
            "price_cents": product.price_cents}


def _media_type(headers):
    return headers.get("content-type", "").split(";", 1)[0].strip().lower()


def _text(headers, body, media_type):
    if _media_type(headers) != media_type:
        raise Problem(415, "unsupported_media_type", f"expected {media_type}")
    try:
        return body.decode("utf-8")
    except UnicodeDecodeError:
        raise Problem(400, "invalid_encoding", "body is not UTF-8") from None


def _object(headers, body):
    text = _text(headers, body, "application/json")
    try:
        document = json.loads(text)
    except ValueError:
        raise Problem(400, "invalid_json", "body is not valid JSON") from None
    if not isinstance(document, dict):
        raise Problem(400, "invalid_request", "body must be a JSON object")
    return document


def _field(document, name, kind, required=True, default=None):
    if name not in document:
        if required:
            raise Problem(400, "invalid_request", f"missing field: {name}")
        return default
    value = document[name]
    if kind is int and type(value) is not int or kind is str and not isinstance(value, str):
        raise Problem(400, "invalid_request", f"wrong type for field: {name}")
    return value


def _dispatch(store, method, path, headers, body):
    for pattern, methods in ROUTES:
        match = pattern.match(path)
        if match is None:
            continue
        if method not in methods:
            raise Problem(405, "method_not_allowed", f"{method} is not allowed on {path}",
                          headers={"Allow": ", ".join(methods)})
        if path == "/products" and method == "GET":
            return _json(200, {"products": [_product(p) for p in store.list_products()]})
        if path == "/products":
            document = _object(headers, body)
            sku = _field(document, "sku", str)
            name = _field(document, "name", str)
            quantity = _field(document, "quantity", int, required=False, default=0)
            price = _field(document, "price_cents", int, required=False, default=0)
            try:
                product = store.create_product(sku, name, quantity, price)
            except ValueError as error:
                raise Problem(400, "invalid_request", str(error)) from None
            return _json(201, _product(product), {"Location": "/products/" + product.sku})
        if path.endswith("/stock"):
            document = _object(headers, body)
            delta = _field(document, "delta", int)
            return _json(200, _product(store.adjust_stock(match.group(1), delta)))
        if path.startswith("/products/"):
            return _json(200, _product(store.get_product(match.group(1))))
        if path == "/import":
            report = import_csv(store, _text(headers, body, "text/csv"))
            return _json(200, {"imported": report.imported, "updated": report.updated, "skipped": report.skipped,
                               "errors": [{"line": error.line, "code": error.code} for error in report.errors]})
        return _response(200, {"Content-Type": "text/csv; charset=utf-8"}, export_csv(store).encode("utf-8"))
    raise Problem(404, "not_found", f"no route for {path}")


def handle(store, method, path, headers, body):
    headers = {str(name).lower(): str(value) for name, value in dict(headers).items()}
    try:
        if len(body) > MAX_BODY_BYTES:
            raise Problem(413, "payload_too_large", f"body exceeds {MAX_BODY_BYTES} bytes")
        declared = headers.get("content-length")
        if declared is not None and declared.strip() != str(len(body)):
            raise Problem(400, "content_length_mismatch", "Content-Length does not match the body")
        try:
            return _dispatch(store, method.upper(), path, headers, body)
        except InsufficientStock as error:
            raise Problem(409, error.code, str(error), extra={"available": error.available, "delta": error.delta}) from None
        except CsvFormatError as error:
            raise Problem(400, error.code, error.detail) from None
        except KhoError as error:
            raise Problem(STATUS.get(error.code, 500), error.code, str(error)) from None
    except Problem as problem:
        return _problem(problem, path)
