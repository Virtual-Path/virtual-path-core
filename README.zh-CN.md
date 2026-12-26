<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/logo-dark.png"/>
    <img src="docs/brand/logo.png" alt="Virtual Path Core" width="340"/>
  </picture>
</p>

<h1 align="center">Virtual Path Core · 虚拟路径核心引擎</h1>

<p align="center">
  <b>内置虚拟相机的工业 3D 场景工作台：程序化生成精细工厂场景，实时查看与编辑，并导出深度图、彩色图、相机内参与带标注的视觉数据集。</b>
</p>

<p align="center">
  <a href="https://github.com/Virtual-Path/virtual-path-core/releases/latest"><img src="https://img.shields.io/badge/下载-Windows_·_Linux_·_macOS-0A84FF?style=for-the-badge&logo=github&logoColor=white" alt="下载 Windows、Linux、macOS 安装包"/></a>
  <a href="https://github.com/Virtual-Path/virtual-path-core/releases/latest"><img src="https://img.shields.io/badge/版本-v0.5.1-30D158?style=for-the-badge" alt="最新版本 v0.5.1"/></a>
  <a href="README.md"><img src="https://img.shields.io/badge/Language-English-5E5CE6?style=for-the-badge" alt="English"/></a>
</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md"><b>简体中文</b></a> ·
  <a href="#界面预览">界面预览</a> ·
  <a href="#核心特性">核心特性</a> ·
  <a href="#下载安装">下载安装</a> ·
  <a href="#虚拟相机与-camerabridge">虚拟相机</a> ·
  <a href="#快速开始">快速开始</a> ·
  <a href="#路线图">路线图</a>
</p>

---

## 动态演示

<p align="center">
  <img src="docs/demo/demo.gif" alt="Virtual Path Core 动态演示：一键生成程序化工业场景、选中对象并使用带平面手柄的变换操纵器、切换世界/局部坐标与吸附、在按属性分轨的时间轴上添加关键帧" width="860"/>
</p>

<p align="center">
  <sub>生成程序化工业场景 → 选中对象 → 平面手柄 / 吸附 / 世界与局部操纵器 → 按属性分轨添加关键帧</sub>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8"/>
  <img src="https://img.shields.io/badge/Avalonia-12.2-8B5CF6?style=for-the-badge&logo=avalonia&logoColor=white" alt="Avalonia 12.2"/>
  <img src="https://img.shields.io/badge/OpenGL_ES-3.00-5586A4?style=for-the-badge&logo=opengl&logoColor=white" alt="OpenGL ES 3.0"/>
  <img src="https://img.shields.io/badge/平台-Windows_·_Linux_·_macOS-0A84FF?style=for-the-badge" alt="跨平台"/>
  <img src="https://img.shields.io/badge/许可证-MIT-green?style=for-the-badge" alt="MIT License"/>
</p>

---
## 项目简介

**Virtual Path Core（虚拟路径核心引擎）** 是面向工业机器视觉工作流的桌面 3D 工作台。它将实时 PBR 视口、程序化工业场景生成器和内置虚拟相机整合在一起，让视觉软件可以把 3D 工厂场景当作真实相机使用：**MJPEG 彩色视频流 + 16 位深度图 + 相机内参 + 带标注的真值数据集**。

编辑器采用 Apple 风格的中性石墨灰界面，支持 **深色 / 浅色 / 跟随系统** 外观，**English（默认）与 简体中文** 运行时切换，配套 SF Symbols 风格描边图标与自绘对话框。

| 40 | 6 | 3 | 2 | 26k+ | 0.5.1 |
| --- | --- | --- | --- | --- | --- |
| 检测产线场景对象数量 | 程序化工业场景类型 | 实时相机输出（RGB · 深度 · 内参） | 界面语言（English · 简体中文） | 默认检测产线三角形数（程序化网格） | 当前版本 |

---

## 界面预览

**3D 编辑器 · 深色主题 · 写实 PBR 渲染的检测线（柔和阴影、反射、选中包围框与检查器）**

[![Virtual Path Core 深色编辑器](docs/screenshots/editor-dark.jpg)](docs/screenshots/editor-dark.jpg)

**3D 编辑器 · 浅色主题 · 同一场景的浅色界面，选中输送机机架、尺寸读数与检查器**

[![Virtual Path Core 浅色编辑器](docs/screenshots/editor-light.jpg)](docs/screenshots/editor-light.jpg)

**设置 · 外观、画质与性能预设、渲染比例、阴影、后处理与工作区选项**

[![设置窗口](docs/screenshots/settings.jpg)](docs/screenshots/settings.jpg)

| 工业场景生成器 | 虚拟相机 |
| :---: | :---: |
| [![工业场景生成器](docs/screenshots/industrial-generator.jpg)](docs/screenshots/industrial-generator.jpg) | [![虚拟相机](docs/screenshots/virtual-camera.jpg)](docs/screenshots/virtual-camera.jpg) |

**应用自绘模态弹窗** —— 错误提示与未保存确认与编辑器主题保持一致

[![未保存更改弹窗](docs/screenshots/dialog-unsaved.jpg)](docs/screenshots/dialog-unsaved.jpg)

---

## 核心特性

| 模块 | 亮点 |
| --- | --- |
| **PBR 3D 视口** | **写实线性 PBR 管线** —— Cook-Torrance GGX / Smith / Schlick 着色，sRGB → 线性光照与 **ACES 电影级色调映射**，**方向光 PCF 阴影贴图**（按场景包围盒拟合 512 / 1024 / 2048 px 质量、3×3 PCF、法线与斜率偏移），解析式工厂环境（半球漫反射 + 柔光箱 / 窗光反射，随粗糙度变化的菲涅耳），**自发光材质**，**世界空间程序化表面细节**（拉丝金属、喷漆金属、混凝土、纸箱、木纹、橡胶、屏幕扫描线、带斑驳 / 划痕 / 伸缩缝的环氧地坪、窗玻璃）并扰动法线，桌面端呈现 **泛光 + 暗角** 后处理（深度 / 彩色导出保持纯净）；实时深度缓冲捕获、MSAA 1×–16×、多视口（透视 + 俯视 / 前视 / 右视）、网格与坐标轴指示、可开关的渲染统计浮层（帧率 / 帧耗时、绘制调用、可见对象、三角形、顶点）、按完整材质（反照率、金属度、粗糙度、自发光、细节）分组的**静态网格合批** |
| **画质与性能** | 设置 → **画质与性能**：画质预设 **性能优先 / 均衡 / 高画质 / 极致 / 自定义**、**渲染比例** 50–150%、MSAA 1×–16×、**阴影质量** 关闭 / 低（512 px）/ 中（1024 px）/ 高（2048 px）、**后处理（泛光 + 暗角）** 开关、**程序化表面细节** 开关与渲染统计浮层；修改实时生效并持久化到 `settings.json` |
| **工作区与 UI** | 可折叠单行工具栏（历史 / 操纵器改为纯图标 + 提示，**添加** 与 **工具** 分组弹出菜单，右侧折叠箭头）；**可折叠侧边栏**（页签栏右侧的折叠箭头，隐藏后在视口左缘显示细长展开栏）内含可折叠的 **场景** 树 / **快捷工具** 以及整厂页签的 **整厂布局** / **设备库** 分区；**可折叠顶部菜单栏**——折叠为紧凑的汉堡按钮，其弹出菜单由同一份菜单定义克隆（所有子菜单、命令、可用状态、分隔线与 `InputGesture` 快捷键完全一致），并提供 **视图 / 窗口 → 折叠 / 展开菜单栏**；菜单整合为 **文件 → 导出**、**场景 → 添加 / 检查**、**视图**、**工具**、**窗口**；标题栏保留侧栏开关与设置；侧栏、工具栏、分区、当前侧边栏页签与菜单栏状态跨重启保留，并在窗口宽度跨越紧凑阈值时保持用户选择。**可拖动调整宽度的侧边栏与属性面板**（视口边槽中的细长拖柄，强调色悬停高亮，双击 / `Home` 恢复默认，方向键调整；200–440 px 与 240–520 px，默认 264 / 328 px，随工作区持久化）；**三级响应式宽度档位**（紧凑 / 常规 / 宽屏）：标题栏标语与应用标题在可能碰撞前自动隐藏，紧凑档位按比例缩放面板宽度，时间轴停靠区高度与视口边距随档位变化，仿真回放卡片在窄窗口下横向滚动而不裁切 |
| **视口交互** | CPU 射线三角形拾取、悬停轮廓、蓝色选中包围框、双击聚焦、可拖拽的移动 / 旋转 / 缩放操纵器（`1` `2` `3` 切换），支持平面手柄（XY / XZ / YZ）、吸附（0.25 单位 · 15° · 0.1，可切换或按住 `Ctrl`）、世界 / 局部坐标系（`X`）与始终置顶的操纵器绘制，每次拖拽合并为一步撤销 |
| **CAD 工具集** | 毫米（默认）/ 米显示单位可在设置中切换（位置输入、包围盒尺寸、测量、阵列间距统一换算）；包围盒**尺寸**读数与一键**贴地** / **居中 (XZ)**；**测量**工具（`M`），支持顶点 / 边中点 / 面中心 / 地面捕捉、实时预览线与距离标签、测量列表；**参数化基础体**（长方体、圆柱、圆管、棱柱），修改尺寸与倒角直接重新生成网格而非缩放变换；多选后**对齐**（X/Y/Z 最小 / 居中 / 最大）、**等距分布**与**线性 / 环形阵列**；**STL / OBJ / glTF** 导入与 STL（二进制）/ OBJ + MTL / glTF 导出（STL/OBJ 按毫米读写）。**CAD 检查与装配**：实时**剖切平面**（X / Y / Z 轴、偏移、翻转，着色器裁剪并显示场景内平面网格）、**尺寸标注**（选中对象周围的宽 / 高 / 深尺寸线与标签）、**干涉检查**（包围盒重叠深度与接近间隙列表，阈值按当前单位输入）、**零件库**（托盘、纸箱、螺栓、法兰、支架、传感器立柱、齿轮、滚筒——落地的组合件，可一步撤销）、**BOM 导出**为 UTF-8 CSV（世界空间毫米尺寸、材质属性、参数化参数与层级名称） |
| **节点图与视觉编程** | **场景图**提供 19 种节点（参数化基础体、变换、线性 / 环形 / **路径阵列**（直线或螺旋）、对齐、贴地、带种子的随机散布、**镜像**、**实例化**、**表面散布**、材质、合并 → 场景输出），内置 **5 个工业场景预设**（检测线、码垛堆叠、法兰螺栓环、表面散布底板、螺旋踏步），支持**自动烘焙**与可撤销的**烘焙到场景**；**逻辑图**提供 13 种节点（**On Start / On Tick / On Time** 事件 → **Move / Rotate / Scale Tween / Set Visible / Set Color** 动作，**If / Sequence** 流程，**Number / Compare / Random** 数据），具备确定性运行时、补间缓动、暂停与停止即恢复；自绘画布支持平移 / 缩放、多选（Ctrl+点击 / 框选）、复制 / 粘贴 / 创建副本、右键菜单、**分组框**、拖动节点、端口连线（含环检测）、可搜索节点库与按节点定义生成的属性检查器 |
| **程序化工业场景** | 6 种精细场景，由倒角网格、车削体、管线和拉伸体构成：带视觉龙门架/机械臂/安全围栏/控制柜/信号灯的输送线、加强筋钢制料框、木托盘与贴带纸箱、机加工零件、花岗岩平台、V 型块、百分表、检测灯条。每个生成场景都带有按舞台尺寸拟合的灯光组（带阴影的暖色主光、冷 / 暖补光、环境光）、金属度-粗糙度材质调色板、程序化表面细节以及自发光灯具、信号灯、HMI 屏幕与窗玻璃；灯光组随 `.vpproj` 持久化并在撤销 / 重做时恢复。每个生成场景还自带一套**循环预置动画**——输送线上的工件移动与机械臂摆动、料框零件抬升旋转、进料纸箱输送与机械臂摆动、装配板抬升与快速夹钳开合、百分表指针与量块摆动、检测灯条往复扫描——可在时间轴预览，也可通过 CameraBridge 实时推流给 `virtual-path-vision` |
| **虚拟相机** | 桌面窗口 + 无头 `VirtualPathCore.CameraBridge`：`/cam1` MJPEG 流、`/cam1/depth`（16 位 PNG，毫米）、`/cam1/rgb`（JPEG）、`/cam1/intrinsics`（JSON）；桌面窗口内置**镜头与传感器参数化**——焦距（mm）与 1/2.8″、1/1.8″、2/3″、1″ 传感器预设，实时显示水平 / 垂直 / 对角视场，**应用到视口**会更新相机 FOV 与导出的内参，并持久化到设置 |
| **视觉数据集导出** | 生成 `depth.png`、`rgb.png`、`intrinsics.json`、`instances.json`、`manifest.json`、`pointcloud.ply`，可直接供 `virtual-path-vision` 使用；CameraBridge 支持 `--scene`、`--seed`、`--workpieces`、`--no-defects` 与批量 `--export-vision --variants N`；`--serve --scene <name>` 会自动播放该场景的循环预置动画 |
| **检查器** | 分页布局（**对象**：变换 / 尺寸 / 参数；**外观**：材质 / 反照率 / 灯光；**布置**：剖切平面 / 尺寸标注 / 干涉检查 / 测量 / 对齐 / 阵列），可复用的 `SliderField` 行（带可编辑数值框）、分区重置按钮、RGB 色块 + 十六进制读数、材质预设（钢/铝/黄铜/橡胶/塑料/木材）、贴图选择与清除 |
| **场景树** | 多选（Ctrl+点击）、右键菜单（重命名/聚焦/复制/显隐/移到根节点/删除）、拖拽调整层级、搜索清除与空结果提示、眼睛显隐开关 |
| **时间轴与动画** | 可折叠底部时间轴：**按属性分轨**（位置 / 旋转 / 缩放）、**可拖动关键帧**（0.1 秒吸附，拖到另一关键帧上自动合并）、**播放头磁吸**、分通道添加关键帧按钮、关键帧**缓动**（线性 / 缓入 / 缓出 / 缓入缓出 / 阶梯）、当前对象关键帧列表（跳转 / 缓动 / 删除）及播放实时同步；通道与缓动随 `.vpproj` 持久化 |
| **场景生成与仿真回放** | **Scenario → 场景生成**：每个 Scenario v1 工位生成一个装配根——净空垫 + 工位主体，主体下的嵌套设备模型由设备库来源解析（`PlantModelMeshResolver`：`builtin:scene/...` 提取输送线段、视觉龙门、机器人单元等；`builtin:part/roller` 变为带机架与辊轴的多辊输送床；7 个专属 `builtin:equip/<kind>` 程序化设备——分拣机、装箱机、缠绕机、CNC 车床、VMC850 加工中心、超声波清洗机与激光打标机；旧 `builtin:placeholder/...` 来源仍获得带倒角与类别色带的改进外壳；未知 ID 保持纯盒体），毫米 → 场景米、`rotY`。相同模型跨工位共享缓存 `MeshData`，部件按材质静态合批；超过 80 个工位时整厂切换为类别色简化轮廓（`PlantLodPolicy`）；均匀网格 `PlantSpatialIndex`（半径 / 盒体 / 点 / 射线查询与适配视图包围盒）支撑工位查询和 **视图 → 适配整厂视图**。逐工位根按工位 id 原地同步、随工厂浏览器编辑保持更新，并在 `.vpproj` 保存时被过滤。侧边栏「整厂」页签把整厂浏览器、设备库浏览器与工位检查器组合在一起，检查器可编辑名称、模型、变换、占地 / 净空、工艺（节拍分布、换型时间、MTBF、MTTR、报废率）与缓冲区容量——错误卡片校验、按字段合并撤销，并通过 Scenario v1 导出。**仿真回放停靠栏**（与关键帧时间轴并列）：通过 `GET /api/v1/sim-runs/{runId}` + NDJSON `/events?seed=N` 从 `virtual-path-sim` 加载运行、加载本地 `run.json` + 事件文件，或仅播放事件；播放 / 暂停、1×–60× 速度、时间拖动条、`mm:ss / mm:ss` 时钟、完成单位 / 订单 / 活动工件实时计数；工位主体及其嵌套模型部件按设备状态着色（空闲 / 换型 / 加工 / 阻塞 / 缺料 / 故障），第 1 名瓶颈工位带金色辉光，池化工件标记在工位间线性插值移动，点击工位显示其 KPI 面板（利用率、OEE、阻塞 %、缺料 %、完成单位）——回放期间编辑与关键帧时间轴暂停 |
| **PLC 闭环 3D 场景模拟** | **工具 → PLC 场景模拟**：从 `virtual-path-sim` 拉取内置 PLC 场景（场景列表 / 文档 / 运行，`/api/v1/plc/*`）并在独立 OpenGL 视口中按 trace 回放——双击气缸（缸筒 + 活塞杆 + 推板 + 到位传感器，位置在状态迁移间线性插值并支持 `STALLED` 估算）、视觉工位（相机 / 镜头 / 检测光锥 / PASS·NG·IDLE 信标与工件着色）、输送带（运行指示灯、移动工件）、控制柜输出位指示灯（最多 8 个）与工作台；侧栏实时显示设备状态、输出位、场景摘要、逐设备统计与 KPI / 计数器；底部支持播放 / 暂停、0.25×–4× 倍速、时间轴拖动、步进一扫描、回到开头；服务地址可编辑，错误展示 `INVALID_PLC_SCENARIO` 的 message 与 details；需要 sim 的 PLC 场景端点（详见 [docs/plc-simulation.zh-CN.md](docs/plc-simulation.zh-CN.md)） |
| **双语与主题** | 运行时 **English / 简体中文** 切换（默认英文）、**跟随系统 / 深色 / 浅色** 外观；设置持久化到 `%APPDATA%\VirtualPathCore\settings.json` |
| **桌面体验** | 自绘标题栏与对话框、弹窗淡入动效、最近项目列表、拖入 `.vpproj` / `.gltf` / `.glb` / `.stl` / `.obj` / Scenario `.json` / CAD（`.dxf` `.dwg` `.step` `.stp` `.ifc`）文件打开或导入（支持多文件，不支持的类型会提示，工程文件优先）、记忆窗口与工作区布局、关闭窗口前确认未保存修改、`Ctrl+,` 打开设置、关于窗口；快捷键不会抢占文本输入与文本编辑键（文本框内的 `Ctrl+Z` / `Ctrl+Y` / `Ctrl+N` / `Ctrl+O` 等仍作用于文本，仅 `Ctrl+S` / `Ctrl+Shift+S` 穿透） |
| **项目文件** | `.vpproj` 保存完整场景图（网格、变换、层级、材质、贴图、灯光、动画关键帧）、参数化参数、测量记录与两张节点图；导入 glTF / GLB / STL / OBJ，导出 glTF / STL / OBJ；生成/清空场景、对齐、阵列、参数修改与节点图编辑均单步撤销 |

---

## 下载安装

前往 **[GitHub Releases](https://github.com/Virtual-Path/virtual-path-core/releases/latest)** 下载最新的自包含安装包 —— 无需单独安装 .NET：

| 平台 | 安装包 | 说明 |
| --- | --- | --- |
| Windows x64 | `VirtualPathCore-<version>-win-x64-setup.exe` | 可选安装程序：开始菜单快捷方式与卸载程序 |
| Windows x64 | `VirtualPathCore-<version>-win-x64.zip` | 绿色版单文件可执行程序 |
| Linux x64 | `VirtualPathCore-<version>-linux-x64.AppImage` | 单文件便携 AppImage —— `chmod +x` 后直接运行 |
| Linux x64 | `VirtualPathCore-<version>-linux-x64.tar.gz` | 便携目录，附 `.desktop` 启动器 |
| macOS Apple Silicon / Intel | `VirtualPathCore-<version>-macos-arm64.zip` · `-macos-x64.zip` | 解压后将 `Virtual Path Core.app` 拖入「应用程序」（运行可选签名工作流后为已签名/公证版本） |
| 校验和 | `SHA256SUMS.txt` | 所有发布资源的 SHA-256 校验值 |

---

## 虚拟相机与 CameraBridge

`VirtualPathCore.CameraBridge` **无需窗口**即可渲染场景，并像机器视觉相机一样对外提供画面：

```bash
dotnet run --project VirtualPathCore.CameraBridge -- --serve [--port 8080] [--width 1280] [--height 720] [--fps 30]
```

```text
=== virtual camera server ===
  resolution : 1280x720
  fps        : 30
  stream url : http://127.0.0.1:8080/cam1
  depth url  : http://127.0.0.1:8080/cam1/depth
  rgb url    : http://127.0.0.1:8080/cam1/rgb
  calib url  : http://127.0.0.1:8080/cam1/intrinsics
```

| 端点 | 输出 |
| --- | --- |
| `GET /cam1` | MJPEG RGB 视频流，可用 OpenCV `VideoCapture("http://127.0.0.1:8080/cam1")` 直接读取 |
| `GET /cam1/depth` | 单帧 16 位灰度 PNG 深度图，相机 Z 方向毫米值（`0` 表示背景/无效） |
| `GET /cam1/rgb` | 与深度图对齐的单帧 JPEG 彩色图 |
| `GET /cam1/intrinsics` | JSON 内参（`width, height, fx, fy, cx, cy, near, far, depthUnit, depthScale`）与相机位姿 |

`fx = fy = height / (2 · tan(fov/2))`，`cx = width / 2`，`cy = height / 2`。追加 `--scene bin-picking --seed 42 --workpieces 8` 可提供任意程序化场景，并自动播放其**循环预置动画**；未知路径返回 `404` 及端点列表。

**批量数据集导出**

```bash
dotnet run --project VirtualPathCore.CameraBridge -- --export-vision ./vision-dataset --scene palletizing --variants 5 --seed 100
```

`--scene` 支持 `inspection-line`、`bin-picking`、`palletizing`、`assembly`、`measurement`、`surface-defect`；`--no-defects` 可去除异常对象。批量数据集在动画时间 0 处捕获场景。

与 **virtual-path-vision** 配合：选择 *网络流*，主机 `127.0.0.1`，端口 `8080`，路径 `/cam1`；3D 面板会从同一 Base URL 读取 `/cam1/depth`、`/cam1/rgb` 与 `/cam1/intrinsics`。

**跨平台**：CameraBridge 可在 Windows、Linux 与 macOS 上运行 —— JPEG 帧由纯托管的基础 `JpegEncoder` 编码，PNG 由托管的 `Png16Writer` 编码（不再依赖 `System.Drawing`），GLFW 原生库按平台自动解析。在无图形界面的 Linux 服务器上可借助虚拟显示与 Mesa 运行：`xvfb-run -a dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080`（CI 会在 Ubuntu + Xvfb + Mesa llvmpipe 上执行同样的冒烟测试）。

### 桌面端导出

编辑器内 **文件 → 导出深度图...** 与 **文件 → 导出相机内参...** 可直接保存当前视口捕获；**文件 → 导出 Vision 数据包...** 写出完整的 `virtual-path-vision` 数据集目录。

---

## 技术架构

```mermaid
flowchart TB
    subgraph UI["Avalonia 桌面编辑器"]
        MW["主窗口<br/>标题栏 · 工具栏 · 时间轴"]
        TREE["场景树<br/>多选 · 拖拽"]
        INSP["检查器<br/>数值滑杆 · 材质预设"]
        VP["PBR 视口<br/>拾取 · 操纵器 · 选中框"]
        DLG["对话框<br/>设置 · 工业场景 · 虚拟相机 · 弹窗"]
    end

    subgraph CORE["VirtualPathCore"]
        SCENE["SceneService<br/>场景图 · 动画 · 撤销重做"]
        GEN["IndustrialSceneGenerator<br/>6 种程序化场景 · MeshBuilder"]
        PICK["PickingService<br/>射线拾取 · 投影"]
        LOC["LocalizationService<br/>Strings.en · Strings.zh-CN"]
        THEME["ThemeService<br/>DarkTheme · LightTheme"]
        SET["SettingsService<br/>%APPDATA%/VirtualPathCore/settings.json"]
        EXP["VisionDatasetExporter<br/>depth · rgb · intrinsics · instances · ply"]
    end

    subgraph GL["OpenGL ES 3.0"]
        RENDER["Renderer<br/>PBR 管线 · FBO · MSAA"]
    end

    subgraph HEADLESS["VirtualPathCore.CameraBridge"]
        CAM["无头相机服务<br/>/cam1 · /cam1/depth · /cam1/rgb · /cam1/intrinsics"]
    end

    VISION["virtual-path-vision<br/>3D 面板 · OpenCV 消费端"]

    UI --> SCENE
    UI --> PICK
    VP --> RENDER
    SCENE --> RENDER
    GEN --> SCENE
    SCENE --> EXP
    SET --> LOC
    SET --> THEME
    CAM --> RENDER
    CAM --> VISION
    EXP --> VISION

    classDef ui fill:#EAF3FF,stroke:#0A84FF,stroke-width:1.5px,color:#0A0B0D;
    classDef core fill:#F5F5F7,stroke:#8E8E93,stroke-width:1.5px,color:#0A0B0D;
    classDef gl fill:#EEF9F1,stroke:#30D158,stroke-width:1.5px,color:#0A0B0D;
    classDef ext fill:#FFF4E5,stroke:#FF9F0A,stroke-width:1.5px,color:#0A0B0D;
    class MW,TREE,INSP,VP,DLG ui;
    class SCENE,GEN,PICK,EXP,SET,THEME,LOC core;
    class RENDER gl;
    class CAM,VISION ext;
```

### 技术栈

| 层级 | 技术选型 |
| --- | --- |
| UI 框架 | Avalonia UI 12.2（Fluent 主题 + 自研中性石墨灰设计系统） |
| 语言 | C# 12 / .NET 8（可空引用类型；使用 `global.json` 锁定的 .NET 11 SDK 构建） |
| 图形 | OpenGL ES 3.0（Silk.NET 2.23），自研 PBR / Grid / Gizmo / Shadow / Post 着色器 |
| MVVM | CommunityToolkit.Mvvm 8.4 源生成器 |
| 图像 | StbImageSharp、自研 PNG16 编码器与 JPEG 编码 |
| 模型 I/O | glTF 2.0 / GLB、STL（二进制 + ASCII，毫米）、OBJ / MTL（毫米）导入；glTF、二进制 STL、OBJ + MTL 导出；`.vpproj` JSON 项目格式 |
| CAD 导入 | 可选 Python sidecar（`tools/cad-convert`）：DXF、STEP、IFC → GLB（毫米、Y-up）+ `metadata.json`；Core 服务提供进度、取消、超时与 SHA-256 结果缓存；桌面端提供导入向导、占位符对齐与几何导出（M1b / M8）；**CAD 参考模型渲染**：转换出的 `model.glb` 通过 glTF 导入器载入为不持久化的 `CAD Reference` 场景根（毫米 → 米），下次导入时替换，可在 **文件 → 显示/隐藏 CAD 参考模型** 切换，不受回放着色影响，并在打开项目时由 `CadSource` 恢复 |
| 节点图 | 自研场景图求值器与视觉脚本运行时；自绘 Avalonia 画布（`NodeGraphControl`），不依赖第三方节点编辑器库 |
| 测试 | xUnit —— 几何、项目往返、拾取、动画、场景生成、CAD 单位 / 放置 / 阵列 / 参数化基础体 / STL 与 OBJ 编解码 / 测量捕捉、剖切平面裁剪数学、干涉检查、尺寸标注几何、镜头数学、零件库与 BOM 导出、节点图求值、几何节点、预设与视觉脚本运行时、阴影贴图包围盒与光源拟合、材质细节 / 灯光持久化、程序化合批、着色器契约、画质预设 / 渲染比例解析、整厂层级 / 设备模型库 / Scenario v1 互通 / 整厂浏览器、设备库浏览器与工位检查器 UI（工艺与缓冲区编辑）/ 带真实设备网格、专属 `builtin:equip/...` 模型与旧占位外壳的整厂场景构建 / `.vpproj` 文档接线 / 设备网格解析器与调色板 / LOD 策略 / 整厂空间索引（300 工位）/ 300 工位场景生成与几何共享性能 / CAD 导入管线 / sidecar 运行器 / 元数据校验 / 缓存 / CAD 导入向导、规划器与错误卡片 / 占位符匹配与对齐 / 整厂几何服务与几何导出 / CAD GLB 参考模型加载与场景接线 / 场景生成器 / SimEvent 事件日志解析 / 运行记录 JSON / 回放引擎 / 场景呈现与工件标记 / 仿真 HTTP 客户端 / 回放视图模型与编辑器接线 / 中英文词典一致性 / 工作区布局状态（紧凑布局与用户偏好隔离）、设置持久化与旧版 JSON 兼容、键盘快捷键与 Delete 路由策略、菜单栏弹出菜单克隆、编辑菜单可用状态、文件拖放、线程状态审计（`SafeUiAction`、渲染线程 GL 释放与捕获编组、场景图 / 变换快照、动画锁、回放加载代次、进度编组与释放、CAD 向导过期进度 / 取消竞争、视图模型释放）、可调面板宽度钳制 / 持久化 / 重置与紧凑缩放、宽度档位（标题栏阈值、停靠区高度、视口边距）、静态 XAML 接线（资源键、事件处理器、x:Name 引用、无 `async void`、拖柄与响应式接线）（874 项测试） |

---

## 快速开始

### 环境要求

- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0)（`global.json` 锁定；Avalonia 12 需要其 Roslyn 4.14+ 编译器）以及 [.NET 8 运行时](https://dotnet.microsoft.com/download/dotnet/8.0)（项目目标框架仍为 `net8.0`）
- 支持 OpenGL ES 3.0 的 GPU（集显或独显）

### 构建、测试与运行

```bash
git clone https://github.com/Virtual-Path/virtual-path-core.git
cd virtual-path-core

dotnet build VirtualPathCore.sln
dotnet test  VirtualPathCore.sln

# 启动桌面编辑器
dotnet run --project VirtualPathCore.Desktop

# 启动无头虚拟相机
dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080
```

### 发布为独立程序

```bash
dotnet publish VirtualPathCore.Desktop -c Release -r win-x64 --self-contained
```

> 桌面项目已配置 Windows、Linux、macOS（`win-x64`、`linux-x64`、`osx-x64`、`osx-arm64`）单文件自包含发布支持。

---

## 操作与快捷键

| 输入 | 操作 |
| --- | --- |
| **左键拖拽** | 环绕相机 |
| **滚轮** | 缩放 |
| **右键拖拽** | 平移相机 |
| **单击物体** | 在视口中选中（悬停轮廓 + 选中包围框） |
| **`Ctrl`+单击物体** | 在视口或场景树中切换多选（用于对齐 / 等距分布 / 阵列） |
| **双击物体** | 聚焦物体 |
| **`M`** | 切换测量工具；依次点击两个捕捉点（顶点 / 边中点 / 面中心 / 地面）记录距离；`Esc` 取消当前待定点 |
| **尺寸标注**（工具栏） | 切换选中对象的宽 / 高 / 深尺寸线与标签 |
| **布置分页** | 启用实时**剖切平面**（轴、偏移、翻转）、设置间隙阈值并运行**干涉检查**，以及从**零件**菜单插入零件 |
| **工具栏折叠箭头 / 视图 → 显示 / 隐藏工具栏** | 折叠或展开主工具栏；场景页签的箭头可折叠 **场景** 树与 **快捷工具** 区域，整厂页签的箭头可折叠 **整厂布局** 与 **设备库** 分区 |
| **侧边栏折叠按钮（页签栏）/ 展开栏** | 页签栏中的左箭头按钮隐藏整个侧边栏；隐藏后视口左缘出现带右箭头的细长展开栏（标题栏开关、**窗口 → 显示/隐藏场景面板** 与其提示/无障碍名称保持同步）。重新展开时保留之前的侧边栏页签 |
| **调整侧边栏 / 属性面板宽度** | 拖动侧边栏右缘（200–440 px）或属性面板左缘（240–520 px）的细长拖柄；悬停与拖动时拖柄以强调色高亮。双击拖柄（或聚焦后按 `Home`）恢复默认宽度（264 / 328 px）；聚焦后 `←` / `→` 每次调整 16 px（`Shift`：48 px）。宽度随工作区布局保存，**窗口 → 重置窗口布局** 可恢复默认值 |
| **菜单栏折叠箭头 / 视图或窗口 → 折叠 / 展开菜单栏** | 将文字菜单栏（文件 … 帮助）折叠为紧凑的汉堡按钮；点击后在弹出菜单中显示完全相同的顶级子菜单、命令、可用状态与快捷键。汉堡按钮旁的向下箭头（或菜单项）可重新展开文字菜单。工具栏快捷键（`Ctrl+S`、`Ctrl+Z`、`Delete` 等）在两种模式下均可使用 |
| **视图菜单** | 切换网格、渲染统计浮层、工具栏显示与菜单栏折叠 |
| **添加 / 工具弹出菜单** | **添加** 整合基础体、参数化基础体、灯光与零件库；**工具** 整合节点图、虚拟相机、测量、尺寸标注、剖切平面、干涉检查与导出 Vision |
| **节点图**（侧边栏 / 工具） | 打开场景 / 逻辑节点图编辑器：从输出端口拖到输入端口连线、拖动节点移动（多选时一起移动）、拖动空白框选、右键拖动平移、滚轮缩放、`Ctrl+点击` 切换选中、`Ctrl+C` / `Ctrl+V` 复制 / 粘贴、`Ctrl+D` 创建副本、`Ctrl+G` / `Ctrl+Shift+G` 分组 / 取消分组、`Del` 删除、`Ctrl+Z` / `Ctrl+Y` 撤销 / 重做、右键打开菜单、**预设** 加载内置工业布局 |
| **拖拽操纵器手柄** | 移动 / 旋转 / 缩放选中对象；拖动小方块可在平面内移动（XY / XZ / YZ） |
| **`1` / `2` / `3`** | 切换操纵器模式：移动 / 旋转 / 缩放 |
| **`X`** | 切换操纵器坐标系：世界 / 局部 |
| **拖拽时按住 `Ctrl`** | 按增量吸附：0.25 单位 · 15° · 0.1（也可在工具栏切换 **吸附**） |
| **拖动时间轴关键帧** | 调整关键帧时间（按 0.1 秒吸附；拖到另一关键帧上会合并通道）；单击关键帧可将播放头跳到该处 |
| **`F`** | 聚焦选中对象 |
| **`Esc` / 点击空白** | 取消待定测量 / 退出测量模式，或取消选择；搜索框聚焦时清空场景树搜索 |
| **`Delete`** | 删除选中对象；在整厂页签中选中整厂节点（或焦点位于整厂树内）时改为删除该整厂节点——编辑菜单的删除项使用相同路由，并在无可删除内容或回放模式下禁用 |
| **`Ctrl+Z` / `Ctrl+Y` / `Ctrl+Shift+Z`** | 撤销 / 重做 |
| **`Ctrl+N` / `Ctrl+O` / `Ctrl+S`** | 新建 / 打开 / 保存项目 |
| **`Ctrl+Shift+S`** | 项目另存为 |
| **`Ctrl+,`** | 打开设置 |
| **`W A S D` / `Q E` / `+ -`** | 键盘环绕 / 平移 / 缩放 |
| **在文本框中输入** | 按键与文本编辑快捷键（`Ctrl+Z`、`Ctrl+Y`、`Ctrl+A`、`Ctrl+N`、`Ctrl+O`、`Delete`、`Esc`、空格、操纵器快捷键等）均留给文本框，仅 `Ctrl+S` / `Ctrl+Shift+S` 仍执行保存。`Enter` 提交内联重命名与工位字段，`Esc` 还原 |
| **仿真回放模式** | 编辑菜单、工具栏编辑分组、整厂/侧边栏控件与检查器字段全部禁用；空格播放/暂停、`Esc` 清除工位选择、`F` 聚焦、相机按键与 `Ctrl+S` 继续可用 |

---

## 无障碍

- **键盘优先** —— 两套主题均提供清晰的 `:focus-visible` 焦点环、完整快捷键（见[操作与快捷键](#操作与快捷键)）、可用键盘操作的场景树（`Esc` 清空搜索）、可用键盘调整的侧边栏 / 属性面板（`Tab` 聚焦拖柄，`←` / `→` 调整，`Shift` 加速，`Home` 或双击恢复默认）以及自定义对话框中默认聚焦的主操作按钮。
- **屏幕阅读器** —— 所有仅图标按钮（标题栏窗口控制、播放控制、面板开关、侧边栏折叠 / 展开栏、工具栏与菜单栏折叠、汉堡打开菜单、侧边栏分区箭头、场景树显隐眼睛按钮、四视图关闭按钮、检查器重置、关键帧操作、时间轴等）都带有本地化的 `AutomationProperties.Name` 与对应 Tooltip；侧边栏与属性面板的拖柄分别命名为 **调整侧边栏宽度** / **调整属性面板宽度**。
- **WCAG 2.1 AA 对比度** —— 所有表面上的正文 ≥ 4.5:1，强调色文字/图标 ≥ 4.5:1，填充强调/危险按钮上的白色文字 ≥ 4.5:1（使用专用的 `AccentButtonBrush` / `DangerButtonBrush` 颜色），焦点环 ≥ 3:1；`ThemeContrastTests` 会自动解析两套主题字典完成审计。
- 详细说明与已知限制见 [`docs/accessibility.md`](docs/accessibility.md)。

---

## 设置与存储

所有偏好保存在 `%APPDATA%\VirtualPathCore\settings.json`：

| 设置项 | 选项 | 说明 |
| --- | --- | --- |
| 界面语言 | English（默认）、简体中文 | 运行时切换，无需重启 |
| 外观 | 跟随系统、深色、浅色 | 运行时切换并持久化 |
| 画质预设 | 性能优先、均衡、高画质（默认）、极致、自定义 | 同时设置渲染比例、MSAA、阴影质量、后处理与程序化细节；单独修改任一项后切换为自定义 |
| 渲染比例 | 50%、65%、75%、100%（默认）、150% | 内部 3D 渲染分辨率，呈现时始终铺满视口 |
| 阴影质量 | 关闭、低（512 px）、中（1024 px，默认）、高（2048 px） | 方向光 PCF 阴影贴图分辨率，实时生效 |
| 后处理 | 开（默认）/ 关 | 泛光 + 暗角呈现通道；深度 / 彩色导出保持纯净 |
| 程序化表面细节 | 开（默认）/ 关 | 拉丝金属、环氧地坪伸缩缝、纸箱、木纹与玻璃细节 |
| 默认 MSAA | 1×、2×、4×（默认）、8×、16× | 立即生效；受画质预设控制，单独修改会切换为自定义 |
| 默认相机 FOV | 20°–90°（默认 45°） | 立即生效，并用于创建视口相机；工业场景预设可覆盖 |
| 镜头与传感器 | 焦距 1–500 mm，1/2.8″ / 1/1.8″ / 2/3″ / 1″ 传感器 | 在虚拟相机中点击**应用到视口**时保存；驱动视口 FOV 与内参 |
| 启动时显示网格 | 开 / 关 | 下次启动恢复 |
| 显示渲染统计浮层 | 开 / 关（默认开） | 视口浮层显示帧率、帧耗时、绘制调用、对象数、三角形与顶点数 |
| 自动保存 | 关闭、30 秒、1 分钟、5 分钟 | 写入 `%APPDATA%\VirtualPathCore\autosave.vpproj` |
| 窗口与工作区布局 | 位置、大小、最大化、侧边栏 / 检查器、侧边栏与属性面板宽度、工具栏显示、场景树 / 快捷工具 / 整厂布局 / 设备库分区折叠、当前侧边栏页签（场景 / 整厂）、菜单栏折叠 | 启动时恢复（缺少新字段的旧 `settings.json` 保持展开默认值与默认 264 / 328 px 宽度；越界宽度会被钳制）；紧凑布局随窗口宽度变化但不会覆盖已保存的用户偏好；**窗口 → 重置窗口布局** 会重置窗口位置大小、面板宽度并展开所有次要界面（工具栏、各分区、菜单栏、侧边栏、检查器、场景页签） |
| 最近项目 | 最近 10 个项目 | 在空白检查器中一键打开 |

---

## 项目结构

```text
virtual-path-core/
├── .github/                           # CI、发布工作流、Issue 模板、Dependabot
├── docs/
│   ├── brand/                         # Sigilgen 生成的 Logo、徽记、字标与品牌指南
│   └── screenshots/                   # README 截图
├── packaging/                         # Windows / Linux / macOS 打包脚本与元数据
├── VirtualPathCore/                   # 引擎库（Avalonia + OpenGL ES）
│   ├── Assets/                        # Logo.png、AppIcon.png / .ico
│   ├── Controls/                      # NumericBox、SliderField、TimelineControl、NodeGraphControl（可复用控件）
│   ├── Contracts/                     # 图形 / 绘制抽象
│   ├── Graphics/
│   │   ├── Core/                      # 场景图、Transform、Camera、Material、Light
│   │   └── OpenGL/                    # Renderer、Shader、Mesh、Texture、Pipeline
│   ├── Helpers/                       # MeshFactory、MeshBuilder、LineIcon、转换器
│   ├── Resources/
│   │   ├── Equipment/                 # 设备模型库起始清单（equipment-library.json）
│   │   ├── Localization/              # Strings.en.axaml · Strings.zh-CN.axaml
│   │   ├── Models/                    # 测试模型夹具（Sphere.glb）
│   │   ├── Shaders/                   # PBR、Grid、Gizmo、Shadow、Post（GLSL ES 3.0）
│   │   └── Themes/                    # DarkTheme、LightTheme、Icons
│   ├── Services/                      # 场景、生成器、拾取、设置、主题、本地化、导出
│   │   └── Graph/                     # NodeRegistry、SceneGraphEvaluator、VisualScriptRuntime
│   ├── ViewModels/                    # MainViewModel、SceneObjectViewModel
│   └── Views/                         # MainWindow、NodeGraphWindow、对话框、关于、StartupWindow
│       └── Components/                # AppMenu、DialogTitleBar、MainView 视口宿主
├── tools/
│   └── cad-convert/                   # Python CAD sidecar（DXF / STEP / IFC → GLB + metadata.json；本地 .venv 不入库）
├── VirtualPathCore.Desktop/           # 桌面宿主可执行项目（Avalonia）
├── VirtualPathCore.CameraBridge/      # 无头 MJPEG 服务 + 批量数据集导出
├── VirtualPathCore.Tests/             # xUnit 回归测试（874 项）
└── VirtualPathCore.sln
```

---

## 品牌

Virtual Path 徽记由家族共用的地形三角体拉伸而成：等高线场覆盖顶面与侧面，一条高亮等高线以 **Path Blue** 贯穿拉伸体，蓝色节点标记核心顶点。展开式黑色字标、Inter 描述字体与共享配色 —— **Ink `#0A0B0D` · Paper `#F2F0E9` · Path Blue `#0A84FF`** —— 让 Virtual Path Core、Vision 与 MES 呈现统一的家族视觉。

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/wordmark-dark.png"/>
    <img src="docs/brand/wordmark.png" alt="Virtual Path Core 字标" width="360"/>
  </picture>
</p>

确定性的 Sigilgen 场景、SVG 源文件、PNG 导出与完整设计说明位于 [`docs/brand/`](docs/brand/README.md)。运行时资源位于 `VirtualPathCore/Assets/`：`Logo.png`（启动页、标题栏、关于窗口）、`AppIcon.png`（窗口图标）与 `AppIcon.ico`（Windows 可执行文件图标）。

---

## 路线图

- [x] PBR 渲染管线与深度缓冲捕获
- [x] 多视口布局（透视 + 俯视 / 前视 / 右视）
- [x] 撤销 / 重做（变换合并与场景快照）
- [x] glTF 导入导出与 `.vpproj` 项目持久化
- [x] 虚拟相机端点（MJPEG · 16 位深度 · RGB · 内参）
- [x] 程序化工业场景生成器与精细网格
- [x] Vision 数据集导出（`depth · rgb · intrinsics · instances · manifest · pointcloud.ply`）
- [x] Apple 风格 UI、深色 / 浅色 / 跟随系统、矢量图标集
- [x] 运行时本地化：English（默认）与 简体中文
- [x] 视口拾取、交互式操纵器、时间轴、材质预设、最近项目
- [x] 带吸附的旋转 / 缩放操纵器增强、平面手柄与世界 / 局部坐标系
- [x] 时间轴深化：按属性分轨、可拖动关键帧、播放头磁吸与缓动
- [x] 渲染性能：FPS / 绘制调用 / 三角形统计浮层与同材质静态网格合批
- [x] 跨平台 CameraBridge（托管 JPEG/PNG 编码器、按平台加载 GLFW、Linux CI 冒烟测试）
- [x] 无障碍改进：键盘焦点环、屏幕阅读器名称与 WCAG 2.1 AA 调色板审计
- [x] Linux 与 macOS 打包（tar.gz + AppImage · macOS `.app` 包）及 Windows 安装程序；可选 macOS 签名/公证工作流
- [x] 迁移至 Avalonia 12.2 与 .NET 11 SDK
- [x] 教程与参考文档（[首个场景教程](docs/first-scene.md)、[CameraBridge API](docs/camerabridge-api.md)）
- [x] 节点图与视觉编程：场景图、逻辑图、工业预设、多选、分组与新增几何节点
- [x] CAD 第二梯队：剖切平面、尺寸标注、干涉检查、镜头参数化、零件库与 BOM 导出
- [x] 写实渲染：线性 Cook-Torrance PBR、PCF 阴影贴图、解析式环境光照、程序化表面细节、ACES 色调映射与泛光 / 暗角呈现
- [x] 画质预设、渲染比例、阴影 / 后处理 / 细节开关，以及可折叠工具栏、侧边栏快捷工具与分组菜单
- [x] Scenario → 场景生成与仿真回放停靠栏（NDJSON 事件日志回放、设备状态着色、插值工件标记、瓶颈高亮、工位 KPI 面板）

---

## 路线图与新手任务

公开路线图固定在置顶 Issue 中：**[Virtual Path Core 路线图（v0.3.0 及之后）](https://github.com/Virtual-Path/virtual-path-core/issues/18)**（里程碑：[v0.3.0 - Editor & Platform](https://github.com/Virtual-Path/virtual-path-core/milestone/1)）。

- 🧭 **路线图** —— 操纵器吸附、时间轴增强、绘制合批、跨平台 CameraBridge、无障碍改进、签名打包、教程文档。
- 🌱 **Good First Issue（新手任务）** —— 范围、涉及文件和验收标准都写清楚，适合首次贡献：[查看全部 `good first issue`](https://github.com/Virtual-Path/virtual-path-core/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22)（置顶路线图 Issue 中同样列出了清单）。
- 💡 有新想法？欢迎提交 [Feature Request](https://github.com/Virtual-Path/virtual-path-core/issues/new?template=feature_request.yml)。

---
## 参与贡献

欢迎参与贡献！请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)：

1. Fork 仓库并创建功能分支。
2. 遵循现有的 MVVM、服务与 XAML 样式约定；新增界面文案需同时写入中英文语言字典。
3. 使用 `dotnet build VirtualPathCore.sln` 与 `dotnet test VirtualPathCore.sln` 验证（874 项测试）。
4. 按 PR 模板提交 Pull Request，UI 改动请附改动前后截图。

参与即表示同意遵守我们的[行为准则](CODE_OF_CONDUCT.md)。如发现安全问题，请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开提交 Issue。

| 项目文档 | 说明 |
| --- | --- |
| [CHANGELOG.md](CHANGELOG.md) | 版本历史与重要变更（Keep a Changelog / SemVer） |
| [CONTRIBUTING.md](CONTRIBUTING.md) | 开发环境、编码规范与 PR 流程 |
| [CONTRIBUTORS.md](CONTRIBUTORS.md) | 维护者与社区贡献者名单，以及如何被收录 |
| [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md) | 贡献者公约 2.1（Contributor Covenant） |
| [SECURITY.md](SECURITY.md) | 支持版本与私有漏洞报告流程 |
| [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) | 运行时与测试依赖、许可证及完整许可证文本 |
| [docs/first-scene.md](docs/first-scene.md) | 首个场景快速上手教程：生成、编辑、动画、虚拟相机与数据导出 |
| [docs/camerabridge-api.md](docs/camerabridge-api.md) | CameraBridge API 参考：命令行参数、HTTP 端点、相机内参与数据集格式 |
| [docs/accessibility.md](docs/accessibility.md) | 键盘操作、屏幕阅读器名称、对比度审计与已知限制 |
| [docs/plant-and-equipment.zh-CN.md](docs/plant-and-equipment.zh-CN.md) | 整厂层级、设备模型库清单格式、设备网格解析、LOD / 空间索引、Scenario v1 互通，以及桌面端整厂浏览器 / 设备库浏览器 / 工位检查器 / CAD 导入向导 / 占位符对齐 UI 与整厂几何服务、几何导出（[English](docs/plant-and-equipment.md) · 简体中文） |
| [docs/cad-import.zh-CN.md](docs/cad-import.zh-CN.md) | CAD 导入管线：sidecar CLI 契约、DXF / STEP / IFC 转换、Core 服务、编辑器中的 GLB 参考模型渲染、导入向导、占位符对齐、缓存与限制（[English](docs/cad-import.md) · 简体中文） |
| [docs/sim-playback.zh-CN.md](docs/sim-playback.zh-CN.md) | Scenario → 场景生成 / 同步、SimEvent v1 NDJSON 解析、运行记录模型、回放引擎、仿真 HTTP 客户端、回放停靠栏 UI、状态颜色与限制（[English](docs/sim-playback.md) · 简体中文） |
| [docs/plc-simulation.zh-CN.md](docs/plc-simulation.zh-CN.md) | PLC 闭环 3D 场景模拟：SIM PLC 端点客户端、场景与运行结果解析、回放时间轴（位 / 设备状态 / 气缸插值 / 输送带相位）、参数化 3D 场景呈现、窗口控件与限制（[English](docs/plc-simulation.md) · 简体中文） |
| [docs/brand/](docs/brand/README.md) | Logo、字标、图标与品牌指南 |

---

## 贡献者

<p align="center">
  <a href="https://github.com/xianshi3" title="xianshi3 — 创建者与维护者"><img src="https://github.com/xianshi3.png" width="72" alt="@xianshi3"/></a>
  <a href="https://github.com/rajvveer" title="Rajveer (Chiranjeev) Shekhawat — MeshBuilder 单元测试"><img src="https://github.com/rajvveer.png" width="72" alt="@rajvveer"/></a>
</p>

感谢每一位为 Virtual Path Core 做出贡献的人！

- [@xianshi3](https://github.com/xianshi3) —— 创建者与维护者
- [@rajvveer](https://github.com/rajvveer) —— `MeshBuilder` 图元单元测试（#14、#19）

完整名单与贡献后如何收录见 [CONTRIBUTORS.md](CONTRIBUTORS.md)。

---

## 许可证

本项目基于 **MIT License** 开源，详见 [`LICENSE`](LICENSE)。

<p align="center">
  <sub>Built with .NET 8 · Avalonia · OpenGL ES — Virtual Path Core 0.5.1</sub>
</p>
