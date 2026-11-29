# AGENTS.md — ZTrace Studio 工作备忘

本文件是给后续 agent / 开发者的项目记忆：项目目标、环境、已实现边界、剩余功能清单与验证方法。修改功能后请同步更新本文件中的“已实现/剩余”两节。

## 项目目标与约束

- 私有、内部测试用的 **Tracealyzer 4.12 兼容查看器**，不对外发布。
- 与官方保持同一 UI 技术栈：.NET Framework 4.8、WinForms、WeifenLuo DockPanelSuite 3.0.4、ThemeVS2015 3.0.4、GDI+ 自绘。
- 目标是 UI 与行为尽量完全复刻（内部验证），图标等资源可以替换；**不包含** Percepio 的二进制、图片、源码副本，不包含许可/DRM/激活/云/遥测/DevAlert 相关功能。
- 数据侧使用 **Percepio TraceRecorder**（Apache-2.0 Zephyr 模块），不使用 Zephelin。
- 支持三种数据来源：flat `.psf`、`.psfs` snapshot（含原始 RAM dump）、OpenOCD RTT 实时流。
- 用户明确要求：所有线程始终显示、泳道宽度固定、标签/泳道/引线与官方一致、标签与泳道颜色及选中联动、横竖两种方向、隐藏 actor 时彻底移除泳道但保留时间带底图、不要自创 UI。

## 环境与路径

- 仓库：`D:/ztrace_studio`，主分支 `main`。
- 构建：`dotnet build ZTraceStudio.sln`；产物 `src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe`。
- 构建/复制 exe 前必须先退出正在运行的 ZTraceStudio，否则文件被锁。
- 官方逆向资料：`D:/tracealyzer_analysis`（反编译类：`work/i6.txt`=Trace View controller、`jb`=TraceViewer、`je`=TraceViewerBox、`kg/kh/kj/ks`=字段、`km/kx/k0`=基类；`PSF_READER_SPEC.md`、`spec_*.md`、`horizontal_2x.png`、官方 fixture）。
- 本项目实现设计记录：`docs/design/horizontal-event-field.json`、`docs/design/psfs-snapshot.json`。
- 固件侧：`D:/zephyr_app/apps/percepio_trace_demo`（NUCLEO-F411RE），使用 `CONFIG_PERCEPIO_TRC_START_MODE_START_FROM_HOST=y`，RTT up channel 1（8192 B）、down channel 1（32 B，`TzCtrl`），`CONFIG_PERCEPIO_TRC_CFG_STREAM_PORT_RTT_MODE_NO_BLOCK_SKIP=y`。
- 实时链路：OpenOCD `interface/stlink-dap.cfg` + `target/stm32f4x.cfg`，`_SEGGER_RTT` 地址 `0x20000110`，`rtt polling_interval 5`（默认 100 ms 会丢约 90% 事件），RTT server 端口 9090 / channel 1。
- 录制/采集配置目前硬编码：host 127.0.0.1、port 9090、channel 1、CB 0x20000110、adapter 4 MHz、stlink-dap、stm32f4x。
- 本机 OpenOCD：`D:/zephyr-sdk/hosttools/openocd/bin/openocd.exe`；烧录经 `D:/zephyr-rtos/.venv/Scripts/west.exe`，需从 `D:/zephyr-rtos` 目录执行。
- 命令行：`--live` 实时连接、`--horizontal` 横向启动、`--open <file.psf|.psfs|.bin>` 启动时打开 trace。

## 已实现（不要重复实现）

### 外壳与 UI

- DockPanelSuite 主界面：Trace View、CPU Load Graphs、Event Log、Selection Details、Actor Overview（内部扩展）、Filter 面板；面板可关闭并从 Views / View > Tool Windows 重开。
- GDI+ Trace View（垂直）：24 px actor 列、17 px 条厚、4 px inset、LightGray/White 时间带、Arial 8 标签、30/40 px 标签槽、虚线连接、35 px 切线三次 Bezier、按 EventKind 填色/边框、4 圈蓝色选中辉光；固定泳道宽度、所有可见线程始终显示。
- 横向 Trace View：官方 `kj.an` + `i8` 布局移植——泳道下方事件标签条、旋转 90° 文字、4+30 px slot、虚线事件连接、S 形引线、垂直时间带、底部时间轴、标签/泳道选中联动；窗口过矮时标签条折叠为热点条。
- Actors 菜单显隐；隐藏 actor 完全移除泳道，时间带背景保留，不出现收窄列。
- Filter 面板按官方 4.12 事件类别接线（User / Scheduling / Notice / Service；Raw 事件当前模型不产生，故不显示）：Actor 与 Event Types 勾选实时作用于 Trace View 标签和 Event Log；Context switch 行归 Scheduling，Call/Block/Return/Timeout/Delay 归 Service；隐藏 actor 与类别状态在实时刷新后保持，Event Log 过滤后保持滚动位置。
- Event Log ↔ Trace View 联动：点击日志行选中事件并按官方 5% 边距规则保持缩放居中；View 菜单新增 Sync on Click、Set View Area to Current、Get View Area from Current（官方位于 Event Log 自身菜单，属位置简化）；Sync off 时双击行激活；画布事件选中回写并滚动日志行（SourceId 关联，过滤掉的行不改动选择）；context-switch 行使用官方 “Context switch on CPU n to X” 文本与 to-actor 归属，点击选中切换入 actor 的片段；日志选择跨过滤与实时刷新保持。
- Selection Details 按官方结构重写：实例模型（ready/activation 起点、阻塞/InstanceEnd 终点、fragment 分组）、Previous/Next 实例导航、Instance n/total、Executing on、Starts/Finish、Previous/Next Start + Separation/Period、Execution/Response/Fragmentation min/avg/max、CPU Usage、Priority、不完整实例斜体提示、带标签节点双击跳转时间；事件选择显示简化事件树；实时刷新按 actor 名 + SourceId 恢复选择。Triggered by/Triggers、Priority Changed 历史、Extended Information、底部动作按钮未实现（需要激活/对象状态数据）。
- Actor Overview（原 Actor Information 停靠页）按官方内容重写：actor 选择器（12 px 色块 + 名字）、实例表（Start Time / End Time / Execution Time / Response Time / Fragmentation，25 px 行高）、Instance Details 树（官方指标顺序、min/avg/max、CPU Usage、Priority、点击时间/实例节点导航）、Performed Events（官方 cue banner“Filter events by text”、Timestamp/Event 两列、Showing N event(s)、双击事件导航）；因停靠面板宽度布局改为纵向堆叠（官方为宽浮动窗左右布局，已记录为简化）；栈使用不在该面板显示（官方为独立 Stack Usage 视图），`TraceActor.StackSize` / `MinUnusedStack` 已入模型备用。
- Hide Inactive Actors 官方三态：View > Empty Columns 的 Always/Never/Auto（官方顺序），TraceViewerBox 右键 Hide Empty Actor Columns 子菜单同源；active 判定为“可见时间窗内有实例交集”（实例覆盖激活到结束，含阻塞区间）；Auto 仅在内容放不下时隐藏（竖向按宽度、横向按高度的近似阈值），Flat 不生效；隐藏仅影响画布泳道，不改 `actor.Visible`/Filter/日志/CPU Load；全部隐藏时仍保留表头、整宽时间带与状态栏。
- CPU Load Graphs 按官方重写：Sync / Resolution（Very Low 10 … Single 1，默认 Medium 50）/ CPU 0 工具栏；切片基于 Trace View 可见范围并按 1/2/5 对齐，idle 按官方名称正则排除，Y 轴自动取峰值；堆叠柱、tooltip（时间范围 + `Usage in slice: N us (P:x.xx %)`）、点击选中（Selection Details 显示 Interval / Usage in slice）、双击缩放到切片 ±10%、Ctrl+滚轮锚点缩放、普通滚轮平移、灰色 Trace View 视口矩形、右键 Draw Intervals / Display Mode(Histogram) / Resolution / Data Source。当前单核，`All CPUs`、Polygon 模式和手动 Y 轴对话框未实现。
- 时间区间选择 + Measure：左键空白拖拽选择区间（>3 px；端点钳到可见窗口；清空对象选择），双击空白设置零长 timestamp/playhead；区间带（ARGB 128,128,128,255）+ 括号 + 时长/端点时间（竖向精确、横向文字方向为近似）；View > Measure 与工具栏 Measure 打开官方 “Set Selected Interval” 模型窗口（Selection / Used Value / Interval Start/End + Use / Length / OK/Apply/Cancel；Ready Time 禁用；Clock 解析、无效 Salmon）；Apply 仅平移/缩小到包含区间（len/20 padding，不放大）；左键平移改为中键（状态栏提示更新）。未实现：Selection Details 的 Selected Interval 节点、Shift+点击测量、区间右键菜单、250 ms 防抖。
- 多选与画布右键菜单：Ctrl+点击追加选择（头为当前，Blue 4 环；其余 Coral 4 环 + DarkCyan 3 px tick），空白点击/Esc 清除；右键不改选择，菜单含 Zoom（In/Out/Show Full Trace）、Time（Scroll All Views to Timestamp；Relative Time Zero / Add Bookmark 禁用）、当前 actor 对象子菜单（Instance Details/Actor Overview/Blocking Time Graph/Object History/Object Statistics 禁用）、Hide Empty Actor Columns；缩小后汇总追加 “(M in selection)”；View > Clear Selection。未实现：多选在实时刷新后的完整恢复、Shift+点击测量、对象视图、bookmark/offset、Finder 作用域。
- Views/Layout：View > Tool Windows（Show Selection Details / Show Filter / Show Actor Overview）；顶层 Views 菜单（Trace View, Vertical / Horizontal、CPU Load Graphs、Event Log、Selection Details / Filter / Actor Overview）；Layout 菜单（Reset to Default Layout、Remember Layout 默认开、Lock Layout、Layouts 动态列表、Save New Layout…）；面板改为可关闭（HideOnClose）并从菜单重开；布局存 `%APPDATA%\ZTraceStudio\settings.json` + `Layouts\*.layout.xml`（DockPanelSuite SaveAsXml，官方为 .layout ZIP，已记录简化），启动按 Remember 恢复 autosave，关闭保存 autosave/窗口位置。Actor Overview 为内部扩展（官方无该标题），CPU/Event Log 停靠位置与官方默认不同。未实现：Manage Layout（Remove/Rename/Set Default）、Clear Default Layout、随安装命名布局、官方 .layout ZIP、Window 菜单、多文档。
- 显示设置：View > Display Size（Minimum/Small/Medium/Large；官方条厚 3/7/17/25，gap 2/2/4/4，Medium 保持已记录的 24 px 泳道间距）、Display Mode（Gantt/Compact；单 actor 字段 Compact 等同 Gantt 并抑制 hotspots，Merged 禁用）、Event Hotspots（Ctrl+D，默认开，官方不透明灰阶）、Small Fragment Markers（Ctrl+L，默认关，≤3 px 片段画官方三笔十字标记，Minimum 尺寸抑制）；设置当前仅内存态，未持久化。
- 缩放/导航：窗口模型按官方 nb.e（最小 10 tick、两侧 20% 边距、最大 5/3 trace span）；Zoom In/Out 为 x2 并保持锚点；Ctrl+滚轮 x2 按光标锚点、普通滚轮 7.5% 平移；中键拖拽平移、中键双击居中、XButton1/2 缩放；Add/Subtract、PageUp/PageDown、Home/End、Esc；时间轴标签用官方 26 档 tick 阶梯（按 2–20 标签选取）；Zoom Preset 为可编辑下拉，官方默认 tick 数（100 / 1.000 / …）并支持 “100 us” / “10 s” 输入；Fit/Follow、竖/横切换、Gantt/Flat 切换（Flat 仍是简化实现）；playhead 当前时间光标（点击/选中更新，官方 ARGB 带 + 时钟标签）与可见窗口起止标签（Esc 清除）。demo tick=30.5 µs（32.768 kHz），10 tick 下限=305 µs，官方 100 tick 预设≈3.05 ms；100 µs 窗口低于下限会被钳到 305 µs。
- 标签点击/悬停、片段/actor 选择、Selection Details 与状态栏联动；`--horizontal` 已实机截图验证。

### 数据层

- PSF flat v10–v14 reader（大小端、32/64 位字宽路径、entry table、timestamp block、事件记录）。
- 官方 `demo_zephyr.psf`：196,812 条记录、10 actors、2,851 labels、1,648 context switches、0 warnings。
- `.psfs` snapshot reader：START/END marker 扫描（容忍前后缀/多候选）、`TraceRingBuffer_t`、`MultiCoreBuffer`、每核 `TraceEventBuffer_t`、wrapped/slack/`head==uiSize`、timestamp wrap 修正、精确消费校验；64 位与多核目前明确拒绝。
- 官方 fixture `demo_zephyr.psfs`：261 records、3 actors、159 labels、201 log rows、60 switches、0.80000025 s、0 warnings；markers 0x4/0x1ADC、head 0x8C0/tail 0x8D8/retained 0xFAC。
- PsfTraceLoader 自动区分 `.psf` / `.psfs` / 原始 RAM dump；Open/Save 过滤器支持 `*.psf;*.psfs;*.bin`。
- Event Log 使用完整事件流（与画布标签预算解耦）：demo 195,556 行；DataGridView 虚拟模式；实时模式自动跟随尾部；上下文切换行单独合成。
- 画布标签预算 20k（文件加载保留最初 20k；实时保留最新 20k），实时 Event Log 预算 50k（保留最新）。
- File > Save Trace As：原样写回已加载 PSF；实时断开后仍可保存最后一帧。
- 实时录制：工具栏 Record / Trace 菜单把当前会话缓冲与后续 RTT 数据写入 `.psf`；新会话 header/写失败/断线时自动停止。
- 实时 RTT：stop/start 8 字节命令握手（`01 01 00 00 00 00 FD FF` / 停止 `01 00 00 00 00 00 FE FF`）；OpenOCD accept 后早期写入可能丢失，会重试到首个 header 解析成功。
- 实时自愈：目标复位/停止流 2.5 s → 断开重连（OpenOCD 长连接会持有失效 RTT 指针，必须重连）；解析连续 3 s 失败同样重连；MainForm 监督本程序启动的 OpenOCD，进程退出自动重启。
- 实时视图状态保持：首次快照后不再每秒强制 1 s/Follow；用户缩放/平移/暂停跟随在刷新后保留。
- 实例分组：`TraceInstanceTracker` 处理 0x030 TaskReady、StatusBlocks/Return、0x03C/0x03D InstanceEnd、ISR begin/exit；官方 demo 464 instances（0 invariant violations），snapshot fixture 41 instances；CPU Usage 合计约 100%。THREAD_INIT 的 StackSize 与 0x0EA 最小未用栈已存入 `TraceActor.StackSize` / `MinUnusedStack`（demo：main 1024 / idle 320 / TzCtrl 256 / Philosophers 768），暂未渲染。

### 工具

- `tools/PsfProbe.cs`：解析 PSF 并输出 records/actors/labels/log/switches/warnings。
- `tools/SnapshotProbe.cs`：输出 `.psfs` marker/ring/retained/timestamp 校验值。
- `tools/RecordProbe.cs`：连接 RTT、录制指定文件。
- `tools/RecoveryProbe.cs`：连接后通过 OpenOCD telnet `reset run`，验证复位恢复。
- `tools/capture_window.ps1`：启动/附加 ZTraceStudio 并用 PrintWindow 截图（支持 `-Arguments`、`-Attach`）。
- `tools/watchdog_test.ps1`：kill OpenOCD 验证自动重启与重连。
- 探针用 .NET Framework `csc.exe` 编译，引用 `src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe` + System.Drawing/System.Windows.Forms；`tools/*.exe` 已被 .gitignore 忽略。

## 剩余未实现功能

优先级口径：P0 = 数据/基本工作流阻塞；P1 = 核心 Tracealyzer 体验缺口；P2 = 高级布局/分析视图/多核；P3 = 打磨与便利性。

### P0

- 当前无。flat PSF、`.psfs`、实时采集、保存、录制、断线/复位恢复均可工作。

### P1

- 动态图例/背景图例模式：Legend 按钮/Show Dynamic Legend 只翻转自身状态；无 Background Legend、图例布局、动态图例 hover 反馈。
- Event Log 高级过滤：无正则 include/exclude、时间范围排除、Sources 树、Simple/Advanced 切换、Apply。
- Finder 未实现：工具栏 Find 仍只写状态栏；无结果面板、Find Next/Previous、Goto Timestamp。
- Timestamp type 3–6（OS timer/periodic timer）与 mid-stream `TimestampConfig`（0x002）未处理。
- 实时历史预算：4 MB 滚动缓冲裁到 2 MB、标签 20k、实时日志 50k；无法回看完整会话，裁剪后部分 actor 可能掉出模型。

### P2

**Trace View**

- 布局模式：只有 Gantt + 简化 Flat；缺 Split、Merge、Per-Core/Per-Group Gantt、Vertical Looping；Flat 引线仍指向泳道中心。
- 每字段 Display Mode 的 Compact/Merge 真语义（当前单 actor 字段 Compact=Gantt，Merged 禁用）；显示设置持久化（官方按字段保存 DisplaySize/DisplayMode/标记开关）。
- 次级（跨实例）标签槽：`LabelSlotSecondary=40` 已声明未使用；无灰色文字/灰框/4+40 px 标签链（当前模型没有跨实例标签）。
- 时间轴滚动条（垂直 VScrollBar / 横向底部时间条）；playhead 当前时间光标与可见窗口起止标签已实现。
- 缩放/导航剩余：左键拖拽区间选择（官方左键为时间选择，当前仍用于平移）、350 ms 缩放动画、用户预设持久化、官方自定义横向时间滚动条。
- Bookmarks：模型、画布绿色标记、Organizer、菜单全部缺失。
- Interval channels/sets、state-machine 字段、Add Interval、区间高亮、Compress State Machines。
- Field setup：Add Field/Setup Fields、Actor Names/Metrics/Async Event/External Data 字段、字段增删排序、字段头按钮。
- 分析叠加：Data Event Markers、Instance Lines、Activated By。
- 画布右键项依赖的对象视图（Instance Details / Actor Overview / Blocking Time Graph / Object History / Object Statistics）仍禁用；instance 重叠菜单（模型无重叠实例）与 Activation/Unblock 命令（无激活模型）未实现；多选在实时刷新后只恢复当前选择。
- Actor 管理：重排、颜色编辑、Select Actors、Group Actors By Process。
- 横向官方细节：官方顶部旋转 actor 名带/右侧图例/Docked Legends 未实现（当前保留左侧行头 + 底部时间轴，属已记录的简化）；窗口过矮时标签条折叠。

**分析面板**

- Actor Instance Graphs（execution/response/period/separation 等）。
- Selection Details 高级项：Triggered by/Triggers、Priority Changed 历史、Extended Information、Send/Receive/Entry-Exit/State Machine 按钮、多选根节点（需要激活/对象状态/结构化事件参数）。
- Actor Overview 高级项：Performed Events 的 Previous/(clone)/Next 按钮、actor 选择器完整下拉行为、官方宽浮动窗左右布局对齐、Instance Details 与 Selection Details 共用树构建（当前为两处实现）。
- CPU Load Graphs 高级项：Polygon / Polygon (Per Channel) 绘制、Configure Y-Axis 手动范围对话框、Sync 下拉（Sync with … / Reset all views to default View Port）、拖拽区间选择、per-CPU / All CPUs（需多核模型）。
- Object History / Object List / Object Utilization。
- Kernel service-call 分析：Service Call Intensity、Service Call Block Time、Communication Flow、Priority Changes。
- Stack Usage 视图；Heap Utilization 视图。
- Statistics 报告与 Report Viewer。
- User Event Log + User Event Signal Plot（当前用户事件只是日志文本）。
- Trace Warnings / Application Warnings 诊断视图（当前只有状态栏计数，warning 最多保留 32 条）。
- Event Log 列/源分类：缺 CPU 列、Show Timestamps/Actor、官方 User/Service/Info/Raw/Log 分类、起止行；无 CSV/文本导出。
- Filter 对象层级（Tasks/ISRs/Queues/Mutexes/Heaps…）、搜索、Enable All、保存/加载、按视图生效。
- Layout 高级项：Manage Layout（Remove/Rename/Set Default）、Clear Default Layout、随安装命名布局、官方 .layout ZIP；Tools 菜单仍为空。
- 多 trace 文档 / New Window / 并排比较（当前单文档，打开新文件替换）。
- Docked Legend / Background Legend / 图例布局对话框。

**数据层**

- 增量流式解析：当前每秒 `ToArray` + 全量解析 + 全量投影（O(buffer)）；尾记录静默丢弃后重试。
- 多核语义：projector 使用单一全局 current task，不同核切换会互相污染；Trace View/Event Log 硬编码 CPU 0；TraceStart 的 per-core 参数未用；`.psfs` 多核读取明确拒绝。
- Zephyr syscall extension 与 mid-stream extension 表未消费（扩展码显示为 `event 0xNNN`）。
- User-event printf 只支持 `%d/%u/%x/%X/%s/%%`，缺 flags/宽度/精度/长度与 `%c/%p/%ld/%f`，未知格式会中断后续替换。
- 内核对象状态建模：优先级变更不更新 actor、InstanceEnd 不关闭片段、mutex/semaphore/queue/heap 状态、堆分配历史、栈高水位均缺失。
- Snapshot 采集工作流：无 Record Snapshot、target halt/resume/reset、RingBuffer snapshot 端口；固件只有 RTT streaming。
- 采集配置 UI：RTT 地址/通道/端口/轮询、OpenOCD 路径、目标档案均硬编码；无 ELF 自动找 RTT 控制块；firmware demo 只支持 F411RE，H723ZG 未接入。
- 事件丢失诊断：只保留前 32 个 counter gap 文本；无丢包统计/列表/recorder warning；RTT SKIP 模式的丢弃无法直接上报。
- 导出：Event Log CSV/文本、Trace View 图片、Actor Data。
- 大 trace 预览/部分加载/内存估计（当前整文件读入 + 全量投影）。

### P3

- 事件标签 750 ms ease-out-sine 位移动画。
- 键盘导航/快捷键：方向键选事件、左右键缩放、菜单加速键仍未实现（Add/Subtract、PageUp/PageDown、Home/End、Esc 已实现）。
- Selection Details 时间区间节点（Selected Interval / Selected Time）、Shift+点击测量、区间右键菜单、Measure 250 ms 防抖与 Ready Time（需 ready/activation 数据）。
- Hide Inactive 精确判定：官方 `jn.b` 的时间比较在反编译中不完全明确（完全包含 vs 相交），当前按实例区间相交；Auto 溢出阈值为近似（竖向宽度 / 横向高度）。
- 事件类别/颜色完整性：Error/Async/Raw 目前并入 Return/Notice；blocked sleep 未用官方样式。
- 时间戳显示模式（relative/ticks/wall time）与 offset 模式。
- View presets / 保存视图状态 / Manage Presets。
- Trace metadata / session description / Trace Overview 信息 UI。
- Recent traces/MRU 菜单。
- `.psf/.psfs` 文件关联（双击/Open With）。
- 拖放打开文件（无 AllowDrop）。
- 64 位目标字宽 fixture 验证与指针格式化（reader 有路径，未验证）。
- StringHandle/channel 名称解析（未追踪 channel 会显示成句柄/错误对象名）。
- Navigation Bar、View Port Overview、Trace Details/Overview 工具窗。
- 横向视图的官方顶部 actor 名带/右侧时间轴/图例完全对齐（当前为简化布局）。

## 验证与测试

- flat demo：`assets/demo_zephyr.psf` 期望 196,812 records / 10 actors / 2,851 labels / 1,648 switches / 0 warnings。
- snapshot fixture：`D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs`，期望值见上文；`tools/SnapshotProbe.exe` 可直接回归。
- 实例模型：demo_zephyr.psf 464 instances、demo_zephyr.psfs 41；检查 response≥execution、fragmentation≥1、实例 index 连续、start 单调。
- 实时：F411RE 烧录 `apps/percepio_trace_demo`，OpenOCD 就绪后运行 `ZTraceStudio.exe --live`；标题变为 `live.psf`、状态栏记录数持续增长即正常。
- 复位恢复：`tools/RecoveryProbe.exe`（内部通过 OpenOCD telnet `reset run`），应在数秒内自动重连并恢复。
- OpenOCD 崩溃恢复：`tools/watchdog_test.ps1`，应自动重启 OpenOCD 并恢复 `live.psf`。
- 截图验证：`tools/capture_window.ps1 -Arguments "--live --horizontal"`（或 `--open <file>`）。

## 工作约定

- UI 几何/行为以官方反编译结果和 `docs/design` 为准；不要自创样式，不要缩小/折叠隐藏 actor 的列。
- 修改 PSF/snapshot 解析后必须用两个官方 fixture 回归；修改直播链路后至少验证一次 `live.psf` 增长与停止。
- 提交信息用中文；提交前 `dotnet build` 通过，且先退出 ZTraceStudio 以免 exe 被锁。
- 不提交截图、采集文件、探针 exe；`*.png`、`tools/*.exe` 已在 .gitignore。
- 实时采集依赖固件的 `START_FROM_HOST` 与 stop/start 握手；OpenOCD 必须用 `stlink-dap`，`rtt polling_interval 5`。
- 当前基线：本文件所在提交（2026-11-29，`git log -1` 查看）。
