# PLC 闭环 3D 场景模拟

M3 回放的后续增强：**工具 → PLC 场景模拟** 打开 `PlcSimulationWindow`，从 `virtual-path-sim` 拉取闭环 PLC 场景并运行，
按场景的 `plant` 设备在独立的 OpenGL 视口中生成参数化 3D 工位，再沿运行 trace 时间轴回放。解析、时间轴计算、场景构建与
播放状态全部是不依赖 UI 的纯 .NET 服务，由 xUnit 覆盖；Avalonia 层只负责承载渲染器、绑定控件与绘制 HUD。

| 区域 | 代码 |
| --- | --- |
| 模型 | `VirtualPathCore/Models/Plc/PlcModels.cs`（`PlcScenarioDocument`、`PlcProgramDocument`、`PlcDeviceDocument`、`PlcEventDocument`、`PlcRunResult`、`PlcPlantStat`、`PlcKpis`、`PlcOutputStats`、`PlcTimerState`、`PlcCounterState`、`PlcTraceEvent`、`PlcExampleSummary`、`PlcExampleRun`） |
| JSON 解析 | `Services/PlcScenarioJson.cs`（`ParseDocument`、`ParseExamples`、`ParseRunResult`） |
| SIM HTTP 客户端 | `Services/PlcScenarioClient.cs`（`IPlcScenarioClient`、`PlcScenarioClient`、`PlcScenarioClientException`） |
| 回放时间轴 | `Services/PlcPlaybackEngine.cs`（`PlcPlaybackEngine`、`PlcPlaybackFrame`、`PlcDeviceFrame`） |
| 3D 场景呈现 | `Services/PlcSimulationScene.cs`（`PlcSimulationScene`、`PlcCameraPose`） |
| 回放视图模型 | `ViewModels/PlcSimulationViewModel.cs`（播放 / 暂停 / 倍速 / 拖动 / 步进一扫描 / 回到开头，`IPlaybackClock`） |
| 窗口 | `Views/PlcSimulationWindow.axaml(.cs)`；从 **工具 → PLC 场景模拟** 打开（`AppMenu`、`MainWindow.axaml.cs`） |
| 测试 | `PlcScenarioJsonTests`、`PlcScenarioClientTests`、`PlcPlaybackEngineTests`、`PlcSimulationViewModelTests`、`PlcSimulationSceneTests`、`PlcSimulationWiringTests`，夹具 `PlcTestData` |

## 1. 数据流

```
PlcSimulationWindow ──GET  /api/v1/plc/examples ─────────────▶ sim（场景列表）
                    ──GET  /api/v1/plc/examples/{id} ────────▶ 场景文档（program + plant + events）
                    ──POST /api/v1/plc/scenarios/run ────────▶ 运行结果（outputs、inputs、memoryBits、
                                                               plantStats、kpis、counters、trace）
```

- 服务地址默认 `http://localhost:8090`（窗口内可改；末尾带 `/api/v1` 会自动归一化）。场景列表来自服务端；打开窗口时自动
  选中并运行 `closed-loop-cylinder-sort`。
- `400 INVALID_PLC_SCENARIO` 会把服务端 `message` 与 `details[]` 显示在状态栏；网络失败提示无法连接 PLC 仿真服务并附带地址。
- 新的 **刷新** / **运行** 请求会顶替在途请求（加载版本号）；窗口关闭或新请求之后才返回的结果会被丢弃。所有异步 UI 工作都走
  `SafeUiAction`（无 `async void`）。

## 2. 3D 场景（`PlcSimulationScene`）

窗口自带 `SceneService` + `SimpleDrawingService` + `opengl:Renderer`（与主视口同一渲染栈：MSAA 4×、PBR + 阴影 + 泛光；
左键拖拽旋转、右键拖拽平移、滚轮缩放）。几何体由 `MeshBuilder` 生成——倒角方盒、车削圆柱、圆环与用于气管 / 线缆的管路径——
并按材质合并，每台设备仅少量绘制调用；材质启用程序化表面细节（`BrushedMetal`、`PaintedMetal`、`Rubber`、`Cardboard`、
`EpoxyFloor`）。整个单元放在带框架的工作台上，下方是环氧地坪与工厂影棚灯光组（暖色投影主光 + 冷 / 暖补光）。运动部件带
`DynamicTransform` 自定义属性，不会被静态合批烘焙；设备对象带 `PlcRole` / `PlcDeviceId` 属性便于测试与查找。

| 设备类型 | 3D 对象 | 动画来源 |
| --- | --- | --- |
| `CYLINDER` | 带角螺栓与鞍座的深色底板、后耳轴支架 + 销轴、拉丝阳极氧化缸筒 + 倒角端盖 + 缓冲环、四根拉杆与六角螺母、黄铜快插接头与两根蓝色 PU 气管、舌簧传感器本体 + 线缆 + 带灯圈的 LED、可滑动镀铬活塞杆（定长，尾端始终藏在缸筒内）+ 琥珀色带筋推板（`DynamicTransform`） | 活塞杆与推板从插值后的气缸位置起精确移动 `CylinderTravel`；传感器 LED 由 `retractedInput` / `extendedInput` 位点亮绿色 |
| `VISION_STATION` | 底板 + 法兰、拉丝 T 型槽立柱与横臂 + 锁紧旋钮、相机外壳 + 镜头面板与后接头、车削镜筒 + 高光玻璃镜片、常亮 LED 环形光源、光锥（空闲隐藏）、立杆上的信标灯罩、工装板上的机加工工件（倒角块 + 凸台）、沿立柱走线的相机线缆 | 由 `PLANT` trace 状态驱动：`BUSY` = 蓝灯 + 青色光锥 + 琥珀色工件；`PASS` = 绿灯 + 绿工件；`NG` = 红灯 + 红工件；`IDLE` = 灰色 |
| `CONVEYOR` | 铝型材侧梁、横撑、滚筒 + 轴、导轨、支腿 + 地脚法兰、深色端盖、减速箱 + 带散热筋电机、光电 / 反光板支架、电机与传感器线缆、橡胶皮带、两个带封箱胶带的纸箱（`DynamicTransform`，停机隐藏）、运行 LED | `RUNNING` 时指示灯点亮，两个纸箱按 `spacingMs` 与运行累计时间沿皮带移动；`STOPPED` 时隐藏 |
| — | 浅灰 PLC 控制柜：柜门、铰链、门锁、散热百叶、地脚、黄色警示标牌、灯圈与最多 8 个 LED 输出灯（按地址排序） | 第 i 个灯跟随第 i 个输出位（ON 绿色自发光，OFF 暗色） |
| — | 钢制台面 + 下层搁板、拉丝铝型材桌腿 / 横撑、橡胶调平脚、环氧地坪 | 所有设备下的静态台面；影棚灯光组与相机位姿按总宽度自适应 |

设备按场景顺序从左到右排布，间距 0.35 m（气缸槽宽 2.1 m、视觉工位 1.15 m、输送带 3.25 m）。典型闭环单元（一个气缸 + 一个
视觉工位）：相机目标约在台面中心，距离约 6.5 m，俯仰 -20°、方位 -145°（右前方四分之三视角）。

## 3. 回放时间轴（`PlcPlaybackEngine`）

`FrameAt(timeMs)` 是场景文档 + 运行结果的纯函数：

- **位**：`INPUT` / `MEMORY` / `OUTPUT` 中布尔值的 trace 条目按地址形成变化列表；`frame.Bit(address)` 返回 `t` 时刻（含）之前
  最后一次变化的值（首次变化前为 false）。覆盖地址为结果 `outputs` / `inputs` / `memoryBits`、trace 位地址与所有设备地址的并集。
- **设备状态**：该设备在 `t` 之前（含）最后一条 `PLANT` trace 条目的状态；首条之前使用初始状态（气缸按 `initialPosition`
  取 `RETRACTED` / `EXTENDED`，视觉 `IDLE`，输送带 `STOPPED`）。设备没有任何 trace 条目时保持初始状态。
- **气缸位置**：0 = 缩回，1 = 伸出。在 trace 状态迁移之间线性插值：`EXTENDING → EXTENDED` 由 0 升到 1，
  `RETRACTING → RETRACTED` 由 1 降到 0。`STALLED` 时按文档标称 `strokeMs` / `retractMs` 估算并保持当前位置（plant trace
  不携带抖动后的实际行程时间），直到恢复运动后线性走向下一端。
- **输送带运行累计时间**：停机为 0；运行时为 `t − 当前 RUNNING 状态起点`（每次 `STOPPED` 清零，与 sim 的相位复位一致）。
- **扫描序号**：`floor(t / scanCycleMs)`，钳制在 `0 .. scanCount − 1`。
- `t` 钳制在 `[0, durationMs]`。

## 4. 窗口控件与 HUD

- **数据源卡片**：服务地址、场景下拉框、**刷新列表**、**运行并回放**、状态行（读取中 / 已加载摘要 / 错误）。
- **实时状态**：逐设备行（`id  STATE  pos % | run ms | state ms`）与 PLC 输出位（`Q0.0 ON/OFF …`）。
- **场景与 KPI**：扫描次数 × 扫描周期、时长、rung / 事件数、逐设备最终统计（`extendCount` / `retractCount` /
  `movingMs` / `stalledMs`；`inspections` / `passCount` / `ngCount` / `yieldRate` / `busyMs`；`partsDetected` /
  `runningMs`）、汇总 `kpis` 与计数器状态。
- **视口浮层**：当前时间与扫描（`t = 510 ms · 扫描 52/101`），首次运行前显示空状态提示。
- **底部回放条**：回到开头、播放 / 暂停（图标在 `IconPlay` / `IconPause` 之间切换）、时间轴滑块（拖动定位不改变播放状态）、
  时间读数、**步进一扫描**（先暂停再前进一个扫描周期）、倍速下拉框 `0.25× / 0.5× / 1× / 2× / 4×`。播放到末尾自动暂停，再次点
  播放从 0 重新开始。
- 所有文案均有英文 / 简体中文两套（`Plc*` 共 31 个键，键集合一致性由 `UiWiringTests` 与 `PlcSimulationWiringTests` 校验）。

## 5. 限制

- 需要已启动且包含 `/api/v1/plc/*` 端点的 `virtual-path-sim`；暂不支持离线回退。
- 设备几何是参数化示意而非设备库网格；仅绘制三类 plant 设备（`CYLINDER`、`VISION_STATION`、`CONVEYOR`）与输出位。
  定时激励事件、rung 与 DB 只通过它们对位 / 设备状态的影响（trace）体现。
- 3D 中最多绘制 8 个输出指示灯（侧栏列出全部输出）。
- 无头单元测试覆盖全部纯服务（`PlcPlaybackEngine`、`PlcSimulationScene`、`PlcSimulationViewModel`、`PlcScenarioClient`、
  JSON 解析与接线检查）；OpenGL 视口本身仅由共享渲染栈测试与人工使用验证。
