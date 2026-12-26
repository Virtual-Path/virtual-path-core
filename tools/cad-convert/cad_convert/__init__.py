"""Virtual Path Core CAD conversion sidecar.

Converts DXF / STEP / IFC files into a Y-up, millimetre, right-handed GLB plus a
``metadata.json`` description of the source structure (layers, assemblies, spatial
hierarchy, block placeholders, bounding boxes, triangle counts and warnings).
"""

__version__ = "0.1.0"

SCHEMA_VERSION = "1.0"
