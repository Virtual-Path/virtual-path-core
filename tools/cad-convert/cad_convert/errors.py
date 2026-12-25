"""Structured errors raised by the converter (reported as JSON error lines by the CLI)."""

from __future__ import annotations

from typing import Optional


class CadConvertError(Exception):
    """Base class for all expected conversion failures."""

    code = "conversion_failed"
    exit_code = 1

    def __init__(self, message: str, *, code: Optional[str] = None, hint: Optional[str] = None):
        super().__init__(message)
        self.message = message
        if code is not None:
            self.code = code
        self.hint = hint


class InvalidInputError(CadConvertError):
    code = "invalid_input"


class UnsupportedFormatError(CadConvertError):
    code = "unsupported_format"


class DependencyMissingError(CadConvertError):
    code = "dependency_missing"


class InvalidArgumentsError(CadConvertError):
    code = "invalid_arguments"
    exit_code = 2
