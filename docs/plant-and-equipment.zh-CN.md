# 整厂层级、设备模型库与 Scenario v1 互通

里程碑 **M1a** 的非 UI 数据基座：整厂场景层级、设备模型库，以及与 `virtual-path-sim` **Scenario v1** 契约的读取侧互通。
以下内容全部是 `VirtualPathCore` 中不依赖 UI 的普通 .NET 代码，供后续编辑器面板与渲染逻辑直接使用。

| 模块 | 代码位置 |
| --- | --- |
| 整厂层级 | `VirtualPathCore/Models/Plant/`（`PlantLayout`、`PlantZone`、`PlantLine`、`PlantStation`、`PlantEquipment`、`StationTransform`、`StationFootprint`、`StationProcess`、`ProcessTimeDistribution`、`StationBuffer`） |
| 校验与 ID 生成 | `PlantLayoutValidator`、`PlantIdGenerator`、`PlantIds`、`PlantValidationException` |
| 层级 JSON | `PlantLayoutJson`（独立文档）、`ProjectData.PlantLayout` + `ProjectService.LoadPlantLayout`（`.vpproj` 段落） |
| 设备模型库 | `VirtualPathCore/Models/Equipment/` + `EquipmentLibrary`、`BuiltinEquipmentSources` |
| 起始清单 | `VirtualPathCore/Resources/Equipment/equipment-library.json` |
| Scenario v1 | `VirtualPathCore/Models/Scenario/ScenarioV1.cs`、`ScenarioV1Json`、`ScenarioV1Mapper` |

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
    "source": "builtin:placeholder/cnc-vmc850",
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
| `description` | 可选说明（用于标注占位映射） |

### 来源与起始清单映射

`builtin:` 引用必须存在于 `BuiltinEquipmentSources.All`。该注册表直接由真实代码派生，因此清单不可能指向凭空编造的 ID：

- `builtin:part/<id>` —— `PartsLibrary.All` 中的零件（`roller`、`carton`、`pallet`、`bolt`、`flange`、`bracket`、`sensor-post`、`gear`）。
- `builtin:scene/<kebab 场景 ID>` —— `IndustrialSceneGenerator` 的 `IndustrialSceneType`（`inspection-line`、`bin-picking`、`palletizing`、`assembly`、`measurement`、`surface-defect`）。
- `builtin:placeholder/<name>` —— 尚无专属程序化生成器的设备的**有文档占位**（`BuiltinEquipmentSources.IsPlaceholder(source)` 为 true，暂不生成网格）。

Scenario v1 示例中出现的全部模型 ID 在起始清单中的映射：

| 模型 ID | 来源 | 类型 |
| --- | --- | --- |
| `eq.conveyor.belt@1.0.0` | `builtin:scene/inspection-line` | 真实程序化替代（皮带输送机部件） |
| `eq.conveyor.roller@1.0.0` | `builtin:part/roller` | 真实零件库模型 |
| `eq.vision.station@1.0.0` | `builtin:scene/inspection-line` | 真实程序化替代（检测龙门 + 相机） |
| `eq.robot.palletizer@1.2.0` | `builtin:scene/palletizing` | 真实程序化替代（机器人 + 托盘 + 进料辊道） |
| `eq.sorter.delta@1.0.0` | `builtin:placeholder/sorter-delta` | 有文档占位 |
| `eq.packer.carton@1.0.0` | `builtin:placeholder/packer-carton` | 有文档占位 |
| `eq.wrapper.stretch@1.0.0` | `builtin:placeholder/wrapper-stretch` | 有文档占位 |
| `eq.cnc.lathe@2.1.0` | `builtin:placeholder/cnc-lathe` | 有文档占位 |
| `eq.cnc.vmc850@1.2.0` | `builtin:placeholder/cnc-vmc850` | 有文档占位 |
| `eq.washer.ultrasonic@1.0.0` | `builtin:placeholder/washer-ultrasonic` | 有文档占位 |
| `eq.marker.laser@1.0.0` | `builtin:placeholder/marker-laser` | 有文档占位 |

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

## 局限与后续步骤

- **尚无 UI**：整厂树面板、模型库浏览器、工位属性检查器（占地/净空叠加显示）、吸附放置、工位/子设备渲染是接下来的 M1a UI 工作。
- **尚未绑定网格**：`builtin:` 来源目前只解析到注册表元数据；单机程序化模型（CNC、分拣机、缠绕机、清洗机、激光打标机、装箱机）
  在专属生成器或 glTF 资产就绪前为有文档占位。现有程序化入口为 `PartsLibrary.Find(target).Build()` 与
  `IndustrialSceneGenerator.Build(scene, …)`。
- **PlantLayout 只保存物理层级**：产品、订单、班次、通道、连接、仿真与元数据保留在 `ScenarioV1` 中；无模板导出时合成最小
  Scenario（单一产品按顺序经过全部工位 + 默认 8 小时班次）。
- **未内嵌 JSON Schema 校验器**：校验逻辑按 Scenario v1 中整厂/设备层所需规则手写；契约测试仍以 `virtual-path-sim` 为单一事实源。
- 目前 Scenario → plant 不丢字段；plant → Scenario 会原样保留模板的交叉引用，后续在编辑器中增删工位时需同步更新
  `products[].route` 与 `connections[]`。
