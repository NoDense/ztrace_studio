# ZTrace Studio

ZTrace Studio 是一个面向嵌入式 RTOS 的 trace 采集、查看与分析工具，运行于 Windows 桌面。

## 功能

- **多种数据来源**：flat `.psf`、`.psfs` snapshot、原始 RAM dump（`.bin`），以及通过 OpenOCD RTT 的实时采集；支持保存与录制为 `.psf`。
- **时间戳兼容**：PSF timestamp type 1–6（free-running、OS timer、custom periodic，递增/递减）。
- **实时采集**：自动启动 OpenOCD、RTT stop/start 同步、断线/目标复位后自动重连、滚动解析与录制；裁剪历史时保留 actor 元数据，实时 Event Log 保留最新 100k 行。Trace > Live Configuration... 可配置 host/port/channel、RTT 控制块（可自动从 firmware ELF 的 `_SEGGER_RTT` 解析）、adapter/polling、OpenOCD interface/target、采集缓冲（2–16 MB）。
- **自动落盘与分段回放**：Connect 后自动把完整原始 PSF 顺序写到 `Live capture folder`（首次 Connect 选择并记住，通常沿用上次 PSF 所在盘），live 内存仍只保留最近尾部；Disconnect 后不弹选择框，自动加载上一视口所在段并进入回放，所有回放段共用整份归档时间轴（切段不重置时间零点），早期被 30k Label 上限裁掉的标签也能从磁盘重新读出。段只是内部加载单位（≤10 s / ≤20,000 records），用户无需选段：滚轮、拖动或滚动条到当前已加载范围边界时自动加载相邻段并接续视口（滚轮/拖动需用尽 20% overscroll 余量才触发，避免切段后反向一格立即乒乓跳回）。回放滚动条映射整份归档的全局时间轴（最大范围与位置不随段切换重置），拖到未加载时间会自动定位并加载对应段；缩放到当前段完全可见时滚动条按原行为隐藏，缩回后恢复；缩放窗口需求超过当前段、或单段模式下按 Fit 时，自动加载整份 PSF 进入整档模式，Measure 可选整档时间，之后滚轮不再切回单段粒度。同目录 `.zti` v8（GZip JSON）sidecar 保存分段表、每段 checkpoint（时间、文件偏移、当前 actor、timestamp 状态、当时对象元数据、ISR 栈、open fragment starts、instance tracker 状态、heap tracker 状态）及分段统计。索引由流式 builder 构建（不整文件读入），live 期间后台增量消费，Disconnect 收尾写盘；加载段只读文件头/entry table + 切片，不再扫整份 PSF。缺失/损坏/过期的索引自动重建；≥4 MB 或已有 `.zti` 的 `.psf` 经 File/Open 也直接自动进入回放。live 期间约每 3 秒原子保存带 `Resume` 状态的 partial `.zti`，异常退出后下次打开可从最近记录边界续建为完整索引。
- **Trace View**：竖向/横向布局、Gantt/Flat 模式、缩放、平移、Fit/Follow、playhead、可见窗口时间标签、事件标签 750 ms ease-out-sine 位移动画、时间区间选择与 Measure、多选与右键菜单；横向右侧 Dynamic 图例支持勾选显隐与右键 Show All / Show None / Show Only。
- **显示设置**：Display Size（Minimum/Small/Medium/Large）、Dynamic / Background Legend、Show Actor Names / Show Events / Show Bookmarks、Small Fragment Markers、Event Hotspots、Instance Lines、Hide Inactive Actors（Always/Never/Auto）；显示选项与横竖/Gantt/Flat、Event Log 列显隐随设置持久化。
- **时间显示**：Trace Time / Native Ticks / Event Index 格式；相对最早/最后事件、绝对偏移与自定义 Relative Time Zero，统一作用于所有视图与时间输入。
- **事件视图**：事件标签、Event Log、事件类型与 Actor 过滤（Tasks/ISRs 分组树）、高级过滤（正则 include/exclude、时间范围、Sources 树）、Trace Start/End 边界行、事件类型/Actor 色条标记、列显隐（Timestamp/Actor/CPU）与 CSV/TAB 导出，日志与画布双向选择联动。
- **User Events (custom)**：用户事件文本日志，Timestamp / Actor Name / Tab Separated 格式、文本/正则/大小写过滤、Export / Export All，点击与 Trace View 双向选择。
- **函数级 instrumentation**：Percepio `fn` 通道的 User Event（`enter 0x...` / `exit 0x...`）用 Live settings 的 FirmwareElf 解析为函数名，在 Trace View 黄色标签与 Event Log 中显示 `[fn] enter xMetrics_Step` 等；未提供 ELF 时保留原始十六进制地址。离线打开 PSF 也使用已保存的 FirmwareElf。
- **查找**：Quick Finder（Ctrl+F）在活动视图顶部浮动搜索，实时显示匹配计数与 Time/Text/Description 下拉，支持 pin、D 分离到完整 Finder、cheat sheet 与 F3/Shift+F3 导航；完整 Finder（Views > Finder）提供 Quick Help、事件/实例/时间戳/区间与 help/view 帮助主题搜索、全量虚拟结果列表，并与画布/日志选择联动。
- **Bookmarks**：添加命名/注释书签、绿色画布标记、Selection Details 树、右键 Remove、Bookmark Organizer 跳转，支持自有 JSON 与官方 `fmt-abs` `.bmkxml` 导入/导出，并按 trace 保存。
- **选择详情**：实例指标（Execution/Response/Fragmentation/CPU Usage、Separation/Period）、上一/下一实例导航、优先级变更历史、区间用量、Bookmark / Selected Interval / Selected Time 节点。
- **Actor Overview**：Actor 选择器、实例表、Instance Details、Performed Events（Previous/Next、文本过滤）。
- **Performed Events**：当前 actor 的事件列表、Previous/Next、事件文本过滤、事件计数，点击/Enter/双击与 Trace View 联动。
- **Object List**：PSF 内核对象（Thread/ISR/Mutex/Semaphore/MessageQueue 等）类型、名称、句柄、优先级与栈。
- **Object History**：对象服务事件与线程优先级变更时间线，双击跳转；Actor Overview 的 Instance Details 增加 Priority Changes 历史。
- **Blocking Time Graph**：按实例显示阻塞时间（Response−Execution）散点，支持 actor 聚焦、Sync、缩放与实例选择。
- **Service Call Intensity**：按时间切片统计内核服务调用次数的直方图，支持 Sync、切片数与 Fit。
- **Service Call Block Time**：按时间切片汇总实例阻塞时间（Response−Execution）的直方图，共享 Sync/切片/Fit。
- **Object Utilization**：按时间切片统计所选内核对象的事件活动，支持对象/切片切换。
- **CPU Load Graphs**：按时间窗口切片、分辨率切换、Histogram / Polygon / Polygon (Per Channel)、Configure Y-Axis、拖拽区间选择、tooltip、选择、缩放与 Trace View 视口同步。
- **Actor Instance Graphs**：Execution/Response/Interference/Fragmentation/Separation/Period 散点图、Actor 图例过滤、Sync、缩放、点选联动 Trace View。
- **Trace Warnings**：counter gap 的 Timestamp/CPU/Message/Offset 列表，双击跳转对应时间。
- **Trace Overview**：trace 元数据、PSF Header、Timeline、Warnings、Bookmarks 树与右侧详情列表，支持复制节点。
- **Stack Usage**：0x0EA 未用栈采样曲线、actor 图例、Sync 跟随 Trace View 可见时间范围。
- **字段分组**：View > Add Field / Setup Fields 管理命名字段、字段顺序与 actor 分配，配置持久化并在横向图例/字段分隔线中显示。
- **界面布局**：可停靠面板、面板显隐、布局保存/恢复、Manage Layouts（新建/重命名/移除/设默认）、默认布局与 Clear Default Layout、窗口位置记忆。
- **文件工作流**：Recent Traces 最近打开列表、拖放 `.psf/.psfs/.bin` 打开、Export Trace View Image（PNG）、Tools > Export Actor Data（Actor 多选/过滤、TAB/SPACE、统计摘要）。
- **命令行**：`--live` 实时连接、`--horizontal` 横向启动、`--open <file>` 启动时打开 trace、`--elf <zephyr.elf>` 为本次实时采集从对应固件 ELF 自动解析 `_SEGGER_RTT`（不写回配置）。

## 构建

```bash
dotnet build ZTraceStudio.sln
```

产物：

```
src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe
```

## 运行

```bash
src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe
src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe --open trace.psf
src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe --live --horizontal
src/ZTraceStudio/bin/Debug/net48/ZTraceStudio.exe --live --elf D:/zephyr_app/build_alarm_manager_percepio/zephyr/zephyr.elf
```

## 目录

```
src/ZTraceStudio/
  Controls/        Trace View、CPU Load 等自绘控件
  Dock/            DockPanelSuite 面板与布局持久化
  Live/            OpenOCD RTT 启动器与实时会话
  Model/           trace 模型与过滤/显示设置
  Psf/             PSF / snapshot reader 与投影
  Theme/           自绘图标
tools/             开发辅助工具（PSF 探针、截图、恢复测试）
```
