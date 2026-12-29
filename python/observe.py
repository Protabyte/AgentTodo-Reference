"""Provisional native:python adapter; no answers or verdicts are computed."""

import argparse
import hashlib
import hmac
import importlib
import json
import math
from pathlib import Path
import re
import sys

from priority_binding import InvalidInput


def _type_name(value: object) -> str:
    native_type = type(value)
    return f"{native_type.__module__}.{native_type.__qualname__}"


def _json_native(value: object, active: set[int]) -> bool:
    """Recognize exact built-in values that JSON can record without coercion."""
    kind = type(value)
    if kind is type(None) or kind is bool or kind is str or kind is int:
        return True
    if kind is float:
        return math.isfinite(value)
    if kind is not list and kind is not dict:
        return False
    identity = id(value)
    if identity in active:
        return False
    active.add(identity)
    try:
        if kind is list:
            return all(_json_native(item, active) for item in value)
        return all(type(key) is str and _json_native(item, active)
                   for key, item in value.items())
    finally:
        active.remove(identity)


def _describe(value: object) -> dict:
    """Keep native type and repr; keep the value itself when JSON is lossless."""
    description = {"native_type": _type_name(value)}
    if type(value) is dict and all(type(key) is str for key in value):
        description["native_member_types"] = {
            key: _type_name(item) for key, item in value.items()
        }
    try:
        description["native_repr"] = repr(value)
    except Exception as error:
        description["repr_error_type"] = _type_name(error)
    try:
        if _json_native(value, set()):
            # Verify transportability (e.g. very long int serialization may
            # itself raise in Python 3.11+) before retaining the exact value.
            json.dumps(value, ensure_ascii=True, allow_nan=False)
            description["value"] = value
    except (ValueError, TypeError, OverflowError, RecursionError) as error:
        description["serialization_error_type"] = _type_name(error)
    return description


def _output_shape(value: object) -> bool:
    """Check the declared native return shape, not an expected case answer."""
    return (type(value) is dict
            and all(type(key) is str for key in value)
            and value.keys() == {"score", "class"}
            and type(value["score"]) is int
            and 0 <= value["score"] <= 100
            and type(value["class"]) is str
            and value["class"] in {"low", "normal", "high", "urgent"})


def _observation(subject, raw: bytes) -> dict:
    # The only subject call. The same object read from the fixture is passed
    # without decoding, parsing, trimming, re-encoding, or copying it.
    try:
        returned = subject(raw)
    except Exception as error:
        if type(error) is InvalidInput:
            return {"failure": "invalid-input"}
        return {"unexpected_error": _describe(error)}
    # Do not coerce a mismatched shape into the schema's observation shape.
    if _output_shape(returned):
        return {"result": returned}
    return {"unexpected_return": _describe(returned)}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixture", type=Path)
    parser.add_argument("expected_sha256", help="SHA-256 hex, optionally prefixed sha256:")
    parser.add_argument("--subject", default="agenttodo_priority",
                        help="Importable module exposing score(bytes)")
    args = parser.parse_args()

    wanted = args.expected_sha256.removeprefix("sha256:")
    if re.fullmatch(r"[0-9a-fA-F]{64}", wanted) is None:
        parser.error("expected_sha256 must contain 64 hexadecimal digits")
    try:
        raw = args.fixture.read_bytes()
    except OSError as error:
        parser.error(f"fixture read failed: {error}")
    actual = hashlib.sha256(raw).hexdigest()
    if not hmac.compare_digest(actual, wanted.lower()):
        parser.error(f"fixture SHA-256 mismatch: actual {actual}")

    # Import/setup errors are not calls to the subject and produce no
    # observation. They remain visible through process status and stderr.
    subject = importlib.import_module(args.subject).score
    if not callable(subject):
        parser.error("subject score is not callable")
    observation = _observation(subject, raw)
    sys.stdout.write(json.dumps(observation, ensure_ascii=True, allow_nan=False) + "\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
