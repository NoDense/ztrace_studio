# ZTrace Studio 1.0.0

Internal Tracealyzer-compatible trace viewer for Zephyr / Percepio TraceRecorder.
This release targets single-core traces and the existing F411RE / H723ZG
workflows.

## Requirements

- Windows 10/11
- .NET Framework 4.8
- OpenOCD + ST-Link only for live RTT capture

## Highlights

- Flat `.psf`, `.psfs` snapshot and raw RAM-dump loading; Save Trace As.
- Live RTT capture with OpenOCD start/stop handshake, reconnect, reset
  recovery, recording and save.
- Vertical/horizontal Trace View, Gantt/Flat, display sizes, dynamic or
  background legend, empty-column hiding, zoom/pan/playhead, interval
  selection and Measure.
- Event Log with categories, advanced regex/time/source filters, Start/End
  rows, event-type/Actor markers, column visibility, navigation sync and
  CSV/TAB export.
- Finder, Bookmarks, Selection Details, Actor Overview, CPU Load Graphs
  (Histogram/Polygon/Per Channel, Y axis, interval drag), Stack Usage,
  Actor Instance Graphs, Trace Warnings and Trace Overview.
- Time Format/Offset (Trace Time, Native Ticks; relative earliest/last,
  absolute, custom relative zero).
- Layouts with default layout, Manage Layouts, remembered layout; display
  settings, Recent Traces, drag-and-drop opening and Trace View PNG export.
- Tools > Export Actor Data (TAB/SPACE, statistics summary).

## Known limitations

- Single-core only. Multi-core traces and LPC55S69 are not supported in 1.0.
- Live view keeps a rolling history (currently about 20 seconds of raw
  records); use Record to keep a complete `.psf`.
- Kernel-object analysis views (Object History/List/Utilization, Heap,
  Service Call, Statistics report) are not included.
- Layouts use `.layout.xml` under `%APPDATA%\ZTraceStudio`, not the official
  Tracealyzer `.layout` ZIP format.
- Some horizontal-view and field-setup details are simplified compared with
  Tracealyzer 4.12.
- Application warnings are not modeled; Trace Warnings currently reports
  event-counter gaps from the recorder stream.

## Install

Extract the ZIP and run `ZTraceStudio.exe`. The bundled
`assets\demo_zephyr.psf` is used as the default demo trace.

## Third-party notices

- DockPanelSuite and ThemeVS2015 (MIT) — docking UI.
- Newtonsoft.Json (MIT) — settings/layout serialization.
- Percepio TraceRecorder for Zephyr (Apache-2.0) is used by the firmware that
  produces traces. This package contains no Percepio binaries, resources or
  source code, and is not affiliated with or endorsed by Percepio.
