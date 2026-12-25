# 场景生成与仿真回放

里程碑 **M3**：把 `virtual-path-sim` 的 Scenario v1 文档生成逐工位的 3D 场景对象，并在编辑器中回放一次仿真运行的 NDJSON
事件日志——工位方盒按设备状态着色、工件标记在工位之间移动、显示缓冲区 / 完成计数、瓶颈高亮以及选中工位的 KPI 面板。核心逻辑
（事件解析、索引、回放、场景同步、HTTP 访问、回放视图模型）都是不依赖 UI 的纯 .NET 代码并由 xUnit 覆盖；Avalonia 层只负责
绑定与显示。

| 模块 | 代码 |
| --- | --- |
| 回放模型 | `VirtualPathCore/Models/Playback/SimEvent.cs`（`SimEvent`、`SimEventData`、`PlaybackMachineState`、`SimEventTypes`）、`Models/Playback/SimRunRecord.cs`（`SimRunRecord`、`SimKpi`、`StationKpi`、`KpiAggregate`、`StationAggregate`、`BottleneckRank`、`EventLogRef`） |
| 事件日志读取 | `VirtualPathCore/Services/PlaybackEventLog.cs`（`SimEventReader`、`PlaybackEventLog`、`SimEventFormatException`） |
| 运行记录 JSON | `VirtualPathCore/Services/SimRunRecordJson.cs` |
| 仿真 HTTP 客户端 | `VirtualPathCore/Services/SimRunClient.cs`（`ISimRunClient`、`SimRunClient`、`SimRunClientException`） |
| 回放引擎 | `VirtualPathCore/Services/PlaybackEngine.cs`（`PlaybackEngine`、`PlaybackFrame`、`PlaybackLayout`、`PlaybackStation`、`StationPlaybackStatus`、`ActiveJobFrame`、`PlaybackTime`） |
| 场景呈现 | `VirtualPathCore/Services/PlaybackScenePresenter.cs`（状态颜色、瓶颈辉光、池化工件标记） |
| Scenario → 场景 | `VirtualPathCore/Services/ScenarioSceneGenerator.cs`（`ScenarioSceneGenerator`、`ScenarioSceneSyncResult`） |
| 回放视图模型 | `VirtualPathCore/ViewModels/PlaybackViewModel.cs`（以及 `Services/PlaybackClock.cs` 中的 `IPlaybackClock` / `AvaloniaPlaybackClock`） |
| 编辑器接线 | `VirtualPathCore/ViewModels/MainViewModel.Playback.cs`、`MainViewModel.Plant.cs`、`MainViewModel.cs`、`Views/MainWindow.axaml(.cs)`、`Views/Components/MainView.axaml.cs`、`Views/Components/AppMenu.axaml` |
| 测试 | `VirtualPathCore.Tests/PlaybackEventLogTests.cs`、`SimRunRecordJsonTests.cs`、`PlaybackEngineTests.cs`、`ScenarioSceneGeneratorTests.cs`、`PlaybackScenePresenterTests.cs`、`PlaybackViewModelTests.cs`、`SimRunClientTests.cs`、`MainViewModelPlaybackTests.cs`；样例 `contracts/sim-events.ndjson`、`contracts/sim-run-machining.json` |

## 1. Scenario → 场景生成 / 同步

`ScenarioSceneGenerator.Sync(scene, scenario, library)` 先通过 `ScenarioV1Mapper.ToPlantLayout(scenario, library)` 把
Scenario v1 映射为 `PlantLayout`，再把生成的场景对象与该布局同步。`SyncFromPlant(scene, plant, library)` 对已有工厂布局做
同样的事（传入 `null` 会移除所有生成对象）。

- **对象**：每个工位生成一个装配根节点，带自定义属性 `ScenarioGenerated`（所有生成对象）、`ScenarioStationId`（工位 id，子对象继承）
  和 `ScenarioSpecKind`（`StationBody` / `ClearancePad`）。根节点的子对象与 `PlantSceneBuilder.BuildSpecs` 生成的规格一致：
  按工位占地 × 设备模型高度（缺省 1800 mm）生成参数化方盒，并在需要间隙时生成 20 mm 厚的间隙垫。位置按 `PlantSceneBuilder`
  的约定从毫米换算为场景米（机身抬高自身高度的一半，间隙垫抬高自身厚度的一半），旋转为绕 +Y 的 `rotY`。颜色与材质命名沿用
  占位约定：琥珀色 `PlantPlaceholder`（占位模型）、钢蓝色 `PlantEquipment`（已解析的内置替身）、红色（未知模型 id）、
  深青色间隙垫。工位主体子节点下还挂有嵌套的 `EquipmentModel` 容器（`PlantEquipmentModel` / `PlantEquipmentPart` 标记，由
  `PlantModelMeshResolver` 解析）：其部件跨工位共享几何并替代旧盒体（旧盒体作为停用的逻辑节点保留），嵌套对象带生成标记与工位 id
  但没有 `ScenarioSpecKind`，因此根节点仍恰好只有一个间隙垫子节点和一个主体子节点。超过 80 个工位的工厂会以单部件简化轮廓生成——详见
  `docs/plant-and-equipment.zh-CN.md`。
- **同步语义**：幂等。已有工位根节点按 `ScenarioStationId` 匹配并**原地更新**（根名称、子方盒、参数化尺寸、变换、材质、标记），
  对象标识保持不变。新工位会新增，新布局中已不存在的工位会移除其生成根节点（计入 `Removed`），用户创建的场景对象完全不受影响。
  `ScenarioSceneSyncResult` 报告 `StationIds`、`Added`、`Updated`、`Unchanged`、`Removed`、映射后的 `Plant` 以及场景 `Import` 问题。
- **工厂浏览器同步**：`MainViewModel.GenerateScenarioScene(scenario)`（入口：**文件 → 从场景 JSON 生成场景...**，或编程调用）
  生成 / 同步对象，并通过 `PlantEditorViewModel.ImportScenario` 把映射后的工厂写入工厂工作区（一个撤销步骤，同时保留该场景作为导出模板）。
- **不重复显示占位视觉**：只要存在生成的工位根节点，`MainViewModel.RefreshPlantVisualization` 就会让它们随工厂浏览器编辑保持同步，
  而不再额外添加单个 `PlantVisual` 占位根。进入回放模式时，已有的 `PlantVisual` 根会一次性转换为逐工位生成对象。
- **保存过滤**：生成根节点（场景工位与回放工件标记）在 `.vpproj` 保存与自动保存时被过滤（`MainViewModel.SceneRootsForSave`），
  与 `PlantVisual` 根一致；工厂布局本身仍保存在 `PlantLayout` 段中，加载时重新生成。

## 2. 事件日志模型与解析器

`SimEvent` 对应 `sim-event.v1.schema.json`：`T`（`t`）、`Type`、`EntityId`、`EntityType`，可选 `State`、`OrderId`、`ProductId`、
`StationId` 和 `Data`（`SimEventData` 提供强类型 `JobId`、`Occupancy`、`Capacity`、`Unit`、`Visit`、`Scrapped`、`CycleTime`、
`Produced`、`Scrap`、`DueAt`、`OnTime`、`Reason`、`State`，未知 `data` 键以字符串形式保存在 `Extra` 中）。

`PlaybackEventLog.Load(Stream | TextReader)` / `LoadText(string)` / `LoadAsync(Stream, horizon?, progress?, ct)` 逐行流式解析
（内存占用低；`SimEventReader` 对重复出现的低基数字符串做驻留）。

- 忽略空行；容忍未知顶层字段与未知 `data` 键。
- 结构非法的行（非 JSON、非对象、缺失 / 类型错误 / 为空的 `t`、`type`、`entityId`、`entityType`、负数或非有限 `t`）抛出带
  1 起始物理行号的 `SimEventFormatException`。
- **顺序策略**：SimEvent v1 要求 `t` 非递减。乱序日志会被容忍：按 `t` 稳定排序（相同时间戳保持文件顺序），并用
  `OutOfOrderCount` / `WasSorted` 报告。相同 `t` 的事件始终按文件顺序生效（同一时间戳最后一个 `machine.state` 生效；
  同一时间戳的 buffer push/pop 依次累计）。
- `Duration` 取最后一个事件时间戳与可选显式 `horizon` 中的较大值（运行记录使用首个种子 KPI 的 `horizonSec`；纯事件日志使用
  最后事件时间戳）。

## 3. 运行记录

`SimRunRecordJson.Parse / Load / Serialize / Save` 读取 `virtual-path-sim` 写出的 JSON（`run.json`、
`GET /api/v1/sim-runs/{runId}`），字段名与 Java record 一致：`runId`、`scenarioId`、`status`、`createdAt`、`detail`、`seeds`、
`kpis`（每个种子的 `SimKpi`：`horizonSec`、`warmupSec`、`throughputUnits`、提前期、`onTimeRate`、`ordersCompleted`、`scrapUnits`、
利用率、包含全部 `StationKpi` 字段的 `stations`、`bottlenecks`、`warnings`、`eventCount`）、`aggregate`（`KpiAggregate` 算术平均，
含 `StationAggregate` 行）以及 `eventLogRefs`（`seed`、`events`、`file`、`href`）。camelCase、大小写不敏感、忽略未知属性、
允许注释与尾随逗号。

`SimRunRecord.GetBottlenecks(seed)` 在存在逐种子排名时直接返回该 `BottleneckRank` 列表，否则按与仿真内核相同的规则从聚合工位
推导（利用率降序、工位 id 升序）。回放瓶颈高亮使用该列表的第 1 名。

## 4. 回放引擎

`new PlaybackEngine(PlaybackEventLog log, PlaybackLayout layout)` 一次性索引日志：

- 每工位设备状态时间线（`machine.state` 事件；缺省 `idle`）；
- 每缓冲区占用时间线（`buffer.push` / `buffer.pop`；有 `data.occupancy` 时使用它，否则按 ±1 累计；工位取 `stationId` 或
  `entityId` 前缀；后缀 `.in` / `.out` 分别表示输入 / 输出缓冲区，其余归为“其他”）；
- 工件时间线（`job.arrive`、`job.start`、`job.finish`；缺失 `stationId` 时根据产品工艺路线与 `data.visit` / 访问计数推导）；
- 完成时刻（工艺路线末工位上的非报废终止完工；未知路线时任意非报废终止完工；完全没有工件事件的日志回退到 `order.done`
  `data.produced` 的累计值）；
- `order.done` 时刻（完成订单数）；
- 工件活动区间 `[首个事件, 终止完工)` 的中心区间树，O(log n + k) 刺点查询。

`PlaybackLayout` 提供工位锚点（工位机身顶部中心，由 `PlaybackLayout.FromPlant` 经 `PlantSceneBuilder.BuildSpecs` 计算；
`FromScenario` 额外带上 Scenario v1 的产品路线）；只在事件中出现的工位会追加但没有位置（仍报告状态与缓冲区，但跳过这些工位上的
工件标记）。

**帧计算**（`Seek(time)` 为 O(log n + 活动工件数)，原地更新 `CurrentFrame`）：

- 工位状态 = `t ≤ time` 的最后一个 `machine.state`；order / product 取自该事件；
- 输入 / 输出 / 其他缓冲区计数 = `t ≤ time` 的最后一个缓冲区事件占用，按工位求和；
- 活动工件 = `start ≤ time < end` 的工件，按首次出现顺序排列。工件停留在最近 `job.arrive`（排队）或 `job.start`（加工）的工位。
  在工位 A 的 `job.finish` 与工位 B 的下一次 `job.start` 之间，位置按时间在工位锚点间线性插值
  （`progress = (t − tFinish) / (tStart − tFinish)`）。没有 finish 事件时标记直接吸附到最近 arrive / start 的工位；
- 完成单位 / 订单见上（`t ≤ time` 含端点）。

**播放控制**：`Play()`、`Pause()`、`TogglePlayPause()`、`Reset()`、`Seek(time)`（夹紧到 `[0, Duration]`）、
`Step(deltaSeconds, speed?)` —— 仅在播放时按 `deltaSeconds × speed` 前进，速度夹紧到 1–60×（`Speed` 属性，默认 1），
到达 `Duration` 时夹紧、暂停并触发 `PlaybackEnded`。在末尾调用 `Play()` 会从 0 重新开始。每次移动播放头后都会触发
`FrameChanged`。

## 5. HTTP 数据源

`SimRunClient`（`ISimRunClient`）通过可注入的 `HttpClient` 调用 `virtual-path-sim` 的 `/api/v1` API：

| 方法 | 端点 |
| --- | --- |
| `GetRunAsync(baseUrl, runId)` | `GET {base}/api/v1/sim-runs/{runId}` |
| `GetEventsAsync(baseUrl, runId, seed, horizon, progress)` | `GET {base}/api/v1/sim-runs/{runId}/events?seed=N`（`seed` 为空时省略；流式解析，每 5000 条报告一次进度） |
| `GetScenarioAsync(baseUrl, scenarioId)` | `GET {base}/api/v1/scenarios/{scenarioId}` |

`baseUrl` 可以是服务根地址（`http://localhost:8090`），也可以已包含 `/api/v1`（`SimRunClient.BuildEndpoint` 会规范化）。
非成功状态码映射为 `SimRunClientException`，包含 HTTP 状态码以及响应体为 `ApiError` 时的仿真 `error` 码与 `message`；
网络错误、超时与非法响应体同样包装为该异常。

## 6. 桌面 UI —— 仿真回放模式

| 入口 | 位置 |
| --- | --- |
| **回放** 开关 | 工具栏（时间轴按钮旁）——切换回放模式并打开底部停靠栏 |
| 停靠栏页签 | 底部停靠栏标题：**关键帧时间轴** / **仿真回放**；**窗口 → 仿真回放** 也可切换 |
| 从 Scenario 生成场景 | **文件 → 从场景 JSON 生成场景...** |
| 从工厂同步工位 | 回放数据源卡片中的 **同步工位** 按钮 |

回放模式激活时，关键帧时间轴被隐藏，关键帧动画暂停，工具栏编辑组、侧栏内容、属性面板以及新增 / 删除 / 复制菜单被禁用，
视口不会启动操作手柄拖拽或测量。`MainViewModel.IsPlaybackMode`、`IsEditingEnabled`、`IsEditingPaused` 与
`IsKeyframeDockMode` 暴露该状态。退出回放模式后恢复编辑、还原工位原始颜色并移除工件标记（生成的工位对象保留在场景中，
仍不参与保存）。

**数据源卡片**（左）：
- 服务器地址（默认 `http://localhost:8090`）、运行 ID、可选种子（留空 = 该运行的首个种子）和 **加载运行** → 先获取运行记录，
  再按所选种子获取事件日志，并把 KPI horizon 作为回放总时长。状态文本显示进度（`正在加载运行记录...`、
  `正在加载事件... 已读取 N 条`、`已加载 N 条事件 · …`）；错误以红色显示在控件下方。
- 本地文件：**运行记录 JSON**（`run.json`，可选）+ **事件 NDJSON**（必选），带 **浏览** 按钮和 **加载文件**。仅选择事件文件时
  进行纯事件回放（无 KPI 面板、无瓶颈高亮）。
- **同步工位** 按当前工厂布局创建 / 更新生成的工位对象。

**播放控制行**（中）：**播放 / 暂停**（空格）、速度选择 `1× 2× 5× 10× 30× 60×`、时间拖动条（0 … 总时长；拖动即跳转）、
时间标签 `mm:ss / mm:ss`、**高亮瓶颈** 复选框、实时计数（完成单位、完成订单、活动工件）以及运行摘要
（`runId · scenarioId · 种子数 · 吞吐 · 平均利用率`）。下方是状态图例和简短使用提示。

**图例 / 工位颜色**（3D 视口同样使用）：

| 状态 | 标记 | 反照率（`PlaybackScenePresenter`） |
| --- | --- | --- |
| 空闲 Idle | `idle` | `#8A8F99` `IdleColor` |
| 换型 Setup | `setup` | `#E6C229` `SetupColor` |
| 加工 Processing | `processing` | `#2ECC70` `ProcessingColor` |
| 阻塞 Blocked | `blocked` | `#F28C29` `BlockedColor` |
| 缺料 Starved | `starved` | `#3B82F5` `StarvedColor` |
| 故障 Down | `down` | `#E6474D` `DownColor` |

按状态着色的机身同时发出同色微弱自发光（`EmissiveIntensity = 0.12`）。开启 **高亮瓶颈** 时，排名第 1 的瓶颈工位获得金色
自发光（`BottleneckEmissive`，强度 1.6）。工件标记是池化的小型自发光球体（最多绘制 60 个；更多活动工件不显示），沿插值后的
工件位置在工位锚点间移动；它们在场景树中隐藏，并通过 `DynamicTransform` 标记以非批处理方式逐帧渲染。

**选中工位 KPI 面板**（右）：回放时在视口中点击生成工位（机身 / 间隙垫）或工件标记——或在工厂浏览器中选中工位——即可显示
聚合 KPI：利用率、OEE、阻塞 %、缺料 %、完成单位以及 **瓶颈 #1** 徽标。点击空白或其他非工位对象（Esc）清除选择。
纯事件加载时面板显示“未加载 KPI 数据”。

**回放时的键盘**：`Space` 播放/暂停，`Esc` 清除工位选择，`F` 聚焦所选，`W/A/S/D/Q/E`、`+`/`-` 相机按键，`Ctrl+S` 保存。
编辑类快捷键（Delete、1/2/3、X、M、Ctrl+Z/Y）被忽略。

## 7. 测试

- `PlaybackEventLogTests` —— 契约样例 `sim-events.ndjson`、含未知字段与空行的 12 000 行合成日志、乱序稳定排序、非法行（行号）、
  异步进度。
- `SimRunRecordJsonTests` —— 与 Java record 一致的真实 `run.json` 样例、瓶颈排名回退、未知字段容忍、往返序列化、非法输入。
- `PlaybackEngineTests` —— 事件之前 / 之间 / 之后的状态查询、夹紧、播放 / 步进 / 速度 / 时间线末尾、线性工件插值、吸附回退、
  终止完工 / 报废 / 路线规则、从路线推导工位、缓冲区占用、完成订单 / 单位回退、空日志、500 个工件的区间树刺点查询。
- `ScenarioSceneGeneratorTests` —— 三个契约样例、毫米 → 米位置、旋转、颜色、幂等原地更新、工位增删、未知模型、标记与克隆存活、
  `.vpproj` 保存过滤、工厂浏览器同步。
- `PlaybackScenePresenterTests` —— 状态颜色、瓶颈辉光、还原、标记池上限 60 与复用、点击辅助函数。
- `PlaybackViewModelTests` —— 从假服务端 / 本地文件 / 纯事件加载、校验与错误状态、用手动时钟测试播放 / 暂停 / tick / 速度 / 跳转、
  KPI 面板格式、瓶颈开关、重置、布局刷新。
- `SimRunClientTests` —— URL 规范化、用桩 `HttpMessageHandler` 测试运行 / 事件 / 场景请求、错误映射、非法响应体。
- `MainViewModelPlaybackTests` —— 回放模式端到端接线（转换、着色、标记、暂停编辑、还原、撤销）、场景生成以及所有回放键的
  中英文词典一致性。

## 8. 限制与后续

- **工位视觉与整厂可视化一致**：采用 `PlantModelMeshResolver` 解析的真实设备网格 / 占位外壳 / 简化轮廓（旧主体盒体作为停用的逻辑节点保留）；
  超过 80 个工位时使用单部件简化轮廓，相机距离 LOD 目前仅作策略，工件标记仍是池化球体。直接在视口中编辑生成的工位对象会在下一次工厂同步时被覆盖。
- **工件运动是简化模型**：在 finish → 下一次 start 的间隙内沿工位锚点线性插值；在输入 / 输出缓冲区等待的工件仍绘制为移动中的
  标记，而不是停在缓冲区槽位。最多渲染 60 个工件标记。
- **一次只回放一个种子**：只播放单个种子的事件日志。KPI 面板显示该运行的聚合均值（没有聚合数据时显示逐种子值）；瓶颈高亮优先
  使用已加载 / 首个种子的排名，否则使用聚合排名，并且只高亮第 1 名。
- **仅使用 `/scenarios/{id}`、`/sim-runs/{id}`、`/sim-runs/{id}/events`**；创建运行（`POST /sim-runs`）、对比与快照尚未接入 UI。
- **回放状态不写入 `.vpproj`**（项目不保存运行 / 事件数据）；生成的工位对象与回放标记不参与保存，由工厂布局重新生成。
- **未做实际界面走查**：回放停靠栏 XAML 编译通过、视图模型逻辑有单元测试覆盖，但本次改动未在运行的桌面窗口中实际操作界面；
  评审时请检查两种主题下的间距与对比度。
