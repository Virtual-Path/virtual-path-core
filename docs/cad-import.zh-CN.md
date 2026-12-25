# CAD 导入管线（DXF / STEP / IFC → glTF + 元数据）

里程碑 **M1b** 的首个非 UI 切片：独立的 Python sidecar 将 CAD 文件转换为 `model.glb`（Y-up、毫米、右手系）与 `metadata.json`，`VirtualPathCore` 负责缓存、进度、超时/取消与可操作的错误提示。本切片不包含界面；后续编辑器面板与 M8 占位对齐直接使用 `CadImportResult`。

| 模块 | 代码位置 |
| --- | --- |
| Core 模型 | `VirtualPathCore/Models/Cad/`（`CadMetadata`、`CadNode`、`CadVec3`、`CadBlockPlaceholder`、`CadImportResult`、`CadConversionProgress`） |
| Sidecar 运行器 | `VirtualPathCore/Services/Cad/CadSidecarRunner.cs`、`CadSidecarLocator.cs`、`CadSidecarProcess.cs`、`CadSidecarOptions.cs` |
| 导入服务与缓存 | `VirtualPathCore/Services/Cad/CadConversionService.cs` |
| 元数据读取 / 校验 | `VirtualPathCore/Services/Cad/CadMetadataJson.cs` |
| 异常 | `VirtualPathCore/Services/Cad/CadExceptions.cs` |
| Python sidecar | `tools/cad-convert/`（`cad_convert/`、`tests/`、依赖清单、README） |
| 测试 | `VirtualPathCore.Tests/CadSidecarTests.cs`、`CadConversionServiceTests.cs`、`tools/cad-convert/tests/` |

## 架构

```text
Core (C#)                                         Sidecar（Python 子进程）
─────────                                         ─────────────────────────────
CadConversionService.ConvertAsync(input, format, deflection, progress, ct)
  ├─ SHA-256(输入) → 缓存键
  ├─ 命中缓存？── 是 ──► CadImportResult { FromCache = true }
  └─ 未命中
       └─ CadSidecarRunner.RunAsync
            ├─ 解析命令（VP_CAD_CONVERT / VP_CAD_SIDECAR_DIR / VP_CAD_PYTHON / 自动发现）
            ├─ 启动：python -m cad_convert --input … --output <staging> --format … --deflection … --json-progress
            │     ├─ stdout NDJSON ──► IProgress<CadConversionProgress>
            │     ├─ 捕获 stderr；超时 / 取消时终止整个进程树
            │     └─ 非零退出码或 {"stage":"error"} ──► CadSidecarFailedException
            ├─ 校验 metadata.json（schema 1.x、mm、Y-up、节点 id 唯一、glb.path 安全）
            ├─ 将 <staging> 重命名为 <cache>/<sha256>/<format>-d<deflection>/
            └─ CadImportResult { GlbPath, MetadataPath, Metadata, FromCache = false }
```

Sidecar 是可选组件：缺失时导入 CAD 会抛出带安装说明的 `CadSidecarNotFoundException`，不影响 Core 其余功能。Core 侧不依赖任何 CAD 类 NuGet 包。

## CLI 契约（`tools/cad-convert`）

```text
python -m cad_convert --input <path> --output <dir>
                      [--format auto|dxf|step|ifc] [--deflection 1.0] [--json-progress]
```

| 参数 | 含义 |
| --- | --- |
| `--input <path>` | 源文件 `.dxf`、`.step` / `.stp`、`.ifc`（`.dwg` 会返回带转换建议的 `unsupported_format` 错误） |
| `--output <dir>` | 输出 `model.glb` 与 `metadata.json` 的目录（不存在则创建；先清理旧的同名输出） |
| `--format` | `auto`（默认）按扩展名、再按内容嗅探；也可强制 `dxf` / `step` / `ifc` |
| `--deflection <mm>` | 三角化 / 曲线离散容差（毫米），`0 < d ≤ 1000`，默认 `1.0` |
| `--json-progress` | 显式声明需要 NDJSON 进度；stdout 始终输出 NDJSON |

**stdout** 每行一个 JSON 对象（非 JSON 行如原生库日志会被 Core 忽略）：

```json
{"stage":"detect","progress":0.05,"message":"Format: dxf","elapsedMs":0}
{"stage":"parse","progress":0.2,"message":"Scanning 12 model-space entities","elapsedMs":12}
{"stage":"convert","progress":0.45,"message":"Building geometry (stroke width 24.00 mm)","elapsedMs":40}
{"stage":"export","progress":0.85,"message":"Writing model.glb","elapsedMs":95}
{"stage":"done","progress":1.0,"message":"Conversion complete","glb":"model.glb","metadata":"metadata.json","format":"dxf","triangles":512,"nodes":6,"inserts":2,"warnings":2,"elapsedMs":102}
```

失败时最后一行是错误事件，退出码非零（`1` 转换失败，`2` 参数错误）：

```json
{"stage":"error","progress":0.02,"error":"DWG files are not supported by cad-convert yet.","code":"unsupported_format","hint":"Convert the DWG to DXF first …","elapsedMs":1}
```

错误码：`invalid_input`、`unsupported_format`、`dependency_missing`、`invalid_arguments`、`conversion_failed`、`internal_error`。意外异常的堆栈写到 stderr。

## 输出

- **`model.glb`** — glTF 2.0 二进制：三角网格（POSITION / NORMAL / uint32 索引），每个含几何的节点一个 mesh，PBR metallic-roughness 材质（线性 `baseColorFactor`、`metallicFactor 0`、`roughnessFactor 0.85`、`doubleSided true`）；glTF 节点名与元数据树一致，`extras: { id, kind, sourceId }`。所有变换已烘焙进顶点：**毫米、Y-up、右手系**（CAD Z-up `(x, y, z)` → glTF `(x, z, -y)`）。
- **`metadata.json`** — camelCase，schema `1.0`：

| 字段 | 内容 |
| --- | --- |
| `schemaVersion`、`generator` | `"1.0"`、`cad-convert <version>` |
| `source` | `path`、`fileName`、`format`（`dxf` / `step` / `ifc`）、`sizeBytes`、`sha256` |
| `sourceUnits`、`sourceUnitScaleToMm` | 识别的源单位（`mm`、`cm`、`m`、`inch`、`ft`、`unitless` 等）与每源单位对应的毫米数 |
| `convertedUnits`、`upAxis`、`handedness` | 恒为 `mm`、`Y`、`right` |
| `deflection` | 实际使用的容差（mm） |
| `glb` | `path`（`model.glb`）、`sizeBytes`、`triangleCount`、`vertexCount`、`nodeCount`、`materialCount` |
| `statistics` | `nodes`、`meshes`、`triangles`、`vertices`、`layers`、`inserts`、`entities`、`skippedEntities` |
| `bbox` | `{ min: [x,y,z], max: [x,y,z] }`，毫米 Y-up；空模型为 `null` |
| `tree` | 节点：`id`、`name`、`kind`、`sourceId`、`className`、`layer`、`visible`、`triangleCount`、`vertexCount`、`bbox`、`material { name, baseColor, opacity }`、`children`，可选 `insert`（占位块）与 `annotations`（DXF 文字） |
| `blockPlaceholders` | DXF INSERT 平铺列表：`nodeId`、`blockName`、`layer`、`handle`、`position`、`rotationDeg`、`scale`、`attributes` |
| `layers` | 图层摘要：`name`、`color`、`visible`、`entityCount`、`triangleCount` |
| `warnings` | 非致命提示（假定单位、跳过实体、未展开块、三角化失败等） |

节点的 `triangleCount`、`vertexCount`、`bbox` **汇总该节点及全部后代**。`kind` 取值：`root`、`layer`、`placeholder`（DXF）；`assembly`、`component`（STEP / IFC）；`project`、`site`、`building`、`storey`、`space`、`region`（IFC 空间容器）。

## 支持格式与依赖状态

本仓库在 Python 3.12 / Windows x64 下实测：

| 格式 | 依赖 | 状态 | 源单位 | 说明 |
| --- | --- | --- | --- | --- |
| **DXF**（二维平面图） | `ezdxf` 1.4.5 + `numpy` 2.5.5（`requirements.txt`） | 完整可用（默认路径） | `$INSUNITS` → mm；无单位按 mm 处理并告警 | LINE、LWPOLYLINE/POLYLINE（含凸度）、CIRCLE、ARC、ELLIPSE、SPLINE、HATCH 边界 → 扁平带状几何；SOLID/TRACE/3DFACE → 填充三角形；TEXT/MTEXT → 标注元数据；INSERT → 占位（不展开）；仅模型空间 |
| **STEP** | `cadquery-ocp` 8.0.1.1.0（`requirements-step.txt`） | 完整可用 | 从头文件文本识别；OpenCASCADE 自动换算为 mm | XCAF 读取产品名、表面颜色、图层、带变换的嵌套装配；`BRepMesh_IncrementalMesh` 按 `--deflection`（mm）三角化 |
| **IFC** | `ifcopenshell` 0.9.0.post1（`requirements-ifc.txt`） | 完整可用 | `ifcopenshell.util.unit.calculate_unit_scale` → mm | Project/Site/Building/Storey/Space 层级、容器内产品、世界坐标三角化、每产品取主导表面样式颜色与透明度 |
| **DWG** | — | 本切片不支持 | — | 返回 `unsupported_format`，提示先导出 DXF（AutoCAD 另存为、ODA File Converter、LibreDWG `dwg2dxf`） |

DXF 细节与限制：带状线宽按图纸对角线自适应（0.2%，限制在 1–30 mm），保证厂区尺度下仍可见；`--deflection` 为曲线离散距离（mm）。关闭或冻结的图层保留节点（`visible: false`）但不生成几何。块定义不展开，`INSERT` 记录为供 M8 设备占位对齐使用的占位数据：`position`（mm，Y-up）、`rotationDeg`（绕 +Y 逆时针，俯视，与 DXF 旋转角一致）、`scale`（按 glTF X/Y/Z 轴，即 `[dxf xscale, dxf zscale, dxf yscale]`），ATTRIB `tag → value` 写入 `attributes`。图纸空间、标注（DIMENSION）、引线等未支持实体被跳过并汇总到 `warnings` / `statistics.skippedEntities`。

STEP / IFC 限制：每个产品仅保留一个主导颜色提示；STEP 图层可见性不求值；IFC 产品在单线程中顺序三角化；不做剖切。

## 安装

Sidecar 位于 `tools/cad-convert`，Core 会从应用目录向上查找 `tools/cad-convert/cad_convert/__main__.py` 自动发现。首次使用需创建虚拟环境（Python 3.10+，实测 3.12）：

```powershell
# Windows（PowerShell），在仓库根目录执行
py -3 -m venv tools\cad-convert\.venv
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements.txt              # DXF（必需）
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-step.txt         # STEP（可选）
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-ifc.txt          # IFC（可选）
tools\cad-convert\.venv\Scripts\python.exe -m pip install -r tools\cad-convert\requirements-dev.txt          # pytest（测试）
```

```bash
# Linux / macOS
python3 -m venv tools/cad-convert/.venv
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements.txt
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements-step.txt
tools/cad-convert/.venv/bin/python -m pip install -r tools/cad-convert/requirements-ifc.txt
```

`requirements-step.txt` / `requirements-ifc.txt` 已包含 `requirements.txt`。`.venv` 已加入 `.gitignore`。缺少某格式依赖时，sidecar 返回 `dependency_missing` 错误并给出确切的 `pip install -r requirements-*.txt` 命令。

环境变量（`CadSidecarOptions` 属性优先于环境变量）：

| 变量 | 作用 |
| --- | --- |
| `VP_CAD_CONVERT` | 完整 sidecar 命令前缀，如 `C:\py\python.exe -m cad_convert` 或包装脚本；设置后不再探测 Python |
| `VP_CAD_SIDECAR_DIR` | 包含 `cad_convert/` 的目录（替代向上查找） |
| `VP_CAD_PYTHON` | 用于 `-m cad_convert` 的 Python 解释器，可带参数（`py -3`） |
| `VP_CAD_CACHE_DIR` | 转换缓存根目录（默认 `%LOCALAPPDATA%\VirtualPathCore\cad-cache`） |

解析顺序：`SidecarCommand` / `VP_CAD_CONVERT` → 可执行文件与参数；否则 sidecar 目录（选项 → 环境变量 → 向上查找），再选解释器（选项 → `VP_CAD_PYTHON` → `<sidecar>/.venv` → PATH 上的 `py -3` / `python3` / `python`），最后追加 `-m cad_convert`。启动时设置 `PYTHONPATH`（前置 sidecar 目录）、`PYTHONIOENCODING=utf-8`、`PYTHONUNBUFFERED=1`、`PYTHONDONTWRITEBYTECODE=1`，关闭 stdin，不弹出控制台窗口。

## Core API

```csharp
var service = new CadConversionService(new CadSidecarOptions
{
    CacheDirectory = @"D:\cache\cad",   // null → VP_CAD_CACHE_DIR → %LOCALAPPDATA%\VirtualPathCore\cad-cache
    Timeout = TimeSpan.FromMinutes(5),  // 默认；超时终止整个进程树
    Deflection = 1.0,                   // 可选：所有调用的默认容差
    EnableCache = true                  // false → 每次转换到新的临时目录
});

CadSidecarAvailability availability = service.CheckSidecar(); // 不抛异常；不可用时给出 Problem + Hint
CadImportResult? cached = await service.TryGetCachedAsync("plan.dxf"); // 不启动 sidecar

var progress = new Progress<CadConversionProgress>(p => Console.WriteLine(p));
CadImportResult result = await service.ConvertAsync("plant.ifc", format: "auto", deflection: 1.0,
                                                    progress: progress, cancellationToken: ct);

string glb = result.GlbPath;                 // 绝对路径，如 <cache>/<sha256>/auto-d1/model.glb
CadNode root = result.Tree[0];               // 结构树（mm / Y-up）
CadBlockPlaceholder p = result.BlockPlaceholders[0]; // DXF 块占位（供 M8 使用）
foreach (CadNode node in result.EnumerateNodes()) { /* ... */ }
```

- **进度**：服务先报告 `start`（0.0），随后转发 sidecar 的 `detect`、`parse`、`convert`/`tessellate`、`export`、`done` 事件；命中缓存时只报告一次 `cache`（1.0）。
- **错误**（均继承 `CadConversionException`，带稳定的 `Code`）：`CadSidecarNotFoundException`（`sidecar_not_found`，消息含安装提示）、`CadSidecarFailedException`（`sidecar_failed`，携带 `ExitCode`、`ErrorLine`、`ErrorCode`、`Hint`、完整 `Stderr`）、`CadSidecarTimeoutException`（`sidecar_timeout`）、`CadOutputInvalidException`（`invalid_output`）。输入不存在 → `FileNotFoundException`；格式/容差非法 → `ArgumentException` / `ArgumentOutOfRangeException`；调用方取消 → `OperationCanceledException`（终止进程树并清理暂存目录）。
- **超时**：`CadSidecarOptions.Timeout`（默认 5 分钟）；设为 0 或负值表示不限制。
- **元数据校验**：schema `1.x`、`convertedUnits == "mm"`、`upAxis == "Y"`、源格式属于 `dxf|step|ifc`、`glb.path` 为输出目录内的相对路径、节点 id 非空且唯一、占位节点必须带 `insert`、包围盒有限且 `min ≤ max`。

## 缓存

- 键：**输入 SHA-256** + 请求格式（`auto` / `dxf` / `step` / `ifc`）+ 容差；布局为 `<cache>/<sha256>/<format>-d<deflection>/metadata.json` + `model.glb`。
- sidecar 先写入 `<cache>/<sha256>/<format>-d<deflection>.tmp-<guid>/`，只有输出存在且元数据通过校验后才整体改名到位，因此缓存条目始终完整。失败或取消的运行会删除暂存目录，绝不被缓存。
- 命中缓存要求 `metadata.json` 可解析、校验通过、SHA-256 与输入一致且 GLB 存在；损坏或不完整的条目会被重新转换并替换。
- 可用 `CadConversionService.ComputeFileSha256`、`TryGetCachedAsync`、`GetCacheEntryDirectory` 检查或预热缓存；清空缓存即删除目录。

## 测试

```powershell
# C#（无需 Python：假进程工厂 + 脚本化的假 Python 子进程；真实 sidecar 集成测试在缺少 venv 或 ezdxf 时直接返回）
dotnet test VirtualPathCore.sln

# Python sidecar（未安装 cadquery-ocp / ifcopenshell 时 STEP/IFC 测试自动跳过）
tools\cad-convert\.venv\Scripts\python.exe -m pytest tools\cad-convert\tests -q
```

## 限制与后续（M8）

- **原生 DWG** 未实现（仅 DXF）；后续可在同一 CLI 契约后接入 ODA / LibreDWG 或原生读取器。
- **完整 M1b 界面**（格式选择、导入对话框、图层树、映射提示）不在本切片内。
- **M8 占位对齐**：`blockPlaceholders`（及带 `insert` 的占位节点）提供块名、glTF 坐标系下的位置/旋转/缩放与 ATTRIB 标签，用于将 DXF 块 / IFC 构件匹配到设备库模型并替换为真实设备模型。
- **大体积 IFC**（>100 MB）目前在 Python 中顺序三角化；若接近 3 分钟预算，可改为并行迭代或几何预过滤。
- **单产品多材质** 目前只保留主导材质；逐面材质分组需要在 GLB 写入器中支持多 primitive。
- **DXF** 仅导入模型空间，文字仅作元数据，块仅作占位；标注/引线被跳过并给出告警；几何按图层聚合（不按实体拆分）。
