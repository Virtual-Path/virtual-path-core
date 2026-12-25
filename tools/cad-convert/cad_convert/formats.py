"""Input format detection (explicit flag, extension and content sniffing)."""

from __future__ import annotations

from pathlib import Path

from .errors import UnsupportedFormatError

SUPPORTED_FORMATS = ("dxf", "step", "ifc")
CLI_FORMAT_CHOICES = ("auto",) + SUPPORTED_FORMATS

_EXTENSION_MAP = {
    ".dxf": "dxf",
    ".step": "step",
    ".stp": "step",
    ".p21": "step",
    ".ifc": "ifc",
}

_DWG_HINT = (
    "Convert the DWG to DXF first (AutoCAD: Save As -> DXF, or use the free ODA File Converter / "
    "LibreDWG dwg2dxf), then import the .dxf file. Native DWG parsing is not part of this converter slice."
)


def detect_format(path: Path, requested: str = "auto") -> str:
    """Return ``dxf`` / ``step`` / ``ifc`` for ``path``, raising UnsupportedFormatError otherwise."""
    path = Path(path)
    requested = (requested or "auto").strip().lower()
    if requested != "auto":
        if requested not in SUPPORTED_FORMATS:
            raise UnsupportedFormatError(
                f"Unsupported format '{requested}'. Supported values: auto, dxf, step, ifc."
            )
        return requested

    suffix = path.suffix.lower()
    if suffix == ".dwg":
        raise UnsupportedFormatError(
            "DWG files are not supported by cad-convert yet.",
            hint=_DWG_HINT,
        )
    if suffix in _EXTENSION_MAP:
        return _EXTENSION_MAP[suffix]

    try:
        with open(path, "rb") as handle:
            head = handle.read(65536)
    except OSError:
        head = b""

    if head.startswith(b"AutoCAD Binary DXF"):
        raise UnsupportedFormatError(
            "Binary DXF files are not supported; save the drawing as an ASCII DXF file and retry."
        )
    if head.lstrip().startswith(b"ISO-10303-21"):
        upper = head.upper()
        if b"FILE_SCHEMA" in upper and b"IFC" in upper:
            return "ifc"
        return "step"
    if b"SECTION" in head and (b"HEADER" in head or b"ENTITIES" in head or b"ACADVER" in head):
        return "dxf"

    raise UnsupportedFormatError(
        f"Could not detect the CAD format of '{path.name}'. Supported formats: DXF, STEP (.step/.stp), IFC.",
        hint="Pass --format dxf|step|ifc explicitly. DWG must be converted to DXF first.",
    )
