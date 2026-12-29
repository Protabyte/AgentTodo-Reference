"""Public error type for the provisional native Python byte binding."""


class InvalidInput(ValueError):
    """Stable invalid-input category; no result is returned on this error."""

    category = "invalid-input"

    def __init__(self) -> None:
        super().__init__(self.category)
