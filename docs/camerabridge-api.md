# CameraBridge API Reference

`VirtualPathCore.CameraBridge` is a headless virtual machine-vision camera: it renders a
procedural scene with its looping preset animation (or the animated demo line) into an
offscreen OpenGL ES 3 framebuffer and exposes depth, colour, camera intrinsics and a live MJPEG
stream over HTTP, or exports labelled dataset packages for [`virtual-path-vision`](https://github.com/Virtual-Path).

It is cross-platform (Windows, Linux, macOS): JPEG frames come from the managed baseline
`JpegEncoder` and PNGs from the managed `Png16Writer`, and the GLFW native library is
resolved automatically from the packaged runtimes.

```bash
# Live virtual camera (MJPEG + depth + RGB + intrinsics)
dotnet run --project VirtualPathCore.CameraBridge -- --serve [options]

# Batch Vision dataset export
dotnet run --project VirtualPathCore.CameraBridge -- --export-vision <directory> [options]

# Print usage
dotnet run --project VirtualPathCore.CameraBridge -- --help
```

## Command-line reference

### `--serve`

| Option | Default | Description |
| --- | --- | --- |
| `--port <int>` | `8080` | TCP port on `127.0.0.1` (loopback only) |
| `--fps <int>` | `30` | Target frame rate of the render/streaming loop |
| `--width <int>` | `1280` | Image width in pixels |
| `--height <int>` | `720` | Image height in pixels |
| `--scene <name>` | _(none → animated DemoScene)_ | Procedural scene to serve: `inspection-line`, `bin-picking`, `palletizing`, `assembly`, `measurement`, `surface-defect`; each plays its looping preset animation |
| `--seed <int>` | `42` | Deterministic procedural seed (procedural scenes only) |
| `--workpieces <int>` | `8` | Workpiece count (procedural scenes only) |
| `--no-defects` | off | Omit injected surface/geometry defects |

Without `--scene` the server animates a built-in production-line demo scene. With `--scene`, the
chosen procedural scene is served with its built-in looping preset animation playing automatically.
Press `Ctrl+C` to stop.

Every procedural scene ships with a preset animation (8–10 s seamless loop):

| Scene | Preset motion |
| --- | --- |
| `inspection-line` | Workpieces ride the conveyor from the infeed to the outfeed end while the robot arm sweeps |
| `bin-picking` | The robot arm sweeps and a bin part lifts out, spins 360° and settles back |
| `palletizing` | Infeed cartons advance along the roller conveyor while the robot arm sweeps |
| `assembly` | The plate / bracket / boss assembly lifts and seats while both toggle-clamp handles open and close |
| `measurement` | The dial-indicator needle sweeps and the slotted gauge block turns back and forth |
| `surface-defect` | The inspection light bar scans back and forth over the test plate |

### `--export-vision <directory>`

| Option | Default | Description |
| --- | --- | --- |
| `--export-vision <dir>` / `--out <dir>` | _(required)_ | Output root directory |
| `--scene <name>` | `inspection-line` | Procedural scene type (same names as above) |
| `--variants <int>` | `1` | Number of datasets; variant `i` uses `seed + i` |
| `--seed <int>` | `42` | Base seed; folders are named `<SceneType>_<seed:0000>` |
| `--workpieces <int>` | `8` | Workpiece count |
| `--no-defects` | off | Omit defects |
| `--width <int>` | `640` | Image width (64–4096) |
| `--height <int>` | `480` | Image height (64–4096) |

Scene names are matched leniently (`bin`, `pick`, `pallet`, `stack`, `assembl`, `measure`,
`gauge`, `surface`, `defect`); anything else falls back to `inspection-line`.
Batch packages capture the scene at animation time 0 (the initial pose).

## HTTP API (`--serve`)

Base URL: `http://127.0.0.1:<port>`. All endpoints answer `GET`; unknown paths return
`404 Not Found` with a plain-text list of the valid endpoints.

| Endpoint | Content-Type | Response |
| --- | --- | --- |
| `/cam1` | `multipart/x-mixed-replace; boundary=...` | Continuous **MJPEG** stream. Each part is a `image/jpeg` frame; consume with OpenCV `VideoCapture("http://127.0.0.1:8080/cam1")`, `ffplay`, or any MJPEG client. |
| `/cam1/depth` | `image/png` | One-shot **16-bit greyscale PNG** (top-down, row-major). Pixel value = camera-space Z distance in **millimetres**; `0` marks background/invalid (outside near/far or ≥ 65535 mm). |
| `/cam1/rgb` | `image/jpeg` | One-shot colour JPEG frame (baseline 4:4:4, quality 80) aligned with the depth frame. |
| `/cam1/intrinsics` | `application/json` | Pinhole intrinsics and current camera pose (schema below). |

`/cam1/rgb` and `/cam1/depth` are served from the next rendered frame of the output loop
(latency ≤ one frame interval), so a freshly captured depth/RGB pair matches geometrically.
The MJPEG stream is only pushed while at least one client is connected; the loop renders
at the requested `--fps` regardless.

### Intrinsics JSON schema

```json
{
  "width": 1280,
  "height": 720,
  "fx": 869.12,
  "fy": 869.12,
  "cx": 640.0,
  "cy": 360.0,
  "near": 0.1,
  "far": 1000.0,
  "depthUnit": "mm",
  "depthScale": 1.0,
  "camera": {
    "position": [0.0, 2.2, -6.2],
    "front": [0.0, -0.33, 0.94],
    "right": [1.0, 0.0, 0.0],
    "up": [0.0, 0.94, 0.33]
  }
}
```

- `fx = fy = height / (2 · tan(fov / 2))`, `cx = width / 2`, `cy = height / 2` (square pixels).
- `front` / `right` / `up` are unit vectors in world space (row-vector engine conventions).
- Depth and RGB pixels are top-down: pixel `(u, v)` maps to camera space as
  `x = (u - cx) · z / fx`, `y = (v - cy) · z / fy`, `z = depth_mm`.

### Examples

```bash
# Grab one JPEG colour frame, one depth map and the intrinsics
curl -s -o rgb.jpg       http://127.0.0.1:8080/cam1/rgb
curl -s -o depth.png     http://127.0.0.1:8080/cam1/depth
curl -s -o intrinsics.json http://127.0.0.1:8080/cam1/intrinsics
```

```python
import cv2, json, numpy as np, requests

cap = cv2.VideoCapture("http://127.0.0.1:8080/cam1")
ok, bgr = cap.read()                       # MJPEG frame

intr = requests.get("http://127.0.0.1:8080/cam1/intrinsics").json()
depth = cv2.imdecode(np.frombuffer(requests.get("http://127.0.0.1:8080/cam1/depth").content,
                                   np.uint8), cv2.IMREAD_UNCHANGED)   # uint16, millimetres
```

## Vision dataset package (`--export-vision`)

Each variant is written to `<out>/<SceneType>_<seed:0000>/` (for example `Palletizing_0100/`):

| File | Format | Contents |
| --- | --- | --- |
| `depth.png` | 16-bit greyscale PNG | Camera Z in millimetres, `0` = invalid/background, aligned with `rgb.png` |
| `rgb.png` | 8-bit RGB PNG | Colour frame from the scene camera preset (top-down, row-major) |
| `intrinsics.json` | JSON | Same schema as `/cam1/intrinsics` |
| `instances.json` | JSON | Ground-truth object list: `{ sceneType, seed, objects: [ { name, class, position[3], rotationDegrees[3], scale[3], albedo[3] } ] }` |
| `manifest.json` | JSON | Scene parameters (`sceneType`, `seed`, `workpieceCount`, `includeDefects`, `width`, `height`, `near`, `far`, `depthUnit`, `depthScale`), file map, `pointCount` and the same `instances` list |
| `pointcloud.ply` | Binary little-endian PLY | Coloured point cloud back-projected from depth + intrinsics: `float x, y, z` (camera space, millimetres) and `uchar red, green, blue`; pixels with depth `0` are omitted |

Object classes assigned from object names: `workpiece` (`WP_*`), `defect` (`WP_Defect*`),
`part` (`Part_*`), `carton` (`Carton_*` / `Pallet_*`), `assembly` (`Assembly_*` / `Fixture_*`),
`gauge` (`Gauge_*` / `Granite_*`), `surface_defect` (`Surface_Scratch/Pit/Stain*`),
`bin` (`Bin_*`) and `object` for everything else.

## Cross-platform notes

- **Windows** — runs directly; uses the bundled `glfw3.dll`, then GL entry points from
  `opengl32.dll` as a fallback for GL 1.1 symbols.
- **Linux headless servers** — GLFW needs an X11 display; run under Xvfb with Mesa
  (llvmpipe):

  ```bash
  xvfb-run -a -s "-screen 0 1280x720x24" \
    dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080
  ```

  The CI workflow (`camera-bridge-linux` job) installs `xvfb libgl1-mesa-dri libglx-mesa0
  libegl1 libgles2` and exercises both `--export-vision` and `--serve` on Ubuntu 22.04.
- **macOS** — run from a normal GUI session (Cocoa needs a window server).

## Limitations

- A single camera `/cam1`; the server binds `127.0.0.1` and has no authentication — do not
  expose the port to untrusted networks.
- Depth is a rasterised Z-buffer (not ray-cast) quantised to millimetres in a 16-bit PNG.
- `instances.json` describes object transforms, not rendered 2D bounding boxes; derive boxes
  by projecting the object bounds with `intrinsics.json`.
