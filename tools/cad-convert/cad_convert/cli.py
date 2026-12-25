"""Command line entry point: ``python -m cad_convert --input ... --output ...``.

stdout carries one JSON object per line (NDJSON): progress events while converting and a
final ``done`` or ``error`` event. Diagnostics that are not part of the protocol go to
stderr.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import sys
import time
import traceback
from pathlib import Path
from typing import Any, Callable, Dict, List, Optional, Sequence

from . import __version__
from .errors import CadConvertError, InvalidArgumentsError, InvalidInputError
from .formats import CLI_FORMAT_CHOICES, detect_format

ConverterFn = Callable[..., Any]


class _JsonArgumentParser(argparse.ArgumentParser):
    """argparse subclass that raises instead of printing usage and exiting."""

    def error(self, message: str) -> None:  # type: ignore[override]
        raise InvalidArgumentsError(message)


def build_parser() -> argparse.ArgumentParser:
    parser = _JsonArgumentParser(
        prog="python -m cad_convert",
        description=(
            "Convert DXF / STEP / IFC files to model.glb (Y-up, millimetres, right-handed) "
            "plus metadata.json. Progress is printed to stdout as NDJSON."
        ),
    )
    parser.add_argument("--input", required=True, help="Path to the source .dxf/.step/.stp/.ifc file")
    parser.add_argument("--output", required=True, help="Output directory for model.glb and metadata.json")
    parser.add_argument(
        "--format",
        default="auto",
        choices=list(CLI_FORMAT_CHOICES),
        help="Source format (default: auto-detect from extension and content)",
    )
    parser.add_argument(
        "--deflection",
        type=float,
        default=1.0,
        help="Tessellation / curve flattening tolerance in millimetres (default: 1.0)",
    )
    parser.add_argument(
        "--json-progress",
        action="store_true",
        help="Emit NDJSON progress lines on stdout (always on; accepted for explicitness)",
    )
    parser.add_argument("--version", action="version", version=f"cad-convert {__version__}")
    return parser


class _Emitter:
    def __init__(self, stream: Any, started: float) -> None:
        self._stream = stream
        self._started = started
        self.last_progress = 0.0

    def emit(self, stage: str, progress: float, message: Optional[str] = None, **extra: Any) -> None:
        payload: Dict[str, Any] = {
            "stage": stage,
            "progress": round(max(0.0, min(1.0, float(progress))), 4),
            "elapsedMs": int((time.perf_counter() - self._started) * 1000),
        }
        if message is not None:
            payload["message"] = message
        for key, value in extra.items():
            if value is not None:
                payload[key] = value
        self.last_progress = payload["progress"]
        self._stream.write(json.dumps(payload, ensure_ascii=False, separators=(",", ":")) + "\n")
        self._stream.flush()


def _sha256_of(path: Path) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for chunk in iter(lambda: handle.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _load_converter(source_format: str) -> ConverterFn:
    if source_format == "dxf":
        from .dxf_import import convert_dxf

        return convert_dxf
    if source_format == "step":
        from .step_import import convert_step

        return convert_step
    if source_format == "ifc":
        from .ifc_import import convert_ifc

        return convert_ifc
    raise InvalidArgumentsError(f"Unsupported format '{source_format}'.")


def convert_file(
    input_path: Path,
    output_dir: Path,
    *,
    source_format: str = "auto",
    deflection: float = 1.0,
    emit: Optional[Callable[..., None]] = None,
) -> Dict[str, Any]:
    """Run a full conversion and return the metadata document (also written to disk)."""
    from .scene import finalize, write_outputs

    started = time.perf_counter()
    emitter = _Emitter(sys.stdout, started)
    emit_fn = emit or emitter.emit
    input_path = Path(input_path)
    output_dir = Path(output_dir)

    if not math.isfinite(deflection) or deflection <= 0:
        raise InvalidArgumentsError("--deflection must be a positive finite number (millimetres).")
    if deflection > 1000.0:
        raise InvalidArgumentsError("--deflection must be <= 1000 mm.")
    if not input_path.exists():
        raise InvalidInputError(f"Input file not found: {input_path}")
    if not input_path.is_file():
        raise InvalidInputError(f"Input path is not a file: {input_path}")
    if output_dir.exists() and not output_dir.is_dir():
        raise InvalidInputError(f"Output path exists and is not a directory: {output_dir}")
    output_dir.mkdir(parents=True, exist_ok=True)
    for stale_name in ("model.glb", "metadata.json"):
        stale = output_dir / stale_name
        if stale.exists():
            try:
                stale.unlink()
            except OSError:
                pass

    size_bytes = input_path.stat().st_size
    if size_bytes == 0:
        raise InvalidInputError(f"Input file is empty: {input_path.name}")

    emit_fn("detect", 0.02, "Detecting input format")
    resolved_format = detect_format(input_path, source_format)
    emit_fn("detect", 0.05, f"Format: {resolved_format}")

    def progress(stage: str, value: float, message: Optional[str] = None) -> None:
        emit_fn(stage, value, message)

    converter = _load_converter(resolved_format)
    emit_fn("parse", 0.08, f"Converting {input_path.name}")
    result = converter(input_path, deflection=deflection, progress=progress)

    emit_fn("export", 0.85, "Writing model.glb")
    sha256 = _sha256_of(input_path)
    glb_bytes, metadata = finalize(result, source_path=input_path, sha256=sha256, size_bytes=size_bytes)
    glb_path, metadata_path = write_outputs(output_dir, glb_bytes, metadata)
    emit_fn("export", 0.97, "Writing metadata.json")
    emit_fn(
        "done",
        1.0,
        "Conversion complete",
        glb=str(glb_path.name),
        metadata=str(metadata_path.name),
        format=resolved_format,
        triangles=int(metadata["statistics"]["triangles"]),
        nodes=int(metadata["statistics"]["nodes"]),
        inserts=int(metadata["statistics"]["inserts"]),
        warnings=len(metadata["warnings"]),
    )
    return metadata


def main(argv: Optional[Sequence[str]] = None) -> int:
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")  # type: ignore[attr-defined]
        except Exception:
            pass
    emitter = _Emitter(sys.stdout, time.perf_counter())
    try:
        parser = build_parser()
        args = parser.parse_args(argv)
        convert_file(
            Path(args.input),
            Path(args.output),
            source_format=args.format,
            deflection=float(args.deflection),
        )
        return 0
    except CadConvertError as exc:
        emitter.emit(
            "error",
            emitter.last_progress,
            error=exc.message,
            code=exc.code,
            hint=exc.hint,
        )
        return exc.exit_code
    except KeyboardInterrupt:
        emitter.emit("error", emitter.last_progress, error="Conversion interrupted.", code="interrupted")
        return 130
    except Exception as exc:  # unexpected failure: report as JSON and keep the traceback on stderr
        traceback.print_exc(file=sys.stderr)
        emitter.emit(
            "error",
            emitter.last_progress,
            error=f"Unexpected converter failure: {exc}",
            code="internal_error",
        )
        return 1


if __name__ == "__main__":  # pragma: no cover
    raise SystemExit(main())
