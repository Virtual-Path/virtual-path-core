"""Programmatic sample builders for the converter tests (no binary fixtures are committed)."""

from __future__ import annotations

import sys
from pathlib import Path
from typing import Optional


def dxf_available() -> bool:
    try:
        import ezdxf  # noqa: F401
    except ImportError:
        return False
    return True


def make_floor_plan_dxf(path: Path, *, insunits: int = 4, scale: float = 1.0) -> Path:
    """A tiny 2D floor plan: walls, arc, bulged polyline, solid fill, text and two CNC block inserts."""
    import ezdxf

    path = Path(path)
    doc = ezdxf.new("R2018")
    doc.header["$INSUNITS"] = insunits
    doc.layers.add("WALLS", color=7)
    doc.layers.add("EQUIPMENT", color=3)
    doc.layers.add("NOTES", color=2)
    doc.layers.add("HIDDEN", color=1)
    msp = doc.modelspace()

    def p(x: float, y: float):
        return (x * scale, y * scale)

    msp.add_line(p(0, 0), p(10000, 0), dxfattribs={"layer": "WALLS"})
    msp.add_lwpolyline(
        [p(0, 0), p(0, 6000), p(8000, 6000), p(8000, 0)],
        close=True,
        dxfattribs={"layer": "WALLS"},
    )
    msp.add_circle(p(2000, 2000), radius=500 * scale, dxfattribs={"layer": "WALLS"})
    msp.add_arc(p(5000, 3000), radius=800 * scale, start_angle=0, end_angle=180, dxfattribs={"layer": "WALLS"})
    msp.add_lwpolyline(
        [
            (1000 * scale, 1000 * scale, 0.0, 0.0, 0.5),
            (3000 * scale, 1000 * scale, 0.0, 0.0, 0.0),
        ],
        format="xyseb",
        dxfattribs={"layer": "WALLS"},
    )
    msp.add_solid(
        [p(6000, 1000), p(7000, 1000), p(6000, 2000), p(7000, 2000)],
        dxfattribs={"layer": "WALLS"},
    )

    text = msp.add_text("CNC CELL", dxfattribs={"layer": "NOTES", "height": 250 * scale})
    text.set_placement(p(1000, 4500))
    msp.add_mtext("LINE A", dxfattribs={"layer": "NOTES", "char_height": 200 * scale, "insert": p(1000, 5000)})

    block = doc.blocks.new(name="CNC_850", base_point=(0, 0))
    block.add_lwpolyline([(-600, -500), (600, -500), (600, 500), (-600, 500)], close=True)

    first = msp.add_blockref(
        "CNC_850",
        p(2500, 3000),
        dxfattribs={"layer": "EQUIPMENT", "rotation": 90.0, "xscale": 1.0, "yscale": 1.0},
    )
    first.add_attrib("EQ_TAG", "CNC-01", (0, 0), dxfattribs={"layer": "EQUIPMENT"})
    second = msp.add_blockref(
        "CNC_850",
        p(6000, 3000),
        dxfattribs={"layer": "EQUIPMENT", "rotation": 0.0, "xscale": 2.0, "yscale": 1.5},
    )
    second.add_attrib("EQ_TAG", "CNC-02", (0, 0), dxfattribs={"layer": "EQUIPMENT"})

    msp.add_line(p(0, 7000), p(1000, 7000), dxfattribs={"layer": "HIDDEN"})
    doc.layers.get("HIDDEN").off()
    msp.add_point(p(500, 500), dxfattribs={"layer": "WALLS"})  # unsupported -> counted as skipped
    doc.saveas(str(path))
    return path


def make_simple_line_dxf(path: Path, *, insunits: int = 4, start=(0.0, 0.0), end=(1000.0, 0.0)) -> Path:
    import ezdxf

    path = Path(path)
    doc = ezdxf.new("R2018")
    doc.header["$INSUNITS"] = insunits
    msp = doc.modelspace()
    msp.add_line(start, end, dxfattribs={"layer": "0"})
    doc.saveas(str(path))
    return path


def ifc_available() -> bool:
    try:
        import ifcopenshell  # noqa: F401
        import ifcopenshell.api  # noqa: F401
        import ifcopenshell.geom  # noqa: F401
    except ImportError:
        return False
    return True


def ocp_available() -> bool:
    try:
        import OCP.STEPCAFControl  # noqa: F401
    except ImportError:
        return False
    return True


def make_small_ifc(
    path: Path,
    *,
    length_unit: str = "MILLIMETERS",
    is_metric: bool = True,
    scale: float = 1.0,
) -> Path:
    """A tiny IFC4 model: Project > Site > Building > Storey with a wall, a column and a ghost element."""
    import ifcopenshell
    import ifcopenshell.api

    path = Path(path)
    model = ifcopenshell.file(schema="IFC4")

    def run(usecase: str, **kwargs):
        return ifcopenshell.api.run(usecase, model, **kwargs)

    project = run("root.create_entity", ifc_class="IfcProject", name="Demo Plant")
    run("unit.assign_unit", length={"is_metric": is_metric, "raw": length_unit})
    model_context = run("context.add_context", context_type="Model")
    body = run(
        "context.add_context",
        context_type="Model",
        context_identifier="Body",
        target_view="MODEL_VIEW",
        parent=model_context,
    )
    site = run("root.create_entity", ifc_class="IfcSite", name="Demo Site")
    building = run("root.create_entity", ifc_class="IfcBuilding", name="Hall A")
    storey = run("root.create_entity", ifc_class="IfcBuildingStorey", name="Storey 1")
    run("aggregate.assign_object", products=[site], relating_object=project)
    run("aggregate.assign_object", products=[building], relating_object=site)
    run("aggregate.assign_object", products=[storey], relating_object=building)

    def add_product(ifc_class: str, name: str, dims, color) -> None:
        product = run("root.create_entity", ifc_class=ifc_class, name=name)
        length, height, thickness = (d * scale for d in dims)
        representation = run(
            "geometry.add_wall_representation",
            context=body,
            length=length,
            height=height,
            thickness=thickness,
        )
        run("geometry.assign_representation", product=product, representation=representation)
        style = run("style.add_style", name=f"{name} style")
        run(
            "style.add_surface_style",
            style=style,
            ifc_class="IfcSurfaceStyleShading",
            attributes={"SurfaceColour": {"Name": None, "Red": color[0], "Green": color[1], "Blue": color[2]}},
        )
        run("style.assign_representation_styles", shape_representation=representation, styles=[style])
        run("spatial.assign_container", products=[product], relating_structure=storey)

    add_product("IfcWall", "Wall 1", (1000.0, 2400.0, 200.0), (0.8, 0.1, 0.1))
    add_product("IfcColumn", "Column 1", (400.0, 2400.0, 400.0), (0.1, 0.2, 0.8))
    ghost = run("root.create_entity", ifc_class="IfcBuildingElementProxy", name="Ghost")
    run("spatial.assign_container", products=[ghost], relating_structure=storey)
    model.write(str(path))
    return path


def make_step_box(path: Path, *, size: tuple[float, float, float] = (100.0, 50.0, 20.0), unit: Optional[str] = None) -> Path:
    """Create a STEP file with a single axis-aligned box (X × Y × Z in the STEP model, Z-up).

    OpenCASCADE's writer prints transfer statistics to C-level stdout; file descriptor 1 is
    temporarily redirected to the null device so pytest output stays readable.
    """
    import os
    from contextlib import contextmanager

    from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
    from OCP.Interface import Interface_Static
    from OCP.STEPControl import STEPControl_AsIs, STEPControl_Writer

    @contextmanager
    def _silence_native_stdout():
        try:
            sys.stdout.flush()
        except Exception:
            pass
        saved = os.dup(1)
        devnull = os.open(os.devnull, os.O_WRONLY)
        try:
            os.dup2(devnull, 1)
            yield
        finally:
            try:
                sys.stdout.flush()
            except Exception:
                pass
            os.dup2(saved, 1)
            os.close(saved)
            os.close(devnull)

    path = Path(path)
    previous_unit = None
    if unit is not None:
        previous_unit = Interface_Static.CVal_s("write.step.unit")
        Interface_Static.SetCVal_s("write.step.unit", unit)
    try:
        with _silence_native_stdout():
            writer = STEPControl_Writer()
            box = BRepPrimAPI_MakeBox(float(size[0]), float(size[1]), float(size[2])).Shape()
            writer.Transfer(box, STEPControl_AsIs)
            writer.Write(str(path))
    finally:
        if previous_unit is not None:
            Interface_Static.SetCVal_s("write.step.unit", previous_unit)
    return path
