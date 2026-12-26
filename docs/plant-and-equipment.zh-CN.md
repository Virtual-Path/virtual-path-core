# 整厂层级、设备模型库与 Scenario v1 互通

里程碑 **M1a** 数据基座与 **M8** 几何 / 对齐切片：整厂场景层级、设备模型库、与 `virtual-path-sim` **Scenario v1** 契约的双向互通，
让整厂层级与设备库在应用中可用的编辑面板（整厂浏览器、设备库浏览器、工位属性检查器、Scenario 导入 / 导出与设备网格 3D 可视化）、
**CAD 导入向导 + 占位符对齐** 界面（M1b / M8），以及进程内 **几何服务**（OBB 相交、净空、通道校验、包围盒查询与 JSON 导出，
与仿真器的布局规则保持一致）。数据层是 `VirtualPathCore` 中不依赖 UI 的普通 .NET 代码；编辑器逻辑位于不依赖 UI 的 ViewModel 中，并有单元测试覆盖。

| 模块 | 代码位置 |
| --- | --- |
| 整厂层级 | `VirtualPathCore/Models/Plant/`（`PlantLayout`、`PlantZone`、`PlantLine`、`PlantStation`、`PlantEquipment`、`StationTransform`、`StationFootprint`、`StationProcess`、`ProcessTimeDistribution`、`StationBuffer`） |
| 校验与 ID 生成 | `PlantLayoutValidator`、`PlantIdGenerator`、`PlantIds`、`PlantValidationException` |
| 层级 JSON | `PlantLayoutJson`（独立文档）、`ProjectData.PlantLayout` + `ProjectService.LoadPlantLayout`（`.vpproj` 段落） |
| CAD 来源记录 | `VirtualPathCore/Models/Plant/PlantCadSource.cs`（`PlantLayout.CadSource` → JSON 中的 `cadSource` / `CadSource`） |
| 几何服务 | `VirtualPathCore/Models/Plant/PlantGeometry.cs`、`VirtualPathCore/Services/PlantGeometryService.cs` |
| 设备模型库 | `VirtualPathCore/Models/Equipment/` + `EquipmentLibrary`、`BuiltinEquipmentSources` |
| 起始清单 | `VirtualPathCore/Resources/Equipment/equipment-library.json` |
| Scenario v1 | `VirtualPathCore/Models/Scenario/ScenarioV1.cs`、`ScenarioV1Json`、`ScenarioV1Mapper` |
| 整厂编辑工作区 | `VirtualPathCore/ViewModels/PlantEditorViewModel.cs`、`PlantTreeNode`、`LibraryModelItem`、`StationInspectorViewModel`、`MainViewModel.Plant.cs`、`PlantStationPlacement`、`PlantChangeCommand` |
| CAD 导入向导 + 对齐 | `Models/Cad/CadImportModels.cs`、`Models/Cad/CadAlignment.cs`、`Services/Cad/CadImportPlanner.cs`、`Services/Cad/CadPlacementMatcher.cs`、`Services/Cad/CadPlacementAlignment.cs`、`ViewModels/CadImportViewModel.cs`、`ViewModels/CadAlignmentViewModel.cs`、`Views/CadImportWindow.axaml(.cs)`、`Views/CadAlignmentWindow.axaml(.cs)` |
| 3D 可视化（设备网格） | `VirtualPathCore/Services/PlantSceneBuilder.cs` |
| 桌面 UI | `VirtualPathCore/Views/MainWindow.axaml`（侧边栏「整厂」页签、工位检查器）、`Views/Components/AppMenu.axaml`、`Resources/Localization/Strings.*.axaml` |

## 统一约定

- 长度单位 **毫米**、角度 **度**、时间 **秒**；右手 **Y-up** 坐标系（与 Scenario v1 / glTF 一致）。
- `pos = [x, y, z]`，`y` 为设备底座标高；`rotY` 绕 +Y 轴旋转（俯视逆时针，度）；`scale` 默认 1。
- `footprint.size = [width (X), depth (Z)]` 为施加 `rotY` 之前的占地尺寸；`clearance` 为占地四周要求的最小净空。
- 节点 ID 满足 `^[A-Za-z][A-Za-z0-9_.-]*$`（最长 128 字符），整厂范围内唯一。
- 设备模型 ID 遵循 Scenario v1 的 `modelId` 规则：`eq.<name>` 或 `eq.<name>@<major>.<minor>.<patch>`。

## 1. 整厂层级

`PlantLayout` 为根：**Plant → Zone → Line → Station → Equipment 实例**。

```text
PlantLayout (Id, Name, Description, Zones)
└─ PlantZone (Id, Name, Lines)
   └─ PlantLine (Id, Name, Stations)
      └─ PlantStation (Id, Name, ModelId, Transform, Footprint, Process?, Buffer?, Tags, Equipment)
         └─ PlantEquipment (Id, Name, ModelId, Transform [相对所属工位], Tags)
```

### ID 与树操作

所有通过树 API 添加的节点都会校验 ID 合法性/唯一性，缺失时自动生成稳定 ID：

| 节点 | 生成规则 | 说明 |
| --- | --- | --- |
| Zone | `zone_1`, `zone_2`, … | `PlantIdGenerator.NextZoneId` |
| Line | `line_1`, `line_2`, … | `PlantIdGenerator.NextLineId` |
| Station | `st_10`, `st_20`, `st_30`, … | 步长 10，与 Scenario v1 示例一致（`PlantIdGenerator.NextStationId`） |
| Equipment | `eqp_1`, `eqp_2`, … | `PlantIdGenerator.NextEquipmentId` |

生成器扫描整棵树中已有 ID（含整厂根 ID），取同前缀最大数字后缀 + 步长。重复或非法 ID 会在修改树之前抛出
`PlantValidationException`。

```csharp
var plant = PlantLayout.Create("机加工单元", "plant_demo");
var zone  = plant.AddZone("机加工车间");
var line  = plant.AddLine(zone.Id, "A 线");
var st    = plant.AddStation(line.Id, "eq.cnc.vmc850@1.2.0", "立式加工中心 #1");
st.Transform = StationTransform.At(1200, 0, 4800, rotY: 90);
st.Footprint = StationFootprint.Create(width: 2400, depth: 2200, clearance: 1000);
st.Process   = new StationProcess { CycleTime = ProcessTimeDistribution.Triangular(55, 65, 80), Setup = 600 };
st.Buffer    = new StationBuffer { In = new BufferCapacity { Capacity = 6 } };
var scanner  = plant.AddEquipment(st.Id, "eq.sensor.post@1.0.0", "安全扫描仪");

plant.FindStation("st_10");                 // 另有 FindZone / FindLine / FindEquipment
plant.LocateStation("st_10");               // 所属 zone + line + 各级下标
plant.EnumerateStations();                  // 按顺序枚举所有工位
plant.MoveStation(st.Id, anotherLine.Id, 0);
plant.MoveLine(line.Id, anotherZone.Id, 0);
plant.MoveZone(zone.Id, 1);
plant.MoveEquipment(scanner.Id, anotherStation.Id, 0);
plant.RemoveStation("st_10");               // 级联删除；RemoveZone / RemoveLine / RemoveEquipment 同理
```

`StationProcess` 对应 Scenario v1 的 `process`；`ProcessTimeDistribution` 覆盖契约中的全部分布——
`constant`（`value`）、`uniform`（`min`、`max`）、`triangular`（`min`、`mode`、`max`）、
`normal`（`mean`、`stdDev`，可选 `min`/`max`）、`lognormal`（`mu`、`sigma`）、`exponential`（`mean`）与
`empirical`（`samples[]`）——提供工厂方法（如 `ProcessTimeDistribution.Triangular(...)`）与 `Validate()`。
与当前分布无关的字段保持 `null`，序列化时不会输出。

### 校验

`plant.Validate()` 返回 `IReadOnlyList<ValidationIssue>`（`Code`、`Path`、`Message`）；`EnsureValid()` 会抛出
`PlantValidationException`。校验项包括：schema 版本、根名称、ID 语法与全局唯一性、工位/子设备 `modelId` 是否存在且符合
格式、变换数值有限且 `scale > 0`、占地 `width/depth > 0` 与 `clearance >= 0`、工艺参数范围与分布、缓冲容量 `>= 0`、
标签唯一性与长度。

### JSON

独立文档使用 camelCase（`PlantLayoutJson.Save` / `Load` / `Serialize` / `Deserialize`）：

```json
{
  "schemaVersion": "1.0",
  "id": "plant_demo",
  "name": "机加工单元",
  "zones": [{
    "id": "zone_1", "name": "机加工车间",
    "lines": [{
      "id": "line_1", "name": "A 线",
      "stations": [{
        "id": "st_10", "name": "立式加工中心 #1", "modelId": "eq.cnc.vmc850@1.2.0",
        "transform": { "pos": [1200, 0, 4800], "rotY": 90, "scale": 1 },
        "footprint": { "size": [2400, 2200], "clearance": 1000 },
        "process": { "cycleTime": { "dist": "triangular", "min": 55, "mode": 65, "max": 80 }, "setup": 600 },
        "buffer": { "in": { "capacity": 6 } },
        "tags": [], "equipment": []
      }]
    }]
  }]
}
```

`.vpproj` 文件将同一文档作为可选 `PlantLayout` 段嵌入（沿用项目文件的 PascalCase；未设置时不写出，旧项目不受影响）：

```csharp
ProjectService.Save(path, roots, animation, name, measurements, sceneGraph, logicGraph, lighting, plantLayout);
var layout = ProjectService.LoadPlantLayout(path); // 项目没有 PlantLayout 段时返回 null
```

## 2. 设备模型库

起始清单随资源复制到输出目录：源文件
[`VirtualPathCore/Resources/Equipment/equipment-library.json`](../VirtualPathCore/Resources/Equipment/equipment-library.json)，
运行时通过 `EquipmentLibrary.LoadDefault()` / `EquipmentLibrary.DefaultManifestPath` 访问
（位于可执行文件旁 `Resources/Equipment/equipment-library.json`）。自定义模型库就是同格式的 JSON 文件。

```json
{
  "schemaVersion": "1.0",
  "name": "Virtual Path Core Starter Equipment Library",
  "description": "…",
  "models": [{
    "id": "eq.cnc.vmc850@1.2.0",
    "name": "CNC Vertical Machining Center VMC850",
    "category": "machining",
    "source": "builtin:equip/cnc-vmc850",
    "footprint": { "width": 2400, "depth": 2200, "height": 2400 },
    "clearance": 1000,
    "tags": ["cnc", "milling", "machining"],
    "version": "1.2.0",
    "contentHash": "<64 位小写 SHA-256 十六进制>",
    "description": "…"
  }]
}
```

| 字段 | 含义 |
| --- | --- |
| `id` | 带版本的完整标识 `eq.<name>@<major>.<minor>.<patch>`，须与 `version` 一致 |
| `name`、`category`、`tags` | 显示名、分类 slug、可检索标签 |
| `source` | `builtin:<注册表 ID>`，或相对清单目录的 `.glb` / `.gltf` 文件路径 |
| `footprint` | `width`(X)、`depth`(Z)、`height`(Y)，单位毫米，各自 `>= 0` |
| `clearance` | 最小净空（毫米，`>= 0`） |
| `thumbnailPath` | 可选缩略图路径（相对清单目录） |
| `version` | `major.minor.patch`（仅数字） |
| `contentHash` | 见下文 |
| `description` | 可选说明（描述程序化模型或旧占位映射） |

### 来源与起始清单映射

`builtin:` 引用必须存在于 `BuiltinEquipmentSources.All`。该注册表直接由真实代码派生，因此清单不可能指向凭空编造的 ID：

- `builtin:part/<id>` —— `PartsLibrary.All` 中的零件（`roller`、`carton`、`pallet`、`bolt`、`flange`、`bracket`、`sensor-post`、`gear`）。
- `builtin:scene/<kebab 场景 ID>` —— `IndustrialSceneGenerator` 的 `IndustrialSceneType`（`inspection-line`、`bin-picking`、`palletizing`、`assembly`、`measurement`、`surface-defect`）。
- `builtin:equip/<kind>` —— 由 `EquipmentMeshFactory` 用 `MeshBuilder` 图元构建的专属单机程序化网格：`sorter-delta`、`packer-carton`、`wrapper-stretch`、`cnc-lathe`、`cnc-vmc850`、`washer-ultrasonic`、`marker-laser`（`BuiltinEquipmentSources.EquipPrefix`；与其余真实 builtin 一样按已解析处理，`IsPlaceholder` 为 false）。
- `builtin:placeholder/<name>` —— 为旧清单与自定义占位来源保留的**显式回退**（`BuiltinEquipmentSources.IsPlaceholder(source)` 为 true）；视口会为占位模型绘制改进的占位外壳（见下文）。

Scenario v1 示例中出现的全部模型 ID 在起始清单中的映射（11 个模型全部解析为真实几何，不再使用占位来源）：

| 模型 ID | 来源 | 类型 |
| --- | --- | --- |
| `eq.conveyor.belt@1.0.0` | `builtin:scene/inspection-line` | 真实程序化替代（皮带输送机部件） |
| `eq.conveyor.roller@1.0.0` | `builtin:part/roller` | 真实零件库模型 |
| `eq.vision.station@1.0.0` | `builtin:scene/inspection-line` | 真实程序化替代（检测龙门 + 相机） |
| `eq.robot.palletizer@1.2.0` | `builtin:scene/palletizing` | 真实程序化替代（机器人 + 托盘 + 进料辊道） |
| `eq.sorter.delta@1.0.0` | `builtin:equip/sorter-delta` | 专属程序化网格（底座、机柜、斜槽、分拣箱、指示灯柱） |
| `eq.packer.carton@1.0.0` | `builtin:equip/packer-carton` | 专属程序化网格（输送床、龙门架 + 封箱头、纸箱料仓、控制箱） |
| `eq.wrapper.stretch@1.0.0` | `builtin:equip/wrapper-stretch` | 专属程序化网格（转台 + 底座、缠膜立柱 / 滑架 / 膜卷、已缠绕托盘、安全护栏环 / 立柱） |
| `eq.cnc.lathe@2.1.0` | `builtin:equip/cnc-lathe` | 专属程序化网格（封闭底座 + 滑门窗、主轴 / 卡盘、悬臂控制面板、排屑盘） |
| `eq.cnc.vmc850@1.2.0` | `builtin:equip/cnc-vmc850` | 专属程序化网格（封闭罩 + 前门 / 观察窗、主轴箱立柱、工作台、带屏幕控制面板、冷却液箱） |
| `eq.washer.ultrasonic@1.0.0` | `builtin:equip/washer-ultrasonic` | 专属程序化网格（清洗槽 + 液体、翻盖、控制箱、网篮提手） |
| `eq.marker.laser@1.0.0` | `builtin:equip/marker-laser` | 专属程序化网格（机柜底座、立柱、激光头 + 镜头 / 光束、工作台、安全窗、控制面板） |

### 设备网格解析（`builtin:` 来源）

`PlantModelMeshResolver` / `EquipmentMeshFactory`（`Services/PlantModelMeshResolver.cs`、`Services/EquipmentMeshFactory.cs`）
把模型定义解析为不可变、带缓存的 `EquipmentMeshDescriptor`（缓存键 = 模型 ID + 版本 + 来源 + 类别 + 细节级别；重复查询返回同一实例，不会重复构建）：

| 来源 | 解析出的几何（`EquipmentDetailLevel.Detailed`） |
| --- | --- |
| `builtin:scene/inspection-line` + `conveyor` | 从生成场景中提取 `Conveyor_Frame`、`Conveyor_Skirt`、`Conveyor_Belt`、`Conveyor_Rollers`、`Conveyor_Drive`、`Conveyor_Guides` |
| `builtin:scene/inspection-line` + `inspection` | `Gantry_Frame`、`Inspection_Camera`、`Inspection_RingLight`、`Inspection_RingLight_LED`、`Inspection_LensGlass` |
| `builtin:scene/palletizing`（`conveyor` → 进料辊道；其余 → 机器人单元） | `Robot_Base`、`Robot_Arm`、`Robot_Joints`、`Robot_Tool`、`Robot_Cable`、`Pallet_Base` |
| 其他 `builtin:scene/<scene-id>` | 最多 8 个生成的设备部件（排除地面 / 墙体 / 工件），顺序确定 |
| `builtin:part/roller` + `conveyor` | 多辊滚筒输送床：按宽度排布真实的 `PartsLibrary` 滚筒套筒与轴，再加边梁、支腿与脚座（合并为 `Rollers`、`RollerShafts` 两个部件） |
| 其他 `builtin:part/<id>` | `PartsLibrary` 装配体适配到模型包络，按材质合并 |
| `builtin:equip/<kind>` | 由 `MeshBuilder` 图元（盒体、杆、圆柱 / 圆管、圆环弧）构建的专属单机网格，按材质分组为部件并使用 `PlantMachine*` 材质（类别色机身、钢、镀铬、玻璃、自发光屏幕 / 信号灯、橡胶、纸板、薄膜、液体、安全黄）：`sorter-delta`（7 个部件：`Base`、`Cabinet`、`Chutes`、`Bins`、`BinLiners`、`IndicatorPost`、`IndicatorLight`）、`packer-carton`（9 个部件：`Frame`、`Belt`、`Cartons`、`Feet`、`Gantry`、`SealingHead`、`ControlBox`、`Screen`、`Beacon`）、`wrapper-stretch`（9 个部件：`Base`、`Turntable`、`Pallet`、`Load`、`FilmWrap`、`Mast`、`FilmArm`、`FilmRoll`、`SafetyRing`）、`cnc-lathe`（11 个部件：`Base`、`Enclosure`、`DoorFrame`、`Window`、`Spindle`、`ChuckJaws`、`ChipTray`、`ControlArm`、`ControlPanel`、`Screen`、`PanelButtons`）、`cnc-vmc850`（13 个部件：`Base`、`Enclosure`、`DoorFrame`、`Window`、`Worktable`、`ToolHolder`、`SpindleNose`、`Hardware`、`ControlScreen`、`PanelButtons`、`EStop`、`Beacon`、`CoolantTank`）、`washer-ultrasonic`（9 个部件：`Base`、`Cabinet`、`TankRim`、`Liquid`、`Lid`、`Basket`、`ControlBox`、`Screen`、`Buttons`）、`marker-laser`（15 个部件：`Base`、`Cabinet`、`Table`、`Workpiece`、`Column`、`Frame`、`Window`、`LaserHead`、`Lens`、`LensGlass`、`LaserBeam`、`ControlPanel`、`Screen`、`Buttons`、`StatusLight`） |
| `builtin:placeholder/<name>` | 旧清单的显式回退：占位外壳（倒角琥珀色机柜 + 深色底座 / 顶盖 + 类别色色带，`SurfaceDetail.PaintedMetal`） |
| 未知 builtin（含未知 `builtin:equip/<kind>`）/ 外部 `.glb` 路径 | 回退到占位外壳 |
| 未知模型 ID（不在设备库中） | 未知色纯包络盒（不生成嵌套部件） |

- **几何共享**：描述符只构建一次（用 `IndustrialSceneGenerator` 无头生成场景、用 `PartsLibrary` 构件），拟合进模型包络
  （`宽 × 高 × 深`，底面在 `Y = 0`，X/Z 居中），按材质合并后缓存。所有工位引用同一批 `MeshData` 实例——不会为每个工位复制顶点数据；只有
  `SceneObject` 节点、变换与 `Material` 副本是逐工位的。
- **材质**：真实网格保留生成器调色板（拉丝铝、机床蓝漆、橡胶皮带、自发光指示灯等）；`builtin:equip/<kind>` 专属网格使用
  `EquipmentPalette.CategoryColor(category)` 的 `PlantMachineBody`（输送线钢蓝、检测青绿、机器人暖棕橙、机加石板灰蓝、包装牛皮纸色、分拣紫灰、
  清洗青灰、打标暖灰），以及共享的 `PlantMachineSteel` / `Base` / `Chrome` / `Rubber` / `Glass` / `Screen` / `Signal` /
  `Cardboard` / `Wood` / `Film` / `Safety` / `Liquid` / `Coolant` / `Laser` / `Stop` 材质。简化 LOD 轮廓使用相同的类别色；
  旧占位外壳的强调色仍把类别色与琥珀占位色混合。
- **简化 LOD**（`EquipmentDetailLevel.Simplified`）为每个模型返回单个类别色轮廓部件。
- **健壮性**：未知 ID、未知 builtin 目标、外部路径以及抛异常的生成器都不会让场景生成崩溃——解析器捕获构建失败并回退到占位外壳（或未知盒体）。

### 内容哈希

`ComputeContentHash(model)`（以及 `RefreshContentHash` / `RefreshContentHashes`）返回小写 SHA-256 十六进制：

- **路径来源**且文件相对清单目录存在 → 对文件字节计算 SHA-256。
- **`builtin:` 来源**（或文件不存在）→ 对规范化元数据字符串（`id、name、category、source、footprint 宽/深/高、clearance、
  排序后的 tags、version、description`）计算确定性 SHA-256。任一字段变化或版本升级都会改变哈希。

`AddOrUpdate` 在写入前总会重新计算哈希；磁盘上引用文件变化后调用 `RefreshContentHashes()` 即可刷新。

### 模型库 API

```csharp
var library = EquipmentLibrary.LoadDefault();          // 或 Load(path) / FromJson(json)
library.Validate();                                    // IReadOnlyList<ValidationIssue>；EnsureValid() 抛异常
library.Find("eq.cnc.vmc850@1.2.0");                   // 精确版本
library.Find("eq.cnc.vmc850");                         // 不带版本 → 语义版本最新
library.FindAll("eq.cnc.vmc850");                      // 全部版本，升序
library.Search(category: "machining");
library.Search(tags: new[] { "cnc", "milling" });      // 默认要求包含全部标签；matchAllTags:false 为任一
library.Search(text: "VMC850", latestOnly: true);
library.AddOrUpdate(definition, baseDirectory: dir);   // 新增或替换同 ID 条目；自动重算哈希
library.Remove("eq.cnc.vmc850@1.2.0");                 // 删除单个版本；不带版本则删除该模型全部版本
var next = library.BumpVersion(definition, EquipmentVersionBump.Minor);     // 仅返回新版本副本，不注册
var published = library.PublishNewVersion("eq.cnc.vmc850", EquipmentVersionBump.Patch); // 注册新版本并保留旧版本
library.Save(path);                                    // 同时把 BaseDirectory 设为清单所在目录
```

`Validate(baseDirectory?)` 校验：schema 版本、ID 语法 + `@version` 后缀 + 与 `version` 一致、完整 ID 唯一、
名称/分类/来源必填、`builtin:` 是否已注册或相对 `.glb`/`.gltf` 文件是否存在（拒绝绝对路径、盘符、URI 与 `..`）、
可选缩略图路径安全性与存在性、占地尺寸非负有限、净空 `>= 0`、标签规则、SHA-256 格式及是否过期。

## 3. Scenario v1 互通

`ScenarioV1`（`VirtualPathCore/Models/Scenario/ScenarioV1.cs`）对应
`virtual-path-sim/contracts/schemas/scenario.v1.schema.json`：

- zones → lines → stations（`id`、`name`、`modelId`、`transform`、`footprint`、`process`、`buffer`、`tags`），
  products（`route`、`bom`）、orders、shifts/breaks、aisles、connections、simulation、metadata；
- 字符串保留契约原始取值（`"mm"`、`"s"`、`"Y"`、`"constant"`、`"triangular"`、`"conveyor"` 等）；
- 源文档中缺省的可选字段保持 `null` 且写出时省略，因此“解析 → 序列化”往返后属性集合与取值与原文档一致（不会凭空补默认值）；
- `ScenarioV1Json` 使用 camelCase 并拒绝未知属性（`UnmappedMemberHandling.Disallow`）；不内嵌完整 JSON Schema 校验，
  语义检查由映射器以问题列表返回。

```csharp
var scenario = ScenarioV1Json.Load(path);                          // 或 Parse(json) / Serialize(scenario) / Save(...)
var library  = EquipmentLibrary.LoadDefault();
var result   = ScenarioV1Mapper.ToPlantLayout(scenario, library);  // ScenarioImportResult { Plant, Issues, IsValid }
var plant    = result.Plant;                                       // 与 Scenario 相同的 ID / 变换 / 占地
var back     = ScenarioV1Mapper.ToScenario(plant, scenario);       // 从 plant 重建 zones，保留模板的 products/orders/…
var minimal  = ScenarioV1Mapper.ToScenario(plant);                 // 无模板：单一产品 p_1 + 8 小时班次 + 默认仿真设置
```

`ToPlantLayout` 用传入模型库解析每个工位的 `modelId`（找不到记 `unknown_model`；测试断言三份契约示例导入零问题），同时报告
语义问题（`duplicate_id`、`id_invalid`、`process_invalid`、`footprint_invalid`、`route_unknown_station`、
`connection_unknown_station`、`order_unknown_product`、`unsupported_units` 等），但仍会尽量构建层级；重复/非法 ID 会用生成 ID
替换，使结果层级保持结构合法。

三份参考 fixture 从 `virtual-path-sim/contracts/examples/` 复制到 `VirtualPathCore.Tests/contracts/`（仍以 sim 仓库为单一事实源），
并在构建时写入测试输出目录的 `contracts/`（说明见 `VirtualPathCore.Tests/contracts/README.md`）。`ScenarioV1InteropTests`
解析它们、断言关键字段、验证语义级往返一致、用起始模型库映射到整厂层级，再从层级重建 Scenario。

## 4. 桌面编辑器 UI

M1a 的 UI 切片在主窗口中提供整厂层级与设备库的编辑能力。所有编辑操作都经过 `PlantEditorViewModel`（不依赖 UI，有 ViewModel
级单元测试），并在共享的 `UndoRedoManager` 上记录基于快照的撤销步骤（Ctrl+Z / Ctrl+Y、工具栏与「编辑」菜单）。

### 入口

| 入口 | 位置 |
| --- | --- |
| 整厂浏览器 + 设备库 | 左侧边栏顶部的 **整厂** 页签（与 **场景** 页签并列） |
| 从菜单打开整厂页签 | **窗口 → 整厂布局与设备库** |
| 导入 Scenario v1 | **文件 → 导入场景 JSON...** |
| 导出 Scenario v1 | **文件 → 导出 → 导出场景 JSON...** |
| 导入 CAD 文件（向导） | **文件 → 导入 CAD 文件…**（`CadImportWindow`） |
| 对齐 CAD 占位符 | **文件 → 对齐 CAD 占位符…**，或「整厂」页签整厂树上方的 **对齐 CAD 占位符…** 按钮（`AlignCadPlaceholdersCommand`，导入 CAD 后启用） |
| 导出整厂几何 JSON | **文件 → 导出 → 导出几何 JSON…** |
| 工位检查器 | 右侧属性面板；在整厂树中选中工位时自动显示 |

不新增单键快捷键；沿用现有的 **Ctrl+Z / Ctrl+Y** 撤销 / 重做、**Esc**（检查器显示工位时取消工位选择）、
**Enter / 失去焦点**（提交树内联重命名与工位名称输入）与 **Delete**（焦点位于整厂树内时删除所选整厂节点，否则与以前一样删除所选场景对象）。

### 整厂浏览器

- 树结构为 **整厂 → 区域 → 产线 → 工位 → 设备**；每行显示节点名称（可直接在树中编辑）与右侧的稳定 ID；工位 / 设备行的
  提示框显示其 ID 与设备模型 ID。
- 工具栏按钮（也在树的右键菜单中）：**+ 区域**、**+ 产线**、**+ 工位**、**+ 设备**、**重命名**、**删除**。添加操作以上下文
  选择为准：产线添加到所选区域（或当前选择所在的区域），工位添加到所选产线，设备添加到所选工位。缺少上下文时按钮保持禁用，
  工具栏下方的状态行会提示需要选择什么。
- 选中工位会更新共享的 `MainViewModel.SelectedStation` 并打开工位检查器。在 3D 场景树（或视口）中选中场景对象会清除工位选择；
  选中工位期间对象检查器让位于工位检查器。`Esc` 清除选择。
- 添加 / 重命名 / 删除会更新脏标记（`IsModified`，标题中的 `*`），并可撤销 / 重做。创建整厂属于第一个区域的撤销步骤：
  撤销第一个区域即回到「无整厂」。

### 设备库浏览器

- 位于 **整厂** 页签底部，加载 `EquipmentLibrary.LoadDefault()`。
- 搜索框（ID / 名称 / 类别 / 描述 / 标签）与 **类别**、**标签** 下拉框过滤列表；清除按钮重置全部筛选。每行显示模型名称、
  仅对旧 `builtin:placeholder/...` 来源显示的 **占位** 徽标（起始清单 11 个模型均不显示）、类别以及毫米制的占地 / 净空；提示框显示模型 ID 与描述。
- **添加为工位** 将所选模型追加到所选产线：`ModelId` 为设备库 ID，占地 `width` / `depth` 与 `clearance` 复制自模型
  （未知模型回退为 1 m × 1 m / 0 mm），名称取模型名称并在产线内去重，位置紧挨着前一个工位沿 +X 放置
  （`prevX + prevExtentX / 2 + prevClearance + clearance + width / 2`，Z 相同，`Y = 0`；前一个工位的 X 向占用范围会考虑其
  `rotY`）。空产线从原点开始。所选模型也可通过 **+ 设备** 作为子设备添加。

### 工位检查器

字段在 Enter 或失去焦点时提交；每个字段都会校验、按（工位, 字段）合并为一个撤销步骤，并同步反映在整厂树中。
工艺 / 缓冲区字段共用同一错误卡片：非法输入恢复为已保存的值。可选的工艺 / 缓冲区值为文本框——留空即从 JSON 中省略该项。

| 字段 | 属性 | 规则 |
| --- | --- | --- |
| 名称 | `PlantStation.Name` | 去除首尾空白，不能为空；树行名称立即更新 |
| 设备模型 | `PlantStation.ModelId` | 设备库 ID 下拉框（当前 ID 不在库中时也会列出）；须符合 `eq.<name>[@<version>]` |
| 位置 X / Y / Z | `Transform.Pos`（mm） | 有限数 |
| 绕 Y 旋转 | `Transform.RotY`（度） | 有限数 |
| 占地宽度 / 深度 | `Footprint.Size`（mm） | 有限数且 `> 0` |
| 净空 | `Footprint.Clearance`（mm） | 有限数且 `>= 0` |
| 节拍时间分布与参数 | `Process.CycleTime` | 类型下拉框 `constant`、`uniform`、`triangular`、`normal`、`lognormal`、`exponential`、`empirical`；只显示并保存当前类型的参数：`constant` → value；`uniform` → min、max（`min <= max`）；`triangular` → min、mode、max（`min <= mode <= max`）；`normal` → mean、stdDev（`stdDev > 0`，已有的可选 `min`/`max` 截断边界会保留）；`lognormal` → mu（任意有限数）、sigma（`sigma > 0`）；`exponential` → mean（`mean > 0`）；`empirical` → 以逗号 / 分号 / 空白分隔的样本列表（`>= 0`，至少一个；可带 `[...]` 方括号）。除 mu 外参数均为有限数且 `>= 0`。切换类型时重叠参数沿用，其余丢弃（默认值：constant `0`；uniform `[0, 1]` / `[0, value]`；triangular `0 / 1 / 2`；normal `0 / 1`；lognormal `0 / 1`；exponential `1`；empirical 单个样本）。 |
| 换型时间 | `Process.Setup`（秒） | 可选；留空清除（`null`，从 JSON 省略）；有限数且 `>= 0` |
| MTBF | `Process.Mtbf`（秒） | 可选；留空清除；有限数且 `> 0` |
| MTTR | `Process.Mttr`（秒） | 可选；留空清除；有限数且 `>= 0` |
| 报废率 | `Process.ScrapRate` | 有限数，范围 `[0, 1]` |
| 缓冲区入口 / 出口容量 | `Buffer.In.Capacity` / `Buffer.Out.Capacity` | 可选整数槽位数（`>= 0`）；留空清除该侧（两侧都为空时同时清除 `Buffer`） |

首次编辑相关字段前 `PlantStation.Process` 与 `PlantStation.Buffer` 保持 `null`（在无工艺的工位上提交未改动的默认报废率 `0` 不产生任何变更）。
在无工艺的工位上编辑换型时间 / MTBF / MTTR / 报废率时会创建 `cycleTime = constant(0)` 的工艺块，确保导出 Scenario 时工艺块合法。
每个字段使用独立合并键（`station:<id>:process.cycle.<field>`、`process.setup|mtbf|mttr|scraprate`、`buffer.in|out`），
因此同一字段的连续编辑合并为一条撤销记录，不同字段各自成步；每次提交或校验失败后都会从实时模型刷新整个检查器，
切换选中工位后旧检查器实例的编辑会被忽略。

### Scenario v1 导入 / 导出

- **文件 → 导入场景 JSON...** 读取 Scenario v1 JSON（`ScenarioV1Json.Load`），用
  `ScenarioV1Mapper.ToPlantLayout(scenario, Library)` 映射并作为一个可撤销步骤替换当前整厂；导入的文档保留为导出模板。
  语义问题（`unknown_model`、`route_unknown_station` 等）会在警告对话框中列出，整厂仍会构建；解析错误显示为错误对话框，
  当前整厂保持不变。
- **文件 → 导出 → 导出场景 JSON...** 生成 `ScenarioV1Mapper.ToScenario(plant, template)` 并用 `ScenarioV1Json.Save` 写出
  （文件选择器，`*.json`）。区域 / 产线 / 工位始终来自当前整厂；产品、订单、班次、通道、连接、仿真与元数据保留自导入模板。
  每个工位的 `transform`、`footprint` 以及 `process` / `buffer` 块都从实时整厂导出：`Process.CycleTime`（仅当前分布的字段，
  未使用字段保持 `null` 并被省略）、已设置的 `setup` / `mtbf` / `mttr` / `scrapRate`，以及已设置的 `buffer.in` / `buffer.out`
  容量；无工艺的工位导出 `cycleTime = constant(0)`。重新导入导出的 JSON 可恢复相同的工艺 / 缓冲区数值（由
  `StationInspectorProcessBufferTests` 验证）。
  新建项目、打开项目或未导入过场景时模板为空，导出会合成最小 Scenario（单一产品按顺序经过全部工位 + 默认 8 小时班次 + 默认仿真）。

### CAD 导入向导与占位符对齐（M1b / M8）

- **文件 → 导入 CAD 文件…** 打开向导（`CadImportWindow` 绑定 `CadImportViewModel`）：文件选择器
  （`.dxf / .dwg / .step / .stp / .ifc`）→ 选项（格式、容差、目标 **新区域** 或现有区域、名称）→ 带进度与取消的转换 →
  成功摘要或结构化错误卡片。完整流程、错误码与匹配规则见 `docs/cad-import.zh-CN.md`。所有向导逻辑位于
  `CadImportViewModel`（不依赖 UI，转换器以委托注入）与 `CadImportPlanner`（格式识别、校验、目标选项、摘要、错误映射）中。
- 应用导入（`PlantEditorViewModel.ApplyCadImport`）是一个可撤销步骤：缺少整厂时创建整厂，创建新区域或向所选区域追加新产线
  （默认目标为所选产线 / 区域所在区域，否则为 **新区域**），写入 `PlantLayout.CadSource` 并选中新产线；此时还不创建工位。
- 成功后可点 **打开占位符对齐…**，之后可通过 **对齐 CAD 占位符…** 对 `PlantEditorViewModel.LastCadImport` /
  `LastCadImportLineId` 重新运行；对话框 `CadAlignmentWindow` 绑定 `CadAlignmentViewModel`：每个 DXF 块引用或 IFC / STEP 构件一行，
  显示自动匹配结果、置信度、CAD 位置 / 旋转（只读）以及下拉框（`未匹配` + 设备库全部模型）。覆盖选择时计数与自动匹配率实时更新。
- **应用到厂区**（`PlantEditorViewModel.ApplyCadAlignment` + `CadAlignmentApplier.BuildStations`）把每个已匹配行作为工位追加到目标产线，
  整体为一个可撤销步骤：`ModelId` 取自设备库，`Transform.Pos` 为 CAD 毫米坐标，`RotY` 取 CAD `rotationDeg`，占地 / 净空来自
  `PlantStationPlacement.DefaultFootprint(model)`，名称在产线内去重。未匹配、未知模型与坐标非有限的行会被跳过并报告
  （`unmatched`、`unknown_model`、`invalid_position`）；至少需要一个已匹配行。第一个新增工位会被选中。
- 匹配（`CadPlacementMatcher`）是确定性的：对名称（以及类名和类型类属性）分词，展开中英文别名（`加工中心`、`CONVEYOR`/`BELT`、`ROLLER` 等），
  再按 ID 词元（1.0）、标签（0.9）、名称（0.8）、类别（0.5）计算加权覆盖率。最高分 ≥ 0.5 且领先第二名 ≥ 0.15 才接受；否则返回未匹配，
  原因 `ambiguous`、`below_threshold`、`no_tokens` 或 `empty_library`。10 个典型名称的验收样例（`CNC_VMC850`、`VMC-850`、`加工中心`、
  `CONVEYOR`、`BELT`、`PALLETIZER`、`WRAPPER`、`LATHE`、`WASHER`、`MARKER`）命中 10 / 10（≥ 80% 目标）。
- `PlantCadSource` 记录输入路径、文件名、格式、容差、SHA-256、GLB / 元数据缓存路径、三角形 / 顶点 / 节点 / 图层 / 占位符 / 警告数量与导入时间。
  该字段可选（缺省时不写入 JSON），随整厂一起克隆并进入撤销 / 重做快照。

### 几何服务与导出（M8）

`PlantGeometryService`（`Services/PlantGeometryService.cs`，纯静态）在进程内复刻 `virtual-path-sim` `ScenarioValidator` 的布局规则，
使编辑器与仿真器结果一致：

| API | 结果 |
| --- | --- |
| `FootprintOf(station)` → `OrientedFootprint` | 由 `footprint.size`、`transform.pos` 的 X/Z 与 `rotY` 得到 X/Z 平面内的旋转矩形（与仿真器相同的轴：`axisX = (cos, sin)`、`axisZ = (-sin, cos)`）；`Corners()` 返回 4 个角点，`Aabb()` 返回轴对齐包围范围 |
| `Overlaps(a, b)` | SAT 相交判定，容差 `1e-9`；仅相触的矩形 **不** 算相交 |
| `Distance(a, b)` / `EdgeGap(a, b)` | 边到边的最小点到线段距离（毫米）；相交或相触时为 0 |
| `EvaluatePair(a, b)` / `EvaluatePairs(plant)` | `Overlaps`、`EdgeGapMm`、`RequiredClearanceMm = max(clearanceA, clearanceB)`、`ClearanceSatisfied` |
| `CheckLayout(plant, aisles)` / `QueryOverlaps(plant, aisles)` | 与仿真器兼容的违规：先 `LAYOUT_FOOTPRINT_OVERLAP`，当 `gap + 1e-9 < max(clearanceA, clearanceB)` 时 `LAYOUT_CLEARANCE_VIOLATION`，当 `width + 1e-9 < minWidth` 时 `AISLE_WIDTH_BELOW_MIN`；实体 ID 按字典序排序；同时填充 `Message`、`FixHint`、`GapMm`、`RequiredMm` |
| `QueryBbox(plant, stationId, library?)` | 单个工位的 3D AABB（`Min`、`Max`、`Size`，毫米）：旋转占地 AABB 加上 `[pos.Y, pos.Y + 高度]`（模型高度，未知时回退 1800 mm）；工位不存在时返回 `null` |
| `BuildStations(plant, library?)` / `ExportGeometry(plant, library?, aisles?)` | 每个工位的 OBB 角点、占地 AABB、3D AABB、高度与净空；全部工位对；通道校验；所有违规 |
| `ExportGeometryJson(...)` / `ParseGeometryJson(json)` | 缩进 camelCase JSON（`schemaVersion`、`units`、`upAxis`、`stations[]` 含 `corners`、`footprintAabb`、`aabbMin`、`aabbMax`、`pairs[]`、`aisles[]`、`violations[]`） |

- **文件 → 导出 → 导出几何 JSON…**（`MainViewModel.ExportGeometryCommand`；无界面等价入口 `MainViewModel.ExportGeometryToPath(path)`）
  把 `PlantGeometryService.ExportGeometryJson(plant, library, ScenarioTemplate?.Aisles)` 写入所选的 `*.json` 文件，并在 `CameraInfo` 中报告文件名。
  没有整厂时会给出警告且不写文件。
- `ScenarioV1Mapper.ToScenario` 已如实导出每个工位的 `transform.pos`、`rotY`、`scale`（为 1 时省略）、`footprint.size` 与 `clearance`
  （为 0 时省略）；测试断言了这些值，并验证 Scenario v1 文档映射回整厂后几何导出完全一致（位置、角点、净空）。
- 净空语义：`gap >= max(clearanceA, clearanceB)` —— 取两个工位所需净空的较大值，而不是两者之和（「添加为工位」的自动摆放更宽松，因此始终满足规则）。
- 占地几何忽略 `transform.scale`（与仿真器一致）；`scale` 仅影响占位 3D 可视化（`PlantSceneBuilder`）。

### 文档接线（`.vpproj`）

- `MainViewModel.Plant` 持有 `PlantEditorViewModel`。`LoadProjectAsync` 通过 `ProjectService.LoadPlantLayout(path)` 读取可选的
  整厂段落并调用 `Plant.LoadPlant(...)`（不记入撤销栈、选中根节点、清空场景模板）。没有 `PlantLayout` 段落的旧项目加载后为
  **无整厂**，其余行为与以前完全一致。
- `SaveProjectToAsync` 与自动保存把 `Plant.Plant` 传给 `ProjectService.Save(..., plantLayout: ...)`；**新建项目** 会清空整厂。
  除项目加载期间外，任何整厂改动都会置 `IsModified`。
- 整厂编辑的撤销 / 重做共用现有的 **编辑 → 撤销 / 重做**（Ctrl+Z / Ctrl+Y）与工具栏按钮。包含整厂占位根克隆的场景撤销快照在
  撤销 / 重做后仍只会解析为一份全新的可视化根。

### 3D 可视化：设备网格、实例化、LOD、空间索引与 CAD 参考模型

- `PlantSceneBuilder` 仍把每个工位转换为纯规格（`PlantSceneObjectSpec`，毫米 → 场景米制）：按工位占地（`width × depth`）与设备模型高度
  （缺省 1800 mm）确定的 **工位主体**，加上净空 `> 0` 时的 **净空垫**（厚 20 mm，尺寸为占地 + `2 × clearance`）。语义颜色保持不变
  （琥珀 = 占位模型、钢蓝 = 已解析的 builtin、红 = 未知模型、深青 = 净空垫），`Transform.Scale` 同时缩放尺寸与净空。同一份规格也供
  `PlaybackLayout`、空间索引与场景构建器使用。
- `PlantSceneBuilder.BuildSceneObject` 将规格包装为带 `PlantVisual` 标记的 `<整厂名> · Layout` 根；`ScenarioSceneGenerator.Sync` /
  `SyncFromPlant` 为每个工位创建 / 更新生成根（每个根仍恰好一个净空垫子节点 + 一个工位主体子节点，ID / 标记 / 原地更新语义不变）。
- **嵌套设备模型**（`PlantEquipmentVisuals`）：每个工位主体子节点下挂一个 `EquipmentModel` 容器（`PlantEquipmentModel` 标记，局部原点位于
  占地底面中心，缩放 = 工位尺寸 ÷ 模型包络，带模型 ID / 缓存键 / 细节级别属性），每个描述符部件一个子节点（`PlantEquipmentPart`，共享
  `MeshBlueprint`，克隆 `Material`）。当部件替代包络盒时（已解析模型与占位外壳），旧的参数化盒体被停用（`Active = false`），但仍作为逻辑工位节点保留
  `Parametric` 属性、规格名称与旧材质值——因此 `FindStationBody`、`GetStationId`、检查器与回放快照继续有效。在逐工位场景中，嵌套部件 / 容器同样带有
  生成标记与工位 ID（不带 `SpecKind` 标记），保存时被过滤，拾取时回溯到工位：`ScenarioSceneGenerator.FindStationBodyFor`、
  `PlantEquipmentVisuals.FindOwningBody` 与 `MainViewModel.MapHitToSelectionTarget`（用于视口悬停 / 点击）返回工位主体。未知模型仍为红色纯盒体，不创建容器。
- **实例化 / 静态合批**：相同 `ModelId` 共享一个描述符，所有工位引用同一批 `MeshData` 对象（`PlantScenePerformanceTests` 按引用相等断言）。隐藏的旧盒体
  被 `MeshBatcher` 跳过；活动部件按材质跨工位合并为一次世界空间绘制批次（10 条相同输送线 → 7 个批次、每批 10 个对象；300 个简化工位 → 5 个批次）。
  回放着色继续作用于嵌套部件：`PlaybackScenePresenter` 绑定主体及其所有后代材质，写入 Albedo / Emissive / Metallic / Roughness / Name（`Playback_<State>`）
  以及便于合批的平面材质参数，状态变化时使批次缓存失效，退出时恢复每个原始材质。
- **LOD**（`PlantLodPolicy`，纯函数且确定）：
  - *工位数量*：`DecideDetailLevel(stationCount)` 在工位超过 `PlantLodSettings.DetailedStationLimit`（默认 80）时为整厂选择简化轮廓；
    `PlantVisualOptions.DetailOverride` 可强制任一细节级别；
  - *相机距离*：`Decide` / `DecideAll` 按到包围球的距离把工位分类为 `Detailed`（≤ `NearDistance` = 18 m）、`Simplified`（≤ `FarDistance` = 45 m）
    或 `Culled`（更远）；选中 / 聚焦的工位始终保持精细；标签（`ShowLabel`）只对 `LabelDistance`（30 m）内的精细工位显示；
  - `MainViewModel` 通过两个构建器与 `FitPlant` 使用工位数量规则；相机距离策略已可供渲染器接入并有测试覆盖，但渲染器目前尚未逐帧切换 LOD。
- **空间索引**（`PlantSpatialIndex`）：X/Z 平面上的工位占地均匀网格（默认 4 m 网格，包围范围含净空垫）。查询：`QueryRadius`（到有向占地的距离，
  先按距离再按 ID 排序）、`QueryBox`（对有向占地做精确 2D SAT）、`PointInStation`（占地命中，最近中心优先，平局按 ID）、
  `RaycastNearest` / `TryRaycastNearest`（网格步进 + 有向占地精确平板测试，可选净空垫）以及 `Bounds`（占地 + 净空 + 高度）。
  `FromPlant(plant, library)` / `FromSpecs(specs)` 复用同一份场景规格。`MainViewModel.GetPlantSpatialIndex()` 按整厂修订版本缓存索引；
  **视图 → 适配整厂视图**（`FitPlantCommand`，`CameraPoseRequested`）用 `Bounds` 取景。视口点击仍采用三角形拾取并映射回工位主体；空间索引为悬停 / 拾取
  调用方提供快速工位查询（`PointInStation` / `QueryRadius` / `RaycastNearest`），并以暴力参考实现对半径、盒体与射线查询逐项校验。
- **CAD 参考模型**（`CadGlbSceneLoader`、`MainViewModel.RefreshCadReference`）：在 CAD 导入之后——以及打开带持久化 `PlantLayout.CadSource` 的项目时——
  通过 `ModelImporterService` 载入转换出的 `model.glb`，作为带 `CadReference` 标记的 `CAD Reference · <文件名>` 场景根加入场景，外层缩放 0.001
  （sidecar 毫米 → 场景米制）。它被 `.vpproj` 保存过滤（`SceneRootsForSave` / `IsGeneratedSceneRoot`），下次导入时替换，不会被回放工位着色触碰，
  并可在 **文件 → 显示/隐藏 CAD 参考模型**（`ToggleCadReferenceCommand`）中切换显示——对整棵子树切换 `Active`，几何保留以即时切换。
  缺失或损坏的 GLB 不会抛异常：`HasCadReference` 保持 false，`CadReferenceStatus` 给出原因。
- **验证**：`EquipmentMeshResolverTests`（各 `builtin:` 前缀、7 个专属 `builtin:equip/<kind>` 网格与旧占位外壳的对比、旧占位来源、
  未知 ID / 未知 kind、缓存键、包络内包围盒、类别材质）、`PlantLodPolicyTests`、`PlantSpatialIndexTests`（300 工位、与暴力实现等价、延迟）、
  `PlantScenePerformanceTests`（300 工位生成耗时、几何共享、合批、空间遍历）、`PlantEquipmentVisualTests`（嵌套视觉、几何共享、回放着色、
  视图模型接线、本地化键）、`StationInspectorProcessBufferTests`（全部 7 种节拍分布、工艺 / 缓冲区校验、撤销合并、Scenario v1 往返、
  本地化键）与 `CadGlbSceneLoaderTests`（微型 GLB、缺失 / 损坏文件、导入 / 重载 / 替换 / 显隐、保存过滤、真实 sidecar 集成）。

## 局限与后续步骤

- **设备视觉 / LOD 限制**：起始 11 个模型全部解析为程序化几何（4 个场景 / 零件库替代 + 7 个专属 `builtin:equip/<kind>` 网格）；
  `builtin:placeholder/...` 仍作为旧清单与未知 builtin 来源的显式回退，渲染改进后的占位外壳（倒角机柜、底座、顶盖、类别色带）而非专属机床网格；
  清单引用的外部 `.glb` / `.gltf` 设备来源在视口中仍回退到占位外壳（目前只有 CAD 参考管线加载 GLB）。专属网格由盒体 / 杆 / 圆柱 / 圆管 /
  圆环弧构成并按材质分组（每个模型 7–15 个部件、约 950–2 500 个三角形）；它们是可辨识的轮廓而非 CAD 级复刻（无内部机构、无运动部件、
  观察窗为不透明外壳）。部件共享 CPU 几何并按材质静态合批，但渲染器在上传时仍会为每个对象创建独立的 GPU `Mesh`（尚未实现共享 GPU 缓冲 /
  硬件实例化），停用的旧工位主体盒体仍作为极小的 CPU 网格留在场景图中。相机距离 LOD（`PlantLodPolicy.Decide*`）已实现为纯函数并有测试，
  但尚未逐帧应用；整厂超过 80 个工位时生成阶段即切换为简化轮廓，此时单个工位不会自动恢复精细细节。
- **CAD 导入 / 对齐限制**：转换后的 GLB 作为静态参考模型渲染（支持 `ModelImporterService` 已实现的索引图元、节点平移 / 旋转 / 缩放、PBR 因子与贴图路径；
  节点的 `matrix` 旋转 / 缩放、蒙皮、变形目标与动画被忽略；没有图层树 / 逐图层显隐，除共享原点外没有图纸到整厂的额外偏移；参考模型按缓存路径重建——GLB 缺失只会关闭参考模型）。
  DWG 需先导出为 DXF；对齐只列出 DXF 块引用与 IFC / STEP 叶子构件（不含装配体或空间容器），对话框中位置 / 旋转为只读，忽略 DXF 引用缩放；
  匹配基于词元 + 别名（无模糊编辑距离，因此单独写 `CNC` 仍为歧义）。详见 `docs/cad-import.zh-CN.md`。
- **几何校验范围**：仅覆盖两两占地相交 / 净空与通道宽度（Scenario v1 通道只有 width / minWidth，没有几何）；不含高度 / 垂直净空或可达性校验，
  几何 JSON 是编辑器侧报告而非 Scenario v1 文档。权威校验仍是 `virtual-path-sim` 对导出 Scenario JSON 执行的 `ScenarioValidator`。
- **编辑范围**：桌面 UI 覆盖 添加 / 重命名 / 删除 / 选择、上述工位字段（变换、占地 / 净空、工艺节拍 / 换型 / MTBF / MTTR / 报废率与缓冲区容量）、
  设备库搜索 / 放置、CAD 导入 + 对齐与 Scenario v1 导入 / 导出。尚未提供：
  跨产线 / 区域的拖拽重排或改挂（模型中已有 `MoveStation` / `MoveLine` / `MoveZone` / `MoveEquipment`）、2D 占地 / 净空叠加显示、
  吸附放置、编辑 `normal` 分布的截断边界（`min` / `max` 在编辑时会保留，但只能在 JSON 中修改）、设备库增删改与版本回退、自定义清单加载。
- **Scenario 模板保持原样**：导入后增删或重排工位不会重写模板的 `products[].route` 与 `connections[]`，因此它们可能引用已不存在的
  工位 ID（`virtual-path-sim` 校验时会报告 `route_unknown_station` / `connection_unknown_station`）。无模板导出时会合成最小
  Scenario，使单一产品按顺序经过当前全部工位。
- **撤销历史**：整厂编辑与场景编辑共用同一个 `UndoRedoManager` 栈；生成工业场景或加载项目会清空该栈（既有行为），整厂撤销历史
  也会一并清空。
- **未内嵌 JSON Schema 校验器**：校验逻辑按 Scenario v1 中整厂 / 设备层所需规则手写；契约测试仍以 `virtual-path-sim` 为单一事实源。
