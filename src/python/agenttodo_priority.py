"""Provisional agenttodo.priority 0.2.0-draft.2 native:python subject."""

from json import JSONDecodeError, JSONDecoder

from priority_binding import InvalidInput

__all__ = ["InvalidInput", "score"]


class _Text:
    """Recognize the restricted valid JSON document, without coercing values."""

    _whitespace = " \t\r\n"  # RFC 8259 JSON whitespace, not Unicode whitespace.
    _string_decoder = JSONDecoder(strict=True)

    def __init__(self, text: str) -> None:
        self.text = text
        self.position = 0

    def skip_whitespace(self) -> None:
        while (self.position < len(self.text)
               and self.text[self.position] in self._whitespace):
            self.position += 1

    def consume(self, literal: str) -> bool:
        self.skip_whitespace()
        if self.text.startswith(literal, self.position):
            self.position += len(literal)
            return True
        return False

    def require(self, literal: str) -> None:
        if not self.consume(literal):
            raise InvalidInput()

    def member_name(self) -> str:
        self.skip_whitespace()
        if not self.text.startswith('"', self.position):
            raise InvalidInput()
        # Only a JSON string is decoded, preserving the object member stream
        # so that no duplicate disappears into a parsed dictionary.
        try:
            name, end = self._string_decoder.raw_decode(self.text, self.position)
        except JSONDecodeError:
            raise InvalidInput() from None
        self.position = end
        return name

    def unsigned_integer(self, maximum: int) -> int:
        self.skip_whitespace()
        start = self.position
        while (self.position < len(self.text)
               and "0" <= self.text[self.position] <= "9"):
            self.position += 1
        length = self.position - start
        if length == 0 or (length > 1 and self.text[start] == "0"):
            raise InvalidInput()
        # Reject overlong or out-of-range tokens before calling int(), so
        # neither a machine bound nor Python's integer-string limit applies.
        limit = str(maximum)
        if length > len(limit):
            raise InvalidInput()
        spelling = self.text[start:self.position]
        if length == len(limit) and spelling > limit:
            raise InvalidInput()
        # Any suffix, including a fraction or exponent, is rejected by the
        # caller's mandatory comma-or-closing-brace syntax.
        return int(spelling)

    def boolean(self) -> bool:
        if self.consume("true"):
            return True
        if self.consume("false"):
            return False
        raise InvalidInput()

    def finish(self) -> None:
        self.skip_whitespace()
        if self.position != len(self.text):
            raise InvalidInput()


def _members(raw: bytes) -> dict[str, int | bool]:
    # The published Python interface takes bytes, not a predecoded string,
    # a buffer object, or parsed values. Other Python argument types are
    # caller misuse, not a JSON-text failure.
    if type(raw) is not bytes:
        raise TypeError("score requires bytes")
    try:
        text = _Text(raw.decode("utf-8", errors="strict"))
    except UnicodeDecodeError:
        raise InvalidInput() from None

    maxima = {"importance": 10, "urgency": 10, "overdueDays": 36500}
    members: dict[str, int | bool] = {}
    text.require("{")
    # Four required members imply that the empty object is invalid.
    while True:
        name = text.member_name()
        if name in members or (name not in maxima and name != "blocked"):
            raise InvalidInput()
        text.require(":")
        if name == "blocked":
            members[name] = text.boolean()
        else:
            members[name] = text.unsigned_integer(maxima[name])
        if text.consume("}"):
            break
        text.require(",")
    text.finish()
    if len(members) != 4:
        raise InvalidInput()
    return members


def score(raw: bytes) -> dict[str, int | str]:
    """Return a native result dict or raise exactly InvalidInput for invalid text."""
    members = _members(raw)
    total = (4 * members["importance"] + 4 * members["urgency"]
             + min(20, 2 * members["overdueDays"])
             - (15 if members["blocked"] else 0))
    total = min(100, max(0, total))
    if total <= 24:
        priority_class = "low"
    elif total <= 49:
        priority_class = "normal"
    elif total <= 74:
        priority_class = "high"
    else:
        priority_class = "urgent"
    return {"score": total, "class": priority_class}
