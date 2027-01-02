# P2 implementation progress

Started: 2026-12-06. Target: attempt to close the remaining P2 items in
small, probe-verified increments; update this file after every increment.

## Recently closed (before this run)

- Communication Flow: Select Objects, Hide, Show All Connected/Only,
  interval range, Full Trace Range.
- Filter: object groups + tri-state, cross-object-view filtering,
  User Event Channels filtering, JSON HiddenObjects/HiddenChannels.
- User Event Signal Plot: Basic Channels mode, channel filtering.
- Actor colors: official Spectrum/Classic/Custom.

## Remaining P2 checklist

### Trace View

- [ ] Split / Merged / Per-Core / Per-Group Gantt / Vertical Looping.
- [x] Flat leader geometry (vertical Flat anchors label connectors on the
      pooled centre lane; Gantt keeps the actor-column anchor).
- [ ] Per-field DisplayMode (Compact/Merge real semantics).
- [ ] Per-field DisplaySize / marker toggles / field header buttons.
- [ ] Secondary (cross-instance) 40 px label slots.
- [ ] Official horizontal content scrollbar (m_b).
- [ ] Interval channels/sets, state-machine fields, Add Interval, interval
      highlighting, Compress State Machines.
- [ ] Field types: Actor Names / Metrics / Async Event / External Data,
      Write Fields to Log.
- [x] Field actor ordering (Move Up/Move Down in Field Setup).
- [ ] Overlays: Data Event Markers, Activated By.
- [x] Canvas actor menu: Actor Overview and Instance Details open Actor
      Overview and focus the actor / containing instance.
- [ ] Canvas object views: Object Statistics; instance overlap and
      activation commands.
- [ ] Group Actors By Process.
- [ ] Horizontal per-instance actor names density, top axis text labels,
      pagination/grid geometry.

### Finder

- [ ] Exact Quick Help layout/config; official generated help pages.

### Analysis panels

- [ ] Selection Details: Triggered by/Triggers, Extended Information,
      Send/Receive/Entry-Exit/State Machine actions.
- [ ] Actor Overview: complete actor selector, official wide layout,
      shared Instance Details tree builder.
- [ ] CPU Load: per-CPU / All CPUs, multi-target sync.
- [x] Object Utilization: multi-object state chart + right-side legend
      (All State Objects); state-machine/raw-state semantics remain.
- [x] Communication Flow: semaphore-as-lock hexagon rule (same actor
      give+take); exact geometry remains.
- [ ] Heap Utilization: Per Heap grouping, xTraceHeap events, official
      EntryOptions.Heap fixture.
- [ ] Report Viewer exact layout/PDF.
- [ ] User Event Signal: official standalone channels page, per-view
      filtering, exact grid/keyboard behavior, legend geometry.
- [x] Signal Templates Reset Templates (restores defaults and saves).
- [ ] Application Warnings data source.
- [ ] Event Log: official User/Service/Info/Raw/Log categories, Raw
      events, per-view/sync filter state.
- [x] Event Log Sources user-event channel hierarchy (`HiddenChannels`).
- [x] Event Log quick filter Apply semantics (button/Enter; no live
      keystroke filtering).
- [ ] Filter: official Heap/EventGroup/MessageBuffer/StreamBuffer/Task
      groups, Filter for View/sync groups, per-view state.
- [ ] Layouts installed with the app.
- [x] Official `.layout` ZIP container (WindowLayout.layout + metadata;
      XML is our DockPanelSuite format, official XML unverified).
- [ ] Multiple trace documents / side-by-side comparison.
- [x] Legend layout dialog (Select Legend Layout form, top View and
      canvas View menus; previews drawn internally).

### Data layer

- [ ] Fully incremental projection (current only record parsing is cached).
- [ ] Mid-stream TimestampConfig (0x002).
- [ ] Multi-core: per-core current task, per-core views, .psfs multi-core.
- [ ] Zephyr syscall extension / mid-stream extension tables.
- [ ] Kernel object state model (priority, InstanceEnd, queues/heaps).
- [ ] Snapshot acquisition workflow (record/halt/resume/reset).
- [ ] Capture config: ELF auto-discovery, H723ZG firmware, remote host.
- [ ] Event-loss diagnostics / RTT SKIP reporting.
- [ ] Large-trace preview / partial loading / memory estimate.

## This run's batch log

- [x] Batch 0: progress tracker (this file).
- [x] Batch 1: Select Legend Layout dialog, MainForm + canvas View menu
      entries, `LegendLayoutProbe` 6/6, screenshot `legend-layout.png`.
- [x] Batch 2: Field Setup actor ordering (Move Up/Move Down),
      `FieldSetupProbe` 16/16, lanes follow persisted actor order.
- [x] Batch 3: Communication Flow semaphore signal/lock shape semantics,
      `CommunicationFlowProbe` 43/43.
- [x] Batch 4: Event Log advanced Sources "User event channels" root,
      `HiddenChannels` JSON roundtrip, EventLog + channel filter tests.
- [x] Batch 5: Layout `.layout` ZIP export/import (official entry name),
      `LayoutArchiveProbe` 5/5, `System.IO.Compression` reference.
- [x] Batch 6: Signal Templates Reset Templates button + persistence,
      `UserEventSignalProbe` templates 4/4.
- [x] Batch 7: Object Utilization All State Objects multi-curve + legend,
      `ObjectUtilizationMultiProbe` 7/7, screenshot `object-states-all.png`.
- [x] Batch 8: Event Log quick filter Apply button/Enter semantics,
      `EventLogProbe` pending/apply counts; screenshots `eventlog-apply.png`.
- [x] Batch 9: vertical Flat label leader now anchors on the pooled centre
      lane (`EventLeaderAnchorX`); actor context menu's Actor Overview /
      Instance Details now open Actor Overview and focus the actor / the
      instance at the menu context time. `FlatLeaderObjectMenuProbe` 10/10,
      screenshot `ztrace_flat_leader_probe.png` (temp).

## Run summary

Closed in this run: legend layout dialog, field actor ordering, semaphore
lock/signal shape, Event Log channel sources, `.layout` ZIP, Signal
Templates reset, Object Utilization multi-object legend, Event Log quick
filter Apply semantics.

Remaining P2 is dominated by large/model-bound items: Trace View
Split/Merged/Per-Group/Per-Core layouts and per-field settings, interval
and state-machine fields, activation/object-state-dependent Selection
Details and overlays, Filter-for-View/sync groups, multi-core semantics,
fully incremental projection, snapshot acquisition, and official-format
pixel/layout alignment (Report/Finder/horizontal details).
