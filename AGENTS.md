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
- 录制/采集配置默认值：host 127.0.0.1、port 9090、channel 1、CB 0x20000110、RTT size 0x1000、adapter 4000 kHz、polling 5 ms、capture buffer 4 MB、stlink-dap、stm32f4x；Trace > Live Configuration... 可修改并写入 `%APPDATA%\ZTraceStudio\live-settings.json`，下次 Connect Live/OpenOCD 重启生效。可选择 zephyr.elf 并用 `_SEGGER_RTT` 符号自动填地址（地址留空或 `auto` 时连接前解析）。
- 本机 OpenOCD：`D:/zephyr-sdk/hosttools/openocd/bin/openocd.exe`；烧录经 `D:/zephyr-rtos/.venv/Scripts/west.exe`，需从 `D:/zephyr-rtos` 目录执行。
- 命令行：`--live` 实时连接、`--horizontal` 横向启动、`--open <file.psf|.psfs|.bin>` 启动时打开 trace。

## 已实现（不要重复实现）

### 外壳与 UI

- DockPanelSuite 主界面：Trace View、CPU Load Graphs、Event Log、Selection Details、Actor Overview（内部扩展）、Filter 面板；面板可关闭并从 Views / View > Tool Windows 重开。
- GDI+ Trace View（垂直）：24 px actor 列、17 px 条厚、4 px inset、LightGray/White 时间带、Arial 8 标签、30/40 px 标签槽、虚线连接、35 px 切线三次 Bezier、按 EventKind 填色/边框、4 圈蓝色选中辉光；固定泳道宽度、所有可见线程始终显示。标签显示位置按官方 `i8` 的 750 ms ease-out-sine 动画过渡（首次出现立即放置，缩放/平移/布局变化从上一显示位置滑到新目标；横向共用同一动画状态，方向切换清空）。
- 横向 Trace View：官方 `kj.an` + `i8` 布局移植——泳道下方事件标签条、旋转 90° 文字、4+30 px slot、虚线事件连接、S 形引线、垂直时间带、顶部刻度尺、右侧 168 px Dynamic actor 图例字段（色块/名称/优先级/显隐勾选，右键 Show All / Show None / Show Only <actor>，Background 无图例且名字画进泳道）、Dynamic 顶部旋转 Actor Names 名带（每 actor 首个可见实例一个旋转名字框 + 引线/圆点，重叠框沿 X 展开；Show Actor Names 关闭时隐藏）、底部时间轴（文字标签保留）、标签/泳道选中联动；窗口过矮时标签条折叠为热点条。
- Actors 菜单显隐；隐藏 actor 完全移除泳道，时间带背景保留，不出现收窄列。
- Filter 面板按官方 4.12 事件类别接线（User / Scheduling / Notice / Service；Raw 事件当前模型不产生，故不显示）：Actor 与 Event Types 勾选实时作用于 Trace View 标签和 Event Log；Actor 列表使用官方对象层级的第一步——Tasks / ISRs 两个组（按优先级排序的 actor 子节点），组勾选批量切换子项，子项变化回写组勾选，顶部 Search 过滤 actor 并隐藏空组（组复选框为二态近似：勾选表示至少一个子项可见，点击切换全部子项；官方三态复选框/Queues/Mutexes 等对象组未实现）。Context switch 行归 Scheduling，Call/Block/Return/Timeout/Delay 归 Service；Search 不改变勾选状态，All/None 一键启用/禁用全部 actor 与事件类别，Save/Load 将 HiddenActors/HiddenCategories 写入/读入 JSON（默认目录 `%APPDATA%\ZTraceStudio\Filters`，官方格式未知，属已记录简化）；隐藏 actor 与类别状态在实时刷新后保持，Event Log 过滤后保持滚动位置。
- Event Log ↔ Trace View 联动：点击日志行选中事件并按官方 5% 边距规则保持缩放居中；View 菜单新增 Sync on Click、Set View Area to Current、Get View Area from Current（官方位于 Event Log 自身菜单，属位置简化）；Sync off 时双击行激活；画布事件选中回写并滚动日志行（SourceId 关联，过滤掉的行不改动选择）；context-switch 行使用官方 “Context switch on CPU n to X” 文本与 to-actor 归属，点击选中切换入 actor 的片段；日志选择跨过滤与实时刷新保持。
- Event Log 高级过滤：Advanced 按钮打开无模式 “Event Log Filter” 窗口——Include/Exclude 每行一条正则（IgnoreCase，匹配 actor + 事件文本）、Exclude Events Before/After Timestamp（m:ss.fff.uuu 或秒）、Sources 复选树（Context switches / User events / Service / Info / notice + actors）；头部 User Events / Service / Info Events 快捷按钮切换对应类别并与高级过滤状态双向同步（窄面板自动隐藏）；Apply 即时过滤，Clear 重置，非法正则/时间在状态栏报错并保留旧过滤；Save.../Load... 将当前 Include/Exclude/时间/来源勾选写入或读入 JSON（默认目录 `%APPDATA%\ZTraceStudio\Filters`，官方格式未知，属已记录简化），Load 立即 Apply，非法文件报错且不改当前状态；顶层 Events 菜单提供 Advanced Filter... 与 Export Event Log...（官方位置；File > Export Event Log 保留兼容）。与快速文本过滤、类型下拉、共享 Filter 面板为 AND 关系，状态跨实时刷新保持。
- Event Log 列/导出/标记：CPU 列（`LogRow.Cpu`，事件取 `TraceLogEntry.Cpu = record.Core`，context-switch 取 `ContextSwitchRow.Cpu`）、View > Event Log 子菜单 Show Timestamps / Show Actor / Show CPU / Show Start and End / Show Event Type Marker / Show Actor Marker；Trace Start/End 为合成边界行（文本 `=== Trace Start ===` / `=== Trace End ===`，默认显示，绕过快速/高级过滤，点击定位该时间）；Event Text 左侧 6×10 色条按事件类型着色（沿用画布 EventKind 近似色），Actor 列隐藏且关闭事件类型标记时改用 actor 颜色；File > Export Event Log 导出当前过滤后的可见行，CSV 对全部字段做引号转义、Text 为 TAB 分隔，并遵守列显隐。
- 文件工作流：File > New Window（Ctrl+N）打开独立 MainForm，各窗口独立 trace/文档面板（时间格式与持久化布局为进程级，已记录简化）；File > Session Description... 编辑当前 trace 描述（按 SourcePath 或 live 名存 `%APPDATA%\ZTraceStudio\session-descriptions.json`），Trace Overview 节点与 Statistics Report 摘要同步；File > Recent Traces 保存最近 10 条（最近打开置顶、缺失文件提示并从列表移除、Clear Recent Traces）；拖放 `.psf/.psfs/.bin` 到窗口任意非文本面板打开；File > Export Trace View Image... 将当前 Trace View 客户区渲染为 PNG。
- Tools > Export Actor Data...：官方对话框（actor 多选列表、Name filter Starts with/Contains、Select all in view / Invert selection / Clear、TAB/SPACE 列、Include Statistics Summary）；输出每 actor 的 `Task/Interrupt <name>`、Instance/Fragment count、Execution/Response/Periodicity/Separation/Fragmentation 统计，以及 `Start time / Execution time / Response time / Fragments` 实例行；时间使用当前 Time Format/Offset。
- Statistics Report：Tools > Statistics Report... 打开无模式 HTML Report Viewer（WebBrowser）——Trace Summary（source/platform/PSF/word/start/end/duration/records/events/labels/actors/instances/switches/warnings/bookmarks/frequency/tick）、Actor Statistics（Type/Prio/Instances/Fragments/Execution total·avg·max/Response avg·max/Fragmentation/Period/Separation/CPU/Stack/Min free）、Recorder Warnings、Bookmarks；Save... 导出 UTF-8 HTML，Refresh 重新生成，Print... 调用 WebBrowser 打印对话框；时间使用当前 Time Format/Offset；官方 Report Viewer 的精确布局/PDF 未对齐，属内部近似。
- Quick Finder：工具栏 Find、顶层 Find 菜单与 Ctrl+F 打开官方 `lp` 浮动搜索条（无边框、TopMost、宽 80% 钳在 300–1000 px、视图顶边下方 20 px、高 56 px）——`Found N matches` / `(showing M)` 计数、`?` 帮助、`D` 分离到完整 Finder、push-pin 固定、`X` 关闭；查询框为无边框 TextBox + `[...]` 下拉标记（官方 `lq` 近似）。输入 450 ms 防抖调用 `TraceSearchEngine`，命中以下拉 Time/Text/Description 列表显示（首列 18 px 图标位留空），Up/Down/PageUp/PageDown/Home/End 选择，Enter/Tab/双击跳转，F3/Shift+F3 循环，Esc/X 关闭；选择命中项时按官方 `lp.d()` 在浮动条右上角显示 5 秒 `Type` 标题 + `Describe` 详情 tooltip（输入/刷新/关闭时隐藏）；pin 勾选时失焦保持并写入 settings.json 的 `FinderPinnedByDefault`，未勾选失焦关闭并清空查询；`D` 把当前查询交给完整 Finder，`?` 打开只读 “Quick Finder Cheat Sheet” 文本窗体。生成式帮助页未实现；结果图标列为自绘近似（调用/阻塞/返回/超时/用户/通知/错误色块、实例菱形、时间钟、区间条、帮助页、上下文切换箭头）；完整 Finder 的 view/help 搜索已通过内置帮助目录实现，虚拟结果列表已实现。
- Finder（完整窗口）：从 Views > Finder / View > Tool Windows > Show Finder 打开浮动 Finder 窗口（官方 Finder 默认浮动，已按截图近似复刻 query / Start Search from Trace Start|active View / Text·Type·Description 列表 / Quick Help / Found N matches）。搜索全事件流、actor 实例、context switch 和内置帮助；支持 `event` / `actor` / `instance` / `time` / `help` / `helpall` / `view` 前缀（`help <keywords>` 在标题+正文中匹配任一关键词，空关键词列出全部；`helpall` 列出全部；`view` 仅匹配视图帮助主题），单时间戳与区间（`time a b`、`time a to b`、`time between a and b`，接受 m:ss.fff.uuu、ss.fff.uuu、秒及 us/ms/s/ticks 后缀，`time 1 ms` 的“数字 空格 单位”也按单时间戳处理）；TQL where 子句支持 `event`/`instance` 查询后的 `where <field> <op> <value>`（字段 time/start/end/execution/response/fragments/separation/period/index/priority/cpu/actor/text/kind；运算符 = != < <= > >=、contains、starts with、ends with、between ... and ...；and/or/括号；时间字段单位相对当前 Time Offset 解析，实例字段仅对 instance 查询有效，作用域错误在状态栏提示）；F3 / Shift+F3 / Enter 循环结果，Ctrl+G 打开官方 Goto Timestamp 小窗，结果与 Trace View / Event Log 双向联动；Quick Help 显示选中事件或实例及 actor min/avg/max 指标。结果列表为 `VirtualMode` 虚拟列表（列出全部命中，不再截断 5000 条；demo `event where cpu = 0` 为 197,204 行，检索约 370 ms），搜索完成后选中首条，窗口在搜索已执行后才显示时于 `OnShown` 补上选中。帮助结果类型为 `(help page)` / `(view help)`，Quick Help 显示主题正文，激活打开只读 `HelpViewerForm`（窗口标题 `Help - <topic>`）；内置目录含 20 个主题（Finder 语法、Quick Finder、Bookmarks、Time Format、Measure、Layouts 与 14 个视图），官方生成的帮助页内容与精确 Quick Help 布局未复制/未对齐。菜单/工具栏的 F3/Shift+F3 优先作用于已打开的 Quick Finder，完整 Finder 可见时仍由完整 Finder 处理。
- Object List：Views 菜单打开的官方内核对象列表（默认浮动，persist `ObjectList`，初始 640×420）——列 Type / Name / Handle / Priority / Stack，来自 PSF object table；Type 由 Zephyr 事件表首个非 virtual 参数的 class 推断（Thread/ISR/Mutex/Semaphore/MessageQueue 及其他对象类型，缺失时回退 Unknown），demo 16 个对象为 9 Thread + 1 ISR + 6 Mutex（Fork 0–5）；名称/优先级/栈来自 entry、THREAD_INIT 与事件状态。官方按对象类型动态生成属性列，当前为固定五列表格（已记录简化）；对象事件历史见独立 Object History 视图，利用率仍未实现。live 每次刷新重建对象列表。
- Object History：Views 菜单打开的独立 Dock 视图（默认浮动，persist `ObjectHistory`）——顶部 Object 下拉列出 PSF 对象（`Type: Name (N)`），列表显示 Timestamp / Event；数据来自 projector 为每个内核对象记录的服务事件历史（mutex/semaphore/queue/heap 等首个对象 handle 参数的事件文本，单对象上限 5000 条）以及 thread `priority_set`/PriorityChange 的 `priority -> N` 记录。双击行或 Enter 跳转该时间并设置零长选择；时间列随 Time Format/Offset 刷新。官方 Object History 的状态/利用率图表未实现，本视图是事件历史子集（对象活动的时间分布由独立 Object Utilization 视图近似）。
- Blocking Time Graph：Views 菜单 / 画布对象右键打开的 Dock 视图（persist `BlockingTimeGraph`），复用 Actor Instance Graphs 引擎并把指标固定为 Interference（Response−Execution）；工具栏 Zoom In/Out、范围、Sync、View（Fit Full Trace / Sync with Trace View），图例可切换 actor，点击散点选中实例，`SetActor` 可聚焦指定 actor。官方按阻塞区间时间线绘制，当前为散点近似，属已记录简化。
- Service Call Intensity：Views 菜单打开的 Dock 视图（persist `ServiceCallIntensity`）——把 Trace View 可见范围（或 Fit 整条 trace）分成 20/50/100/200 片，统计每片中 Call/Block/Return/Timeout/Error 事件数量并画柱状图；工具栏范围文本、Sync（默认关，Fit 自动关闭）、Slices、View（Fit Full Trace / Sync with Trace View）；时间轴随 Time Format/Offset 刷新。官方按对象/actor 的密度视图绘制，当前为全局计数直方图，属已记录近似。
- Service Call Block Time：同引擎的第二个 Dock 视图（persist `ServiceCallBlockTime`，标题 `Service Call Block Time`），把每片内实例的阻塞时间（max(0, Response−Execution)）求和并以 µs 柱状图显示；`TotalSeconds` 汇总、Sync/Fit/Slices/时间格式与 Intensity 共享。官方按服务调用阻塞区间绘制，当前为按实例起点的切片近似。
- Object Utilization：Views 菜单打开的 Dock 视图（persist `ObjectUtilization`）——顶部 Object 下拉列出全部 PSF 对象（`Type: Name (N)`，默认选第一个有事件历史的对象），Slices 20/50/100/200；把整条 trace 按时间切片，统计所选对象 `TraceObject.History` 中每片事件数并画柱状图，标题显示对象类型/名称/历史总数；面板 `EventCount` 为各片合计（应等于钳入 trace 范围的历史条数），随 Time Format/Offset 重绘时间轴。官方按对象状态/利用率绘制，当前为事件活动计数近似；Communication Flow 与对象状态机仍未实现。
- User Events (custom)：Views 菜单打开的官方自定义用户事件日志（默认浮动，persist `UserEventLog`）——只列出 `TraceLogEntry.Kind=UserEvent`（demo 0 条）；按官方 `cv` 近似：SystemFonts.DefaultFont、文本 x=15、行高 font.Height+1、选中行红字/悬停蓝字、右侧 20 px 逐行 VScrollBar；File > Export.../Export All... 导出过滤后/全部行为 TXT（默认 `<trace>_UserEvents.txt`）；Format > Timestamp（默认开）/Actor Name（默认关）/Tab Separated（默认关），分隔符为两个空格或 TAB；右侧 Filter 组含文本、Regex、Case Insensitive（非法 regex 显示全部；匹配事件正文）。单击行选中并同步 SourceId 对应事件到 Trace View，Trace View 选中用户事件时反向高亮并滚动该行；实时刷新按 SourceId 保持选择；三项格式写入 settings.json。官方逐像素 PictureBox 绘制已改为同布局的自绘 Control，属已记录近似。
- Bookmarks：顶层 Bookmarks 菜单 / Ctrl+B / 画布右键 Time > Add Bookmark；官方风格 Add Bookmark 名称+注释窗口；位置取 playhead、选中事件、区间起点或窗口中心。Bookmark Organizer 为无模式窗口（列表、Name/Timestamp/Comment、Remove/Close，编辑即时生效，选中条目跳转并选中该 bookmark），画布竖向/横向绘制绿色虚线 + 旗标。点击旗标选中 bookmark（Canvas Selection，蓝色 4 环辉光；Selection Details 显示官方 `Bookmark: name` / Time / Comment 树，Time 节点双击跳转），右键命中旗标时 Time 菜单追加 `Remove Bookmark <name>` 并清除选择。Bookmarks 菜单提供 Export/Import Bookmarks...，支持两种格式：自有 JSON wrapper（`format`/`version`/`timeBase: trace-seconds`，保存绝对 trace 秒）与官方 Tracealyzer `fmt-abs` XML（`<Bookmarks mode="fmt-abs"><Bookmark><Timestamp>m:ss.fff.uuu</Timestamp><Name/><Comment/></Bookmark>...`，按扩展名 .bmkxml/.xml 选择）；导入按当前 trace 钳位、跳过完全重复项、非法文件/非 fmt-abs 模式报错且不改动现有 bookmarks（官方二进制 .bmk 未支持，属已记录简化）。按 trace 全路径保存到 `%APPDATA%\ZTraceStudio\bookmarks.json`（官方为内部目录、随 trace 保存，已记录简化）；live 会话仅内存保存。
- Selection Details 按官方结构重写：实例模型（ready/activation 起点、阻塞/InstanceEnd 终点、fragment 分组）、Previous/Next 实例导航、Instance n/total、Executing on、Starts/Finish、Previous/Next Start + Separation/Period、Execution/Response/Fragmentation min/avg/max、CPU Usage、Priority、不完整实例斜体提示、带标签节点双击跳转时间；事件选择显示简化事件树；多选（>1）时按选择顺序生成多个顶层根节点（head 展开、其余折叠，标题 `Selection Details - N objects`；事件根显示 Actor/Time/Type，实例根显示 Instance/Starts/Finishes/Execution/Response/Fragmentation，bookmark 根显示 Time/Comment）；实例/片段选择（非事件）额外追加折叠的 `Priority Changes: N`（最多 50 条 `Clock: priority` 子节点，Tag 为该时间，双击跳转；Actor Overview 的 Instance Details 同时保留同名节点）；实时刷新按 actor 名 + SourceId/片段时间恢复全部选择；时间区间选择显示顶层 Selected Interval / Selected Time 节点（Start/End/Duration，双击跳转），可与单对象/多对象选择同时显示，清除区间后保留对象树。Triggered by/Triggers、Extended Information、底部动作按钮未实现（需要激活/对象状态数据）。
- Performed Events：Views 菜单打开的官方独立视图（DockRight，persist `PerformedEvents`）——工具栏 Previous / Clone（禁用，单实例实现）/ Next + “Filter events by text” cue banner；Timestamp / Event 两列列出当前选中 actor 的全部 `TraceLogEntry`（按时间排序），底部 `Showing N event(s)`，文本过滤忽略大小写；Previous/Next 选择并激活事件，双击/Enter 激活，事件通过 SourceId 同步到 Trace View（找不到画布标签时按时间跳转）；随 Trace View 选择切换 actor，随 Time Format/Offset 刷新时间列。
- Actor Overview（原 Actor Information 停靠页）按官方内容重写：actor 选择器（12 px 色块 + 名字）、实例表（Start Time / End Time / Execution Time / Response Time / Fragmentation，25 px 行高）、Instance Details 树（官方指标顺序、min/avg/max、CPU Usage、Priority、Priority Changes 历史（最多 50 条，节点 Tag 为时间可点击跳转）、点击时间/实例节点导航）、Performed Events（官方 cue banner“Filter events by text”、Previous / Clone（禁用）/ Next 工具栏、Timestamp/Event 两列、Showing N (of M) event(s)、双击/Enter 导航、Previous/Next 选中并激活且端点钳位；筛选或 actor/实例变化时清除旧选择）；因停靠面板宽度布局改为纵向堆叠（工具栏与过滤框各占一行，官方宽浮动窗把过滤框放在工具栏内，已记录为简化）；栈使用不在该面板显示，由独立 Stack Usage 视图使用 `TraceActor.StackSize` / `MinUnusedStack` / `StackSamples`。
- Stack Usage - Unused Stack：独立 Dock 视图（Views 菜单）；0x0EA 未用栈采样写入 `TraceActor.StackSamples`（每 actor 上限 10000，超限丢最旧 2500），按 actor 颜色画 step line + 4 px 采样点，Y 轴为 unused stack（0 到 max(StackSize)+10% 取整），X 轴时间网格，右侧 actor 统计表（Actor / Stack / Free / Used；Free=MinUnusedStack，Used=StackSize-Free，宽度随面板收窄）；工具栏 Sync 默认开，跟随 Trace View 可见时间窗，关闭时显示整条 trace。tooltip（actor/时间/unused）与点击采样点选中 actor（调用 `viewer.SelectActorAt` 联动 Trace View/Selection Details）已实现；未实现官方 zoom/preset/View 菜单。
- Hide Inactive Actors 官方三态：View > Empty Columns 的 Always/Never/Auto（官方顺序），TraceViewerBox 右键 Hide Empty Actor Columns 子菜单同源；active 判定为“可见时间窗内有实例交集”（实例覆盖激活到结束，含阻塞区间）；Auto 仅在内容放不下时隐藏（竖向按宽度、横向按高度的近似阈值），Flat 不生效；隐藏仅影响画布泳道，不改 `actor.Visible`/Filter/日志/CPU Load；全部隐藏时仍保留表头、整宽时间带与状态栏。
- CPU Load Graphs 按官方重写：Sync 拆分按钮（主区域切换同步，按官方高亮表示勾选；下拉含 Sync with Trace View 与 Reset all views to default View Port）/ Resolution（Very Low 10 … Single 1，默认 Medium 50）/ CPU 0 工具栏，Reset 会把 Trace View、CPU、Stack、Actor Instance Graphs 全部恢复到整条 trace 并更新状态栏；切片基于 Trace View 可见范围并按 1/2/5 对齐，idle 按官方名称正则排除，Y 轴自动取峰值（Per Channel 按单通道峰值）；堆叠柱、Polygon（堆叠面积）、Polygon (Per Channel)（半透明通道叠加 + 轮廓）、tooltip（时间范围 + `Usage in slice: N us (P:x.xx %)`）、点击选中（Selection Details 显示 Interval / Usage in slice）、双击缩放到切片 ±10%、Ctrl+滚轮锚点缩放、普通滚轮平移、左键空白拖拽选择时间区间并同步 Trace View（>3 px；单击空白清除）、灰色 Trace View 视口矩形、右键 Draw Intervals / Display Mode / Configure Y-Axis（Auto 或手动 Max %）/ Resolution / Data Source。当前单核，`All CPUs` 未实现。
- Actor Instance Graphs：Views 菜单打开的 Dock 文档（可随 Layouts 保存）；默认主 actor 取实例数最多的非 idle 线程，标题显示 `Actor Instance Graphs - <name>`，右侧图例列出全部 actor 且默认只勾选主 actor，点击复选框可叠加/隐藏。属性下拉为 Execution Time / Response Time / Interference / Fragmentation / Separation / Period（Interference=Response-Execution；Separation/Period 跳过每个 actor 的首实例）；X 轴使用当前 Time Format/Offset，时间属性按 µs、Fragmentation 按次数绘制散点；Y 轴 0 到 1/2/5 取整峰值。Sync 默认关，开启后跟随 Trace View；工具栏支持 Zoom In/Out、范围文本、View（Fit Full Trace / Sync with Trace View）；点选散点联动 Trace View 选中实例，悬停显示 actor/起止/指标/Execution/Response/Fragmentation，不等长实例标注 incomplete。
- Trace Warnings：Views 菜单 Dock 视图（可随 Layouts 保存）；DataGridView 列 Timestamp / CPU / Message / Offset；counter gap 以结构化 `TraceWarning`（时间、core、offset、文本）保留最多 1000 条，状态栏与视图计数同源；双击行或 Enter 跳转该时间并设置零长选择；demo 0 warnings，Application Warnings 仍无数据源。
- Trace Overview：Views 菜单打开的浮动窗口（TraceOverviewForm）；左侧树 File / Session Description / Platform / Trace Length / Timestamp Frequency / Events / Capabilities / Extended Details（PSF Header：Platform、PSF format version、word width、Object/Symbol Table）/ Warnings from Recorder / Missing Data Sources / Bookmarks / Imported Logs / Timeline；右侧 Time/Details 列表随节点显示 Timeline（Trace Start/End）、全部 warnings、bookmarks 或 Session Description 文本；Selection 菜单支持 Selection Mode 复选框与 Copy Selected/All Nodes；双击时间行跳转；随 live/trace/bookmark/time-format/session-description 刷新并保留当前节点。DemoTrace 新增 SourcePath/PlatformVersion/PsfVersion/WordWidth/RecordCount/SymbolCount/ObjectCount/TimestampFrequency。
- 时间区间选择 + Measure：左键空白拖拽选择区间（>3 px；端点钳到可见窗口；清空对象选择），双击空白设置零长 timestamp/playhead；区间带（ARGB 128,128,128,255）+ 括号 + 时长/端点时间（竖向精确、横向文字方向为近似）；View > Measure 与工具栏 Measure 打开官方 “Set Selected Interval” 模型窗口（Selection / Used Value / Interval Start/End + Use / Length / OK/Apply/Cancel；Ready Time 禁用；Clock 解析、无效 Salmon；Start/End 编辑按官方 250 ms 防抖，Apply/OK 前刷新未决编辑，Salmon 时阻止应用）；Apply 仅平移/缩小到包含区间（len/20 padding，不放大）；左键平移改为中键（状态栏提示更新）。Shift+点击测量与区间右键 Measure.../Clear Selected Interval 已实现；剩余 Ready Time。
- 多选与画布右键菜单：Ctrl+点击追加选择（头为当前，Blue 4 环；其余 Coral 4 环 + DarkCyan 3 px tick），空白点击/Esc 清除；右键不改画布选择（动态图例/名字列右键查找下一实例，属官方例外），菜单含 Zoom（In/Out/Show Full Trace）、Time（Scroll All Views to Timestamp / Set as Relative Time Zero / Add Bookmark / 命中旗标时的 Remove Bookmark）、当前 actor 对象子菜单（Instance Details/Actor Overview/Object Statistics 禁用；Object History 与 Blocking Time Graph 已接入）、Hide Empty Actor Columns；缩小后汇总追加 “(M in selection)”；View > Clear Selection。实时刷新按 actor 名/SourceId/片段时间恢复完整多选（保持头选择顺序；事件 Text 作为 SourceId 缺失时的回退，bookmark 按名称+时间匹配）；未实现：对象视图、Finder 按多选过滤。
- Views/Layout：View > Tool Windows（Show Selection Details / Show Filter / Show Actor Overview / Show Finder）；顶层 Views 菜单（Trace View, Vertical / Horizontal、CPU Load Graphs、Stack Usage、Actor Instance Graphs、Blocking Time Graph、Service Call Intensity、Service Call Block Time、Object Utilization、Event Log、Trace Warnings、User Events (custom)、Object List、Object History、Trace Overview、Finder、Selection Details / Filter / Actor Overview / Performed Events / Docked Legend）；顶层 Events 菜单（Advanced Filter...、Export Event Log...）；顶层 Find 菜单（Find… Ctrl+F、Find Next F3、Find Previous Shift+F3、Go to Timestamp… Ctrl+G）；顶层 Window 菜单（New Window、Close Window Ctrl+Shift+W、打开窗口动态列表/激活）；Layout 菜单（Reset to Default Layout、Save Remembered Now、Load Remembered Now、Remember Layout 默认开、Clear Default Layout、Lock Layout、Layouts 动态列表、Save New Layout…、Manage Layout…）；View > View Presets 子菜单（Save Current View… 用名称+当前 ViewRange，并保存 Vertical/Gantt-Flat/Time Format/Time Offset；Manage Presets… 无模式列表/Remove、预设动态列表按名称排序；存 `%APPDATA%\ZTraceStudio\view-presets.json`，应用时先恢复视图状态再 SetView，并按当前 trace 钳位；旧 JSON 缺省字段只恢复区间；同名忽略大小写替换，跨 trace 的绝对时间属已记录简化）；面板改为可关闭（HideOnClose）并从菜单重开；布局存 `%APPDATA%\ZTraceStudio\settings.json` + `Layouts\*.layout.xml`（DockPanelSuite SaveAsXml，官方为 .layout ZIP，已记录简化），启动按 Remember 恢复 autosave，关闭保存 autosave/窗口位置。Manage Layout 为无模式窗口：新建、重命名、移除、设默认（列表显示 Default 列）；默认布局在无 autosave 时于启动与 Reset to Default Layout 应用。DockPanelSuite 只允许对空 DockPanel 调用 LoadFromXml，布局加载/恢复统一换入新 DockPanel 并重新挂载现有 DockContent，旧面板销毁；未出现在布局中的面板保持 detached，可从 Views 菜单重新打开（已修复此前 Remember/命名布局实际加载失败的问题）。Actor Overview 为内部扩展（官方无该标题），CPU/Event Log 停靠位置与官方默认不同。未实现：随安装命名布局、官方 .layout ZIP、多文档标签/并排比较。
- 显示设置：View > Display Size（Minimum/Small/Medium/Large；官方条厚 3/7/17/25，gap 2/2/4/4，Medium 保持已记录的 24 px 泳道间距）、Display Mode（Gantt/Compact；单 actor 字段 Compact 等同 Gantt 并抑制 hotspots，Merged 禁用）、Event Hotspots（Ctrl+D，默认开，官方不透明灰阶）、Small Fragment Markers（Ctrl+L，默认关，≤3 px 片段画官方三笔十字标记，Minimum 尺寸抑制）、Instance Lines（默认关，每个 actor 实例起点画淡虚线，竖向为水平线/横向为垂直线）。画布右键新增官方 View 子菜单（Application.decompiled.cs:485707+）：Display Size、Display Mode、Show Actor Names（默认开；关闭时竖向/横向/Background 的 actor 名与 prio 隐藏）、Show Dynamic Legend、Show Events（默认开；关闭时标签、缩放汇总与标签命中全部隐藏）、Show Bookmarks（默认开）、Show Event Hotspots、Small Fragment Markers、Instance Lines、Hide Empty Actor Columns（Auto/Never/Always），以及 Add Field.../Setup Fields...（打开字段设置）与禁用的 Vertical Looping View/Write Fields to Log...；Show Bookmarks 关闭时旗标、虚线与命中测试全部隐藏。上述显示设置与竖向/横向、Gantt/Flat、Hide Inactive 模式、Navigation Bar 显隐、Event Log 列显隐/Sync on Click 均写入 `settings.json`，重启恢复。
- 时间显示：View > Time Format（Trace Time / Native Ticks / Event Index；Wall Clock 仍禁用）和 View > Time Offset（Relative Earliest Event 默认 / Relative Last Event / Absolute）；画布右键 Time > Set as Relative Time Zero 设置自定义 Offset。格式统一作用于画布轴、Event Log、CPU/Stack、Selection/Actor Overview、Bookmark Organizer、Finder/Measure/Goto Timestamp 及过滤时间解析；Native Ticks 输出整数 tick，Relative Last Event 把最后事件显示为 1 tick，自定义 zero 后更早事件显示负时钟。Event Index 使用 projector 为每条记录保存的 `TraceRecordStamp`（时间 + 0-based 记录序号）：显示“不晚于该时间的最后一条记录”的序号（同一时间取第一条；trace 末尾取最后一条；起点为 0），解析整数序号回到对应记录时间，忽略 Time Offset；选择 Event Index 时 Time Offset 菜单项禁用，切回其他格式恢复；无 stamps 的合成 trace 回退 Trace Time；live 每次全量重投影后索引以当前保留缓冲为准（裁剪后序号重新从 0 开始）。
- Dynamic / Background Legend：View > Show Dynamic Legend、工具栏 Legend 按钮和 L 键共用 `TraceViewerBox.ShowDynamicLegend`，默认 Dynamic。竖向 Dynamic 保留 132 px 顶部图例（旋转 actor 名、色块、显隐勾选），Background 隐藏表头、把半透明旋转 actor/state 名和 3 px actor 色条画进泳道背景；横向 Dynamic 使用右侧 168 px actor 图例字段（与时间绘图区间隔 40 px）：列出全部 actor 的色块/名称/优先级/显隐复选框，隐藏 actor 仍保留未勾选条目以便恢复；勾选切换经 `SetActorVisible` 同步 Actors/Filter/Docked Legend，选中 actor 行 LightYellow；时间绘图区从 x=0 开始，窗口过窄放不下图例时自动只保留绘图区。Dynamic 且 Show Actor Names 开时，泳道上方绘制 Actor Names 名带（高度 `min(maxNameWidth+76, max(60, H/5))`，每 actor 首个可见实例一个旋转名字框，重叠框沿 X 展开到右侧、引线圆点仍落在实例时间；实现比官方“每个实例都画”稀疏，属已记录近似）；顶部同时画官方刻度尺，底部时间轴保留文字标签。Background 不绘制图例字段、时间绘图区占满宽度，并把名字和 prio 半透明画在泳道左侧；“CPU 0” 标签固定在 x=190 避免与标题重叠。Background 下泳道左侧名字区域仍可点击；动态图例（竖向顶部或横向右侧）/名字列左键选择该 actor 的上一个实例、右键选择下一个实例（无当前实例时以可见窗口中心或 playhead 为参考，到端点时钳到首/末实例）。Docked Legend 面板（Views 菜单）用 DataGridView 列出 actor 色块/名称/优先级/显隐复选框；切换经 `viewer.SetActorVisible` 与画布图例、Actors 菜单、Filter 面板同步；Actor 集合不变时原位更新复选框以保留选中行，随 Layouts 保存（persist string `DockedLegend`），默认不显示。面板右键提供 Move Up / Move Down / Change Color...：重排直接改 `TraceActor` 列表顺序并同步画布/CPU/Stack/Actor Overview（会话级），颜色编辑写入 settings.json 的 `ActorColors`（按 actor 名 ARGB），`ApplyTrace` 时覆盖 projector 默认色。Actors 工具栏下拉新增 Select Actors（官方 SelectCoresAndActorsDialog 的单核折叠形式：标题 `Select Actors`、Cores 面板隐藏、Actors 组按优先级排序列出复选列表；OK 把选中集合应用到所有 actor 的 Visible，并同步画布/Filter/Docked Legend/Actors 菜单计数与状态栏；官方自绘复选框改为标准 CheckedListBox，属已记录近似）。
- Fields / Setup Fields：View > Add Field... / Setup Fields... 与画布右键 View 子菜单打开内部 Field Setup 对话框（字段列表、名称编辑、Add/Remove/Up/Down、actor 复选分配，每个 actor 仅属于一个字段）；配置保存到 settings.json 的 `Fields`（字段名 + actor 名列表），`ApplyTrace`/`UpdateTrace` 后按名称映射到 Trace View。未配置时为单字段按优先级排序；配置后 Trace View 按字段顺序排列 actor，未分配 actor 自动追加到 “Unassigned” 字段，保证所有线程仍显示。横向右侧图例按字段绘制分组标题，横向/纵向在字段边界绘制分隔线；竖向 Dynamic 图例增加 16 px 字段名称行（按组列宽裁剪），Background 仍只显示分隔线。已记录简化：无字段类型（Actor Names/Metrics/Async Event/External Data）、无 per-field Display Size/Display Mode/标记、无字段内 actor 排序，Write Fields to Log 仍禁用。
- 缩放/导航：窗口模型按官方 nb.e（最小 10 tick、两侧 20% 边距、最大 5/3 trace span）；Zoom In/Out 为 x2 并保持锚点；鼠标 XButton/Ctrl+滚轮、画布右键 Zoom、工具栏与 MainForm Zoom 使用 350 ms cubic ease-out 动画（16 ms 帧、22 帧，重绘阻塞时按帧推进；公开 `ZoomIn()/ZoomOut()` 与键盘保持即时以兼容探针/脚本）；Ctrl+滚轮 x2 按光标锚点、普通滚轮 7.5% 平移；中键拖拽平移、中键双击居中、XButton1/2 缩放、右侧时间 VScrollBar（16 px，毫秒值映射视图起点，LargeChange=可见窗口，Fit/全览隐藏，横向隐藏）、横向底部时间 HScrollBar（同样毫秒映射，横向视图显示，Fit/全览隐藏）；Add/Subtract、PageUp/PageDown、Home/End、Esc、方向键（竖向 Up/Down 选上/下一可见事件、Left/Right 缩放；横向按官方 90° 旋转映射）；时间轴标签用官方 26 档 tick 阶梯（按 2–20 标签选取）；Zoom Preset 为可编辑下拉，官方默认 tick 数（100 / 1.000 / …）并支持 “100 us” / “10 s” 输入；用户按 Enter 确认的预设写入 settings.json 的 ZoomPresets（最多 20 条，内置 5 档不重复保存），重启后加载；Fit/Follow、竖/横切换、Gantt/Flat 切换（Flat 仍是简化实现）；playhead 当前时间光标（点击/选中更新，官方 ARGB 带 + 时钟标签）与可见窗口起止标签（Esc 清除）。demo tick=30.5 µs（32.768 kHz），10 tick 下限=305 µs，官方 100 tick 预设≈3.05 ms；100 µs 窗口低于下限会被钳到 305 µs。
- Navigation Bar：Trace View 文档底部 52 px 缩略时间条，每 actor 一行 fragment 色线（隐藏 actor 半透明）、蓝半透明视口矩形；点击/拖动将视图中心移到对应时间；View > Navigation Bar 开关，settings.json 的 `ShowNavigationBar` 默认开；官方精确布局未对齐，属内部近似。
- 标签点击/悬停、片段/actor 选择、Selection Details 与状态栏联动；`--horizontal` 已实机截图验证。

### 数据层

- PSF flat v10–v14 reader（大小端、32/64 位字宽路径、entry table、timestamp block、事件记录）。
- 64-bit fixture：合成 `psf64_min.psf`（v14、options 0x8、wordWidth 8、句柄 `0x1_0000_0000`/`0x2_0000_0000`、2 actors、13 records）reader+projector 通过；main stack 1024、0–0.25 s、3 fragments、3 switches。
- Timestamp converter 支持官方 type 1–6：free-running 32 位递增/递减、OS timer 递增/递减（24 位硬件计数 + 8 位 OS tick 复合值、period 回绕）、custom periodic 递增/递减；OS timer 缺 frequency 时回退 `period × osTickHz`，`DemoTrace.TickSeconds` 改用有效频率。合成数据回归 type 1–6 全部通过，demo type 1 时间戳/记录数不变。mid-stream `TimestampConfig`（0x002）仍未应用（当前 TraceRecorder 无 emitter，也无 fixture）。
- User-event printf：`UserEventPrintf` 解析 flags/宽度/精度/长度，支持 `%d/i/u/o/x/X/c/s/p/f/F/e/E/g/G/%%`；`%s` 解析对象表、`%p` 按字宽、`%f` 按 float32；未知格式保留原文并继续；`PsfEventFormatter.FormatUserEvent` 已接入。
- 官方 `demo_zephyr.psf`：196,812 条记录、10 actors、2,851 labels、1,648 context switches、0 warnings。
- `.psfs` snapshot reader：START/END marker 扫描（容忍前后缀/多候选）、`TraceRingBuffer_t`、`MultiCoreBuffer`、每核 `TraceEventBuffer_t`、wrapped/slack/`head==uiSize`、timestamp wrap 修正、精确消费校验；64 位与多核目前明确拒绝。
- 官方 fixture `demo_zephyr.psfs`：261 records、3 actors、159 labels、201 log rows、60 switches、0.80000025 s、0 warnings；markers 0x4/0x1ADC、head 0x8C0/tail 0x8D8/retained 0xFAC。
- PsfTraceLoader 自动区分 `.psf` / `.psfs` / 原始 RAM dump；Open/Save 过滤器支持 `*.psf;*.psfs;*.bin`。
- Event Log 使用完整事件流（与画布标签预算解耦）：demo 195,556 事件 + 1,648 context + 2 Start/End = 197,206 行；DataGridView 虚拟模式；实时模式自动跟随尾部；上下文切换行与 Trace Start/End 单独合成。
- 画布标签预算 20k（文件加载保留最初 20k；实时保留最新 30k），实时 Event Log 预算 100k（保留最新）。
- 实时 actor 元数据缓存：`PsfLoadOptions.ActorCache` 保存 handle→name/kind/priority/stack；缓冲裁剪后 `PsfDemoTraceProjector.SeedActorCache` 先回填 object table，再建 actor，保证所有 actor 仍在模型中（名称/优先级/栈不丢）；新 PSF 会话头出现时清空缓存，并用 session generation 丢弃旧会话的并发解析结果。
- File > Save Trace As：原样写回已加载 PSF；实时断开后仍可保存最后一帧。
- 实时录制：工具栏 Record / Trace 菜单把当前会话缓冲与后续 RTT 数据写入 `.psf`；新会话 header/写失败/断线时自动停止。
- 实时 RTT：stop/start 8 字节命令握手（`01 01 00 00 00 00 FD FF` / 停止 `01 00 00 00 00 00 FE FF`）；OpenOCD accept 后早期写入可能丢失，会重试到首个 header 解析成功。
- 实时自愈：目标复位/停止流 2.5 s → 断开重连（OpenOCD 长连接会持有失效 RTT 指针，必须重连）；解析连续 3 s 失败同样重连；MainForm 监督本程序启动的 OpenOCD，进程退出自动重启。
- 实时配置：Trace > Live Configuration... 无模式对话框编辑 host/port/RTT channel/CB address/RTT search size(hex)/adapter kHz/polling ms/capture buffer MB（2–16，默认 4，作为 RttLiveSession 上限）/OpenOCD interface/target/可执行文件路径/Firmware ELF；可从 ELF 的 `_SEGGER_RTT` 符号填地址，地址留空或 `auto` 时连接前用 ELF 解析；校验端口/channel/hex 地址/大小/速率/轮询/openocd/ELF 存在性，OK 保存到 `%APPDATA%\ZTraceStudio\live-settings.json` 并在状态栏提示（已连接时下次连接生效）；默认值与旧硬编码一致，Connect Live 与 OpenOCD watchdog 都使用该配置；连接时克隆为 `_activeLiveSettings`，连接中修改配置只影响下次连接，watchdog 继续用当前连接快照；非 127.0.0.1/localhost 的 host 只检查端口可达，要求用户手动启动 OpenOCD，不再尝试本地启动。ELF 解析支持 32/64 位小端 section symbol table（SYMTAB/DYNSYM），用于真实 zephyr.elf。
- 实时视图状态保持：首次快照后不再每秒强制 1 s/Follow；用户缩放/平移/暂停跟随在刷新后保留。
- 实例分组：`TraceInstanceTracker` 处理 0x030 TaskReady、StatusBlocks/Return、0x03C/0x03D InstanceEnd、ISR begin/exit；官方 demo 464 instances（0 invariant violations），snapshot fixture 41 instances；CPU Usage 合计约 100%。THREAD_INIT 的 StackSize 与 0x0EA 最小未用栈已存入 `TraceActor.StackSize` / `MinUnusedStack`（demo：main 1024 / idle 320 / TzCtrl 256 / Philosophers 768），暂未渲染。

### 工具

- `tools/PsfProbe.cs`：解析 PSF 并输出 records/actors/labels/log/switches/warnings。
- `tools/SnapshotProbe.cs`：输出 `.psfs` marker/ring/retained/timestamp 校验值。
- `tools/RecordProbe.cs`：连接 RTT、录制指定文件。
- `tools/RecoveryProbe.cs`：连接后通过 OpenOCD telnet `reset run`，验证复位恢复。
- `tools/LiveConfigProbe.cs`：验证 LiveSettings 默认值/JSON roundtrip/损坏回退、校验规则、ELF `_SEGGER_RTT` 解析（真实 zephyr.elf 0x20000110/0x20001010）与 auto 地址、OpenOCD config/arguments 生成、Live Configuration 对话框字段/ELF 按钮/接受/截图、MainForm 菜单与应用保存。
- `tools/capture_window.ps1`：启动/附加 ZTraceStudio 并用 PrintWindow 截图（支持 `-Arguments`、`-Attach`）。
- `tools/WorkspaceProbe.cs`：in-process 检查显示设置/Event Log 列恢复、Recent Traces 菜单、Trace View PNG 导出、布局加载/Reset/Manage Layouts（会读写 `%APPDATA%\ZTraceStudio` 的 settings/autosave，运行前先备份）。
- `tools/EventLogProbe.cs`：加载 demo PSF，验证 Event Log 基线/过滤计数、Start/End 边界行、Show Start and End 开关、CSV 导出首末行。
- `tools/EventLogFilterIoProbe.cs`：验证 Event Log 高级过滤的 JSON 保存/加载 roundtrip（Include/Exclude/时间/来源勾选）、立即 Apply 和非法文件拒绝。
- `tools/EventLogCategoryProbe.cs`：验证头部 User Events / Service / Info Events 快捷按钮的计数、状态同步和按钮回写。
- `tools/ViewPresetProbe.cs`：验证 View Presets 的 JSON roundtrip、MainForm 加载/应用、同名替换与菜单列表。
- `tools/DockedLegendProbe.cs`：验证 Docked Legend 的 10 actor 行、显隐同步、原位刷新、截图与清理。
- `tools/TraceScrollbarProbe.cs`：验证竖向 VScrollBar 的可见性、值映射、缩放同步、Fit/横向隐藏与截图。
- `tools/TraceHScrollbarProbe.cs`：验证横向底部时间条的值映射、SurfaceHeight、方向切换与截图。
- `tools/HorizontalLegendProbe.cs`：验证横向 Dynamic 右侧 actor 图例字段的布局/全部 actor/显隐勾选/名称导航、右键 Show All/None/Only 菜单与批量显隐、Background 无图例与全宽绘图区，并导出截图。
- `tools/StatisticsReportProbe.cs`：加载 demo，验证 Statistics Report HTML 内容/转义/idle CPU、Report Viewer、Print 按钮与 HTML 文件输出。
- `tools/MenuAccelProbe.cs`：验证 9 个顶层菜单的 `&` 加速键文本与 Alt 字母唯一性。
- `tools/UserEventPrintfProbe.cs`：验证 User-event printf 的格式标志/宽度/精度/长度/字符串/浮点/未知格式与 `PsfEventFormatter` 端到端；含 width/precision 上限 4096 的检查。
- `tools/LayoutReservedProbe.cs`：验证 `autosave` 名称保留，Save/Load/Delete/Rename 拒绝该名称。
- `tools/InputGuardProbe.cs`：验证 NaN/Infinity 时间被拒绝、NaN 区间/视图被忽略、图例 Show Only 按名称匹配。
- `tools/SnapshotGuardProbe.cs`：用官方 fixture 构造超界 `MultiCoreBufferSize` 与截断 64 位 header，验证抛 `InvalidDataException` 而非 OOM/`EndOfStreamException`。
- `tools/CpuTooltipGuardProbe.cs`：验证 trace 更新清除 CPU tooltip hover/计时器，越界 hover 下标被忽略。
- `tools/PerformedTraceSwitchProbe.cs`：验证新 trace 到达后 Performed Events 清空旧 actor/rows。
- `tools/SelectActorsLiveProbe.cs`：验证 Select Actors 的旧 actor 引用按名称应用，不会在实时刷新后隐藏全部泳道。
- `tools/NewWindowProbe.cs`：验证 `CreateNewWindow` 返回独立 MainForm 与 File > New Window 的 Ctrl+N 绑定。
- `tools/ShiftMeasureProbe.cs`：验证 Shift+点击测量的锚点（事件选择/playhead/ViewStart）与区间结果。
- `tools/MeasureDebounceProbe.cs`：验证 Measure 的 250 ms Start/End 防抖、无效 Salmon、Apply 前刷新未决编辑与截图。
- `tools/ActorManageProbe.cs`：验证 Docked Legend 的 actor 重排、颜色编辑与 settings.json 颜色持久化。
- `tools/SelectActorsProbe.cs`：验证 Select Actors 对话框的标题/优先级排序/初始勾选/全选全不选、Actors 菜单入口、MainForm 应用选择后的可见性、Filter/Docked Legend/菜单计数同步与截图。
- `tools/Psf64FixtureProbe.cs`：合成最小 64 位 PSF，验证 reader 的 8 字节字宽/句柄与 projector 输出。
- `tools/WindowMenuProbe.cs`：验证 Window 菜单静态项、打开窗口动态列表与标题。
- `tools/NavigationBarProbe.cs`：验证 Navigation Bar 的可见性、分数居中与截图。
- `tools/SessionDescriptionProbe.cs`：验证 Session Description 的 JSON roundtrip、报告/Overview 显示与编辑窗体默认值。
- `tools/FilterPanelProbe.cs`：验证 Filter 面板的 Tasks/ISRs 树分组、组/子节点勾选联动、搜索剪枝、All/None、状态应用与 JSON 保存加载、树截图。
- `tools/TimeFormatProbe.cs`：验证 Human Readable/Native Ticks、三种内置 offset、自定义 zero、时间解析 roundtrip，并通过 MainForm 调用 SetTimeFormat/SetTimeOffset 导出 tick 轴 PNG。
- `tools/EventIndexProbe.cs`：验证 TraceRecordStamp 数量、Event Index 起止/解析/roundtrip/越界、忽略 offset、无 stamps 回退、菜单启用、Event Log 首行索引与画布截图。
- `tools/CpuLoadProbe.cs`：加载 demo，导出 Histogram/Polygon/Polygon (Per Channel)/手动 Y 轴截图，并模拟空白拖拽验证 Trace View 时间区间与单击清除。
- `tools/CpuSyncProbe.cs`：验证 CPU Load 的 Sync 拆分按钮高亮/主按钮切换/菜单恢复、Sync with Trace View 与 Reset all views to default View Port（Trace View、CPU own range、Actor Graphs 全量恢复、状态栏）及 toolbar 截图。
- `tools/ActorGraphProbe.cs`：加载 demo，导出 Execution/Response/Fragmentation/Separation/Period 图，验证点选实例、图例开关、Zoom/Fit、MainForm 标题/显示/范围同步。
- `tools/ActorDataProbe.cs`：加载 demo，验证 Export Actor Data 文件内容（统计/TAB/SPACE）、默认全选、Name filter 与对话框布局截图。
- `tools/WarningsProbe.cs`：复制 demo 并把中段起所有记录 count +2 制造一次 counter gap，验证 warning 时间/文本、视图行、双击事件与截图。
- `tools/TraceOverviewProbe.cs`：加载 demo（注入 2 warnings/2 bookmarks），验证元数据、Timeline/Warnings/Bookmarks 右列表与截图。
- `tools/BookmarkProbe.cs`：验证 bookmark JSON/官方 fmt-abs XML roundtrip、非 fmt-abs 拒绝、非法文件、画布旗标命中与点击选择、Selection Details 树、右键 Remove、Organizer 跳转、Export/Import（钳位、去重、错误不改状态）与竖/横向命中截图。
- `tools/FieldSetupProbe.cs`：验证 Field Setup 对话框默认字段/Add/actor 分配/重命名/排序/互斥分配、字段 JSON 往返、横向与纵向 lane 顺序、MainForm 应用 settings.json 字段，并导出对话框/视图截图。
- `tools/TraceViewMenuProbe.cs`：验证画布右键 View 子菜单（Display Size/Display Mode/各显示开关/Hide Empty/禁用项）、Show Bookmarks 隐藏旗标与命中，以及点击后的属性/事件与截图。
- `tools/LabelAnimationProbe.cs`：验证事件标签首次立即布局、视图变化启动 750 ms 动画/计时器、完成后停止、位置移动、方向切换清空动画与截图。
- `tools/ErrorEventProbe.cs`：用合成 trace 验证 Error 事件归 Service、标签命中和 IndianRed 填充像素、截图。
- `tools/PerformedEventsProbe.cs`：验证独立 Performed Events 的 actor 事件列表、Timestamp/Event 列、Previous/Next 选择与激活、文本过滤、时间格式刷新、Views 菜单/DockRight 与选择联动截图。
- `tools/ActorOverviewEventsProbe.cs`：加载 demo，验证 Actor Overview 内嵌 Performed Events 的 Previous/Clone(禁用)/Next 工具栏、Philosopher 0 的 25,193 条事件、过滤计数、选中/激活与端点钳位、筛选后从首行开始，并导出截图。
- `tools/MultiSelectionLiveProbe.cs`：验证多选顺序、UpdateTrace 清除、RestoreSelections 按 SourceId/actor 名/片段时间恢复、MainForm live ApplyTrace 完整恢复与 Selection Details 多根。
- `tools/MultiSelectionDetailsProbe.cs`：验证 Selection Details 多选根节点、head 展开/其余折叠、片段指标根、bookmark 根、区间并存与单选取恢复。
- `tools/SelectionPriorityProbe.cs`：验证 Selection Details 实例根/多选根上的 Priority Changes 节点、最多 50 条子节点、节点 Tag 与折叠状态。
- `tools/UserEventLogProbe.cs`：用合成 trace 验证 User Events (custom) 的事件筛选、Timestamp/Actor/Tab 格式、Export/Export All、文本/Regex/大小写过滤、行点击/滚动/滚轮、双向选择同步、Views 浮动窗口、settings 持久化与截图。
- `tools/ObjectListProbe.cs`：加载 demo，验证对象表计数/类型推断（9 Thread + 1 ISR + 6 Mutex）/名称、Object List 五列与 main 行、Views 浮动窗口和截图。
- `tools/ZoomAnimationProbe.cs`：验证 API 即时缩放、`ZoomIn(animate)` 的起始/插值/22 帧完成、`ViewChanged` 次数与 `ZoomOut(animate)` 完成。
- `tools/IncrementalParseProbe.cs`：加载 demo 字节，验证记录缓存首次/重复解析与截断后增长解析结果一致、缓存前缀长度增长，并输出耗时。
- `tools/ObjectHistoryProbe.cs`：加载 demo，验证 projector 对象/优先级历史计数、Object History 对象下拉/事件行/激活时间/时间格式刷新、MainForm 菜单与视图接线，并导出截图。
- `tools/BlockingTimeProbe.cs`：加载 demo，验证 Blocking Time Graph 的 Interference 指标、默认/指定 actor、范围、MainForm 菜单与截图。
- `tools/ServiceCallProbe.cs`：加载 demo，验证 Service Call Intensity 的全量/分片计数、Sync 范围、Fit、MainForm 菜单与截图。
- `tools/ObjectUtilizationProbe.cs`：加载 demo，验证对象下拉 16 项、默认对象历史计数、Fork 0 的 52 条历史、切片重分桶与 MainForm 菜单接线，并导出截图。
- `tools/FinderTqlProbe.cs`：加载 demo，回归 Finder TQL where（实例/事件字段、时间单位、between、括号、作用域错误、`time 1 ms` offset）。
- `tools/FinderUiProbe.cs`：通过 `FinderForm.SetQuery` 验证 where 查询的 UI 结果计数与 `event thread` 基线。
- `tools/QuickFinderProbe.cs`：加载 demo，验证 Ctrl+F 菜单路由、Quick Finder 的 80%/20 px 定位与控制布局、计数与下拉列、结果图标、Find Next/Previous 与 Trace View 选中联动、选中结果 tooltip、无匹配/空查询、pin 持久化、cheat sheet 与 D 分离到完整 Finder，并导出截图。
- `tools/FinderLargeProbe.cs`：加载 demo，验证完整 Finder 的虚拟全量结果（`event where cpu = 0` 197,204 行）、状态栏计数、首行锚定与 Find Next、跳到 150,000 行、小查询回归、Quick Finder 仍保持 5000 条预算，并导出截图。
- `tools/FinderHelpProbe.cs`：加载 demo，验证 `view` / `helpall` / `help` / `help <keyword>` 帮助搜索、结果类型与格式化、where 拒绝、结果激活、Quick Finder 帮助结果、MainForm 打开 `Help - <topic>` 查看器与截图。
- `tools/SelectionIntervalProbe.cs`：验证 Selection Details 的 Selected Interval / Selected Time 节点、对象+区间并存、清除区间和双击 Tag。
- `tools/LegendNavProbe.cs`：验证动态图例左/右键的上/下一实例导航、端点钳位和以可见窗口中心为参考。
- `tools/KeyboardNavProbe.cs`：验证竖向/横向方向键的选事件与缩放映射。
- `tools/ZoomPresetProbe.cs`：验证 Zoom Preset 的 settings.json 加载、Enter 保存与内置项去重。
- `tools/StackStatsProbe.cs`：验证 Stack Usage 右侧统计表的 8 个采样 actor、已知 Stack/Free/Used 值，并导出视图截图。
- `tools/StackHitProbe.cs`：验证 Stack Usage 采样点命中与 Trace View 选中联动。
- `tools/InstanceLinesProbe.cs`：验证 Instance Lines 属性/事件与竖向实例边界截图。
- `tools/watchdog_test.ps1`：kill OpenOCD 验证自动重启与重连。
- 探针用 .NET Framework `csc.exe`（C# 5）或 dotnet SDK 的 Roslyn `csc.dll`（`/nostdlib+` + Framework 程序集引用）编译，引用 `src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe` + System.Drawing/System.Windows.Forms；`tools/*.exe` 已被 .gitignore 忽略。

## 剩余未实现功能

优先级口径：P0 = 数据/基本工作流阻塞；P1 = 核心 Tracealyzer 体验缺口；P2 = 高级布局/分析视图/多核；P3 = 打磨与便利性。

### P0

- 当前无。flat PSF、`.psfs`、实时采集、保存、录制、断线/复位恢复均可工作。

### P1

- 当前无。Finder、Dynamic/Background Legend、Event Log 高级过滤、Timestamp type 1–6 已实现；实时 actor 元数据与预算已改善，剩余全量历史/0x002 属 P2 或阻塞项。

### P2

**Trace View**

- 布局模式：只有 Gantt + 简化 Flat；缺 Split、Merge、Per-Core/Per-Group Gantt、Vertical Looping；Flat 引线仍指向泳道中心。
- 每字段 Display Mode 的 Compact/Merge 真语义（当前单 actor 字段 Compact=Gantt，Merged 禁用）；官方按字段保存的 DisplaySize/DisplayMode/标记开关未实现（当前为全局设置并已持久化）。
- 次级（跨实例）标签槽：`LabelSlotSecondary=40` 已声明未使用；无灰色文字/灰框/4+40 px 标签链（当前模型没有跨实例标签）。
- 竖向 VScrollBar 与横向底部 HScrollBar 均已实现；官方 m_b 的内容宽度横向滚动（当前单字段视图无内容溢出）未实现。playhead 当前时间光标与可见窗口起止标签已实现。
- 缩放/导航剩余：官方自定义横向内容滚动条（m_b）。
- Interval channels/sets、state-machine 字段、Add Interval、区间高亮、Compress State Machines。
- Field setup 剩余：官方字段类型（Actor Names/Metrics/Async Event/External Data）、按字段的 Display Size/Display Mode/标记与字段头按钮、字段内 actor 排序、Write Fields to Log；命名/顺序/actor 分组、横向/竖向字段名与 settings 持久化已实现。
- 分析叠加剩余：Data Event Markers、Activated By（Instance Lines 已实现）。
- 画布右键项依赖的对象视图（Instance Details / Actor Overview / Object Statistics）仍禁用（Blocking Time Graph 与 Object History 已实现）；instance 重叠菜单（模型无重叠实例）与 Activation/Unblock 命令（无激活模型）未实现。
- Actor 管理剩余：Group Actors By Process（Select Actors、重排/颜色编辑已实现；重排为会话级，颜色持久化到 settings.json）。
- 横向官方细节：右侧 actor 图例字段、顶部 Actor Names 名带与顶部刻度尺已实现近似；官方每个实例都绘制名字的密度、顶部时间轴的文字标签、官方截图中的分页/连续网格几何未实现（当前保留底部时间轴文字与单一连续时间带，属已记录的简化）；窗口过矮时标签条折叠。

**Finder**

- 官方 Quick Help 的精确布局/配置、官方生成的帮助页内容（当前为自建 20 主题帮助目录）；完整 Finder 虚拟结果列表已实现（全部命中，不再截断 5000），view/help 搜索已实现（help / helpall / view 前缀）。Quick Finder 已实现（浮动条、计数、pin、D 分离、cheat sheet 文本窗体、选中项详情 tooltip、自绘结果图标列）。TQL where 子句已支持 time/start/end/execution/response/fragments/separation/period/index/priority/cpu/actor/text/kind。

**分析面板**

- Selection Details 高级项：Triggered by/Triggers、Extended Information、Send/Receive/Entry-Exit/State Machine 按钮（需要激活/对象状态/结构化事件参数）；多选根节点已实现简化摘要；Priority Changes 历史已实现（实例/片段选择与多选非事件根）。
- Actor Overview 高级项：actor 选择器完整下拉行为、官方宽浮动窗左右布局对齐、Instance Details 与 Selection Details 共用树构建（当前为两处实现）；内嵌 Performed Events 已具备 Previous / Clone（禁用）/ Next 与文本过滤，工具栏/过滤框分行的窄面板布局为已记录简化。
- CPU Load Graphs 高级项：per-CPU / All CPUs（需多核模型）；Sync 下拉已实现 Trace View 目标与 Reset all views，跨视图多目标同步仍受单视图限制。
- Object Utilization 的官方对象状态/利用率语义（当前为对象历史事件数的切片柱状图近似）、Communication Flow 分析（Object List、Object History、Object Utilization、Blocking Time Graph、Service Call Intensity/Block Time 已实现）。
- Kernel service-call 分析：Service Call Intensity、Service Call Block Time、Communication Flow、Priority Changes。
- Heap Utilization 视图。
- 官方 Report Viewer 的精确布局/PDF（当前为 HTML 近似；Print... 已接 WebBrowser 打印对话框）。
- User Event Signal Plot（User Events (custom) 文本日志已实现；数值信号绘图仍缺数据含义/通道模型）。
- Application Warnings（缺少数据源）；Trace Warnings 目前只包含 counter gap。
- Event Log 列/源分类剩余：官方 User/Service/Info/Raw/Log 分类与 Raw events；Events 菜单已补 Advanced Filter.../Export Event Log...（File 菜单保留兼容），CSV/TAB 文本无官方格式对齐。高级过滤剩余：quick filter 的 Apply 语义、Sources 的 user-event channel 层级、每视图/同步组过滤状态。
- Filter 对象层级剩余 Queues/Mutexes/Heaps 等对象组与三态组勾选（Tasks/ISRs 两级树已实现；对象组没有可过滤的视图内容），以及按视图生效（搜索/All-None/JSON 保存加载已实现）。
- Layout 高级项：随安装命名布局、官方 .layout ZIP。
- 多 trace 文档/并排比较（New Window 已实现；单窗口内打开新文件仍替换；时间格式/布局设置进程级共享）。
- 图例布局对话框。

**数据层**

- 增量流式解析：已实现记录级增量缓存（`PsfRecordCache` + `PsfDocument.ReadRecordsFrom`；实时会话复用未变前缀，只解析新增记录；session 重启/TrimHistory 通过前缀 FNV 哈希失效；projector 单次解析记录并在两遍处理中复用）。投影仍全量重建（O(buffer)）；demo 2.2 MB 实测单次加载 407–472 ms，其中记录解析约 40 ms，主导成本是投影。4 MB 缓冲裁到 2 MB（约 20 s），标签 30k/日志 100k，actor 元数据缓存已避免裁剪后 actor 掉出模型；仍无法在实时视图中回看完整会话，完整会话需 Record 到 `.psf` 或后续增量投影。尾记录静默丢弃后重试。
- Mid-stream `TimestampConfig`（0x002）未应用：官方反编译显示有 3/5 参数两种布局，但当前 TraceRecorder 没有 emitter，两个官方 fixture 也无 0x002 记录，缺少可验证数据。
- 多核语义：projector 使用单一全局 current task，不同核切换会互相污染；Trace View/Event Log 硬编码 CPU 0；TraceStart 的 per-core 参数未用；`.psfs` 多核读取明确拒绝。
- Zephyr syscall extension 与 mid-stream extension 表未消费（扩展码显示为 `event 0xNNN`）。
- User-event printf 已支持 flags（`-+`/空格/`0`/`#`）、宽度/精度、`h/hh/l/ll/z/j/t/L`、`%d/i/u/o/x/X/c/s/p/f/F/e/E/g/G/%%`；`%s` 走对象表解析（未注册句柄显示 `0x…`），`%p` 按 4/8 字节字宽，`%f` 按 float32 位型解释（32 位 varargs 近似），未知格式保留原文并继续。剩余：`%n` 与 `*` 宽度/精度的真实参数语义未验证（TraceRecorder 按每个 `%` 计一个参数）。
- 内核对象状态建模：优先级变更不更新 actor、InstanceEnd 不关闭片段、mutex/semaphore/queue/heap 状态、堆分配历史、栈高水位均缺失。
- Snapshot 采集工作流：无 Record Snapshot、target halt/resume/reset、RingBuffer snapshot 端口；固件只有 RTT streaming。
- 采集配置剩余：需手动选择 firmware ELF（未自动发现构建目录）；firmware demo 只支持 F411RE，H723ZG 未接入；远程 host 需手动启动 OpenOCD（本地启动逻辑仅在 localhost）。
- 事件丢失诊断：counter gap 保留最多 1000 条并进入 Trace Warnings；无丢包统计/recorder warning；RTT SKIP 模式的丢弃无法直接上报。
- 大 trace 预览/部分加载/内存估计（当前整文件读入 + 全量投影）。

### P3

- 顶层菜单 Alt 加速键已实现（`&File` / `&View` / `&Events` / `F&ind` / `&Bookmarks` / `&Layout` / `Vie&ws` / `&Trace` / `T&ools` / `Wi&ndow` / `&Help`，字母 F/V/E/I/B/L/W/T/O/N/H 唯一）；菜单项加速键仍未实现。方向键已实现：竖向 Up/Down 选上/下一可见事件、Left/Right 缩放；横向按官方 90° 旋转映射（Left/Right 选事件、Up/Down 缩放）。
- Measure Ready Time（需 ready/activation 数据；250 ms 防抖已实现）。
- Hide Inactive 精确判定：官方 `jn.b` 的时间比较在反编译中不完全明确（完全包含 vs 相交），当前按实例区间相交；Auto 溢出阈值为近似（竖向宽度 / 横向高度）。
- 事件类别/颜色完整性：Service Call Error 已独立为官方 IndianRed 填充/边框与 Event Log 标记；Async/Raw 仍无独立模型（Raw 事件当前不产生）；blocked sleep 未用官方样式。
- Wall Clock 时间格式（Event Index/Trace Time/Native Ticks 与 TraceStart/TraceEnd/Absolute/Custom Offset 已实现；Wall Clock 缺 wall-clock anchor）。
- View presets 的官方每 trace 作用域与布局绑定（当前为全局 JSON 简化）。
- 官方会话文件格式的 trace metadata 编辑（当前 Session Description 为 JSON 简化）。
- `.psf/.psfs` 文件关联（双击/Open With）。
- 真实 64 位目标文件与指针格式化（合成 64-bit fixture 已验证 reader/projector）。
- StringHandle/channel 名称解析（未追踪 channel 会显示成句柄/错误对象名）。
- View Port Overview、Trace Details 工具窗（Trace Overview 已实现）。
- 横向视图的官方顶部 actor 名带/右侧时间轴/图例完全对齐（当前为简化布局）。

## 静态分析与防御性修复（2026-12-05）

- 分析方式：`dotnet build ZTraceStudio.sln -t:Rebuild -p:EnableNETAnalyzers=true -p:RunAnalyzers=true -p:AnalysisMode=All -p:AnalysisLevel=latest -p:WarningLevel=9999`；0 个编译错误，最终约 1176 条唯一分析器警告，主要是样式/API 规则（CA1303 本地化、CA2213 子控件、CA1051 公共字段、CA1515 internal 建议），未按这些规则重构内部应用；正确性相关规则（CA2000/CA1031/CA1305/CA1823 等）已逐项人工复核。
- 已修复的潜在崩溃/泄漏：
  - 非有限时间：`TraceFormat.TryParseClock` 拒绝 NaN/Infinity（含 Ticks 与单位后缀路径）；`SetTimeSelection`/`SetView` 忽略非有限值，避免 GDI+ `DrawLine` 抛 `OverflowException` 终止进程。
  - 横向图例 Show Only 按 actor 名回退匹配，实时重投影后菜单不再误隐藏全部泳道；图例/画布右键菜单改为复用实例，避免 `Closed` 中 Dispose 触发 `SelectPreviousToolStrip` 的 `ObjectDisposedException`。
  - 视图/计时器释放：`_zoomAnimTimer`、MainForm OpenOCD watchdog、Measure 的 250 ms 计时器、Stack Usage/Actor Overview/Selection Details 字体、EventLog/Filter ToolTip、CpuLoad/DockedLegend 右键菜单；`RttLiveSession.Dispose` 关闭录制文件。
  - 实时：Connect Live 增加 `_connecting` 防重入与取消标志，菜单项同步禁用；断开期间取消会杀掉刚启动的 OpenOCD；OpenOCD watchdog 的 async void tick 包 try/catch。
  - 实时刷新跨模型引用：Select Actors 按名称应用选择；Performed Events 在新 trace 时清空旧 actor/rows；CPU tooltip 清空 hover/计时器并校验下标；`_dropTargets` 用 `Disposed` 事件移除旧控件。
  - 数据健壮性：PSF entry 数量按剩余字节校验；`.psfs` `MultiCoreBufferSize` 用 long 比较并限制到 payload，64 位 header 探测按 0x54 字节检查且拒绝超过 int.Max 的计数；snapshot 时间戳仅 type 1/2 推断 wrap（3–6 保留 header 值）；User-event printf 的宽度/精度累计上限 4096；Event Log/User Events 正则 250 ms 超时（超时的单个 pattern 会被移除/停用）；Finder TQL 括号嵌套上限 64；Finder `actor/instance` 末尾为 0 的名字不再被当作实例编号；布局名 `autosave` 保留给自动布局。
- 未修复但已知/接受：CA1305 显示字符串按当前区域格式（UI 本地化，非数据解析）；CA1031 边界处的 best-effort catch（文件/网络/设置）；CA2000 的一次性图标 Bitmap/ToolTip 所有权；CA5392 原生 SendMessage 的默认搜索路径（内部应用）；未使用的官方保留字段 `LabelSlotSecondary`/`LaneEven`/`LaneOdd`/`DelayFill`/`NoticeBorder` 保留作文档/后续实现。

## 验证与测试

- flat demo：`assets/demo_zephyr.psf` 期望 196,812 records / 10 actors / 2,851 labels / 1,648 switches / 0 warnings。
- snapshot fixture：`D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs`，期望值见上文；`tools/SnapshotProbe.exe` 可直接回归。
- 实例模型：demo_zephyr.psf 464 instances、demo_zephyr.psfs 41；检查 response≥execution、fragmentation≥1、实例 index 连续、start 单调。
- 实时：F411RE 烧录 `apps/percepio_trace_demo`，OpenOCD 就绪后运行 `ZTraceStudio.exe --live`；标题变为 `live.psf`、状态栏记录数持续增长即正常。Live Configuration 默认值保持不变时连接行为与旧硬编码一致。
- 实时配置：`tools/LiveConfigProbe.exe` 22 项全过——缺失文件默认 127.0.0.1:9090/ch1/0x20000110/0x1000/4000 kHz/5 ms/4 MB/stlink-dap/stm32f4x；自定义设置（含 8 MB buffer）JSON roundtrip、损坏回退默认；11 类非法值（含 buffer 1/17）全部拒绝；真实 ELF 符号解析 `build_percepio_trace_demo` → `0x20000110`、`build_alarm_manager_f411re_rtt` → `0x20001010`，非 ELF 拒绝；`auto` 地址从 ELF 解析且 BuildConfig 为 `rtt setup 0x20000110 0x2000`，缺失 ELF 被校验且 EnsureRunning 在启动 OpenOCD 前拒绝；`BuildConfig` 含 `adapter speed 1234`/`rtt setup 0x20000200 0x2000`/`polling_interval 7`/`server start 9191 2`，`BuildArguments` 为 `-f interface/test.cfg -f target/test.cfg -f "C:\temp\ztrace_rtt_demo.cfg"`；对话框字段/RTT size `0x2000`/Firmware ELF/From ELF 解析/OK 接受，截图 `D:\CrawlerLab\output\live-config.png`；Trace 菜单存在 `Live Configuration...`，MainForm 应用 198.51.100.7:9191/8 MB 并持久化、状态栏 `Live configuration saved`（未纳入仓库）。
- 复位恢复：`tools/RecoveryProbe.exe`（内部通过 OpenOCD telnet `reset run`），应在数秒内自动重连并恢复。
- OpenOCD 崩溃恢复：`tools/watchdog_test.ps1`，应自动重启 OpenOCD 并恢复 `live.psf`。
- Timestamp converter：合成 type 1–6 回归全部通过——type 1 `0/500/1000` → `0/0.5/1 s`，type 2 `0xFFFFFFFF/0xFFFFFFFE/0xFFFFFFFD` → `0/1/2 ms`，type 3/4 的 24+8 复合值在 period=1000、1 MHz 下按 `0/100 us/1 ms/1.1 ms` 递增，type 5/6 custom periodic 回绕正确；demo type 1 仍为 196,812 records / 10 actors / 2,851 labels / 1,648 switches / 0 warnings，start `0.501373291`、end `14.459686279`、tick `30.517578 us` 不变；snapshot fixture 仍为 261/3/159/201/60、0.80000025 s。
- Live actor cache：完整 demo 解析得到 10 actors/10 ActorInfo；把 demo 从 75% 记录处截断后无缓存只剩 9 个十六进制名 actor，带 `ActorCache` 恢复 10 个带 name/priority/stack 的 actor。2 MB live slice + 30k labels/100k log/actor cache：184,441 records、2,714 labels、83,229 log、10 actors、0 warnings，全量重解析约 313–404 ms。
- Finder：demo fixture 离屏探针通过——`event main` 4,921 hits、`actor Philosopher` 69 instances、`event context switch` 1,648、`time` 单时间戳/区间/`between` 均返回 1 条；`FinderForm.SetQuery` 填充结果数一致。in-process 冒烟测试通过：`MainForm.ShowFinder` 打开 FinderForm（Visible，936×639），`event thread` 853、`actor Philosopher` 69、`FindNext` 返回 true。实际窗口截图已验证：event / instance 两种查询均正常，列宽自动填满且无水平滚动条，Quick Help 显示选中事件与实例指标。
- Finder TQL where：`tools/FinderTqlProbe.exe` 21 项全过——`instance where execution > 1 ms` 71、`instance Philosopher where response >= 1 ms and fragments > 1` 53、`event where time >= 1 ms and time < 2 ms` 130、`event where kind = "Context switch"` 1,648、`instance where separation > 0` 454、`instance where index = 1` 10、`instance where execution between 1 ms and 2 ms` 2、括号/or 70、`instance where priority > 0` 46、context-switch actor/kind 268、`event where cpu = 0` 197,204；`actor Philosopher 0` 15、`instance idle 00` 1（末尾 0 不再被当作实例号）；`time NaN` 返回 “Invalid timestamp” 且 0 结果；100 层括号返回 “where clause is nested too deeply”；非法语法与作用域错误返回 “Invalid where clause” 且 0 结果；`time 1 ms` 解析为 start+1 ms（0.502373291）。`tools/FinderUiProbe.exe` 通过 `FinderForm.SetQuery` 验证同样计数，`event thread` 仍为 853。
- Finder help 搜索：`tools/FinderHelpProbe.exe` 12 项全过——`view` 14 个视图主题（首条 Trace View）、`helpall`/裸 `help` 20 个主题、`help organizer` 1 条 Bookmarks（Type `Help`/Description `(help page)`/FormatText 为标题/Describe 含 fmt-abs）、`view trace` 首条为视图主题 `(view help)`、`help zzzz` 0 条、`help ... where` 返回 `not supported for help searches`、独立 Finder 激活 Bookmarks、Quick Finder 对 `help trace view` 显示 16 条帮助结果、MainForm 打开 `Help - Bookmarks` 查看器（`Help - Layouts` 复用同一窗口，仅 1 个 Help 窗口）并截图 `D:\CrawlerLab\output\finder-help.png`（未纳入仓库）。`QuickFinderProbe` 20 项、`FinderUiProbe` 7 项、`FinderTqlProbe` 16 项、`FinderLargeProbe` 10 项回归通过。
- Actor Overview Performed Events：`tools/ActorOverviewEventsProbe.exe` 11 项全过——选择 Philosopher 0 后 25,193 条事件/`Showing 25193 event(s)`；`Priority Changes: 16` 节点含 16 个子节点；工具栏 Previous/Clone/Next，Clone 禁用、Previous/Next 启用；Next 选中并激活第 0 条、再 Next 到 1、Previous 回 0 且端点钳位；过滤 `mutex` 后 46 条/`Showing 46 (of 25193) event(s)`，Next 从过滤后的第 0 条开始；清空过滤恢复 25,193；过滤框 cue banner 可见。截图 `D:\CrawlerLab\output\actor-overview-events.png`（未纳入仓库）。`PerformedEventsProbe` 10 项、`MultiSelectionDetailsProbe` 7 项回归通过。
- Finder 全量虚拟列表：`tools/FinderLargeProbe.exe` 10 项全过——`event where cpu = 0` 检索 366–381 ms、Total/ResultCount 197,204（旧实现截断 5000），`ListView.VirtualMode=true` 且 `VirtualListSize=197204`，状态栏 `Found 197204 matches`（无 showing）；搜索后锚定第 0 行并选中，Find Next 依次到 1/2 且触发 `ResultActivated`；`SelectResult(150000)` 选中并滚动到 150,000；`event thread` 仍 853/853/`Found 853 matches`；Quick Finder 对同一查询为 197,204 total/5,000 rows/`Found 197204 matches (showing 5000)`。截图 `D:\CrawlerLab\output\finder-large.png`（未纳入仓库）。既有 `FinderUiProbe` 7 项、`FinderTqlProbe` 16 项回归通过。
- Quick Finder：`tools/QuickFinderProbe.exe` 22 项全过——Find... 菜单快捷键 `Ctrl+F`、`MenuStrip.ProcessCmdKey` 路由打开 Quick Finder；浮动条 `TopMost`/无边框/高 56、宽度 80% 钳到 1000、顶边下 20 px；`? D X`、pin 图标与空查询/空计数；`event thread` 853/853 与 `Found 853 matches`，下拉 4 列（Time/Text/Description，853 行）首行 `0:00.000.275 / thread "main" stack 1024 prio 0`；图标列表 12 个图标，首行 Notice 图标 index 5，`event context switch` 首行为上下文切换图标 index 11；Find Next 选中 SourceId 112、Next 到 160、Previous 回 112，随后选择结果 tooltip 标题为 `Event`；无匹配显示 `Found no matches` 且收起下拉；空查询清空计数；`time 1 ms` 1 条 Timestamp 且 `Found 1 match`；pin 写入 settings.json 的 `FinderPinnedByDefault`；cheat sheet 标题/只读/Where clauses；D 打开完整 Finder（853 条）并隐藏浮动条；pin 时失焦保留浮动条但收起下拉，live/SetTrace 刷新不重新打开已收起下拉且计数保持，unpin 失焦关闭并清空查询。截图 `D:\CrawlerLab\output\quick-finder.png`、`quick-finder-empty.png`、`quick-finder-help.png`（未纳入仓库）。
- Selection Details 区间节点：`tools/SelectionIntervalProbe.exe` 9 项全过——1.0–1.5 s 区间生成 Selected Interval + Start/End/Duration（500 ms），Start/End 节点 Tag 为绝对时间可双击跳转；对象选择可与区间并存（Philosopher 0 inst 1）；清除区间保留对象树；零长区间显示 Selected Time；全部清除回到 (Nothing Selected)。
- Stack Usage：demo 0x0EA 共 271 samples / 8 actors（Philosopher 4 为 33，其余 34），minUnused：idle 212、TzCtrl 72、Philosopher 0–5 392；main/Zephyr ISR 无采样不绘制。视图截图验证 Sync 跟随 Trace View、Y 轴 0–850、3 个时间标签不重叠、右侧统计表。
- Stack Usage 统计表：`tools/StackStatsProbe.exe` 5 项全过——8 个采样 actor；idle 00 Stack 320 / Free 212 / Used 108、TzCtrl 256/72/184、Philosopher 0–5 768/392/376；960×520 截图确认表头与数值列对齐（输出 `D:\CrawlerLab\output\stack-usage-stats.png`，未纳入仓库）。
- Stack Usage 命中：`tools/StackHitProbe.exe` 3 项全过——idle 00 采样点 `(245,401)`、选中后 `viewer.Selection=idle 00 / 4.795837`、图外点不命中；tooltip 文本为 actor/时间/unused。
- Instance Lines：`tools/InstanceLinesProbe.exe` 4 项全过——属性开关、`ViewOptionsChanged` 2 次、2.0–2.6 s 截图确认每个 actor 实例起点虚线（输出 `D:\CrawlerLab\output\instance-lines.png`，未纳入仓库）。
- 多选实时恢复：`tools/MultiSelectionLiveProbe.exe` 6 项全过——初始 2 项 head SourceId 112；UpdateTrace 清空；RestoreSelections 恢复 2 项且 head 112、均指向新 trace actor；Fragment 选择恢复为 Zephyr ISR；MainForm 对重新加载的 trace 调用 ApplyTrace(live) 后仍 2 项/head 112；Selection Details 标题 `Selection Details - 2 objects`、两个根、head 根 Tag 为 SourceId 112。无截图输出。
- 多选 Selection Details：`tools/MultiSelectionDetailsProbe.exe` 7 项全过——两个事件根按选择顺序、head 展开其余折叠、标题 `2 objects`；片段根含 `inst 1` 与 Execution/Fragmentation；bookmark 根 `Bookmark: Multi mark`+Comment；区间与多根并存 3 个顶层；单选取恢复 `Selected Interval`+事件根、标题 `Selection Details - main`。
- Selection Details 优先级历史：`tools/SelectionPriorityProbe.exe` 3 项全过——Philosopher 0 `PriorityHistory` 16 条；片段选择根含 `Priority Changes: 16`、16 个折叠子节点且首节点 Tag 为 Double；多选（P0/P1）两个实例根各含 Priority Changes（16/7），head 根展开、其余折叠、历史节点均折叠。`MultiSelectionDetailsProbe` 7 项、`SelectionIntervalProbe` 9 项回归通过。
- Performed Events：`tools/PerformedEventsProbe.exe` 10 项全过——Philosopher 0 共 25,193 条事件；Timestamp/Event 两列、`Showing 25193 event(s)`、首行 Human 时间含 `:`；Next 选中并激活 index 1、Previous 回 index 0；`mutex` 过滤 46 条；Native Ticks 首行 `1270`、切回 Human 为 `0:00.038.757`；Views 菜单 DockRight 显示；MainForm 选中 Philosopher 0 后视图同步 25,193 条；截图 `D:\CrawlerLab\output\performed-events.png`（未纳入仓库）。
- Error 事件：`tools/ErrorEventProbe.exe` 4 项全过——`CategoryOf(Error)=Service`；合成标签命中 `(144,320,58.67×15.25)`；标签内部 397 个像素为 IndianRed `(205,92,92)` 且无 PaleGreen；截图 `D:\CrawlerLab\output\error-event.png`（未纳入仓库）。
- 标签动画：`tools/LabelAnimationProbe.exe` 7 项全过——首次布局 `anim=0/last=21` 且计时器停止；视图变化后 `anim=2`、计时器启动；850 ms 后 `anim=0`、计时器停止；标签位置从 `4.887687` 移到 `4.915833`；动画中隐藏视图后计时器停止且状态清空；再次启动动画后切到横向，`anim=0/last=0`；截图 `D:\CrawlerLab\output\label-animation.png`（未纳入仓库）。
- Fields / Setup Fields：`tools/FieldSetupProbe.exe` 14 项全过——默认单字段 Actors（10 actor 全勾选）；Add Field 生成 Field 2（0 勾选）；显式勾选 Philosopher 0/1 并重命名 Philosophers；Up/Down 调整顺序；切回 Actors 后 8 个勾选且不含 P0/P1、包含 main；Accept 后 Result 两个字段及分配正确；对话框/水平/垂直截图；字段 JSON roundtrip（System + Philosophers）；MainForm 启动读取 settings.json 并应用，`_paintVisibleActors` 首项 main、idle 00；竖向字段名行使 `_dataTop=182`。截图 `D:\CrawlerLab\output\field-setup.png`、`field-viewer.png`、`field-viewer-vertical.png`（未纳入仓库）。`TraceViewMenuProbe` 更新后 20 项通过（Add/Setup 已启用）。
- Trace View 右键 View 子菜单：`tools/TraceViewMenuProbe.exe` 20 项全过——View 子菜单存在，Display Size 4 项（Medium 勾选）、Display Mode 3 项（Gantt 勾选、Merged 禁用）、Show Actor Names/Show Dynamic Legend/Show Events/Show Bookmarks/Show Event Hotspots 默认勾选、Small Fragment Markers/Instance Lines 默认未勾选、Hide Empty 3 项（Never 勾选）、Vertical Looping/Write Fields 禁用、Add Field/Setup Fields 启用；标签命中点 `(460,187)` 为 `k_thread_sched_resume(Philosopher 0)`，关闭 Show Events 后命中为 null；Show Actor Names 关闭/恢复属性与勾选同步；Show Bookmarks 关闭后属性/勾选同步且旗标像素从绿色 `(44,119,48)` 变为黑色 `(0,0,0)`；点击 Display Size=Large、Display Mode=Compact、Hotspots=false、Instance Lines=true、Hide Inactive=Always，ViewOptionsChanged 共 11 次；截图输出 `D:\CrawlerLab\output\trace-view-menu.png`（未纳入仓库）。
- 缩放动画：`tools/ZoomAnimationProbe.exe` 5 项全过——`ZoomIn()` 立即到 1.000 s 且不进入动画；`ZoomIn(animate)` 起始 1.870 s/animating=true、150 ms 后 1.162 s 仍在动画中、22 帧后 1.000 s 且停止（ViewChanged=22）；`ZoomOut(animate)` 从 2 s 到 4.000 s。
- 增量记录解析：`tools/IncrementalParseProbe.exe` 8 项全过——baseline 196,812 records/10 actors/2,851 labels/1,648 switches；缓存首次/重复解析结果一致且 cache 196,812 records/ParsedLength 2,237,880；截断 75% 流解析 147,596 records/ParsedLength 1,678,408，随后全量流通过缓存增长到 196,812 records，结果与 baseline 完全一致。耗时：baseline 580 ms、首次缓存 446 ms、重复缓存 407 ms、增长 472 ms（记录解析约 40 ms，投影占主导）。
- Service Call Intensity/Block Time：`tools/ServiceCallProbe.exe` 10 项全过——demo 服务事件 194,001 条（Call/Block/Return/Timeout/Error），20/50 片总数不变；Sync 到 1.501..2.501 窗口后 9,016 条；Fit 回 0.501..14.460/194,001；Block Time 全量 90.956 s、同窗口 4.347 s、Fit 回 90.956 s，`TotalCalls=0`；MainForm Views 菜单同时接入 Intensity/Block Time；截图 `D:\CrawlerLab\output\service-call-intensity.png`、`service-call-block-time.png`（未纳入仓库）。
- Object Utilization：`tools/ObjectUtilizationProbe.exe` 6 项全过——Object 下拉 16 项、默认 `Mutex: Fork 0` 且 `EventCount=52` 等于历史条数；选择 Fork 0 后 52 条；Slices=20 时 20 个桶、18 个非空、总数仍 52；MainForm Views 菜单含 `Object Utilization` 且打开后事件数 52；截图 `D:\CrawlerLab\output\object-utilization.png`（未纳入仓库）。
- 静态分析防御性回归：`SnapshotGuardProbe` 2 项（超界 ring size 抛 `InvalidDataException`、截断 64 位 header 返回非匹配）、`InputGuardProbe` 4 项（NaN/Infinity 时钟/区间/视图、Show Only 按名称）、`CpuTooltipGuardProbe` 3 项、`PerformedTraceSwitchProbe` 1 项、`SelectActorsLiveProbe` 1 项、`LayoutReservedProbe` 2 项全部通过；官方 snapshot fixture 仍为 261/3/159/201/60、0.80000025 s。
- Blocking Time Graph：`tools/BlockingTimeProbe.exe` 5 项全过——默认 Philosopher 1/Interference/18 点，`SetActor(Philosopher 0)` 后标题 `Blocking Time Graph - Philosopher 0`/15 点，Fit 范围 0.501..14.460，MainForm Views 菜单接线；截图 `D:\CrawlerLab\output\blocking-time.png`（未纳入仓库）。
- Object History：`tools/ObjectHistoryProbe.exe` 8 项全过——Fork 0 历史 52 条、11 个对象有历史、Philosopher 0 16 次优先级变更且最终 prio 3；Object History 下拉 16 个对象/52 行/`Showing 52 event(s)`，首行 `k_mutex_init(Fork 0) returned 0`；激活返回 0.539673；Native Ticks 首行 `1255`，切回 Human 为 `0:00.038.300`；MainForm Views 菜单 `Object History` 且下拉 16 项。截图 `D:\CrawlerLab\output\object-history.png`（未纳入仓库）。`ActorOverviewEventsProbe` 11 项（含 Priority Changes 节点）通过。
- Object List：`tools/ObjectListProbe.exe` 10 项全过——`DemoTrace.Objects` 16 个且与 header ObjectCount 一致；9 Thread + 1 ISR（Zephyr ISR）、6 Mutex `Fork 0–5`、16 个名称解析；Object List 5 列 `Type/Name/Handle/Priority/Stack`、16 行、main 行 `Thread|main|0x200005A8|0|1024`；Views 菜单可打开浮动 `Object List`（DockState=Float），MainForm 行数 16；截图 `D:\CrawlerLab\output\object-list.png`（未纳入仓库）。
- User Events (custom)：`tools/UserEventLogProbe.exe` 23 项全过——3 条 user event + 1 条 service 只显示 3 条；默认导出 `0:00.500.000  value 42`，Actor+Tab 为 `0:00.500.000\tmain\tvalue 42`，隐藏 Timestamp 为 `main\tvalue 42`；`queue` 过滤 1 条且 Export=1/Export All=3；`VALUE` 大小写敏感 1、忽略大小写 2；`^value\s+\d+$` 1 条、非法 regex 恢复 3 条；点击首行选中 `value 42`、滚到第 3 行点击选中 `VALUE ready`、滚轮回 0；外部选择按 SourceId 选中第 3 行、非用户事件清空；Views 菜单可打开浮动 `User Events (custom)`（DockState=Float）；MainForm 注入 2 条用户事件后点击首行选中 Trace View SourceId 900001，Trace View 选中 900002 反选日志行；Timestamp/Actor/Tab 写入 settings.json。截图见 `D:\CrawlerLab\output\user-event-log.png`（未纳入仓库）。
- Bookmarks：JSON 持久化 roundtrip 通过（乱序 1.25/2.5 s 保存后按时间加载，空列表可清空）；in-process 截图验证竖向/横向绿色虚线与旗标（4.2/4.7 s）、Add Bookmark 窗口、Bookmark Organizer（名称/时间/注释/Remove/Close）。`tools/BookmarkProbe.exe` 25 项全过——`Alpha@5.25`/`Beta@7.5` JSON 导出加载、官方 XML `<Bookmarks mode="fmt-abs">`/`<Timestamp>0:05.250.000</Timestamp>` roundtrip、`nt-abs` XML 拒绝、损坏 JSON 与裸数组拒绝、竖向旗标命中 `(3,360)`、点击后 `Source=Bookmark`/状态栏 `Bookmark: Probe mark`、Selection Details 根 `Bookmark: Probe mark` + Time(double Tag)/Comment、右键 Time 菜单含 `Remove Bookmark Probe mark`、删除后选择清空、导出 1 条/内容正确、导入 1 条/重复导入 0 条/官方 XML 导入 2 条、越界 `-5`/`9999` 钳到 trace 起止、非法导入保持 2 条、Organizer 选中 `Later` 触发跳转、横向旗标命中 `(638,31)`；截图确认蓝色选中辉光与绿色虚线（输出 `D:\CrawlerLab\output\bookmarks-probe.png`，未纳入仓库）。
- Legend：in-process 截图验证 vertical/horizontal × dynamic/background 四种组合；viewer / 工具栏 Legend / View 菜单三处状态同步（均为 true 或 false）；横向 Background 的 “CPU 0” 标签已避开 “Trace View - Horizontal” 标题。
- Legend 导航：`tools/LegendNavProbe.exe` 6 项全过——Philosopher 0 共 15 实例；从第 3 实例左键回第 2、右键回第 3；首实例左键钳位、末实例右键钳位；清空对象选择后以可见窗口中心为参考，左键选中心前实例、右键再进下一实例。
- 键盘导航：`tools/KeyboardNavProbe.exe` 8 项全过——竖向 Up 选中上一可见事件、Down 下一事件，Left 缩放 0.1→0.2 s、Right 回 0.1 s；横向 Left 选中上一事件、Up 0.1→0.2 s、Down 回 0.1 s。
- Zoom Preset 持久化：`tools/ZoomPresetProbe.exe` 6 项全过——settings.json 预置 “250 us”/“2.5 s” 后启动 MainForm 下拉包含两项；输入 “750 us” 并按 Enter 后加入下拉、settings 对象与重新读取的 settings.json；选择内置 “1.000” 不写入用户预设（3→3，文本格式化为 30.518 ms）。
- Event Log 高级过滤：demo fixture 基线 197,206 行（195,556 事件 + 1,648 context + 2 Start/End）；`include thread` 855、`exclude ^main` 192,289、时间 1.0–1.5 s（相对最早事件）4,916、隐藏 idle 00 196,457、隐藏 Context switches 195,558；Start/End 行始终保留，故所有过滤结果相对旧基线 +2。非法正则/时间返回错误且保持上一次结果。窗体 Apply 实测 85 行、hiddenCategories=1、hiddenActors=1；对话框与 Event Log 头部 Advanced 按钮已截图验证。
- Event Log 过滤器保存/加载：`tools/EventLogFilterIoProbe.exe` 6 项全过——Include `thread\\nqueue`、Exclude `^idle`、Before `0:01.000.000`、After `0:02.000.000`、HiddenCategories `User events`、HiddenActors `Philosopher 0` 保存为 242 B JSON 后，新窗加载的对话框状态与 panel 已应用状态均一致；非法 JSON 被拒绝且不改变当前状态。
- Event Log 快捷类别：`tools/EventLogCategoryProbe.exe` 10 项全过——基线 197,206；隐藏 Service 后 2,810（Service 194,396）、恢复 197,206；隐藏 Info / notice 后 196,046（Info 1,160）、恢复；demo 无 User events（0）；按钮勾选状态与高级过滤 Apply 双向同步。
- View Presets：`tools/ViewPresetProbe.exe` 10 项全过——store roundtrip（Alpha 1.25–2.5、Beta 3–4）、损坏 JSON 返回空、MainForm 启动加载 2 条、ApplyViewPreset 后 ViewRange 精确 3.0–4.0、StoreViewPreset 新增 Gamma 并持久化、同名 gamma 忽略大小写替换、View Presets 菜单列出 gamma；状态预设应用后 Vertical=False、Mode=Flat、TimeFormat=Ticks、TimeOffset=Absolute。
- Docked Legend：`tools/DockedLegendProbe.exe` 9 项全过——10 个 actor 行、idle 00/prio 40、勾选框与 `actor.Visible` 同步、隐藏触发 `viewer.VisibilityChanged`、`RefreshActors` 原位保留行、viewer 恢复勾选、清除 trace 清空；380×420 截图确认色块/名称/优先级列（输出 `D:\CrawlerLab\output\docked-legend.png`，未纳入仓库）。
- 竖向时间滚动条：`tools/TraceScrollbarProbe.exe` 10 项全过——初始 Visible、thumb 在末端（max 13958/large 100）、2 s 窗口 Value/LargeChange=2000、`SurfaceWidth`=940−17、`scroll.Value=5000` 后 ViewRange.Start=trace.Start+5（5.501373）、WindowSeconds=1 时 LargeChange=1000、Fit 隐藏、横向隐藏/竖向恢复；截图确认右侧 scrollbar 与时间标签不重叠（输出 `D:\CrawlerLab\output\trace-scrollbar.png`，未纳入仓库）。
- 横向右侧图例：`tools/HorizontalLegendProbe.exe` 16 项全过——1000×620 Dynamic 时 `_scheduleLeft=0`、`_scheduleRight=780`（=1000−12−168−40），事件字段 0..780；图例列出全部 10 个 actor（10 个复选框 + 10 个名称命中区）；顶部名带 band=124/top=28/dataTop=156，Show Actor Names 关闭后 band=0/dataTop=28；点击 idle 00 复选框隐藏后 `VisibilityChanged` 触发、再点恢复；点击 Philosopher 0 名称区选中该 actor 实例；`_horizontalLegendBounds` 820×28/168×558 且 `_legendRows` 10 行；`ShowNoneActors/ShowOnlyActor/ShowAllActors` 分别 0/1/10 可见并各触发一次 `VisibilityChanged`；右键菜单（含 actor）为 `Show All|Show None|Show Only Philosopher 0`、空白处仅 2 项；在图例行上模拟右键 down/up 设置并清除 `_legendMenuPending` 且不抛异常（菜单在 MouseUp 显示，关闭不 Dispose，避免 `SelectPreviousToolStrip` 的 ObjectDisposedException）；Background 后 `_scheduleRight=988`（=1000−12）、无复选框、10 个泳道名字命中区。截图 `D:\CrawlerLab\output\horizontal-legend-dynamic.png`、`horizontal-legend-background.png`（未纳入仓库）。`TraceHScrollbarProbe` 10 项、`LabelAnimationProbe` 7 项、`KeyboardNavProbe` 8 项、`InstanceLinesProbe` 4 项、`LegendNavProbe` 6 项回归通过。
- 横向时间条：`tools/TraceHScrollbarProbe.exe` 10 项全过——初始 HScroll 可见/VScroll 隐藏、2 s 窗口 Value/LargeChange=2000、SurfaceHeight=740−17、`h.Value=5000` 后 ViewRange.Start=trace.Start+5、WindowSeconds=1 时 LargeChange=1000、Fit 隐藏、竖向切换显示 VScroll/隐藏 HScroll、横向恢复；截图确认底部时间条与右上窗口起止标签不重叠（输出 `D:\CrawlerLab\output\trace-hscrollbar.png`，未纳入仓库）。
- Statistics Report：`tools/StatisticsReportProbe.exe` 11 项全过——demo HTML 含 196,812 records、Zephyr-v3.0.0、Philosopher 0/idle 00、Warnings None、2 bookmarks、HTML 转义（`&lt;mark&gt;`/`&amp;`）、idle CPU `88.04 %`；Report Viewer `CurrentHtml` 6,772 字符、标题 `Statistics Report - demo_zephyr.psf`、`Print...` 按钮与 `PrintReport` 方法存在；Chrome 1200×1000 截图确认 Summary/Actor 表（输出 `D:\CrawlerLab\output\statistics-report.html/.png`，未纳入仓库）。
- 菜单加速键：`tools/MenuAccelProbe.exe` 12 项全过——`&File` / `&View` / `&Events` / `F&ind` / `&Bookmarks` / `&Layout` / `Vie&ws` / `&Trace` / `T&ools` / `Wi&ndow` / `&Help` 全部匹配，Alt 字母 F,V,E,I,B,L,W,T,O,N,H 唯一。
- User-event printf：`tools/UserEventPrintfProbe.exe` 25 项全过——`%d`/`%-6d`/`%08X`/`%+d`/`% d`/`%.3d`/`%#x`/`%c`/`%p`/`%ld`/`%lld`/`%f`/`%8.2f`/`%05d`/`%s`（对象表与回退）/`%%`/未知 `%q`/缺参/`%u`/`%o`；width/precision 上限 4096（`%999999999d` 长度 4096、`%.999999999d` 长度 4096）；端到端 1/2 参数记录输出 `[MyChannel] value 42`、`[MyChannel] f=1.000000 d=7`。
- New Window：`tools/NewWindowProbe.exe` 2 项全过——`CreateNewWindow` 返回独立 MainForm；File > New Window 绑定 Ctrl+N。
- Shift+点击测量：`tools/ShiftMeasureProbe.exe` 4 项全过——事件选择锚点 2.507904→3.507904、playhead 5.501373→6.001373、视图起点 2.501373→3.501373、无锚点用 ViewStart 1.501373→2.501373；区间右键菜单新增 Measure.../Clear Selected Interval。
- Measure 防抖：`tools/MeasureDebounceProbe.exe` 7 项全过——Start/End 计时器 250 ms；初始 `1.501373..2.501373`；编辑后未到 250 ms 不应用、timer 运行；400 ms 后 `_start=3.501373` 且背景恢复；输入 `not a clock` 后 Salmon 且 `_start` 不变；输入 End 后立即 Apply 刷新未决编辑得到区间 `3.501373..4.501373`；截图 `D:\CrawlerLab\output\measure-debounce.png`（未纳入仓库）。
- Actor 管理：`tools/ActorManageProbe.exe` 6 项全过——idle 00 下移后顺序 `TzCtrl,idle 00,Philosopher 0`、grid 行 1 同步、上移恢复；颜色 `0xFF123456`；MainForm 写入 `ActorColors[idle 00]=0xFFFF0000` 并重新读取 settings.json 验证持久化。
- Select Actors：`tools/SelectActorsProbe.exe` 12 项全过——标题 `Select Actors`、3 actor 按优先级 `ISR/worker/idle`、初始勾选 `1/0/1`、SelectedActors `ISR/idle`、全不选 0、勾选 worker 1、全选 3；Actors 菜单含 `Select Actors`；MainForm 应用 `idle 00/TzCtrl` 后仅 2 个可见、菜单 `Actors (8 hidden)`、状态栏 `2 actor(s) selected`、Docked Legend 勾选 2、恢复全部后文本 `Actors`；截图 `D:\CrawlerLab\output\select-actors.png`（未纳入仓库）。
- 64-bit PSF：`tools/Psf64FixtureProbe.exe` 13 项全过——合成 428 B v14 options 0x8 fixture，wordWidth 8、句柄 `0x1_0000_0000`/`0x2_0000_0000`、2 entries、13 records；`PsfTraceLoader` 得到 main/idle 2 actors、main stack 1024、0–0.25 s、3 fragments、3 switches。
- Window 菜单：`tools/WindowMenuProbe.exe` 4 项全过——`Wi&ndow` 存在、动态列表 5 项（New/Close/分隔符 + 2 windows）、两个窗口标题均为 `ZTrace Studio - demo_zephyr.psf`、标题含 trace 名。
- Navigation Bar：`tools/NavigationBarProbe.exe` 4 项全过——52 px 可见、`CenterAtFraction(0.5)` 视图中心 7.480530、`0.25` 中心 3.990952、截图确认底部缩略条与蓝色视口矩形（输出 `D:\CrawlerLab\output\navigation-bar.png`，未纳入仓库）。
- Session Description：`tools/SessionDescriptionProbe.exe` 6 项全过——store roundtrip `line1\nline2`、空文本清除、Statistics Report 含 `Session &lt;note&gt;`、Trace Overview 节点 `Session Description: Session <note>` 与详情标题/行、`SessionDescriptionForm` 默认值 `abc`。
- Filter 面板：`tools/FilterPanelProbe.exe` 18 项全过——基线 10 actors、树根 `Tasks:9/ISRs:1` 且均勾选；取消 Tasks 组后仅 ISR 可见，恢复后 10；取消 `Philosopher 0` 子节点后 actor 不可见且 Tasks 组保持勾选（表示仍有选中项）；搜索 `Phil` 树仅 Tasks:6，搜索 `Zephyr` 仅 ISRs；清空回 10；None 隐藏 10 actors/全部类别、All 恢复；ApplyState 隐藏 `Philosopher 0` 与 `Notice` 并同步树勾选；Save/Load JSON roundtrip；CaptureState 含两项 hidden；截图 `D:\CrawlerLab\output\filter-panel-tree.png`（未纳入仓库）。
- Event Log 列/导出：`include thread` 855 行导出 CSV 共 856 行（含 header），首行 `"Timestamp","Actor","CPU","Event Text"`；过滤时首条数据为 `=== Trace Start ===`（边界行不参与过滤，时间 `0:00.000.000`），`thread "main"` 引号正确转义；隐藏 Timestamp/Actor 后 TEXT 首行为 `CPU<TAB>Event Text`；CPU 列已截图验证。
- 时间格式：TimeFormatProbe 验证 demo（start `0.501373291`、tick `30.517578 us`）Human Readable 起点 `0:00.000.000`、+1 ms `0:00.001.000`；Native Ticks 起点 `0`、end `457386`；Relative Last Event 最后事件 `1`、首事件 `-457385`；Absolute 起点 `16429`；自定义 zero 后 `-0:01.000.000`/`0:00.000.000`；解析 "0:00.000.000"/"0"/"1,000" 均回到绝对秒。MainForm 的 SetTimeFormat/SetTimeOffset 调用后无异常，Trace View 导出显示整数 tick 轴标签；默认相对时间截图已验证。
- Event Index：`tools/EventIndexProbe.exe` 12 项全过——196,812 条 RecordStamp；起点索引 `0`、末尾 `196811`；中间索引 `98406` 解析回 `8.127472`、格式化 roundtrip 稳定；`999999`/`-1`/`abc` 拒绝；Absolute offset 下起点仍为 `0`；无 stamps 配置回退 Human Readable（`0:00.000.000`）且整数解析失败；MainForm 的 Event Index 菜单启用，Event Log 首行 Timestamp 为 `0`；Event Index 下 3 个 Time Offset 项全部禁用，切回 Human Readable 后恢复启用；截图 `D:\CrawlerLab\output\event-index.png`（未纳入仓库）。
- CPU Load 高级项：CpuLoadProbe 导出 900×420 的 Histogram、Polygon、Polygon (Per Channel)、手动 Y=50% 截图（Per Channel 自动轴 8.02%）；模拟在空白处拖拽 120 px 得到 Trace View 区间 `14.409686..14.425991`，单击空白后区间清除；Configure Y-Axis 窗体 Auto=false/75% 读回正确。
- CPU Sync：`tools/CpuSyncProbe.exe` 11 项全过——初始 Sync=true、菜单勾选、SplitButton 高亮 Highlight；主按钮关闭后 false/Transparent，菜单点击恢复 true；下拉含 `Sync with Trace View` 与 `Reset all views to default View Port`；预置 viewer 2.501–3.501、CPU own 5.501–6.501、Graphs Zoom；Reset 后 viewer `0.501373..14.459686`、CPU own 同范围、Graphs Range 同范围、状态栏 `All views reset to default View Port`；toolbar 3 项（SplitButton + Resolution/CPU 0 host）；截图 `D:\CrawlerLab\output\cpu-sync.png`（未纳入仓库）。
- Actor Instance Graphs：demo 464 instances；默认主 actor Philosopher 1（18 实例），Execution/Response/Fragmentation 18 点、Separation/Period 17 点；点选第一点触发 InstanceRequested（start 0.541）；图例勾选 TzCtrl 后 18→19 点；Zoom span 13.958→6.979、Fit 回 13.958；MainForm 标题 `Actor Instance Graphs - Philosopher 1`，Views 打开后 Visible/Docked，Sync 关闭时范围 0.501..14.460，开启 Sync 后跟随 Trace View（3.991..5.991）。视图截图已用真实窗口验证。
- Export Actor Data：ActorDataProbe 全量导出 10 actors / 464 instances / 646 行，首个块 Task idle 00（603 fragments），含 Execution/Response 统计与 TAB 表头；仅选 Philosopher 1 + Zephyr ISR 时 2 actors / 410 instances，SPACE 表头与对齐正确；对话框默认 10/10 选中，`Starts with`/`Contains` 与 TAB/SPACE 分组互不影响，`Phil` 过滤 6 项、`Contains 'opher 2'` 过滤 1 项，截图已验证。
- Trace Warnings：demo 基线 0；WarningsProbe 把中段起记录 count +2 后得到 1 条 `expected 32871, got 32873`（time 8.127472、offset 0x111450），视图 Timestamp `0:07.626.099`、CPU 0、Offset 0x111450，row/双击事件与截图验证通过。
- Trace Overview：demo 元数据 source 全路径、Platform `Zephyr-v3.0.0`、PSF `0x0A`、word 4、records 196812、freq 32768 Hz、objects 16；注入 2 warnings/2 bookmarks 后树计数正确，Timeline 0:00.000.000/0:13.958.313，Warnings 0:01.000.000/0:02.000.000，Bookmarks 0:00.500.000/0:01.500.000，窗口截图验证。
- Event Log Start/End 与标记：probe 验证首/末行为 `=== Trace Start ===`（0.501373 s）/ `=== Trace End ===`（14.459686 s），关闭 Show Start and End 后回到 197,204 行；截图验证 Event Text 左侧事件类型色条与文本不重叠，Actor 列隐藏时 actor 标记生效。
- 工作区/布局：`tools/WorkspaceProbe.cs` in-process 验证 settings.json 的 Large/Compact/横向/Flat/背景图例/Small Markers/Auto hide 与 Event Log 列显隐/Sync 恢复；Recent Traces 菜单与 `--open` 正确写入并置顶（缺失路径提示后移除）；Trace View PNG 导出（1121×616）；启动 autosave 恢复、Reset/命名布局换新 DockPanel 后 6 个内容、布局外的 Stack Usage 保持 detached 且可经 ShowPanel 重开；Manage Layouts 列表 Default 列已截图。
- 截图验证：`tools/capture_window.ps1 -Arguments "--live --horizontal"`（或 `--open <file>`）。

## 工作约定

- UI 几何/行为以官方反编译结果和 `docs/design` 为准；不要自创样式，不要缩小/折叠隐藏 actor 的列。
- 修改 PSF/snapshot 解析后必须用两个官方 fixture 回归；修改直播链路后至少验证一次 `live.psf` 增长与停止。
- 提交信息用中文；提交前 `dotnet build` 通过，且先退出 ZTraceStudio 以免 exe 被锁。
- 不提交截图、采集文件、探针 exe；`*.png`、`tools/*.exe` 已在 .gitignore。
- 实时采集依赖固件的 `START_FROM_HOST` 与 stop/start 握手；OpenOCD 必须用 `stlink-dap`，`rtt polling_interval 5`。
- 当前基线：`v1.0.0`（2026-12-02，单核内部发布；包含 Trace Overview 等上述功能）；提交与发布日期以 `git log` / tag 为准。2026-12-04 的 `work/2026-12-04-agent` 分支增量（Event Index、标签 750 ms 动画、Performed Events、User Events、Object List、Live Configuration/ELF、官方 fmt-abs Bookmark XML、Filter Tasks/ISRs 树等）尚未发版。
