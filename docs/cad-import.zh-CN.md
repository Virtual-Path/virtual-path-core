# CAD 导入管线（DXF / STEP / IFC → glTF + 元数据）

里程碑 **M1b**：独立的 Python sidecar 将 CAD 文件转换为 `model.glb`（Y-up、毫米、右手系）与 `metadata.json`；
`VirtualPathCore` 负责缓存、进度、超时 / 取消与可操作的错误提示；桌面编辑器在此之上提供 **CAD 导入向导** 与
**M8 占位符 ↔ 设备对齐** 对话框，二者都基于同一个 `CadImportResult`。转换得到的 GLB 网格尚未在视口中渲染
（见 [限制与后续](#限制与后续)）。

| 模块 | 代码位置 |
| --- | --- |
| Core 模型 | `VirtualPathCore/Models/Cad/`（`CadMetadata`、`CadNode`、`CadVec3`、`CadBlockPlaceholder`、`CadImportResult`、`CadConversionProgress`、`CadImportModels`、`CadAlignment`） |
| Sidecar 运行器 | `VirtualPathCore/Services/Cad/CadSidecarRunner.cs`、`CadSidecarLocator.cs`、`CadSidecarProcess.cs`、`CadSidecarOptions.cs` |
| 导入服务与缓存 | `VirtualPathCore/Services/Cad/CadConversionService.cs` |
| 元数据读取 / 校验 | `VirtualPathCore/Services/Cad/CadMetadataJson.cs` |
| 异常 | `VirtualPathCore/Services/Cad/CadExceptions.cs` |
| 导入规划（不依赖 UI） | `VirtualPathCore/Services/Cad/CadImportPlanner.cs` |
| 占位匹配与对齐构建（不依赖 UI） | `VirtualPathCore/Services/Cad/CadPlacementMatcher.cs`、`CadPlacementAlignment.cs` |
| 向导 / 对齐 ViewModel | `VirtualPathCore/ViewModels/CadImportViewModel.cs`、`CadAlignmentViewModel.cs` |
| 对话框 | `VirtualPathCore/Views/CadImportWindow.axaml(.cs)`、`CadAlignmentWindow.axaml(.cs)`；菜单入口在 `Views/Components/AppMenu.axaml`，重新对齐按钮在 `Views/MainWindow.axaml` |
| Python sidecar | `tools/cad-convert/`（`cad_convert/`、`tests/`、依赖清单、README） |
| 测试 | `VirtualPathCore.Tests/CadSidecarTests.cs`、`CadConversionServiceTests.cs`、`CadImportWizardTests.cs`、`CadPlacementMatcherTests.cs`、`CadPlacementIntegrationTests.cs`、`tools/cad-convert/tests/` |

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

## 编辑器中的 GLB 参考模型渲染

转换结果应用到整厂之后（向导第 5 步，或打开带有持久化 `PlantLayout.CadSource` 的项目时），`MainViewModel.RefreshCadReference`
（`ViewModels/MainViewModel.Plant.cs`）通过 `CadGlbSceneLoader`（`Services/CadGlbSceneLoader.cs`）把缓存中的 `model.glb`
载入 3D 场景：

- **导入**：`CadGlbSceneLoader.Load(CadImportResult)` / `Load(PlantCadSource)` 解析 GLB 路径（绝对路径、相对输出 / 元数据目录的路径，
  或相对可选项目基准目录的路径），调用现有的 `ModelImporterService.ImportModel(path, sceneService)`（索引图元、POSITION / NORMAL /
  TEXCOORD_0、节点 TRS、PBR 因子、基础色 / 法线贴图），并把导入的根节点包在带 `CadReference` 自定义属性的 `CAD Reference · <文件名>`
  场景根下（`CadReferenceSource` 记录 GLB 绝对路径，导入的网格对象带 `CadReferenceRole = geometry`）。外层缩放 `0.001`：sidecar 输出为
  毫米 / Y-up / 右手系，与整厂布局（毫米 → 场景米制）一致。
- **场景行为**：参考根是普通场景根，但与整厂视觉、生成工位一样在 `.vpproj` 保存与自动保存时被过滤（`MainViewModel.SceneRootsForSave`、
  `IsGeneratedSceneRoot`）。新的 CAD 导入会替换旧的参考根（不叠加）；回放继续独立地给工位着色，不会修改参考模型的材质。打开项目时依据
  持久化的 `PlantLayout.CadSource`（`GlbPath`）恢复参考模型，无需重新转换。
- **显隐切换**：**文件 → 显示/隐藏 CAD 参考模型**（`ToggleCadReferenceCommand`，本地化键 `MenuToggleCadReference`、`VmCadReferenceShown` /
  `VmCadReferenceHidden`）对参考子树切换 `Active`（`CadGlbSceneLoader.SetSubtreeActive`）并保留已加载几何，切换即时生效。
- **失败处理**：GLB 缺失 / 无法读取 / 格式错误或不含网格时绝不抛异常；`HasCadReference` 保持 false，`CadReferenceStatus` 记录原因
  （`VmCadReferenceMissing`），编辑器其余部分照常工作。缺失文件会在下次整厂变更或切换显隐时重试。
- **限制**：仅导入 glTF 导入器支持的内容——索引图元与节点 TRS（节点 `matrix` 只读取平移，旋转 / 缩放被忽略）、PBR 因子以及外部 / 内嵌的
  基础色与法线贴图；不应用蒙皮、变形目标与动画；CAD 图层仅按 GLB 材质渲染（没有图层树或逐图层显隐）；参考模型位于图纸原点，不附带额外的
  图纸到整厂偏移。

## 桌面 UI：CAD 导入向导（M1b）

| 入口 | 位置 |
| --- | --- |
| 导入 CAD 文件… | **文件 → 导入 CAD 文件…**（`MainViewModel.ImportCadCommand`、`ShowCadImportAsync(path)`） |
| 对齐 CAD 占位符… | **文件 → 对齐 CAD 占位符…** 以及左侧 **整厂** 页签树上方按钮 |
| 导出几何 JSON… | **文件 → 导出 → 导出几何 JSON…**（见 `docs/plant-and-equipment.zh-CN.md`） |

逻辑完全不依赖 UI：`CadImportViewModel`（`ViewModels/CadImportViewModel.cs`）是一个小状态机
（`Idle → Converting → Success | Error | Cancelled`），转换器以委托注入（生产默认调用
`CadConversionService.ConvertAsync`）；`CadImportWindow` 只负责绑定。

1. **选择文件**：文件选择器过滤 `*.dxf;*.dwg;*.step;*.stp;*.ifc`。向导显示路径、识别出的格式徽标（`DXF`、`STEP`、
   `IFC`，或 `DWG（暂不支持，请先导出 DXF）`），并用文件名自动预填导入名称。
2. **导入选项**：请求格式（`auto` / `dxf` / `step` / `ifc`）、容差（毫米，默认 `1.0`，有效范围 `0 < d ≤ 1000`）、
   目标（**新区域** 或现有区域——在整厂树中选中产线 / 工位 / 区域时默认选中该产线所在区域）与可选名称。
   **新区域** 会创建以导入名称命名的区域和一条名为 `CAD 导入` 的产线；现有区域会在其中新增一条以导入名称命名的产线。
   尚无整厂时会同时创建整厂。
3. **转换**：`CadImportViewModel.StartCommand` 先通过 `CadImportPlanner.TryBuildPlan` 校验请求，再带进度接收器调用转换器
   （存在 `SynchronizationContext` 时 `CadProgressRelay` 会回到 UI 线程）。对话框显示进度条、百分比、本地化阶段文字
   （`Detect`、`Parse`、`Convert`、`Export`、`Done`、`Cache`）与 sidecar 消息。**取消转换** 会取消令牌：服务终止进程树并清理
   暂存输出，向导进入 `Cancelled`，不会导入任何内容。
4. **错误卡片**：`CadImportPlanner.DescribeError` 把失败映射为稳定错误码、本地化标题、技术信息与处理建议：
   - `sidecar_not_found` → 按 `docs/cad-import.md` 安装 `tools/cad-convert` 及其 `.venv`，或设置 `VP_CAD_CONVERT` / `VP_CAD_SIDECAR_DIR`；
   - `unsupported_format`（DWG 或其他 sidecar 拒绝的格式）→ 先导出为 DXF（AutoCAD 另存为、ODA File Converter、LibreDWG `dwg2dxf`）；
   - `dependency_missing` → 在 sidecar 虚拟环境中安装 `requirements-step.txt` / `requirements-ifc.txt`；
   - `sidecar_timeout` → 已终止转换并丢弃未完成输出；请简化图纸或调大 `CadSidecarOptions.Timeout`；
   - `invalid_output` → 缺少或无效的 `model.glb` / `metadata.json`；
   - `input_missing`、`invalid_arguments`、`io_error`、`conversion_failed`。
   DWG 与非法容差在启动 sidecar 之前就会被校验卡片拦截。
5. **成功摘要**：显示格式、容差、节点 / 图层 / 三角形 / 顶点数、占位符数量、包围盒尺寸、输出文件名（命中缓存时带
   `（来自缓存）`）、警告数量与警告行。转换结果已作为 **单个可撤销步骤** 应用到整厂：创建区域 / 产线，在
   `PlantLayout.CadSource`（`Models/Plant/PlantCadSource.cs`）中记录输入路径、文件名、格式、容差、SHA-256、GLB / 元数据缓存路径、
   统计数量与时间戳，并选中新产线。随后可选择 **打开占位符对齐…**（进入下方 M8）或 **完成**。完成之后可通过
   **对齐 CAD 占位符…** 重新打开上次导入的对齐步骤。

## M8：占位符 ↔ 设备对齐

`CadPlacementCandidates.FromImportResult` 提取待对齐的占位符：

- **DXF**：`blockPlaceholders` 中的每一项（块名、图层、句柄、毫米 Y-up 插入位置、`rotationDeg`、缩放、ATTRIB 字典）；
  缺少平铺列表时改用带 `insert` 负载的占位节点。
- **IFC / STEP**：每个带有限包围盒的 `component` 节点（名称、类名，位置取包围盒 X/Z 中心与底部 Y，旋转为 0）。

### 匹配器（`CadPlacementMatcher`，纯函数、确定性）

- **分词**：转小写，按非字母数字分隔符以及 ASCII 字母 / 数字 / CJK 边界切分（`CNC_VMC850` → `cnc`、`vmc`、`850`；
  `VMC-850` → `vmc`、`850`；`加工中心` 保持为一个词元）。
- **中英文别名扩展**：常见行业词扩展为概念词元，例如 `加工中心` → machining / center / cnc / vmc，`CONVEYOR` → 皮带输送机
  （除非同时出现 `ROLLER` / `滚筒`），`输送带` → conveyor + belt，`滚筒线` → conveyor + roller，`激光打标` → marker + laser 等
  （完整表见 `CadPlacementMatcher.Aliases`）。
- **查询词元**：块 / 构件名称词元（权重 1.0），以及类名和键名包含 `type`、`model`、`class`、`category`、`kind`、`equip` 的属性值
  （权重 0.5）。`EQ_TAG`、`HANDLE_REF` 等标签类属性被忽略。通用词（`eq`、`equipment`、`block`、`insert`、`ifc`、`component` 等）与单个字母为停用词。
- **模型画像**：查询词元在模型中的权重取 ID 词元（1.0）、标签（0.9）、显示名（0.8）、类别（0.5）中的最高匹配；
  `score = Σ(查询权重 × 模型权重) / Σ(查询权重)`，范围 `[0, 1]`；别名扩展词元权重为种子词元的 0.85 倍。
- **判定**：最高分 `≥ 0.5` 且领先第二名 `≥ 0.15` 才算匹配；展示时平分按设备库顺序打破。否则视为未匹配并在 `reason` 中说明：
  `ambiguous`（前两名过近，例如单独写 `CNC`）、`below_threshold`、`no_tokens` 或 `empty_library`。阈值与领先幅度均可作为
  `CadPlacementMatcher.Match` 的参数调整。

样例集合（10 个典型名称，`CadPlacementMatcherTests` 断言）：`CNC_VMC850`、`VMC-850`、`加工中心` → `eq.cnc.vmc850@1.2.0`；
`CONVEYOR`、`BELT` → `eq.conveyor.belt@1.0.0`；`PALLETIZER` → `eq.robot.palletizer@1.2.0`；`WRAPPER` → `eq.wrapper.stretch@1.0.0`；
`LATHE` → `eq.cnc.lathe@2.1.0`；`WASHER` → `eq.washer.ultrasonic@1.0.0`；`MARKER` → `eq.marker.laser@1.0.0` → **10 / 10（100%）**，
高于 ≥ 80% 的验收目标。另覆盖 `LASER`、`SORTER`、`PACKER`、`VISION`、`ROBOT_PALLETIZER`、`STRETCH_WRAPPER`、`ROLLER_CONVEYOR`、
`CNC_LATHE` 及属性提示。

### 对齐对话框

`CadAlignmentViewModel` 为每个占位符列出一行：来源名称、类型徽标（DXF 块 / IFC 构件 / STEP 构件）、图层 / 类名 / 最多两条属性、
位置（`X … · Y … · Z … mm`）、旋转角、匹配状态（`自动匹配`、`手动选择`、`未匹配（原因）`）、置信度百分比，以及可编辑的设备模型下拉框
（`未匹配` + 设备库全部模型）。计数（`N 个占位符 · 已匹配 · 未匹配`、`自动匹配：x/y（z%）`）实时更新。

**应用到厂区** 会为每个已匹配行在向导创建的产线（若不存在则取当前选择所在产线）中创建 `PlantStation`：`ModelId` 为设备库 ID，
变换取 CAD 位置（毫米）与 `rotationDeg` 作为 `rotY`，占地 / 净空来自设备模型定义（`PlantStationPlacement.DefaultFootprint`），
名称在产线内去重。未匹配 / 未知模型 / 非有限坐标会被跳过并报告（`CadAlignmentApplyResult.Skipped`，原因 `unmatched`、`unknown_model`、
`invalid_position`）；第一个新增工位会被选中。应用本身是一个可撤销步骤，导入本身是另一个。因此对齐后的工位与仿真器使用同一套
OBB / 净空校验规则（见 `docs/plant-and-equipment.zh-CN.md` 中的 `PlantGeometryService`）。

对齐切片的限制：对话框中的位置与旋转为只读（直接使用 CAD 变换，可随后在工位检查器中编辑），忽略 DXF 块引用的缩放；
IFC 空间容器 / STEP 装配体不会列出，只列出叶子 `component` 节点。

## 缓存

- 键：**输入 SHA-256** + 请求格式（`auto` / `dxf` / `step` / `ifc`）+ 容差；布局为 `<cache>/<sha256>/<format>-d<deflection>/metadata.json` + `model.glb`。
- sidecar 先写入 `<cache>/<sha256>/<format>-d<deflection>.tmp-<guid>/`，只有输出存在且元数据通过校验后才整体改名到位，因此缓存条目始终完整。失败或取消的运行会删除暂存目录，绝不被缓存。
- 命中缓存要求 `metadata.json` 可解析、校验通过、SHA-256 与输入一致且 GLB 存在；损坏或不完整的条目会被重新转换并替换。
- 可用 `CadConversionService.ComputeFileSha256`、`TryGetCachedAsync`、`GetCacheEntryDirectory` 检查或预热缓存；清空缓存即删除目录。

## 测试

```powershell
# C#（无需 Python：假进程工厂 + 脚本化的假 Python 子进程；向导 / 匹配 / 几何 / GLB 参考加载测试均不依赖 UI；
# 真实 sidecar 与 DXF→对齐、DXF→GLB→场景 集成测试在缺少 venv 或 ezdxf 时直接返回）
dotnet test VirtualPathCore.sln          # 当前 658 项测试

# Python sidecar（未安装 cadquery-ocp / ifcopenshell 时 STEP/IFC 测试自动跳过）
tools\cad-convert\.venv\Scripts\python.exe -m pytest tools\cad-convert\tests -q   # 24 passed
```

新增 Core 测试文件：`CadImportWizardTests.cs`（规划、请求校验、错误映射、向导状态机：空闲 → 转换中 → 成功 / 错误 / 取消、
整厂应用与撤销 / 重做）、`CadPlacementMatcherTests.cs`（匹配样例集、别名、歧义、属性、候选提取、对齐 ViewModel、应用 / 覆盖 / 撤销、
`CadSource` 往返）、`PlantGeometryServiceTests.cs`（OBB / SAT / 净空 / 通道 / 导出）、`CadPlacementIntegrationTests.cs`
（用 `ezdxf` 生成含块引用的微型 DXF → 真实 sidecar → 向导 → 匹配 → 工位）以及 `CadGlbSceneLoaderTests.cs`
（内存微型 GLB → 层级 / 材质 / 毫米→米包装、缺失 / 损坏文件、路径解析、主编辑器加载 / 替换 / 显隐 / 保存过滤，以及真实 sidecar GLB 集成测试）。

## 限制与后续

- **GLB 参考渲染限制**：转换出的 `model.glb` 作为静态参考模型渲染（见上文“编辑器中的 GLB 参考模型渲染”）；尚未实现节点 `matrix` 旋转 / 缩放、
  蒙皮、变形目标、动画、CAD 图层树 / 逐图层显隐以及额外的图纸到整厂对齐偏移；参考模型仅作视觉辅助（不参与拾取、几何校验或对齐）；GLB 缺失只会关闭参考模型。
- **原生 DWG** 未实现（仅 DXF）；向导会直接拒绝 `.dwg` 并提示先导出 DXF（AutoCAD 另存为、ODA File Converter、LibreDWG `dwg2dxf`）。
  后续可在同一 CLI 契约下接入 ODA / LibreDWG 或原生读取器。
- **对齐是建议 + 手动下拉框**：匹配基于词元与中英文别名表（不含模糊编辑距离）；单独写 `CNC` 会报告歧义，未知块名保持未匹配。
  尚无图层树 / 映射编辑器、逐行位置编辑，也不会在设备库变化时自动重新对齐；DXF 块引用的缩放不参与计算。
- **大体积 IFC**（>100 MB）目前在 Python 中顺序三角化；若接近 3 分钟预算，可改为并行迭代或几何预过滤。
- **单产品多材质** 目前只保留主导材质；逐面材质分组需要在 GLB 写入器中支持多 primitive。
- **DXF** 仅导入模型空间，文字仅作元数据，块仅作占位；标注/引线被跳过并给出告警；几何按图层聚合（不按实体拆分）。
