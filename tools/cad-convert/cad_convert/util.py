"""Small numeric / colour helpers shared by the importers and the exporter."""

from __future__ import annotations

import math
from typing import Iterable, Optional, Sequence, Tuple

import numpy as np


def empty_geometry_arrays() -> Tuple[np.ndarray, np.ndarray]:
    return np.zeros((0, 3), dtype=np.float32), np.zeros((0, 3), dtype=np.uint32)


def zup_to_yup(points: np.ndarray) -> np.ndarray:
    """Convert Z-up right-handed coordinates (CAD) to Y-up (glTF): (x, y, z) -> (x, z, -y)."""
    p = np.asarray(points, dtype=np.float32)
    if p.size == 0:
        return p.reshape(0, 3)
    p = p.reshape(-1, 3)
    out = np.empty_like(p)
    out[:, 0] = p[:, 0]
    out[:, 1] = p[:, 2]
    out[:, 2] = -p[:, 1]
    return out


def compute_vertex_normals(positions: np.ndarray, indices: np.ndarray) -> np.ndarray:
    """Area-weighted smooth vertex normals for a triangle soup with shared vertices."""
    p = np.asarray(positions, dtype=np.float64).reshape(-1, 3)
    tri = np.asarray(indices, dtype=np.int64).reshape(-1, 3)
    normals = np.zeros_like(p)
    if len(tri) and len(p):
        a = p[tri[:, 0]]
        b = p[tri[:, 1]]
        c = p[tri[:, 2]]
        face = np.cross(b - a, c - a)
        for k in range(3):
            np.add.at(normals, tri[:, k], face)
    lengths = np.linalg.norm(normals, axis=1, keepdims=True)
    valid = lengths[:, 0] > 1e-12
    normals[valid] /= lengths[valid]
    normals[~valid] = (0.0, 1.0, 0.0)
    return normals.astype(np.float32)


def hex_to_rgb(hex_color: str) -> Tuple[int, int, int]:
    value = (hex_color or "").strip().lstrip("#")
    if len(value) == 3:
        value = "".join(ch * 2 for ch in value)
    if len(value) != 6:
        return (180, 188, 200)
    try:
        return (int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16))
    except ValueError:
        return (180, 188, 200)


def rgb_to_hex(rgb: Sequence[int]) -> str:
    r, g, b = (max(0, min(255, int(round(float(c))))) for c in tuple(rgb)[:3])
    return f"#{r:02x}{g:02x}{b:02x}"


def _srgb_channel_to_linear(c: float) -> float:
    c = max(0.0, min(1.0, c))
    if c <= 0.04045:
        return c / 12.92
    return ((c + 0.055) / 1.055) ** 2.4


def linear_rgba_from_hex(hex_color: str, opacity: float = 1.0) -> Tuple[float, float, float, float]:
    """sRGB hex colour -> linear RGBA tuple for glTF ``baseColorFactor``."""
    r, g, b = hex_to_rgb(hex_color)
    alpha = max(0.0, min(1.0, float(opacity)))
    return (
        _srgb_channel_to_linear(r / 255.0),
        _srgb_channel_to_linear(g / 255.0),
        _srgb_channel_to_linear(b / 255.0),
        alpha,
    )


def normalize_hex(value: Optional[str], fallback: str = "#b4bcc8") -> str:
    if not value:
        return fallback
    value = value.strip()
    if not value.startswith("#"):
        value = "#" + value
    if len(value) == 4:
        value = "#" + "".join(ch * 2 for ch in value[1:])
    if len(value) != 7:
        return fallback
    try:
        int(value[1:], 16)
    except ValueError:
        return fallback
    return value.lower()


def bbox_of_points(points: np.ndarray) -> Optional[Tuple[np.ndarray, np.ndarray]]:
    p = np.asarray(points, dtype=np.float64).reshape(-1, 3)
    if not len(p):
        return None
    return p.min(axis=0), p.max(axis=0)


def union_bbox(
    a: Optional[Tuple[np.ndarray, np.ndarray]], b: Optional[Tuple[np.ndarray, np.ndarray]]
) -> Optional[Tuple[np.ndarray, np.ndarray]]:
    if a is None:
        return b
    if b is None:
        return a
    return np.minimum(a[0], b[0]), np.maximum(a[1], b[1])


def bbox_to_json(bbox: Optional[Tuple[np.ndarray, np.ndarray]]) -> Optional[dict]:
    if bbox is None:
        return None
    lo, hi = bbox
    return {
        "min": [round(float(v), 6) for v in lo],
        "max": [round(float(v), 6) for v in hi],
    }


def clean_float(value: float, digits: int = 6) -> float:
    if value is None or (isinstance(value, float) and (math.isnan(value) or math.isinf(value))):
        return 0.0
    return round(float(value), digits)
