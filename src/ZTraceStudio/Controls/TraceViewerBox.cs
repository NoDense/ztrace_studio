using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// GDI+ trace surface. The visual model follows Percepio Tracealyzer:
/// a CPU scheduling field with one fixed-width column per actor, a dynamic
/// legend with rotated names, an optional SystemState interval field, and an
/// event field with color-coded, pointed labels connected by curved leaders.
/// </summary>
public sealed class TraceViewerBox : Control
{
    // Geometry extracted from the official Tracealyzer 4.12 implementation.
    private const int HeaderHeight = 24;
    private const int LegendHeight = 132;
    private const int FieldHeaderHeight = 16;
    private const int AxisWidth = 86;
    private const int BarLeftPad = 4;
    private const int FieldGap = 40;
    private const int StateColumnWidth = 20;
    private const int StateBarWidth = 16;
    private const int LabelSlotPrimary = 30;
    private const int LabelSlotSecondary = 40;
    private const int LabelEdgeGap = 4;
    private const int LeaderTangent = 35;
    private const double LabelMinStep = 24;

    private static readonly Color SurfaceColor = Color.White;
    private static readonly Color HeaderColor = Color.FromArgb(0xED, 0xF1, 0xF5);
    private static readonly Color TextColor = Color.FromArgb(0x1A, 0x1A, 0x1A);
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);
    private static readonly Color GridColor = Color.FromArgb(0xE2, 0xE6, 0xEB);
    private static readonly Color AxisColor = Color.FromArgb(0xB8, 0xC0, 0xC8);
    private static readonly Color LaneEven = Color.FromArgb(0xF8, 0xFA, 0xFC);
    private static readonly Color LaneOdd = Color.FromArgb(0xEE, 0xF3, 0xF8);
    private static readonly Color HeaderEven = Color.FromArgb(0xF4, 0xF7, 0xFA);
    private static readonly Color HeaderOdd = Color.FromArgb(0xE9, 0xEF, 0xF5);

    private static readonly Color CallFill = Color.White;
    private static readonly Color BlockFill = Color.FromArgb(0xFA, 0x80, 0x72);   // Salmon
    private static readonly Color ReturnFill = Color.FromArgb(0x98, 0xFB, 0x98); // PaleGreen
    private static readonly Color TimeoutFill = Color.FromArgb(0xFF, 0xA5, 0x00); // Orange
    private static readonly Color UserFill = Color.FromArgb(0xFF, 0xFF, 0x00);    // Yellow
    private static readonly Color NoticeFill = Color.FromArgb(0xB4, 0xD2, 0xFF);  // notice
    private static readonly Color ErrorFill = Color.FromArgb(0xCD, 0x5C, 0x5C);   // IndianRed
    private static readonly Color DelayFill = Color.White;
    private static readonly Color ReturnBorder = Color.FromArgb(0x22, 0x8B, 0x22);
    private static readonly Color BlockBorder = Color.Red;
    private static readonly Color TimeoutBorder = Color.Orange;
    private static readonly Color NoticeBorder = Color.Gray;

    private readonly Font _font = new Font("Arial", 8f);
    private readonly Font _fontSmall = new Font("Arial", 8f);
    private readonly Font _fontTiny = new Font("Arial", 8f);
    private readonly Font _fontBold = new Font("Arial", 8f, FontStyle.Bold);
    private readonly Font _fontActor = new Font("Arial", 8f);
    private readonly Font _fontLabel = new Font("Arial", 8f);
    private readonly Font _fontClock = new Font("Arial", 8f);

    private readonly List<LabelHit> _labelHits = new();
    private readonly List<FragmentHit> _fragmentHits = new();
    private readonly List<ActorHit> _actorHits = new();
    private readonly List<CheckHit> _checkHits = new();
    private readonly List<LegendRowHit> _legendRows = new();
    private Rectangle _horizontalLegendBounds;
    private bool _legendMenuPending;
    private Point _legendMenuPoint;
    private TraceActor _legendMenuActor;
    private ContextMenuStrip _legendMenu;
    private ContextMenuStrip _viewMenu;

    private DemoTrace _trace;
    private double _windowSeconds = 0.1;
    private double _viewEnd;
    private bool _follow = true;
    private bool _vertical = true;
    private TraceViewMode _mode = TraceViewMode.Gantt;
    private double? _archiveRangeStart;
    private double? _archiveRangeEnd;

    private readonly List<TraceSelectionEventArgs> _selections = new();
    private bool _ctrlAtMouseDown;
    private TraceSelectionEventArgs _selection
    {
        get => _selections.Count > 0 ? _selections[0] : null;
        set
        {
            _selections.Clear();
            if (value != null) _selections.Add(value);
        }
    }
    private TraceEventLabel _hoverLabel;
    private double _currentTime;
    private bool _hasCurrentTime;
    private double? _timeSelStart;
    private double? _timeSelEnd;
    private bool _intervalArmed;
    private bool _intervalDragging;
    private Point _intervalPressPoint;
    private double _intervalAnchorTime;

    private double _dataTop;
    private double _dataBottom;
    private double _scheduleLeft;
    private double _scheduleRight;
    private double _stateLeft;
    private double _stateRight;
    private double _eventLeft;
    private double _eventRight;
    private double _eventTop;
    private double _eventBottom;
    private int _laneHeight = 24;
    private bool _horizontalFieldVisible;
    private double _horizontalBandTop;
    private double _horizontalBandHeight;
    private List<TraceFieldConfig> _fieldConfigs = new();

    private bool _dragging;
    private Point _dragStart;
    private double _dragStartEnd;
    private bool _middleDragging;
    private Point _middleDragStart;
    private double _middleDragEnd;
    private HideInactiveMode _hideInactive = HideInactiveMode.Never;
    private List<TraceActor> _paintVisibleActors;
    private TraceDisplaySize _displaySize = TraceDisplaySize.Medium;
    private TraceFieldDisplayMode _fieldDisplayMode =
        TraceFieldDisplayMode.Gantt;
    private bool _showSmallFragmentMarkers;
    private bool _showEventHotspots = true;
    private bool _showInstanceLines;
    private bool _showDynamicLegend = true;
    private bool _showBookmarks = true;
    private bool _showEvents = true;
    private bool _showActorNames = true;
    private readonly VScrollBar _vScroll = new();
    private readonly HScrollBar _hScroll = new();
    private readonly Dictionary<TraceEventLabel, LabelAnimation> _labelAnim = new();
    private readonly Dictionary<TraceEventLabel, double> _labelLast = new();
    private readonly Timer _labelAnimTimer = new() { Interval = 16 };
    private readonly Timer _zoomAnimTimer = new() { Interval = 16 };
    private const int ZoomAnimationMs = 350;
    private bool _zoomAnimating;
    private double _zoomFromWindow;
    private double _zoomFromEnd;
    private double _zoomToWindow;
    private double _zoomToEnd;
    private int _zoomFrame;
    private int _zoomFrames;
    private bool _syncingScroll;
    private List<TraceBookmark> _bookmarks = new();
    private static readonly Pen SmallMarkerBlack = new(Color.Black, 2f);
    private static readonly Pen SmallMarkerWhite = new(Color.White, 2f);
    private static readonly Color TimeSelectionFill =
        Color.FromArgb(128, 128, 128, 255);
    private static readonly Color TimeSelectionEdge =
        Color.FromArgb(128, 64, 64, 64);

    public TraceViewerBox()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = SurfaceColor;
        SetStyle(ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint, true);
        Cursor = Cursors.Cross;
        TabStop = true;
        // Horizontal time bar: bottom-docked. Added before the VScroll so the
        // VScroll docks first and the HScroll does not run underneath it.
        _hScroll.Dock = DockStyle.Bottom;
        _hScroll.Height = SystemInformation.HorizontalScrollBarHeight;
        _hScroll.Visible = false;
        _hScroll.TabStop = false;
        _hScroll.ValueChanged += HScroll_ValueChanged;
        Controls.Add(_hScroll);
        // Official je.m_c: a right-docked time scrollbar reserving 16 px.
        _vScroll.Dock = DockStyle.Right;
        _vScroll.Width = SystemInformation.VerticalScrollBarWidth;
        _vScroll.Visible = false;
        _vScroll.TabStop = false;
        _vScroll.ValueChanged += VScroll_ValueChanged;
        Controls.Add(_vScroll);
        _zoomAnimTimer.Tick += ZoomAnimTimer_Tick;
        _labelAnimTimer.Tick += (_, _) =>
        {
            if (_labelAnim.Count == 0)
            {
                _labelAnimTimer.Stop();
                return;
            }
            Invalidate();
        };
        VisibleChanged += (_, _) =>
        {
            if (Visible) return;
            _labelAnimTimer.Stop();
            _labelAnim.Clear();
            _labelLast.Clear();
        };
    }

    public event EventHandler<TraceSelectionEventArgs> SelectionChanged;
    public event EventHandler ViewChanged;

    /// <summary>
    /// Raised when a pan/wheel/scrollbar gesture reaches an edge of the
    /// loaded trace. Direction is -1 (start) or +1 (end); archive replay uses
    /// it to load the adjacent section seamlessly.
    /// </summary>
    public event Action<int> ViewBoundaryRequested;
    /// <summary>Scrollbar seek outside the loaded archive section. Time is
    /// absolute on the archive's global timeline.</summary>
    public event Action<double> ViewTimeRequested;
    public event EventHandler VisibilityChanged;

    /// <summary>View > Add Field... / Setup Fields... requested.</summary>
    public event EventHandler AddFieldRequested;
    public event EventHandler FieldsSetupRequested;
    public event EventHandler LegendLayoutRequested;

    /// <summary>Canvas object menu > Object History / Blocking Time.</summary>
    public event EventHandler<TraceActor> ObjectHistoryRequested;
    public event EventHandler<TraceActor> BlockingTimeRequested;
    /// <summary>Canvas object menu > Actor Overview / Instance Details.</summary>
    public event EventHandler<TraceActor> ActorOverviewRequested;
    public event EventHandler<TraceSelectionEventArgs> InstanceDetailsRequested;
    public event EventHandler ViewOptionsChanged;

    /// <summary>Add Bookmark from the canvas context menu (time).</summary>
    public event EventHandler<double> BookmarkRequested;

    /// <summary>Remove Bookmark from the canvas context menu.</summary>
    public event EventHandler<TraceBookmark> BookmarkRemoveRequested;

    /// <summary>Set as Relative Time Zero from the canvas context menu.</summary>
    public event EventHandler<double> RelativeTimeZeroRequested;

    /// <summary>Open the Measure tool from the interval context menu.</summary>
    public event EventHandler MeasureRequested;

    public List<TraceBookmark> Bookmarks
    {
        get => _bookmarks;
        set
        {
            _bookmarks = value ?? new List<TraceBookmark>();
            Invalidate();
        }
    }

    /// <summary>
    /// Official "Empty Columns" setting (jf.r): Never by default. Hides lanes
    /// whose actor has no instance intersecting the visible window; the
    /// choice is per view and is not persisted or written into the Filter.
    /// </summary>
    public HideInactiveMode HideInactiveActors
    {
        get => _hideInactive;
        set
        {
            if (_hideInactive == value) return;
            _hideInactive = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Official View > Display Size (bar 3/7/17/25 px).</summary>
    public TraceDisplaySize DisplaySize
    {
        get => _displaySize;
        set
        {
            if (_displaySize == value) return;
            _displaySize = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Official field Display Mode. Our fields hold one actor, so Compact
    /// renders like Gantt (official single-actor fallback) and only
    /// suppresses hotspots; Merge is not supported.
    /// </summary>
    public TraceFieldDisplayMode FieldDisplayMode
    {
        get => _fieldDisplayMode;
        set
        {
            if (_fieldDisplayMode == value) return;
            _fieldDisplayMode = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool ShowSmallFragmentMarkers
    {
        get => _showSmallFragmentMarkers;
        set
        {
            if (_showSmallFragmentMarkers == value) return;
            _showSmallFragmentMarkers = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool ShowEventHotspots
    {
        get => _showEventHotspots;
        set
        {
            if (_showEventHotspots == value) return;
            _showEventHotspots = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Faint dashed boundaries at each actor instance start.</summary>
    public bool ShowInstanceLines
    {
        get => _showInstanceLines;
        set
        {
            if (_showInstanceLines == value) return;
            _showInstanceLines = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Official View > Show Dynamic Legend. True draws the actor names in a
    /// header above the vertical lanes (or a left name column horizontally);
    /// false draws them inside the lane background, freeing that space.
    /// </summary>
    public bool ShowDynamicLegend
    {
        get => _showDynamicLegend;
        set
        {
            if (_showDynamicLegend == value) return;
            _showDynamicLegend = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Official View > Show Bookmarks (default on).</summary>
    public bool ShowBookmarks
    {
        get => _showBookmarks;
        set
        {
            if (_showBookmarks == value) return;
            _showBookmarks = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Official View > Show Events (default on).</summary>
    public bool ShowEvents
    {
        get => _showEvents;
        set
        {
            if (_showEvents == value) return;
            _showEvents = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Official View > Show Actor Names (default on).</summary>
    public bool ShowActorNames
    {
        get => _showActorNames;
        set
        {
            if (_showActorNames == value) return;
            _showActorNames = value;
            Invalidate();
            ViewOptionsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private DisplayMetrics Metrics => DisplayMetrics.For(_displaySize);
    private int BarThickness => Metrics.BarThickness;
    private int ActorColumnWidth => Metrics.LanePitch;

    /// <summary>
    /// Shared Filter panel state (actor and event-type visibility). Null is
    /// treated as "everything visible" for standalone use.
    /// </summary>
    public TraceFilter Filter { get; set; }

    public DemoTrace Trace
    {
        get => _trace;
        set => UpdateTrace(value, preserveView: false);
    }

    /// <summary>
    /// Replaces the trace model. Live updates pass preserveView=true so a
    /// user's zoom/pan/follow state survives the once-per-second refresh.
    /// </summary>
    public void SetArchiveTimeRange(double? start, double? end)
    {
        _archiveRangeStart = start;
        _archiveRangeEnd = end;
        SyncScrollBar();
        Invalidate();
    }

    public void UpdateTrace(DemoTrace trace, bool preserveView)
    {
        StopZoomAnimation();
        double previousEnd = _viewEnd;
        bool wasFollowing = _follow;

        _trace = trace;
        _selection = null;
        _hoverLabel = null;
        _labelAnim.Clear();
        _labelLast.Clear();

        if (!preserveView)
        {
            _viewEnd = trace?.End ?? 0;
            _follow = true;
            _hasCurrentTime = false;
            NormalizeWindow();
        }
        else
        {
            _follow = wasFollowing;
            double traceEnd = trace?.End ?? previousEnd;
            _viewEnd = wasFollowing ? traceEnd : previousEnd;
            NormalizeWindow();
        }

        SelectionChanged?.Invoke(this, null);
        Invalidate();
    }

    public double WindowSeconds
    {
        get => _windowSeconds;
        set
        {
            double clamped = Math.Max(MinWindowSeconds(), value);
            if (Math.Abs(clamped - _windowSeconds) < 1e-9) return;
            StopZoomAnimation();
            _windowSeconds = clamped;
            NormalizeWindow();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Official zoom preset apply: change the duration but keep the current
    /// window start (Application.decompiled.cs:7587-7603).
    /// </summary>
    public void SetWindowLengthPreservingStart(double duration)
    {
        if (_trace == null) return;
        double start = Window().Start;
        _windowSeconds = Math.Max(MinWindowSeconds(), duration);
        _viewEnd = start + _windowSeconds;
        _follow = false;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool Follow
    {
        get => _follow;
        set
        {
            if (_follow == value) return;
            _follow = value;
            if (value) _viewEnd = _trace?.End ?? 0;
            NormalizeWindow();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool Vertical
    {
        get => _vertical;
        set
        {
            if (_vertical == value) return;
            _vertical = value;
            _labelAnim.Clear();
            _labelLast.Clear();
            SyncScrollBar();
            Invalidate();
        }
    }

    public TraceViewMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            Invalidate();
        }
    }

    public TraceSelectionEventArgs Selection => _selection;

    /// <summary>Selected bookmark marker, or null.</summary>
    public TraceBookmark SelectedBookmark => _selection?.Bookmark;

    /// <summary>All selected objects; head is the current selection.</summary>
    public IReadOnlyList<TraceSelectionEventArgs> Selections => _selections;

    /// <summary>
    /// Official mv.ji: Ctrl+click removes the same object and inserts the new
    /// one at the front; a plain click replaces the whole list.
    /// </summary>
    private void SetSelection(TraceSelectionEventArgs selection,
        bool additive)
    {
        if (additive)
        {
            if (selection == null)
            {
                _selections.Clear();
            }
            else
            {
                _selections.RemoveAll(existing =>
                    SameSelection(existing, selection));
                _selections.Insert(0, selection);
            }
        }
        else
        {
            _selections.Clear();
            if (selection != null) _selections.Add(selection);
        }
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    private static bool SameSelection(TraceSelectionEventArgs a,
        TraceSelectionEventArgs b)
    {
        if (a == null || b == null) return false;
        if (a.Label != null && b.Label != null)
        {
            return ReferenceEquals(a.Label, b.Label);
        }
        if (a.Fragment != null && b.Fragment != null)
        {
            return ReferenceEquals(a.Fragment, b.Fragment);
        }
        return ReferenceEquals(a.Actor, b.Actor) &&
               Math.Abs(a.Time - b.Time) < 1e-12;
    }

    /// <summary>Start of the currently visible time window.</summary>
    public double ViewStart => Window().Start;

    /// <summary>Visible time range, used by the CPU Load Graph sync.</summary>
    /// <summary>Paint width excluding the right-docked time scrollbar.</summary>
    private int SurfaceWidth => Math.Max(1,
        ClientSize.Width - (_vScroll.Visible ? _vScroll.Width : 0));

    /// <summary>Paint height excluding the bottom time scrollbar.</summary>
    private int SurfaceHeight => Math.Max(1,
        ClientSize.Height - (_hScroll.Visible ? _hScroll.Height : 0));

    public (double Start, double End) ViewRange => Window();

    /// <summary>Selected interval; equal endpoints mean a timestamp.</summary>
    public (double Start, double End)? TimeSelection =>
        _timeSelStart.HasValue && _timeSelEnd.HasValue
            ? (_timeSelStart.Value, _timeSelEnd.Value)
            : ((double, double)?)null;

    public event EventHandler TimeSelectionChanged;

    /// <summary>Requests Communication Flow for the selected interval.</summary>
    public event EventHandler<TraceRangeEventArgs>
        CommunicationFlowRequested;

    /// <summary>
    /// Time used by Add Bookmark: playhead, selected event, interval start,
    /// or the center of the current window.
    /// </summary>
    public double CurrentTimeForBookmark
    {
        get
        {
            if (_hasCurrentTime) return _currentTime;
            if (_selection != null) return _selection.Time;
            if (TimeSelection is { } interval) return interval.Start;
            return ViewStart + WindowSeconds / 2.0;
        }
    }

    /// <summary>
    /// Official Shift+click measurement: from the playhead, current object
    /// selection, or the visible window start, to the clicked time.
    /// </summary>
    public void MeasureTo(double time)
    {
        if (_trace == null) return;
        double anchor = _hasCurrentTime
            ? _currentTime
            : (_selection?.Time ?? ViewStart);
        anchor = Math.Max(_trace.Start, Math.Min(_trace.End, anchor));
        time = Math.Max(_trace.Start, Math.Min(_trace.End, time));
        SetTimeSelection(Math.Min(anchor, time), Math.Max(anchor, time));
    }

    public void SetTimeSelection(double start, double end)
    {
        if (_trace == null) return;
        if (double.IsNaN(start) || double.IsInfinity(start) ||
            double.IsNaN(end) || double.IsInfinity(end))
        {
            return;
        }
        if (end < start) (start, end) = (end, start);
        start = Math.Max(_trace.Start, start);
        end = Math.Min(_trace.End, end);
        if (end < start) end = start;
        _timeSelStart = start;
        _timeSelEnd = end;
        if (end - start <= _trace.TickSeconds * 0.5)
        {
            _currentTime = start;
            _hasCurrentTime = true;
        }
        else
        {
            _hasCurrentTime = false;
        }
        Invalidate();
        TimeSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearTimeSelection()
    {
        if (!_timeSelStart.HasValue && !_timeSelEnd.HasValue &&
            !_hasCurrentTime)
        {
            return;
        }
        _timeSelStart = null;
        _timeSelEnd = null;
        _hasCurrentTime = false;
        Invalidate();
        TimeSelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Official Measure Apply visibility rule: if the interval is already
    /// contained do nothing; otherwise pad by 10% and never zoom in.
    /// </summary>
    public void EnsureTimeRangeVisible(double start, double end)
    {
        if (_trace == null) return;
        if (end < start) (start, end) = (end, start);
        var (visibleStart, visibleEnd) = Window();
        if (start >= visibleStart && end <= visibleEnd) return;
        double length = Math.Max(0, end - start);
        double padding = length / 20.0;
        double newLength = Math.Max(_windowSeconds, length + padding * 2);
        _windowSeconds = newLength;
        _viewEnd = start - padding + newLength;
        _follow = false;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ctrl+wheel zoom anchored at a fraction of the plot width.</summary>
    public void ZoomAtPoint(double anchorFraction, double factor)
    {
        if (_trace == null) return;
        ZoomAt(factor, Math.Max(0, Math.Min(1, anchorFraction)));
    }

    /// <summary>Plain-wheel pan over the shared time range.</summary>
    public void PanBy(double seconds)
    {
        if (_trace == null) return;
        StopZoomAnimation();
        _follow = false;
        _viewEnd += seconds;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        // Treat the 20% overscroll margin as the gesture threshold, not the
        // data edge itself. Otherwise a fresh adjacent section, which opens
        // exactly at its incoming edge, pages straight back on one reverse
        // notch (a visible ping-pong loop).
        if (seconds > 0 &&
            _viewEnd >= _trace.End + _windowSeconds / 5.0 - 1e-9)
            ViewBoundaryRequested?.Invoke(1);
        else if (seconds < 0 &&
                 _viewEnd - _windowSeconds <=
                 _trace.Start - _windowSeconds / 5.0 + 1e-9)
            ViewBoundaryRequested?.Invoke(-1);
    }

    /// <summary>Sets actor visibility from the Docked Legend.</summary>
    public void SetActorVisible(TraceActor actor, bool visible)
    {
        if (actor == null || actor.Visible == visible) return;
        actor.Visible = visible;
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    /// <summary>Legend context menu: show every actor.</summary>
    public void ShowAllActors() => ApplyLegendVisibility(null, false, false);

    /// <summary>Legend context menu: hide every actor.</summary>
    public void ShowNoneActors() => ApplyLegendVisibility(null, true, false);

    /// <summary>Legend context menu: show only the given actor.</summary>
    public void ShowOnlyActor(TraceActor actor) =>
        ApplyLegendVisibility(actor, true, true);

    private void ApplyLegendVisibility(TraceActor only, bool hideAll,
        bool showOnly)
    {
        if (_trace == null) return;
        bool changed = false;
        foreach (TraceActor actor in _trace.Actors)
        {
            bool visible = showOnly
                ? ReferenceEquals(actor, only) ||
                  (only != null && string.Equals(actor.Name, only.Name,
                      StringComparison.Ordinal))
                : !hideAll;
            if (actor.Visible == visible) continue;
            actor.Visible = visible;
            changed = true;
        }
        if (!changed) return;
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    /// <summary>Official TimelineClear: clears object and time selections.</summary>
    public void ClearSelection()
    {
        _hasCurrentTime = false;
        SetSelection(null, additive: false);
    }

    /// <summary>Applies an externally built selection (e.g. CPU Load slice).</summary>
    public void SelectSelection(TraceSelectionEventArgs selection)
    {
        if (selection?.Actor == null) return;
        SetCurrentTime(selection.Time);
        _selection = selection;
        EnsureTimeVisible(selection.Time);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    /// <summary>
    /// Official bookmark selection (jd): clicking a flag selects the bookmark
    /// so Selection Details can show its name/time/comment.
    /// </summary>
    public void SelectBookmark(TraceBookmark bookmark, bool ensureVisible = true)
    {
        if (bookmark == null) return;
        SetCurrentTime(bookmark.Time);
        _selection = new TraceSelectionEventArgs
        {
            Time = bookmark.Time,
            Bookmark = bookmark,
            Source = TraceSelectionSource.Bookmark,
        };
        if (ensureVisible) EnsureTimeVisible(bookmark.Time);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    public void SelectEvent(TraceEventLabel ev, bool ensureVisible = true)
    {
        if (ev == null) return;
        // Event Log rows carry a transient label; resolve it back to the
        // canvas label that shares the source record so the glow follows
        // the selection (official matches the act object itself).
        TraceEventLabel resolved = ev;
        if (ev.SourceId != 0)
        {
            resolved = _trace?.Events.FirstOrDefault(e =>
                e.SourceId == ev.SourceId) ?? ev;
        }
        Select(resolved, ensureVisible);
    }

    /// <summary>Adds one event to the selection (Ctrl+click equivalent).</summary>
    public void SelectEventAdditive(TraceEventLabel ev)
    {
        if (ev == null) return;
        TraceEventLabel resolved = ev.SourceId == 0
            ? ev
            : _trace?.Events.FirstOrDefault(e =>
                e.SourceId == ev.SourceId) ?? ev;
        Select(resolved, ensureVisible: true,
            source: TraceSelectionSource.Event, additive: true);
    }

    /// <summary>
    /// Restores a multi-selection after a live trace rebuild. Actor objects
    /// are re-resolved by name, events by SourceId and fragments by time;
    /// bookmarks are matched by name and timestamp. The original order is
    /// preserved so the head selection stays the same.
    /// </summary>
    public void RestoreSelections(
        IReadOnlyList<TraceSelectionEventArgs> previous)
    {
        if (_trace == null || previous == null || previous.Count == 0)
            return;
        var restored = new List<TraceSelectionEventArgs>();
        foreach (TraceSelectionEventArgs old in previous)
        {
            if (old == null) continue;
            if (old.Bookmark != null)
            {
                TraceBookmark bookmark = _bookmarks?.FirstOrDefault(b =>
                    b != null && string.Equals(b.Name, old.Bookmark.Name,
                        StringComparison.Ordinal) &&
                    Math.Abs(b.Time - old.Bookmark.Time) <=
                        _trace.TickSeconds);
                if (bookmark != null)
                {
                    restored.Add(new TraceSelectionEventArgs
                    {
                        Time = bookmark.Time,
                        Bookmark = bookmark,
                        Source = TraceSelectionSource.Bookmark,
                    });
                }
                continue;
            }

            TraceActor actor = old.Actor == null
                ? null
                : _trace.Actors.FirstOrDefault(a =>
                    string.Equals(a.Name, old.Actor.Name,
                        StringComparison.Ordinal));
            if (old.Label != null)
            {
                TraceEventLabel label = old.Label.SourceId == 0
                    ? null
                    : _trace.Events.FirstOrDefault(e =>
                        e.SourceId == old.Label.SourceId);
                if (label == null && actor != null)
                {
                    label = _trace.Events.FirstOrDefault(e =>
                        ReferenceEquals(e.Actor, actor) &&
                        string.Equals(e.Text, old.Label.Text,
                            StringComparison.Ordinal) &&
                        Math.Abs(e.Time - old.Time) <=
                            _trace.TickSeconds);
                }
                if (label != null)
                {
                    TraceFragment fragment = label.Actor.Fragments
                        .FirstOrDefault(f => f.Start <= label.Time &&
                            label.Time <= f.End);
                    restored.Add(new TraceSelectionEventArgs
                    {
                        Actor = label.Actor,
                        Time = label.Time,
                        Fragment = fragment,
                        Label = label,
                        Source = TraceSelectionSource.Event,
                    });
                    continue;
                }
            }
            if (actor == null) continue;

            TraceFragment hit = actor.Fragments.FirstOrDefault(f =>
                f.Start <= old.Time && old.Time <= f.End);
            restored.Add(new TraceSelectionEventArgs
            {
                Actor = actor,
                Time = old.Time,
                Fragment = hit,
                Label = old.Source == TraceSelectionSource.Event
                    ? NearestEvent(actor, old.Time)
                    : null,
                Source = old.Source,
            });
        }

        _selections.Clear();
        _selections.AddRange(restored);
        if (_selections.Count > 0) SetCurrentTime(_selections[0].Time);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    /// <summary>
    /// Selection navigation, ported from official nb.e
    /// (Tracealyzer.Application.decompiled.cs:82313): keep the current zoom;
    /// if the timestamp is not inside the view with a 5% margin, center it
    /// and clamp to the trace bounds.
    /// </summary>
    public void EnsureTimeVisible(double time)
    {
        if (_trace == null) return;
        var (start, end) = Window();
        double margin = _windowSeconds / 20.0;
        if (time - margin >= start && time + margin <= end) return;

        _viewEnd = time + _windowSeconds / 2.0;
        _follow = false;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Centers the view on a timestamp keeping the current zoom.</summary>
    public void GoToTime(double time)
    {
        if (_trace == null) return;
        _viewEnd = time + _windowSeconds / 2.0;
        _follow = false;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Selects an instance (root/first fragment) and reveals it.</summary>
    public void SelectInstance(TraceInstance instance, bool ensureVisible = true)
    {
        if (instance?.Actor == null) return;
        SetCurrentTime(instance.Start);
        TraceFragment fragment = instance.Fragments.Count > 0
            ? instance.Fragments[0]
            : null;
        _selection = new TraceSelectionEventArgs
        {
            Actor = instance.Actor,
            Time = instance.Start,
            Fragment = fragment,
            Label = null,
            Source = TraceSelectionSource.Fragment,
        };
        if (ensureVisible) EnsureTimeVisible(instance.Start);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    /// <summary>
    /// Official dynamic-legend navigation: left click finds the previous
    /// instance of the actor, right click the next. Without a current
    /// selection the view center is the reference; at the ends the first or
    /// last instance is selected so the click always lands on the actor.
    /// </summary>
    private void SelectAdjacentInstance(TraceActor actor, bool previous)
    {
        if (actor == null || _trace == null) return;
        List<TraceInstance> instances = TraceInstanceQueries.ForActor(actor);
        if (instances.Count == 0)
        {
            SelectActorAt(actor, _hasCurrentTime
                ? _currentTime
                : ViewStart + WindowSeconds / 2.0);
            return;
        }

        TraceInstance current = null;
        if (_selection != null && ReferenceEquals(_selection.Actor, actor))
        {
            current = _selection.Fragment != null
                ? TraceInstanceQueries.FindByFragment(instances,
                    _selection.Fragment)
                : TraceInstanceQueries.FindByTime(instances,
                    _selection.Time);
        }

        TraceInstance target = null;
        if (current != null)
        {
            target = previous
                ? TraceInstanceQueries.Previous(instances, current)
                : TraceInstanceQueries.Next(instances, current);
        }
        if (target == null)
        {
            double reference = _hasCurrentTime
                ? _currentTime
                : (_selection?.Time ?? ViewStart + WindowSeconds / 2.0);
            if (previous)
            {
                target = instances.LastOrDefault(i =>
                    i.Start < reference - 1e-12);
                if (target == null) target = instances[0];
            }
            else
            {
                target = instances.FirstOrDefault(i =>
                    i.Start > reference + 1e-12);
                if (target == null) target = instances[instances.Count - 1];
            }
        }
        SelectInstance(target);
    }

    /// <summary>Selects an actor at a time (fragment when running).</summary>
    public void SelectActorAt(TraceActor actor, double time)
    {
        if (actor == null) return;
        var fragment = actor.Fragments.FirstOrDefault(f =>
            f.Start <= time && time <= f.End);
        if (fragment != null)
        {
            SelectFragment(fragment, time);
            return;
        }
        SetCurrentTime(time);
        _selection = new TraceSelectionEventArgs
        {
            Actor = actor,
            Time = time,
            Fragment = null,
            Label = NearestEvent(actor, time),
            Source = TraceSelectionSource.Actor,
        };
        EnsureTimeVisible(time);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    /// <summary>Selects an execution fragment (used to restore live selection).</summary>
    public void SelectFragment(TraceFragment fragment, double time,
        bool ensureVisible = true)
    {
        if (fragment?.Actor == null) return;
        SetCurrentTime(time);
        _selection = new TraceSelectionEventArgs
        {
            Actor = fragment.Actor,
            Time = time,
            Fragment = fragment,
            Label = null,
            Source = TraceSelectionSource.Fragment,
        };
        if (ensureVisible) EnsureTimeVisible(time);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    /// <summary>
    /// Official context switches are ac6 task-switch events with no backing
    /// data event: clicking one selects the switched-in actor's fragment
    /// (m7 maps ac6 to SelectedObjectType.Fragment).
    /// </summary>
    public void SelectContextSwitch(ContextSwitchRow cs)
    {
        if (cs == null || _trace == null) return;
        SetCurrentTime(cs.Time);
        var actor = cs.ToActor;
        if (actor == null)
        {
            EnsureTimeVisible(cs.Time);
            return;
        }
        TraceFragment fragment = actor.Fragments.FirstOrDefault(f =>
                f.Start <= cs.Time + 1e-9 && cs.Time <= f.End) ??
            actor.Fragments.FirstOrDefault(f =>
                Math.Abs(f.Start - cs.Time) <= 1e-9);
        _selection = new TraceSelectionEventArgs
        {
            Actor = actor,
            Time = cs.Time,
            Fragment = fragment,
            Label = null,
            Source = TraceSelectionSource.ContextSwitch,
        };
        EnsureTimeVisible(cs.Time);
        SelectionChanged?.Invoke(this, _selection);
        Invalidate();
    }

    public void SetView(double start, double end)
    {
        if (_trace == null) return;
        if (double.IsNaN(start) || double.IsInfinity(start) ||
            double.IsNaN(end) || double.IsInfinity(end))
        {
            return;
        }
        StopZoomAnimation();
        double window = Math.Max(MinWindowSeconds(), end - start);
        _windowSeconds = window;
        _viewEnd = start + window;
        _follow = false;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ZoomIn() => ZoomAt(0.5, 0.5);
    public void ZoomIn(bool animate) => ZoomAt(0.5, 0.5, animate);
    public void ZoomOut() => ZoomAt(2.0, 0.5);
    public void ZoomOut(bool animate) => ZoomAt(2.0, 0.5, animate);

    public void Fit()
    {
        if (_trace == null) return;
        StopZoomAnimation();
        _windowSeconds = Math.Max(MinWindowSeconds(),
            _trace.End - _trace.Start);
        _viewEnd = _trace.End;
        _follow = false;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private double MinWindowSeconds()
    {
        double tick = _trace?.TickSeconds ?? 1e-6;
        return Math.Max(10.0 * tick, 1e-9);
    }

    /// <summary>
    /// Official nb.e(ref) normalization: minimum 10 ticks and a 20% margin
    /// on each side of the trace, so a window can grow to 5/3 of the span.
    /// </summary>
    private void NormalizeWindow()
    {
        if (_trace == null) return;
        double min = MinWindowSeconds();
        if (_windowSeconds < min) _windowSeconds = min;
        double window = _windowSeconds;
        // Official repeated Zoom Out converges to 5/3 of the trace span;
        // direct window requests are clamped to the same fixpoint.
        double maxWindow = Math.Max(min,
            Math.Max(0, _trace.End - _trace.Start) * 5.0 / 3.0);
        if (_archiveRangeStart.HasValue && _archiveRangeEnd.HasValue)
        {
            double archiveSpan = Math.Max(0,
                _archiveRangeEnd.Value - _archiveRangeStart.Value);
            if (archiveSpan > maxWindow) maxWindow = archiveSpan;
        }
        if (window > maxWindow)
        {
            window = maxWindow;
            _windowSeconds = window;
        }
        double allowedStart = _trace.Start - window / 5.0;
        double allowedEnd = _trace.End + window / 5.0;
        double end = _follow ? _trace.End : _viewEnd;
        if (double.IsNaN(end) || double.IsInfinity(end)) end = _trace.End;
        double start = end - window;
        if (start < allowedStart) start = allowedStart;
        if (start + window > allowedEnd) start = allowedEnd - window;
        _viewEnd = start + window;
        SyncScrollBar();
    }

    /// <summary>
    /// Maps the visible window onto the official right-hand VScrollBar.
    /// Values are milliseconds from the trace start; the thumb size is the
    /// visible window so a drag is a direct pan.
    /// </summary>
    private void SyncScrollBar()
    {
        if (_syncingScroll) return;
        if (_trace == null)
        {
            if (_vScroll.Visible) _vScroll.Visible = false;
            if (_hScroll.Visible) _hScroll.Visible = false;
            return;
        }

        double navStart = _archiveRangeStart ?? _trace.Start;
        double navEnd = _archiveRangeEnd ?? _trace.End;
        double span = Math.Max(0, navEnd - navStart);
        double loadedSpan = Math.Max(0, _trace.End - _trace.Start);
        double window = Math.Max(MinWindowSeconds(),
            Math.Min(_windowSeconds, Math.Max(span, MinWindowSeconds())));
        long maxUnits = (long)Math.Round(span * 1000.0);
        long largeUnits = (long)Math.Round(window * 1000.0);
        ScrollBar active = _vertical
            ? (ScrollBar)_vScroll
            : (ScrollBar)_hScroll;
        ScrollBar inactive = _vertical
            ? (ScrollBar)_hScroll
            : (ScrollBar)_vScroll;
        // Zoomed out far enough that the whole loaded section fits: there is
        // nothing left to scroll in the viewport, so hide the bar just as the
        // non-archive viewer always did. The archive-wide range still comes
        // back as soon as the user zooms in again.
        if (loadedSpan <= window + 1e-9 ||
            span <= window + 1e-9 || maxUnits <= largeUnits + 1)
        {
            if (_vScroll.Visible) _vScroll.Visible = false;
            if (_hScroll.Visible) _hScroll.Visible = false;
            return;
        }

        int max = (int)Math.Min(int.MaxValue, maxUnits);
        int large = (int)Math.Max(1, Math.Min(max, largeUnits));
        _syncingScroll = true;
        try
        {
            inactive.Visible = false;
            active.Visible = true;
            active.Minimum = 0;
            active.Maximum = max;
            active.LargeChange = large;
            active.SmallChange = Math.Max(1, large / 10);
            var (start, _) = Window();
            int value = (int)Math.Round(
                (start - navStart) * 1000.0);
            int maxValue = Math.Max(0, max - large);
            value = Math.Max(0, Math.Min(maxValue, value));
            if (active.Value != value) active.Value = value;
        }
        finally
        {
            _syncingScroll = false;
        }
    }

    private void VScroll_ValueChanged(object sender, EventArgs e) =>
        ScrollValueChanged(_vScroll, vertical: true);

    private void HScroll_ValueChanged(object sender, EventArgs e) =>
        ScrollValueChanged(_hScroll, vertical: false);

    private void ScrollValueChanged(ScrollBar bar, bool vertical)
    {
        if (_syncingScroll || _trace == null || _vertical != vertical)
            return;
        double oldStart = ViewStart;
        double window = _windowSeconds;
        if (_archiveRangeStart.HasValue && _archiveRangeEnd.HasValue)
        {
            double rangeStart = _archiveRangeStart.Value;
            double rangeEnd = _archiveRangeEnd.Value;
            double rangeMaxStart = Math.Max(rangeStart, rangeEnd - window);
            double sought = rangeStart + bar.Value / 1000.0;
            sought = Math.Max(rangeStart, Math.Min(rangeMaxStart, sought));
            if (sought < _trace.Start - 1e-9 ||
                sought + window > _trace.End + 1e-9)
            {
                _follow = false;
                ViewTimeRequested?.Invoke(sought);
                return;
            }
            _follow = false;
            _viewEnd = sought + window;
            NormalizeWindow();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        double maxStart = Math.Max(_trace.Start, _trace.End - window);
        double start = _trace.Start + bar.Value / 1000.0;
        start = Math.Max(_trace.Start, Math.Min(maxStart, start));
        _follow = false;
        _viewEnd = start + window;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        double newStart = ViewStart;
        if (newStart < oldStart - 1e-12 &&
            newStart <= _trace.Start + 1e-9)
            ViewBoundaryRequested?.Invoke(-1);
        else if (newStart > oldStart + 1e-12 &&
                 newStart + window >= _trace.End - 1e-9)
            ViewBoundaryRequested?.Invoke(1);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        SyncScrollBar();
    }

    private void ZoomAt(double factor, double anchorFraction,
        bool animate = false)
    {
        if (_trace == null) return;
        StopZoomAnimation();
        var (oldStart, oldEnd) = Window();
        double anchor = oldStart + _windowSeconds * anchorFraction;
        double newWindow = Math.Max(MinWindowSeconds(),
            _windowSeconds * factor);
        double newStart = anchor - newWindow * anchorFraction;
        double allowedStart = _trace.Start - newWindow / 5.0;
        double allowedEnd = _trace.End + newWindow / 5.0;
        if (newStart < allowedStart) newStart = allowedStart;
        if (newStart + newWindow > allowedEnd)
            newStart = allowedEnd - newWindow;
        double newEnd = newStart + newWindow;

        if (!animate)
        {
            _windowSeconds = newWindow;
            _viewEnd = newEnd;
            _follow = false;
            NormalizeWindow();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _zoomFromWindow = _windowSeconds;
        _zoomFromEnd = oldEnd;
        _zoomToWindow = newWindow;
        _zoomToEnd = newEnd;
        _zoomFrame = 0;
        _zoomFrames = Math.Max(1, (ZoomAnimationMs + 15) / 16);
        _zoomAnimating = true;
        _zoomAnimTimer.Start();
        Invalidate();
    }

    private void StopZoomAnimation()
    {
        if (!_zoomAnimating) return;
        _zoomAnimating = false;
        _zoomAnimTimer.Stop();
    }

    private void ZoomAnimTimer_Tick(object sender, EventArgs e)
    {
        if (!_zoomAnimating || _trace == null)
        {
            StopZoomAnimation();
            return;
        }
        // Frame-based progression keeps the animation visible even when a
        // heavy repaint blocks the UI thread between timer ticks.
        _zoomFrame++;
        double t = _zoomFrame / (double)_zoomFrames;
        if (t >= 1.0) t = 1.0;
        double ease = 1.0 - Math.Pow(1.0 - t, 3);
        _windowSeconds = _zoomFromWindow +
                         (_zoomToWindow - _zoomFromWindow) * ease;
        _viewEnd = _zoomFromEnd +
                   (_zoomToEnd - _zoomFromEnd) * ease;
        _follow = false;
        if (t >= 1.0)
        {
            _zoomAnimating = false;
            _zoomAnimTimer.Stop();
            NormalizeWindow();
        }
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private (double Start, double End) Window()
    {
        if (_trace == null) return (0, 0.1);
        double end = _follow ? _trace.End : _viewEnd;
        if (double.IsNaN(end) || double.IsInfinity(end)) end = _trace.End;
        double window = Math.Max(_windowSeconds, 1e-9);
        double start = end - window;
        double allowedStart = _trace.Start - window / 5.0;
        double allowedEnd = _trace.End + window / 5.0;
        if (start < allowedStart) start = allowedStart;
        if (start + window > allowedEnd) start = allowedEnd - window;
        return (start, start + window);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(SurfaceColor);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        _labelHits.Clear();
        _fragmentHits.Clear();
        _actorHits.Clear();
        _checkHits.Clear();
        _legendRows.Clear();
        _horizontalLegendBounds = Rectangle.Empty;

        if (_trace == null)
        {
            DrawEmpty(g);
            return;
        }

        if (_vertical) DrawVertical(g);
        else DrawHorizontal(g);

        DrawTimeSelection(g);
        if (_selection != null)
        {
            DrawSelectionOverlay(g);
        }
    }

    private void DrawEmpty(Graphics g)
    {
        using var title = new Font("Segoe UI", 13f);
        using var brush = new SolidBrush(Color.FromArgb(0x8A, 0x8F, 0x98));
        g.DrawString("Open a trace or connect to a target", title, brush,
            new PointF(28, 28));
        using var small = new Font("Segoe UI", 9f);
        g.DrawString("Trace View", small, brush, new PointF(30, 58));
    }

    private void DrawVertical(Graphics g)
    {
        var (start, end) = Window();
        int width = SurfaceWidth;
        int height = SurfaceHeight;

        PrepareActorVisibility(start, end);
        int fieldHeader = _fieldConfigs.Count > 0 && ShowDynamicLegend
            ? FieldHeaderHeight : 0;
        _dataTop = HeaderHeight +
                   (ShowDynamicLegend ? LegendHeight + fieldHeader : 0) + 10;
        _dataBottom = height - 10;
        _scheduleLeft = 6;
        var columns = BuildActorColumns();
        // Hide-inactive removes lanes but the header, time bands and state
        // field must stay (user requirement: background preserved).
        _scheduleRight = columns.Count > 0
            ? columns[columns.Count - 1].X + columns[columns.Count - 1].Width
            : _scheduleLeft;
        _stateLeft = _scheduleRight + FieldGap;
        _stateRight = _stateLeft + _trace.States.Count * StateColumnWidth;
        _eventLeft = _stateRight + FieldGap;
        _eventRight = width - AxisWidth - 4;

        if (_eventRight - _eventLeft < 220)
        {
            _stateLeft = _scheduleRight + FieldGap;
            _stateRight = _scheduleRight + FieldGap;
            _eventLeft = _scheduleRight + FieldGap;
            _eventRight = width - AxisWidth - 4;
        }

        DrawVerticalHeader(g);
        if (ShowDynamicLegend && columns.Count > 0)
        {
            DrawVerticalLegend(g, columns);
        }
        DrawVerticalBackground(g, columns, start, end);
        if (_fieldConfigs.Count > 0)
        {
            DrawVerticalFieldSeparators(g, columns);
        }
        DrawVerticalStates(g, start, end);
        if (columns.Count > 0)
        {
            DrawVerticalFragments(g, columns, start, end);
            DrawVerticalEventLabels(g, columns, start, end);
        }
        DrawEventSummary(g);
        DrawBookmarks(g, start, end);
        DrawPlayhead(g, start, end);
        DrawWindowLabels(g);

        if (!_trace.Actors.Any(a => a.Visible))
        {
            using var empty = new SolidBrush(MutedColor);
            g.DrawString("All actors hidden — use the Actors menu to restore",
                _font, empty, 20f, (float)(_dataTop + 12));
        }
    }

    private void DrawHorizontal(Graphics g)
    {
        var (start, end) = Window();
        int width = SurfaceWidth;
        int height = SurfaceHeight;
        PrepareActorVisibility(start, end);
        var actors = VisibleActors();

        // Official horizontal layout: the actor legend is a field on the
        // right (TraceView_Horizontal.xml) and the time plot occupies the
        // space to its left. Background legend mode has no legend field and
        // paints actor names inside the lanes instead.
        bool showLegend = ShowDynamicLegend;
        int legendWidth = showLegend ? 168 : 0;
        int legendGap = showLegend ? FieldGap : 0;
        if (width - 12 - legendWidth - legendGap < 200)
        {
            // Too narrow for both fields; let the time plot win.
            showLegend = false;
            legendWidth = 0;
            legendGap = 0;
        }
        const int bottomReserve = 34;   // time axis below everything
        int top = HeaderHeight + 4;
        _horizontalBandTop = top;
        _horizontalBandHeight = 0;

        // Official horizontal Dynamic Legend includes the rotated Actor
        // Names field above the scheduling lanes (spec_2.md §3.5). Reserve
        // its text-width extent, capped so the lanes keep usable height.
        if (showLegend && _showActorNames)
        {
            double maxNameWidth = 0;
            foreach (var actor in actors)
            {
                double nameWidth = g.MeasureString(actor.Name, _fontActor,
                    1000, StringFormat.GenericTypographic).Width;
                if (nameWidth > maxNameWidth) maxNameWidth = nameWidth;
            }
            int bandHeight = (int)Math.Min(maxNameWidth + 76,
                Math.Max(60, height / 5));
            if (bandHeight >= 60) _horizontalBandHeight = bandHeight;
        }

        int laneTop = top + (_horizontalBandHeight > 0
            ? (int)_horizontalBandHeight + 4
            : 0);

        // The Event Field is a horizontal strip below the lanes. Rotated
        // labels are as tall as their text is wide, so size it from the
        // longest visible label, then cap it so the lanes keep >= 16 px.
        double maxTextWidth = 0;
        if (actors.Count > 0)
        {
            foreach (var ev in _trace.Events)
            {
                if (ev.Time < start || ev.Time > end || !IsEventVisible(ev))
                {
                    continue;
                }
                double textWidth = g.MeasureString(ev.Text, _fontLabel).Width;
                if (textWidth > maxTextWidth) maxTextWidth = textWidth;
            }
        }

        int laneTarget = BarThickness + 8;   // 4 px top + bar + 4 px bottom
        int availableForField = height - laneTop - FieldGap - bottomReserve -
                                actors.Count * laneTarget;
        int eventHeight = actors.Count == 0
            ? 0
            : (int)Math.Min(maxTextWidth + 50,
                Math.Max(0, availableForField));
        if (eventHeight < 42) eventHeight = 0;   // no room for labels

        int laneArea = height - laneTop - bottomReserve -
                       (eventHeight > 0 ? eventHeight + FieldGap : 0);
        int laneHeight = actors.Count == 0
            ? 0
            : Math.Max(11, Math.Min(laneTarget,
                laneArea / actors.Count));

        _laneHeight = Math.Max(11, laneHeight);
        _horizontalFieldVisible = eventHeight > 0;
        _dataTop = laneTop;
        // Keep a banded background even when every lane is hidden.
        _dataBottom = actors.Count == 0
            ? laneTop + Math.Max(40, laneArea)
            : laneTop + actors.Count * laneHeight;
        _scheduleLeft = 0;
        _scheduleRight = Math.Max(80,
            width - 12 - legendWidth - legendGap);
        _eventLeft = _scheduleLeft;
        _eventRight = _scheduleRight;
        _eventTop = _dataBottom + FieldGap;
        _eventBottom = _eventTop + eventHeight;

        DrawHorizontalHeader(g, actors, laneHeight, showLegend);
        if (showLegend && _showActorNames && _horizontalBandHeight > 0)
        {
            DrawHorizontalActorBand(g, actors, start, end);
        }
        DrawHorizontalTimeBands(g, start, end);
        DrawHorizontalTopRuler(g, start, end);
        DrawHorizontalGrid(g, actors, laneHeight, start, end, showLegend);
        DrawHorizontalFragments(g, actors, laneHeight, start, end);
        if (eventHeight > 0)
        {
            DrawHorizontalEventLabels(g, actors, laneHeight, start, end);
        }
        DrawHorizontalTimeAxis(g, start, end);
        if (showLegend)
        {
            DrawHorizontalLegend(g, actors, legendWidth);
        }
        DrawBookmarks(g, start, end);
        DrawPlayhead(g, start, end);
        DrawWindowLabels(g);
    }

    /// <summary>Field groups configured by View > Setup Fields...</summary>
    public IReadOnlyList<TraceFieldConfig> FieldConfig =>
        _fieldConfigs.Select(f => f.Clone()).ToList();

    public void SetFieldConfig(IEnumerable<TraceFieldConfig> fields)
    {
        _fieldConfigs = fields == null
            ? new List<TraceFieldConfig>()
            : fields.Select(f => f.Clone()).ToList();
        _paintVisibleActors = null;
        Invalidate();
    }

    private sealed class FieldGroup
    {
        public string Name;
        public readonly List<TraceActor> Actors = new();
    }

    /// <summary>
    /// Orders actors by the configured fields, then appends unassigned
    /// actors by priority. With no configuration the historical priority
    /// order is used.
    /// </summary>
    private List<TraceActor> OrderActors(IEnumerable<TraceActor> source)
    {
        var list = source.ToList();
        if (_fieldConfigs.Count == 0)
        {
            return list.OrderByDescending(a => a.Priority).ToList();
        }
        var assigned = new HashSet<TraceActor>();
        var result = new List<TraceActor>();
        foreach (TraceFieldConfig field in _fieldConfigs)
        {
            foreach (string name in field.Actors)
            {
                foreach (TraceActor actor in list)
                {
                    if (assigned.Contains(actor)) continue;
                    if (!string.Equals(actor.Name, name,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }
                    assigned.Add(actor);
                    result.Add(actor);
                }
            }
        }
        foreach (TraceActor actor in list
                     .OrderByDescending(a => a.Priority))
        {
            if (assigned.Add(actor)) result.Add(actor);
        }
        return result;
    }

    private List<FieldGroup> BuildFieldGroups(bool includeHidden)
    {
        var source = _trace.Actors
            .Where(a => includeHidden || a.Visible).ToList();
        var groups = new List<FieldGroup>();
        if (_fieldConfigs.Count == 0)
        {
            var all = new FieldGroup { Name = "Actors" };
            all.Actors.AddRange(OrderActors(source));
            groups.Add(all);
            return groups;
        }
        var assigned = new HashSet<TraceActor>();
        foreach (TraceFieldConfig field in _fieldConfigs)
        {
            var group = new FieldGroup { Name = field.Name };
            foreach (string name in field.Actors)
            {
                foreach (TraceActor actor in source)
                {
                    if (assigned.Contains(actor)) continue;
                    if (!string.Equals(actor.Name, name,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }
                    assigned.Add(actor);
                    group.Actors.Add(actor);
                }
            }
            groups.Add(group);
        }
        var remaining = source.Where(a => !assigned.Contains(a))
            .OrderByDescending(a => a.Priority).ToList();
        if (remaining.Count > 0)
        {
            var other = new FieldGroup { Name = "Unassigned" };
            other.Actors.AddRange(remaining);
            groups.Add(other);
        }
        return groups;
    }

    private List<TraceActor> VisibleActors()
    {
        // During paint this is the cache prepared for the visible window
        // (which may hide inactive lanes); outside paint it is user-only.
        if (_paintVisibleActors != null) return _paintVisibleActors;
        return BuildFieldGroups(includeHidden: false)
            .SelectMany(g => g.Actors).ToList();
    }

    /// <summary>
    /// Official jn.b/jn.c: an actor is active when one of its instances
    /// intersects the visible window. Our instance model covers activation
    /// through finish (including blocked spans), which is the closest match
    /// to the official ac3.n interval lookup. Auto hides only while the
    /// content does not fit; Flat never hides (official jm).
    /// </summary>
    private void PrepareActorVisibility(double start, double end)
    {
        var all = OrderActors(_trace.Actors.Where(a => a.Visible));
        if (_mode != TraceViewMode.Gantt ||
            _hideInactive == HideInactiveMode.Never)
        {
            _paintVisibleActors = all;
            return;
        }
        if (_hideInactive == HideInactiveMode.Auto &&
            !ContentDoesNotFit(all.Count))
        {
            _paintVisibleActors = all;
            return;
        }

        var active = new HashSet<TraceActor>();
        foreach (var actor in all)
        {
            bool isActive;
            if (actor.Instances.Count > 0)
            {
                isActive = actor.Instances.Any(i =>
                    i.End >= start && i.Start <= end);
            }
            else
            {
                isActive = actor.Fragments.Any(f =>
                    f.End >= start && f.Start <= end);
                if (!isActive)
                {
                    foreach (var label in _trace.Events)
                    {
                        if (label.Actor == actor &&
                            label.Time >= start && label.Time <= end &&
                            IsEventVisible(label))
                        {
                            isActive = true;
                            break;
                        }
                    }
                }
            }
            if (isActive) active.Add(actor);
        }
        _paintVisibleActors = all.Where(active.Contains).ToList();
    }

    /// <summary>
    /// Official je.a7 overflow heuristic. Vertical is width-based like the
    /// official column layout; horizontal adapts the same idea to height.
    /// The count is always the user-visible actor count, never the post-hide
    /// set, so Auto cannot oscillate.
    /// </summary>
    private bool ContentDoesNotFit(int actorCount)
    {
        if (_vertical)
        {
            double need = 6 + actorCount * ActorColumnWidth + FieldGap +
                (_trace.States.Count > 0
                    ? _trace.States.Count * StateColumnWidth + FieldGap
                    : 0) +
                220 + AxisWidth + 8;
            return need > SurfaceWidth;
        }
        double laneNeed = HeaderHeight + 4 + actorCount * 16 +
            FieldGap + 42 + 34;
        return laneNeed > SurfaceHeight;
    }

    private bool IsEventVisible(TraceEventLabel ev) =>
        Filter != null ? Filter.IsEventVisible(ev) : ev?.Actor?.Visible == true;

    private List<ActorColumn> BuildActorColumns()
    {
        var columns = new List<ActorColumn>();
        double x = _scheduleLeft;
        foreach (var actor in VisibleActors())
        {
            columns.Add(new ActorColumn
            {
                Actor = actor,
                X = x,
                Width = ActorColumnWidth,
            });
            x += ActorColumnWidth;
        }
        return columns;
    }

    private double MapY(double time, double start, double end)
    {
        double span = Math.Max(1e-9, end - start);
        return _dataTop + (time - start) / span * (_dataBottom - _dataTop);
    }

    private double MapX(double time, double start, double end, double left, double right)
    {
        double span = Math.Max(1e-9, end - start);
        return left + (time - start) / span * (right - left);
    }

    private void DrawVerticalHeader(Graphics g)
    {
        using var header = new SolidBrush(HeaderColor);
        g.FillRectangle(header, 0, 0, SurfaceWidth, HeaderHeight);
        using var line = new Pen(AxisColor);
        g.DrawLine(line, 0, HeaderHeight, SurfaceWidth, HeaderHeight);

        using var bold = new SolidBrush(TextColor);
        g.DrawString("CPU 0", _fontBold, bold, (float)(_scheduleLeft + 5), 4f);
        g.DrawString("Event Field", _fontBold, bold, (float)(_eventLeft + 5), 4f);
        if (_stateRight > _stateLeft)
        {
            g.DrawString("SystemState", _fontBold, bold, (float)(_stateLeft + 5), 4f);
        }
        using var muted = new SolidBrush(MutedColor);
        g.DrawString("Kernel API", _fontSmall, muted, (float)(_eventLeft + 84), 6f);
    }

    private void DrawVerticalLegend(Graphics g, List<ActorColumn> columns)
    {
        int headerTop = HeaderHeight;
        bool hasFieldHeader = _fieldConfigs.Count > 0;
        int top = headerTop + (hasFieldHeader ? FieldHeaderHeight : 0);
        int bottom = top + LegendHeight;
        using var axis = new Pen(AxisColor);
        using var grid = new Pen(GridColor);

        for (int i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var actor = column.Actor;
            double x = column.X;
            double width = column.Width;
            using var back = new SolidBrush(i % 2 == 0 ? HeaderEven : HeaderOdd);
            g.FillRectangle(back, (float)x, top, (float)width, LegendHeight);
            g.DrawLine(grid, (float)x, top, (float)x, bottom);

            double center = column.Center;
            if (_showActorNames)
            {
                DrawRotatedText(g, actor.Name, _fontActor, TextColor,
                    center, bottom - 24);
            }

            using var chip = new SolidBrush(actor.Color);
            g.FillRectangle(chip, (float)(center - 5), bottom - 18, 10, 10);
            g.FillRectangle(chip, (float)(x + 2), bottom - 3,
                (float)Math.Max(4, width - 4), 3);

            var check = new Rectangle((int)(center - 5), top + 5, 10, 10);
            g.DrawRectangle(Pens.DimGray, check);
            if (actor.Visible)
            {
                using var checkPen = new Pen(Color.FromArgb(0x1A, 0x73, 0xE8), 1.6f);
                g.DrawLines(checkPen, new[]
                {
                    new PointF(check.Left + 2, check.Top + 5),
                    new PointF(check.Left + 4, check.Top + 8),
                    new PointF(check.Left + 9, check.Top + 1),
                });
            }
            _checkHits.Add(new CheckHit(check, actor));
            _actorHits.Add(new ActorHit(
                new Rectangle((int)x, top, (int)width, LegendHeight), actor));
        }

        for (int i = 0; i < _trace.States.Count; i++)
        {
            var state = _trace.States[i];
            double x = _stateLeft + i * StateColumnWidth;
            using var back = new SolidBrush(i % 2 == 0 ? HeaderEven : HeaderOdd);
            g.FillRectangle(back, (float)x, top, StateColumnWidth, LegendHeight);
            g.DrawLine(grid, (float)x, top, (float)x, bottom);
            DrawRotatedText(g, state.Name, _fontSmall, TextColor,
                x + StateColumnWidth / 2.0, bottom - 24);
        }

        if (hasFieldHeader)
        {
            DrawVerticalFieldHeaders(g, columns, headerTop);
        }
        g.DrawLine(axis, 0, bottom, SurfaceWidth, bottom);
    }

    private void DrawVerticalFieldHeaders(Graphics g,
        List<ActorColumn> columns, int headerTop)
    {
        var groups = BuildFieldGroups(includeHidden: false);
        int index = 0;
        using var back = new SolidBrush(Color.FromArgb(0xEE, 0xF2, 0xF6));
        using var text = new SolidBrush(TextColor);
        using var line = new Pen(AxisColor);
        foreach (FieldGroup group in groups)
        {
            int count = group.Actors.Count;
            if (count <= 0) continue;
            int start = index;
            index += count;
            if (start >= columns.Count) continue;
            int end = Math.Min(index, columns.Count) - 1;
            float x1 = (float)columns[start].X;
            float x2 = (float)(columns[end].X +
                               columns[end].Width);
            g.FillRectangle(back, x1, headerTop,
                Math.Max(0f, x2 - x1), FieldHeaderHeight);
            g.DrawString(group.Name, _fontBold, text, x1 + 3,
                headerTop + 1);
            g.DrawLine(line, x1, headerTop + FieldHeaderHeight,
                x2, headerTop + FieldHeaderHeight);
        }
    }

    private void DrawRotatedText(Graphics g, string text, Font font,
        Color color, double centerX, double bottom)
    {
        var state = g.Save();
        g.TranslateTransform((float)centerX, (float)bottom);
        g.RotateTransform(-90);
        using var brush = new SolidBrush(color);
        var size = g.MeasureString(text, font, 1000, StringFormat.GenericTypographic);
        g.DrawString(text, font, brush, 0, (float)(-size.Height / 2));
        g.Restore(state);
    }

    private void DrawVerticalBackground(Graphics g, List<ActorColumn> columns,
        double start, double end)
    {
        int width = SurfaceWidth;
        using (var white = new SolidBrush(Color.White))
        {
            g.FillRectangle(white, 0, (float)_dataTop, width,
                (float)(_dataBottom - _dataTop));
        }

        // Official Tracealyzer has no per-actor tint: alternating LightGray /
        // White time bands span the whole client. Labels are right-aligned.
        DrawTimeBands(g, start, end, 0, width);

        using var silver = new Pen(Color.Silver);
        using var axis = new Pen(Color.Black, 2f);
        foreach (var column in columns)
        {
            // Hidden actors only collapse their lane; the alternating
            // LightGray/White time bands must stay visible underneath.
            g.DrawLine(silver, (float)(column.X + column.Width - 2),
                (float)_dataTop, (float)(column.X + column.Width - 2),
                (float)_dataBottom);
        }
        if (_stateRight > _stateLeft)
        {
            for (int i = 0; i < _trace.States.Count; i++)
            {
                double x = _stateLeft + i * StateColumnWidth;
                g.DrawLine(silver, (float)(x - 2 + StateColumnWidth),
                    (float)_dataTop, (float)(x - 2 + StateColumnWidth),
                    (float)_dataBottom);
            }
        }
        g.DrawLine(axis, (float)(_scheduleLeft - 3), (float)_dataTop,
            (float)(_scheduleLeft - 3), (float)_dataBottom);
        if (_stateRight > _stateLeft)
        {
            g.DrawLine(axis, (float)(_stateLeft - 3), (float)_dataTop,
                (float)(_stateLeft - 3), (float)_dataBottom);
        }
        g.DrawLine(axis, (float)(_eventLeft - 3), (float)_dataTop,
            (float)(_eventLeft - 3), (float)_dataBottom);

        if (!ShowDynamicLegend)
        {
            DrawVerticalBackgroundLegend(g, columns);
        }
    }

    /// <summary>
    /// Background Legend: no header row; actor and state names are drawn
    /// rotated inside their lane, with a thin actor color strip at the top.
    /// </summary>
    private void DrawVerticalBackgroundLegend(Graphics g,
        List<ActorColumn> columns)
    {
        Color labelColor = Color.FromArgb(120, TextColor);
        foreach (var column in columns)
        {
            var actor = column.Actor;
            var size = g.MeasureString(actor.Name, _fontActor, 1000,
                StringFormat.GenericTypographic);
            if (_showActorNames)
            {
                DrawRotatedText(g, actor.Name, _fontActor, labelColor,
                    column.Center, _dataTop + size.Width + 8);
            }

            using (var chip = new SolidBrush(actor.Color))
            {
                g.FillRectangle(chip, (float)(column.X + 2),
                    (float)_dataTop + 2,
                    (float)Math.Max(4, column.Width - 4), 3);
            }

            int height = (int)Math.Min(size.Width + 8,
                Math.Max(0, _dataBottom - _dataTop));
            _actorHits.Add(new ActorHit(
                new Rectangle((int)column.X, (int)_dataTop,
                    (int)column.Width, Math.Max(1, height)), actor));
        }

        for (int i = 0; i < _trace.States.Count; i++)
        {
            var state = _trace.States[i];
            var size = g.MeasureString(state.Name, _fontSmall, 1000,
                StringFormat.GenericTypographic);
            double center = _stateLeft + i * StateColumnWidth +
                            StateColumnWidth / 2.0;
            DrawRotatedText(g, state.Name, _fontSmall, labelColor,
                center, _dataTop + size.Width + 8);
        }
    }

    private void DrawTimeBands(Graphics g, double start, double end,
        double left, double right)
    {
        // je.f: auto step from the 26-entry table, alternating LightGray /
        // White bands, right-aligned labels before the scrollbar.
        double duration = Math.Max(1e-9, end - start);
        double step = ChooseTimeStep(duration);
        long first = (long)Math.Floor(start / step);
        int index = 0;
        using var gray = new SolidBrush(Color.LightGray);
        using var white = new SolidBrush(Color.White);
        using var grayText = new SolidBrush(Color.Gray);
        using var whiteText = new SolidBrush(Color.White);
        for (double t = first * step; t < end; t += step, index++)
        {
            double y1 = MapY(Math.Max(t, start), start, end);
            double y2 = MapY(Math.Min(t + step, end), start, end);
            bool grayBand = (index & 1) == 0;
            var brush = grayBand ? gray : white;
            g.FillRectangle(brush, (float)left, (float)y1,
                (float)(right - left), (float)(y2 - y1));

            string label = TraceFormat.Clock(Math.Max(t, start));
            var size = g.MeasureString(label, _fontClock);
            g.DrawString(label, _fontClock, grayBand ? whiteText : grayText,
                (float)(right - size.Width - 6), (float)y1);
        }
    }

    private void DrawVerticalStates(Graphics g, double start, double end)
    {
        if (_stateRight <= _stateLeft) return;
        for (int i = 0; i < _trace.States.Count; i++)
        {
            var state = _trace.States[i];
            double x = _stateLeft + i * StateColumnWidth;
            foreach (var interval in state.Intervals)
            {
                if (interval.End <= start || interval.Start >= end) continue;
                double y1 = MapY(Math.Max(interval.Start, start), start, end);
                double y2 = MapY(Math.Min(interval.End, end), start, end);
                double w = StateBarWidth;
                var rect = new RectangleF((float)(x + (StateColumnWidth - w) / 2),
                    (float)y1, (float)w, (float)Math.Max(1, y2 - y1));
                using var brush = new SolidBrush(state.Color);
                g.FillRectangle(brush, rect);
            }
        }
    }

    private void DrawVerticalFragments(Graphics g, List<ActorColumn> columns,
        double start, double end)
    {
        var actors = columns.Select(c => c.Actor).ToList();
        if (_mode == TraceViewMode.Flat)
        {
            var all = actors.SelectMany(a => a.Fragments)
                .Where(f => f.End > start && f.Start < end)
                .OrderBy(f => f.Start)
                .ToList();
            double center = (_scheduleLeft + _scheduleRight) / 2;
            double w = BarThickness;
            foreach (var fragment in all)
            {
                DrawFragment(g, center - w / 2, w, fragment, start, end,
                    fragment.Actor.Color, fragment.Actor, actors.IndexOf(fragment.Actor));
            }
            return;
        }

        if (_showInstanceLines)
        {
            using var line = new Pen(Color.FromArgb(70, Color.Black), 1f)
            {
                DashStyle = DashStyle.Dot,
            };
            foreach (var column in columns)
            {
                var instances = TraceInstanceQueries.ForActor(
                    column.Actor);
                foreach (var instance in instances)
                {
                    if (instance.Start < start || instance.Start > end)
                        continue;
                    float y = (float)MapY(instance.Start, start, end);
                    g.DrawLine(line, (float)(column.X + 2), y,
                        (float)(column.X + column.Width - 2), y);
                }
            }
        }

        for (int i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            double x = column.X + BarLeftPad;
            double w = BarThickness;
            foreach (var fragment in column.Actor.Fragments)
            {
                if (fragment.End <= start || fragment.Start >= end) continue;
                DrawFragment(g, x, w, fragment,
                    start, end, column.Actor.Color, column.Actor, i);
            }
        }
    }

    private void DrawFragment(Graphics g, double x, double w,
        TraceFragment fragment, double start, double end, Color color,
        TraceActor actor, int column)
    {
        double y1 = MapY(Math.Max(fragment.Start, start), start, end);
        double y2 = MapY(Math.Min(fragment.End, end), start, end);
        double h = Math.Max(1.0, y2 - y1);
        var rect = new RectangleF((float)x, (float)y1, (float)w, (float)h);
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, rect);
        if (rect.Height > 3f)
        {
            g.DrawRectangle(Pens.Black, rect.X, rect.Y, rect.Width, rect.Height);
        }
        else if (_showSmallFragmentMarkers &&
                 _displaySize != TraceDisplaySize.Minimum)
        {
            DrawSmallMarkerVertical(g, rect);
        }
        _fragmentHits.Add(new FragmentHit(rect, actor, fragment));
    }

    /// <summary>
    /// Official small-fragment cross marker for the column/vertical
    /// orientation: two black 2 px strokes and a white center stroke.
    /// </summary>
    private static void DrawSmallMarkerVertical(Graphics g, RectangleF rect)
    {
        double x = rect.X + rect.Width / 2.0;
        double y = rect.Y + rect.Height / 2.0;
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawLine(SmallMarkerBlack, (float)(x - 2), (float)(y - 1),
            (float)(x - 2), (float)(y + 2));
        g.DrawLine(SmallMarkerBlack, (float)(x + 2), (float)(y - 1),
            (float)(x + 2), (float)(y + 2));
        g.DrawLine(SmallMarkerWhite, (float)x, (float)(y - 1),
            (float)x, (float)(y + 2));
        g.SmoothingMode = mode;
    }

    private static void DrawSmallMarkerHorizontal(Graphics g, RectangleF rect)
    {
        double x = rect.X + rect.Width / 2.0;
        double y = rect.Y + rect.Height / 2.0;
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        g.DrawLine(SmallMarkerBlack, (float)(x - 1), (float)(y - 2),
            (float)(x + 2), (float)(y - 2));
        g.DrawLine(SmallMarkerBlack, (float)(x - 1), (float)(y + 2),
            (float)(x + 2), (float)(y + 2));
        g.DrawLine(SmallMarkerWhite, (float)(x - 1), (float)y,
            (float)(x + 2), (float)y);
        g.SmoothingMode = mode;
    }

    private void DrawVerticalEventLabels(Graphics g, List<ActorColumn> columns,
        double start, double end)
    {
        if (!_showEvents) return;
        // Event Field layout, ported from Tracealyzer 4.12 i8/kj:
        // 1) capacity = (timeAxisHeight - 20) / 24
        // 2) clusters are clamped to the central 96 % of the range
        // 3) overlapping clusters are merged by weighted average
        // 4) labels inside a cluster are spaced by unit + d
        double fieldWidth = _eventRight - _eventLeft;
        if (fieldWidth < 80) return;

        var actorColumn = new Dictionary<TraceActor, ActorColumn>();
        foreach (var column in columns)
        {
            actorColumn[column.Actor] = column;
        }

        var all = _trace.Events
            .Where(e => e.Time >= start && e.Time <= end && IsEventVisible(e))
            .OrderBy(e => e.Time)
            .ToList();

        int capacity = Math.Max(1,
            (int)((_dataBottom - _dataTop - 20) / LabelMinStep));
        var chosen = new List<TraceEventLabel>();
        if (all.Count <= capacity)
        {
            chosen.AddRange(all);
        }
        else
        {
            // Spread the visible subset over the whole range instead of
            // showing only the first N events.
            for (int i = 0; i < capacity; i++)
            {
                int index = capacity == 1
                    ? 0
                    : (int)Math.Round(i * (all.Count - 1) /
                        (double)(capacity - 1));
                chosen.Add(all[index]);
            }
            chosen = chosen.Distinct().ToList();
        }

        double boxHeight = g.MeasureString("Ag", _fontLabel).Height + 2;
        double labelLeft = _eventLeft + LabelEdgeGap + LabelSlotPrimary;

        var placed = BuildLabelLayout(chosen, start, end,
            _dataBottom - _dataTop);
        AnimatePlacements(placed);

        int shown = 0;
        foreach (var placement in placed)
        {
            var ev = placement.Event;
            double displayTime = placement.DisplayTime;

            if (displayTime < start || displayTime > end)
            {
                continue;
            }
            if (!actorColumn.TryGetValue(ev.Actor, out var actorCol))
            {
                continue;
            }

            double eventY = MapY(ev.Time, start, end);
            double displayY = MapY(displayTime, start, end);
            displayY = Math.Max(_dataTop + 8,
                Math.Min(_dataBottom - boxHeight + 8, displayY));

            double textWidth = g.MeasureString(ev.Text, _fontLabel).Width;
            double boxWidth = textWidth + 2;
            double maxWidth = SurfaceWidth - 4 - labelLeft;
            if (boxWidth > maxWidth) boxWidth = Math.Max(10, maxWidth);
            var box = new RectangleF((float)labelLeft,
                (float)(displayY - 8), (float)boxWidth, (float)boxHeight);

            double eventX = EventLeaderAnchorX(actorCol.Center);
            bool focused = (_selection?.Label != null &&
                ReferenceEquals(ev, _selection.Label)) ||
                (_hoverLabel != null &&
                 ReferenceEquals(ev, _hoverLabel));
            using (var connector = EventPen(ev.Kind, true, focused))
            {
                g.DrawLine(connector, (float)eventX, (float)eventY,
                    (float)_eventLeft, (float)eventY);
            }
            using (var leader = EventPen(ev.Kind, false, focused))
            {
                g.DrawBezier(leader,
                    (float)_eventLeft, (float)eventY,
                    (float)(_eventLeft + LeaderTangent), (float)eventY,
                    (float)(labelLeft - LeaderTangent), (float)displayY,
                    (float)labelLeft, (float)displayY);
            }

            DrawEventLabelBox(g, box, ev.Text, ev, focused);
            if (focused) DrawBlueGlow(g, box);
            _labelHits.Add(new LabelHit(box, ev));
            shown++;
        }

        int hidden = Math.Max(0, all.Count - shown);
        if (hidden > 0)
        {
            string text = $"Zoom in to show {hidden} events";
            int selected = SelectionEventCount(all);
            if (selected > 0) text += $" ({selected} in selection)";
            var size = g.MeasureString(text, _fontSmall);
            using var brush = new SolidBrush(Color.Gray);
            g.DrawString(text, _fontSmall, brush,
                (float)(_eventRight - size.Width - 4), 4f);
            DrawEventHotspots(g, start, end, all);
        }
    }

    /// <summary>
    /// The label connector must end on the actor's drawn column. Flat mode
    /// stacks every actor into the single centre lane (DrawVerticalFragments),
    /// so the old actor-column centre pointed the leader at an empty lane.
    /// </summary>
    private double EventLeaderAnchorX(double actorColumnCenter)
    {
        return _mode == TraceViewMode.Flat
            ? (_scheduleLeft + _scheduleRight) / 2.0
            : actorColumnCenter;
    }

    /// <summary>
    /// Shared i8 label placement engine used by both orientations. It takes
    /// the chosen events and returns their display times after the official
    /// cluster/clamp/merge pass.
    /// </summary>
    private static List<PlacedLabel> BuildLabelLayout(
        List<TraceEventLabel> chosen, double start, double end, double axisPx)
    {
        var placed = new List<PlacedLabel>();
        if (chosen.Count == 0) return placed;

        int count = Math.Max(1, chosen.Count);
        double duration = Math.Max(1e-9, end - start);
        double height = Math.Max(40, axisPx);
        double margin = Math.Max(1e-9, duration / 50.0);
        double rangeStart = start + margin;
        double rangeSpan = Math.Max(2e-9, duration - 2 * margin);
        double scaledHeight = 0.9 * height;
        double unit = 20.0 * rangeSpan / scaledHeight;
        double perPx = Math.Min(scaledHeight / count - 20.0, 25.0);
        if (perPx < 1.0) perPx = 1.0;
        double slot = perPx * rangeSpan / height;

        var clusters = new List<LabelCluster>();
        foreach (var ev in chosen)
        {
            var cluster = new LabelCluster
            {
                B = ev.Time,
                C = unit / 2 + slot / 2,
                D = slot / 2,
                Count = 1,
            };
            cluster.Labels.Add(ev);
            cluster.B = Math.Max(rangeStart + cluster.C,
                Math.Min(rangeStart + rangeSpan - cluster.C, cluster.B));
            clusters.Add(cluster);
        }

        // Merge overlapping neighbours (i8 merge loop).
        for (int i = clusters.Count - 1; i > 0; i--)
        {
            var left = clusters[i - 1];
            var right = clusters[i];
            if (left.B + left.C - left.D <= right.B - right.C) continue;

            double n1 = left.Count;
            double n2 = right.Count;
            double b = left.B + (right.B - left.B) * n2 / (n1 + n2);
            double c = b + right.C - left.D / 2;
            b = Math.Max(rangeStart + c,
                Math.Min(rangeStart + rangeSpan - c, b));
            left.B = b;
            left.C = c;
            left.Count += right.Count;
            left.Labels.AddRange(right.Labels);
            clusters.RemoveAt(i);
        }

        foreach (var cluster in clusters)
        {
            int index = 0;
            foreach (var ev in cluster.Labels.OrderBy(e => e.Time))
            {
                double displayTime = cluster.B - cluster.C + cluster.D +
                    unit / 2 + index * (unit + cluster.D);
                index++;
                placed.Add(new PlacedLabel
                {
                    Event = ev,
                    DisplayTime = displayTime,
                });
            }
        }

        return placed;
    }

    /// <summary>
    /// Official 750 ms ease-out-sine label movement (spec i8: easeOutSine
    /// x0→x1 over T=750 ms). The first appearance of a label is immediate;
    /// later layout changes glide from the last displayed time. Panning and
    /// zooming therefore animate the labels, matching the official view.
    /// </summary>
    private void AnimatePlacements(List<PlacedLabel> placed)
    {
        var now = DateTime.UtcNow;
        var seen = new HashSet<TraceEventLabel>();
        bool active = false;
        foreach (PlacedLabel placement in placed)
        {
            TraceEventLabel ev = placement.Event;
            if (ev == null) continue;
            seen.Add(ev);
            double target = placement.DisplayTime;
            if (!_labelLast.TryGetValue(ev, out double last))
            {
                _labelLast[ev] = target;
                continue;
            }
            if (!_labelAnim.TryGetValue(ev, out LabelAnimation anim))
            {
                if (Math.Abs(target - last) <= 1e-12)
                {
                    placement.DisplayTime = target;
                    _labelLast[ev] = target;
                    continue;
                }
                anim = new LabelAnimation
                {
                    From = last,
                    To = target,
                    Start = now,
                };
                _labelAnim[ev] = anim;
            }
            else if (Math.Abs(anim.To - target) > 1e-12)
            {
                // Layout changed while the label was in flight: restart the
                // easing from the currently displayed position.
                double current = AnimationValue(anim, now);
                anim.From = current;
                anim.To = target;
                anim.Start = now;
            }
            double elapsed = (now - anim.Start).TotalMilliseconds;
            double value;
            if (elapsed >= 750)
            {
                value = anim.To;
                _labelAnim.Remove(ev);
            }
            else
            {
                value = anim.From + (anim.To - anim.From) *
                    Math.Sin(elapsed / 750.0 * Math.PI / 2);
                active = true;
            }
            placement.DisplayTime = value;
            _labelLast[ev] = value;
        }

        if (_labelLast.Count > 0)
        {
            var stale = _labelLast.Keys.Where(e => !seen.Contains(e))
                .ToList();
            foreach (TraceEventLabel ev in stale)
            {
                _labelLast.Remove(ev);
                _labelAnim.Remove(ev);
            }
        }
        if (active)
        {
            if (!_labelAnimTimer.Enabled) _labelAnimTimer.Start();
        }
        else
        {
            _labelAnimTimer.Stop();
        }
    }

    private static double AnimationValue(LabelAnimation anim, DateTime now)
    {
        double elapsed = (now - anim.Start).TotalMilliseconds;
        if (elapsed >= 750) return anim.To;
        if (elapsed <= 0) return anim.From;
        return anim.From + (anim.To - anim.From) *
            Math.Sin(elapsed / 750.0 * Math.PI / 2);
    }

    /// <summary>
    /// kj.g9: 2 px density bars at the Event Field edge when labels are
    /// suppressed. Length = 3 + log10(count), alpha fades as density grows.
    /// </summary>
    private void DrawEventHotspots(Graphics g, double start, double end,
        List<TraceEventLabel> events)
    {
        if (!_showEventHotspots ||
            _fieldDisplayMode == TraceFieldDisplayMode.Compact)
        {
            return;
        }
        int height = (int)(_dataBottom - _dataTop);
        if (height <= 0) return;
        var counts = new int[height];
        foreach (var ev in events)
        {
            int y = (int)MapY(ev.Time, start, end) - (int)_dataTop;
            if (y < 0 || y >= height) continue;
            counts[y]++;
        }
        for (int i = 0; i < height; i++)
        {
            int count = counts[i];
            if (count <= 0) continue;
            double length = 3 + Math.Log10(count);
            double level = 255.0 * Math.Min(0.7,
                Math.Max(0.0, 1.0 - (length - 2) / 5.0));
            if (level <= 0) continue;
            int gray = (int)level;
            using var brush = new SolidBrush(Color.FromArgb(gray, gray, gray));
            g.FillRectangle(brush, (float)(_eventLeft + 3),
                (float)(_dataTop + i), (float)length, 2f);
        }
    }

    private static Pen EventPen(EventKind kind, bool dashed, bool blue)
    {
        Color color = blue ? Color.Blue : kind switch
        {
            EventKind.Block => Color.Red,
            EventKind.Return => ReturnBorder,
            EventKind.Timeout => Color.Orange,
            EventKind.Error => ErrorFill,
            _ => Color.Gray,
        };
        var pen = new Pen(color, 1f);
        if (dashed) pen.DashStyle = DashStyle.Dash;
        return pen;
    }

    private void DrawEventLabelBox(Graphics g, RectangleF box, string text,
        TraceEventLabel ev, bool focused)
    {
        DrawEventLabelChrome(g, box, ev, focused);
        using var textBrush = new SolidBrush(Color.Black);
        g.DrawString(text, _fontLabel, textBrush, box.X + 1, box.Y + 1);
    }

    private void DrawEventLabelChrome(Graphics g, RectangleF box,
        TraceEventLabel ev, bool focused)
    {
        Color fill = ev.Kind switch
        {
            EventKind.Block => BlockFill,
            EventKind.Return => ReturnFill,
            EventKind.Timeout => TimeoutFill,
            EventKind.UserEvent => UserFill,
            EventKind.Notice => NoticeFill,
            EventKind.Error => ErrorFill,
            _ => CallFill,
        };
        Color border = focused ? Color.Blue : ev.Kind switch
        {
            EventKind.Block => BlockBorder,
            EventKind.Return => ReturnBorder,
            EventKind.Timeout => TimeoutBorder,
            EventKind.Error => ErrorFill,
            _ => Color.Gray,
        };

        using var shadow = new Pen(Color.Gray);
        g.DrawRectangle(shadow, box.X + 1, box.Y + 1, box.Width, box.Height);
        using var fillBrush = new SolidBrush(fill);
        g.FillRectangle(fillBrush, box);
        using var borderPen = new Pen(border, 1f);
        g.DrawRectangle(borderPen, box.X, box.Y, box.Width, box.Height);
    }

    /// <summary>
    /// Official "(M in selection)" suffix: events belonging to the current
    /// selection (selected event, fragment or instance range).
    /// </summary>
    private int SelectionEventCount(List<TraceEventLabel> events)
    {
        var sel = _selection;
        if (sel == null) return 0;
        int count = 0;
        foreach (var ev in events)
        {
            if (sel.Label != null && ReferenceEquals(ev, sel.Label))
            {
                count++;
                continue;
            }
            if (sel.Fragment != null &&
                ReferenceEquals(ev.Actor, sel.Fragment.Actor) &&
                ev.Time >= sel.Fragment.Start &&
                ev.Time <= sel.Fragment.End)
            {
                count++;
            }
        }
        return count;
    }

    private void DrawEventSummary(Graphics g)
    {
        using var brush = new SolidBrush(MutedColor);
        // Count the user-hidden actors only; inactivity-hidden lanes are a
        // display option and must not look like filter changes.
        int visible = _trace.Actors.Count(a => a.Visible);
        int hidden = _trace.Actors.Count - visible;
        string text = hidden > 0
            ? $"{visible} actors · {hidden} hidden"
            : $"{visible} actors";
        g.DrawString(text, _fontSmall, brush, (float)(_eventLeft + 4),
            (float)(_dataBottom + 4));
    }

    /// <summary>
    /// Official playhead/current-time band (ARGB 128,128,128,255) with the
    /// black right-aligned clock label. Horizontal is transposed (approx.).
    /// </summary>
    private void DrawBookmarks(Graphics g, double start, double end)
    {
        if (!_showBookmarks || _bookmarks == null ||
            _bookmarks.Count == 0)
        {
            return;
        }
        using var pen = new Pen(Color.FromArgb(0x2E, 0x7D, 0x32), 1.4f)
        {
            DashStyle = DashStyle.Dash,
        };
        using var flag = new SolidBrush(Color.FromArgb(0xD0, 0x2E, 0x7D, 0x32));
        foreach (TraceBookmark bookmark in _bookmarks)
        {
            if (bookmark == null || bookmark.Time < start ||
                bookmark.Time > end)
            {
                continue;
            }
            if (_vertical)
            {
                float y = (float)MapY(bookmark.Time, start, end);
                g.DrawLine(pen, 0f, y, (float)_eventRight, y);
                g.FillPolygon(flag, new[]
                {
                    new PointF(0f, y - 4f),
                    new PointF(7f, y),
                    new PointF(0f, y + 4f),
                });
                if (ReferenceEquals(_selection?.Bookmark, bookmark))
                {
                    DrawBlueGlow(g, new RectangleF(0f, y - 5f, 8f, 10f));
                }
            }
            else
            {
                float x = (float)MapX(bookmark.Time, start, end,
                    _scheduleLeft, _scheduleRight);
                float bottom = (float)(_horizontalFieldVisible
                    ? _eventBottom
                    : _dataBottom);
                g.DrawLine(pen, x, (float)_dataTop, x, bottom);
                g.FillPolygon(flag, new[]
                {
                    new PointF(x - 4f, (float)_dataTop),
                    new PointF(x + 4f, (float)_dataTop),
                    new PointF(x, (float)_dataTop + 6f),
                });
                if (ReferenceEquals(_selection?.Bookmark, bookmark))
                {
                    DrawBlueGlow(g,
                        new RectangleF(x - 5f, (float)_dataTop, 10f, 7f));
                }
            }
        }
    }

    private void DrawPlayhead(Graphics g, double start, double end)
    {
        if (!_hasCurrentTime) return;
        if (_timeSelStart.HasValue && _timeSelEnd.HasValue &&
            _timeSelEnd.Value - _timeSelStart.Value > 1e-12)
        {
            return;
        }
        if (_currentTime < start || _currentTime > end) return;
        using var band = new SolidBrush(Color.FromArgb(128, 128, 128, 255));
        using var line = new Pen(Color.FromArgb(128, 64, 64, 64));
        string text = TraceFormat.Clock(_currentTime);
        if (_vertical)
        {
            float y = (float)MapY(_currentTime, start, end);
            g.FillRectangle(band, 0, y - 8, SurfaceWidth, 16);
            g.DrawLine(line, 0, y, SurfaceWidth - 26, y);
            var size = g.MeasureString(text, _fontClock);
            g.DrawString(text, _fontClock, Brushes.Black,
                SurfaceWidth - size.Width - 21, y - 6);
        }
        else
        {
            float x = (float)MapX(_currentTime, start, end, _scheduleLeft,
                _scheduleRight);
            g.FillRectangle(band, x - 8, (float)_dataTop, 16,
                (float)Math.Max(0, _dataBottom - _dataTop));
            g.DrawLine(line, x, (float)_dataTop, x, (float)_dataBottom);
            g.DrawString(text, _fontClock, Brushes.Black, x + 3,
                (float)_dataTop + 2);
        }
    }

    /// <summary>
    /// Selected interval band + duration/bracket (official i6/je painter).
    /// Vertical geometry follows the official offsets; horizontal uses
    /// normal text instead of rotated text (documented approximation).
    /// </summary>
    private void DrawTimeSelection(Graphics g)
    {
        if (!_timeSelStart.HasValue || !_timeSelEnd.HasValue) return;
        double selectionStart = _timeSelStart.Value;
        double selectionEnd = _timeSelEnd.Value;
        if (selectionEnd - selectionStart <= 1e-12) return;

        var (visibleStart, visibleEnd) = Window();
        if (selectionEnd < visibleStart ||
            selectionStart > visibleEnd)
        {
            return;
        }
        double start = Math.Max(selectionStart, visibleStart);
        double end = Math.Min(selectionEnd, visibleEnd);
        double length = selectionEnd - selectionStart;
        string duration = TraceFormat.MeasureDuration(length);
        var size = g.MeasureString(duration, _fontClock);
        using var fill = new SolidBrush(TimeSelectionFill);
        using var edge = new Pen(TimeSelectionEdge);

        if (_vertical)
        {
            float y1 = (float)MapY(start, visibleStart, visibleEnd);
            float y2 = (float)MapY(end, visibleStart, visibleEnd);
            if (y2 < y1) (y1, y2) = (y2, y1);
            float right = SurfaceWidth - 16;
            g.FillRectangle(fill, 0, y1, right,
                Math.Max(3, y2 - y1));
            float bracketX = right - size.Width - 26;
            g.DrawLine(edge, bracketX, y1, bracketX, y2);
            g.DrawLine(edge, bracketX - 7, y1, bracketX + 7, y1);
            g.DrawLine(edge, bracketX - 7, y2, bracketX + 7, y2);
            float textY = (y1 + y2) / 2 - 6;
            if (y2 - y1 < 16) textY = y1 - 15;
            g.DrawString(duration, _fontClock, Brushes.Black,
                bracketX + 5, textY);
            if (y2 - y1 >= 32)
            {
                string startText = TraceFormat.Clock(selectionStart);
                string endText = TraceFormat.Clock(selectionEnd);
                var startSize = g.MeasureString(startText, _fontClock);
                var endSize = g.MeasureString(endText, _fontClock);
                g.DrawString(startText, _fontClock, Brushes.Black,
                    right - 6 - startSize.Width, y1);
                g.DrawString(endText, _fontClock, Brushes.Black,
                    right - 6 - endSize.Width, y2 - 12);
            }
        }
        else
        {
            float x1 = (float)MapX(start, visibleStart, visibleEnd,
                _scheduleLeft, _scheduleRight);
            float x2 = (float)MapX(end, visibleStart, visibleEnd,
                _scheduleLeft, _scheduleRight);
            if (x2 < x1) (x1, x2) = (x2, x1);
            float top = (float)_dataTop;
            float axisY = (float)((_horizontalFieldVisible
                ? _eventBottom : _dataBottom) + 6);
            g.FillRectangle(fill, x1, top,
                Math.Max(3, x2 - x1), Math.Max(0, axisY - top));
            float bracketY = axisY - size.Height - 26;
            g.DrawLine(edge, x1, bracketY, x2, bracketY);
            g.DrawLine(edge, x1, bracketY - 7, x1, bracketY + 7);
            g.DrawLine(edge, x2, bracketY - 7, x2, bracketY + 7);
            g.DrawString(duration, _fontClock, Brushes.Black,
                (x1 + x2) / 2 - size.Width / 2, bracketY - size.Height - 2);
            if (x2 - x1 >= 32)
            {
                g.DrawString(TraceFormat.Clock(selectionStart),
                    _fontClock, Brushes.Black, x1, bracketY - size.Height - 16);
                var endSize = g.MeasureString(
                    TraceFormat.Clock(selectionEnd), _fontClock);
                g.DrawString(TraceFormat.Clock(selectionEnd), _fontClock,
                    Brushes.Black, x2 - endSize.Width,
                    bracketY - size.Height - 16);
            }
        }
    }

    /// <summary>Visible-window start/end labels (official style).</summary>
    private void DrawWindowLabels(Graphics g)
    {
        var (start, end) = Window();
        using var brush = new SolidBrush(Color.Black);
        string startText = TraceFormat.Clock(start);
        string endText = TraceFormat.Clock(end);
        if (_vertical)
        {
            var size = g.MeasureString(startText, _fontClock);
            g.DrawString(startText, _fontClock, brush,
                SurfaceWidth - size.Width - 6, 0);
            size = g.MeasureString(endText, _fontClock);
            g.DrawString(endText, _fontClock, brush,
                SurfaceWidth - size.Width - 6,
                SurfaceHeight - 15);
        }
        else
        {
            // Right-align to the time plot; the actor legend occupies the
            // right-hand field.
            var size = g.MeasureString(startText, _fontClock);
            g.DrawString(startText, _fontClock, brush,
                (float)(_scheduleRight - size.Width - 6), 0);
            size = g.MeasureString(endText, _fontClock);
            g.DrawString(endText, _fontClock, brush,
                (float)(_scheduleRight - size.Width - 6),
                SurfaceHeight - 15);
        }
    }

    private void DrawHorizontalHeader(Graphics g, List<TraceActor> actors,
        int laneHeight, bool showLegend)
    {
        using var back = new SolidBrush(HeaderColor);
        g.FillRectangle(back, 0, 0, SurfaceWidth, 24);
        using var bold = new SolidBrush(TextColor);
        g.DrawString("Trace View - Horizontal", _fontBold, bold, 8, 4);
        using var muted = new SolidBrush(MutedColor);
        // Keep the CPU label clear of the "Trace View - Horizontal" title.
        g.DrawString("CPU 0", _fontSmall, muted, 190f, 5);
        if (showLegend)
        {
            g.DrawString("Actors", _fontBold, bold,
                SurfaceWidth - 12 - 168 + 8, 4);
        }
    }

    private void DrawHorizontalGrid(Graphics g, List<TraceActor> actors,
        int laneHeight, double start, double end, bool showLegend)
    {
        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        for (int i = 0; i < actors.Count; i++)
        {
            var actor = actors[i];
            int y = (int)_dataTop + i * laneHeight;
            g.DrawLine(grid, 0, y, SurfaceWidth, y);

            // Dynamic legend names live in the right-hand legend field.
            // Background legend (or a too-narrow dynamic view) keeps
            // semi-transparent names in each lane.
            if (!showLegend)
            {
                using var chip = new SolidBrush(actor.Color);
                g.FillRectangle(chip, 8, y + laneHeight / 2 - 5, 10, 10);
                if (_showActorNames)
                {
                    using var text = new SolidBrush(
                        Color.FromArgb(130, TextColor));
                    g.DrawString(actor.Name, _fontBold, text, 24, y + 2);
                    using var prio = new SolidBrush(
                        Color.FromArgb(110, Color.DimGray));
                    g.DrawString($"prio {actor.Priority}", _fontTiny,
                        prio, 24, y + 14);
                }
                _actorHits.Add(new ActorHit(
                    new Rectangle(0, y, 168, laneHeight), actor));
            }
        }

        double bottom = _horizontalFieldVisible ? _eventBottom : _dataBottom;
        g.DrawLine(grid, 0, (float)_dataBottom, SurfaceWidth,
            (float)_dataBottom);
        g.DrawLine(axis, (float)_scheduleLeft, (float)_dataTop,
            (float)_scheduleLeft, (float)bottom);

        if (_fieldConfigs.Count > 0)
        {
            var groups = BuildFieldGroups(includeHidden: false);
            int index = 0;
            using var fieldPen = new Pen(AxisColor, 1.5f);
            foreach (FieldGroup group in groups)
            {
                index += group.Actors.Count;
                if (index <= 0 || index >= actors.Count) continue;
                float y = (float)(_dataTop + index * laneHeight);
                g.DrawLine(fieldPen, 0, y, SurfaceWidth, y);
            }
        }
    }

    private void DrawVerticalFieldSeparators(Graphics g,
        List<ActorColumn> columns)
    {
        var groups = BuildFieldGroups(includeHidden: false);
        int index = 0;
        using var pen = new Pen(AxisColor, 1.5f);
        foreach (FieldGroup group in groups)
        {
            index += group.Actors.Count;
            if (index <= 0 || index >= columns.Count) continue;
            float x = (float)(columns[index].X - 1);
            g.DrawLine(pen, x, (float)_dataTop, x, (float)_dataBottom);
        }
    }

    /// <summary>
    /// Official horizontal time bands: alternating LightGray/White vertical
    /// columns across the whole plot (no row stripes, no tick grid lines).
    /// </summary>
    private void DrawHorizontalTimeBands(Graphics g, double start, double end)
    {
        int left = (int)_scheduleLeft;
        int right = (int)_scheduleRight;
        int top = (int)_dataTop;
        int bottom = (int)(_horizontalFieldVisible ? _eventBottom : _dataBottom);
        if (right <= left || bottom <= top) return;

        double step = ChooseTimeStep(Math.Max(1e-9, end - start));
        long first = (long)Math.Floor(start / step);
        using var gray = new SolidBrush(Color.LightGray);
        using var white = new SolidBrush(Color.White);
        int index = 0;
        for (double t = first * step; t < end; t += step, index++)
        {
            double x1 = MapX(Math.Max(t, start), start, end, left, right);
            double x2 = MapX(Math.Min(t + step, end), start, end, left, right);
            if (x2 <= x1) continue;
            g.FillRectangle((index & 1) == 0 ? gray : white,
                (float)x1, top, (float)(x2 - x1), bottom - top);
        }
    }

    /// <summary>
    /// Official horizontal view draws its time ruler along the top edge
    /// (Trace View - Horizontal.png). The bottom axis keeps the textual
    /// clock labels in this implementation.
    /// </summary>
    private void DrawHorizontalTopRuler(Graphics g, double start, double end)
    {
        double y = _horizontalBandHeight > 0
            ? _horizontalBandTop : _dataTop;
        using var pen = new Pen(AxisColor);
        g.DrawLine(pen, (float)_scheduleLeft, (float)y,
            (float)_scheduleRight, (float)y);
        double step = ChooseTimeStep(Math.Max(1e-9, end - start));
        long first = (long)Math.Ceiling(start / step);
        for (double t = first * step; t <= end + 1e-12; t += step)
        {
            double x = MapX(t, start, end, _scheduleLeft, _scheduleRight);
            g.DrawLine(pen, (float)x, (float)y, (float)x, (float)y + 5f);
        }
    }

    private void DrawHorizontalFragments(Graphics g, List<TraceActor> actors,
        int laneHeight, double start, double end)
    {
        if (_showInstanceLines)
        {
            using var line = new Pen(Color.FromArgb(70, Color.Black), 1f)
            {
                DashStyle = DashStyle.Dot,
            };
            for (int i = 0; i < actors.Count; i++)
            {
                int top = (int)_dataTop + i * laneHeight + 4;
                int height = Math.Max(4, laneHeight - 8);
                var instances = TraceInstanceQueries.ForActor(actors[i]);
                foreach (var instance in instances)
                {
                    if (instance.Start < start || instance.Start > end)
                        continue;
                    float x = (float)MapX(instance.Start, start, end,
                        _scheduleLeft, _scheduleRight);
                    g.DrawLine(line, x, top, x, top + height);
                }
            }
        }

        for (int i = 0; i < actors.Count; i++)
        {
            var actor = actors[i];
            int y = (int)_dataTop + i * laneHeight + 4;
            int h = Math.Max(4, laneHeight - 8);
            foreach (var fragment in actor.Fragments)
            {
                if (fragment.End <= start || fragment.Start >= end) continue;
                double x1 = MapX(Math.Max(fragment.Start, start), start, end,
                    _scheduleLeft, _scheduleRight);
                double x2 = MapX(Math.Min(fragment.End, end), start, end,
                    _scheduleLeft, _scheduleRight);
                var rect = new RectangleF((float)x1, y,
                    (float)Math.Max(1, x2 - x1 - 0.4), h);
                using var brush = new SolidBrush(actor.Color);
                g.FillRectangle(brush, rect);
                if (rect.Width > 3f && rect.Height > 3f)
                {
                    g.DrawRectangle(Pens.Black, rect.X, rect.Y,
                        rect.Width, rect.Height);
                }
                else if (_showSmallFragmentMarkers &&
                         _displaySize != TraceDisplaySize.Minimum)
                {
                    DrawSmallMarkerHorizontal(g, rect);
                }
                _fragmentHits.Add(new FragmentHit(rect, actor, fragment));
            }
        }
    }

    private void DrawHorizontalTimeAxis(Graphics g, double start, double end)
    {
        double y = (_horizontalFieldVisible ? _eventBottom : _dataBottom) + 6;
        using var axis = new Pen(AxisColor);
        g.DrawLine(axis, (float)_scheduleLeft, (float)y,
            (float)_scheduleRight, (float)y);
        double step = ChooseTimeStep(Math.Max(1e-9, end - start));
        long first = (long)Math.Ceiling(start / step);
        using var brush = new SolidBrush(MutedColor);
        for (double t = first * step; t <= end + 1e-12; t += step)
        {
            double x = MapX(t, start, end, _scheduleLeft, _scheduleRight);
            g.DrawLine(axis, (float)x, (float)y, (float)x, (float)y + 4);
            string label = TraceFormat.Clock(t);
            var size = g.MeasureString(label, _fontClock);
            g.DrawString(label, _fontClock, brush,
                (float)(x - size.Width / 2), (float)y + 5);
        }
    }

    /// <summary>
    /// Official horizontal Actor Names field (kh, spec_2.md §3.5): rotated
    /// actor-name boxes placed at each instance time in a band above the
    /// scheduling lanes, with a leader and colored dot at the band bottom.
    /// Our model has no per-instance name labels, so instance starts are
    /// used and the box is centered on the time axis.
    /// </summary>
    private void DrawHorizontalActorBand(Graphics g,
        List<TraceActor> actors, double start, double end)
    {
        if (_horizontalBandHeight <= 0) return;
        int top = (int)_horizontalBandTop;
        int height = (int)_horizontalBandHeight;
        int bottom = top + height;
        int left = (int)_scheduleLeft;
        int right = (int)_scheduleRight;
        if (right <= left || height <= 8) return;

        using var back = new SolidBrush(Color.FromArgb(0xF7, 0xF8, 0xFA));
        g.FillRectangle(back, left, top, right - left, height);
        using var axis = new Pen(AxisColor);
        g.DrawLine(axis, left, bottom, right, bottom);

        TraceActor selected = _selection?.Actor;
        var labels = new List<BandLabel>();
        foreach (var actor in actors)
        {
            var size = g.MeasureString(actor.Name, _fontActor, 1000,
                StringFormat.GenericTypographic);
            int boxWidth = (int)Math.Ceiling(size.Height) + 2;
            int boxHeight = (int)Math.Ceiling(size.Width) + 2;
            boxHeight = Math.Min(boxHeight, height - 8);
            if (boxHeight < 10) continue;
            TraceInstance first = null;
            foreach (var instance in TraceInstanceQueries.ForActor(actor))
            {
                if (instance.Start < start || instance.Start > end) continue;
                first = instance;
                break;
            }
            if (first == null) continue;
            double x = MapX(first.Start, start, end, left, right);
            labels.Add(new BandLabel
            {
                X = x,
                Box = new RectangleF((float)x - boxWidth / 2f,
                    top + 4, boxWidth, boxHeight),
                Actor = actor,
                Instance = first,
                Selected = ReferenceEquals(selected, actor),
            });
        }

        // The official field fans out every instance; that becomes a solid
        // fence at demo densities. Show one name per actor (its first
        // visible instance) and spread overlapping boxes along the band,
        // keeping the leader dot on the instance time.
        labels.Sort((a, b) => a.X.CompareTo(b.X));
        float lastRight = -10000f;
        foreach (BandLabel label in labels)
        {
            float boxLeft = label.Box.Left;
            if (boxLeft < lastRight + 2f) boxLeft = lastRight + 2f;
            if (boxLeft > right - label.Box.Width)
            {
                boxLeft = Math.Max(lastRight + 2f,
                    right - label.Box.Width);
            }
            if (boxLeft + label.Box.Width > right) continue;
            RectangleF box = new RectangleF(boxLeft, label.Box.Top,
                label.Box.Width, label.Box.Height);
            lastRight = box.Right;
            using var fill = new SolidBrush(label.Selected
                ? Color.LightYellow : Color.White);
            using var border = new Pen(
                label.Selected ? Color.Blue : Color.Gray, 1f);
            g.FillRectangle(fill, box);
            g.DrawRectangle(border, box.X, box.Y,
                box.Width, box.Height);

            DrawRotatedText(g, label.Actor.Name, _fontActor, TextColor,
                box.Left + box.Width / 2.0, box.Bottom - 2);

            float dotY = bottom - 7;
            float x = (float)label.X;
            float boxCenterX = box.Left + box.Width / 2f;
            using var dot = new SolidBrush(label.Actor.Color);
            using var leader = new Pen(
                label.Selected ? Color.Blue : Color.Gray, 1f);
            g.FillEllipse(dot, x - 3.5f, dotY, 7, 7);
            g.DrawEllipse(border, x - 3.5f, dotY, 7, 7);
            g.DrawBezier(leader, boxCenterX, box.Bottom,
                boxCenterX, box.Bottom + 10f,
                x, dotY - 10f, x, dotY);

            TraceFragment fragment = label.Instance.Fragments.Count > 0
                ? label.Instance.Fragments[0] : null;
            if (fragment != null)
            {
                _fragmentHits.Add(new FragmentHit(box, label.Actor,
                    fragment));
            }
        }
    }

    private sealed class BandLabel
    {
        public double X;
        public RectangleF Box;
        public TraceActor Actor;
        public TraceInstance Instance;
        public bool Selected;
    }

    /// <summary>
    /// Official horizontal Dynamic Legend: an actor field on the right with
    /// color, name, priority and a visibility check box (the help page
    /// documents selecting displayed actors from this legend). Hidden actors
    /// stay listed so they can be restored from here.
    /// </summary>
    private void DrawHorizontalLegend(Graphics g, List<TraceActor> actors,
        int legendWidth)
    {
        // Leave the same 12 px right margin as the time plot, so the gap
        // between the two fields is exactly FieldGap (40 px). The legend
        // starts beside the Actor Names band when it is present.
        int legendX = SurfaceWidth - 12 - legendWidth;
        int top = (int)(_horizontalBandHeight > 0
            ? _horizontalBandTop : _dataTop);
        int bottom = (int)(_horizontalFieldVisible
            ? _eventBottom : _dataBottom);
        if (legendX <= 0 || bottom <= top) return;

        _horizontalLegendBounds = new Rectangle(legendX, top, legendWidth,
            bottom - top);
        int rowHeight = 26;
        const int headerHeight = 18;
        bool grouped = _fieldConfigs.Count > 0;
        var groups = BuildFieldGroups(includeHidden: true);
        using var axis = new Pen(AxisColor);
        using var separator = new Pen(GridColor);
        int y = top;
        int actorRow = 0;
        bool full = false;
        foreach (FieldGroup group in groups)
        {
            if (full) break;
            if (grouped)
            {
                if (y + headerHeight > bottom) break;
                using var headerBack = new SolidBrush(
                    Color.FromArgb(0xEC, 0xF0, 0xF5));
                g.FillRectangle(headerBack, legendX, y, legendWidth,
                    headerHeight);
                using var headerText = new SolidBrush(TextColor);
                g.DrawString(group.Name, _fontBold, headerText,
                    legendX + 8, y + 2);
                g.DrawLine(separator, legendX, y + headerHeight,
                    legendX + legendWidth, y + headerHeight);
                y += headerHeight;
            }
            foreach (TraceActor actor in group.Actors)
            {
                if (y + rowHeight > bottom)
                {
                    full = true;
                    break;
                }
                bool selected = ReferenceEquals(_selection?.Actor, actor);
                using var back = new SolidBrush(selected
                    ? Color.LightYellow
                    : (actorRow & 1) == 0
                        ? Color.FromArgb(0xF7, 0xF8, 0xFA)
                        : Color.White);
                g.FillRectangle(back, legendX, y, legendWidth, rowHeight);

                using var chip = new SolidBrush(actor.Color);
                g.FillRectangle(chip, legendX + 8, y + 7, 10, 10);
                if (_showActorNames)
                {
                    using var text = new SolidBrush(actor.Visible
                        ? TextColor : MutedColor);
                    g.DrawString(actor.Name, _fontBold, text,
                        legendX + 24, y + 1);
                    using var prio = new SolidBrush(Color.DimGray);
                    g.DrawString($"prio {actor.Priority}", _fontTiny,
                        prio, legendX + 24, y + 13);
                }

                var check = new Rectangle(legendX + legendWidth - 22,
                    y + 7, 11, 11);
                g.DrawRectangle(Pens.DimGray, check);
                if (actor.Visible)
                {
                    using var checkPen = new Pen(
                        Color.FromArgb(0x1A, 0x73, 0xE8), 1.6f);
                    g.DrawLines(checkPen, new[]
                    {
                        new PointF(check.Left + 2, check.Top + 6),
                        new PointF(check.Left + 4, check.Top + 9),
                        new PointF(check.Left + 10, check.Top + 1),
                    });
                }
                _checkHits.Add(new CheckHit(check, actor));
                _actorHits.Add(new ActorHit(
                    new Rectangle(legendX, y, legendWidth - 26,
                        rowHeight), actor));
                _legendRows.Add(new LegendRowHit(
                    new Rectangle(legendX, y, legendWidth, rowHeight),
                    actor));
                g.DrawLine(separator, legendX, y + rowHeight,
                    legendX + legendWidth, y + rowHeight);
                y += rowHeight;
                actorRow++;
            }
        }

        g.DrawLine(axis, legendX, top, legendX, bottom);
    }

    /// <summary>
    /// Horizontal Event Field painter (port of the official kj.an / i8
    /// layout): rotated labels in a strip below the actor lanes, connected
    /// to their event markers by a dashed connector and a cubic leader.
    /// </summary>
    private void DrawHorizontalEventLabels(Graphics g, List<TraceActor> actors,
        int laneHeight, double start, double end)
    {
        if (!_showEvents) return;
        double fieldWidth = _eventRight - _eventLeft;
        if (fieldWidth < 80) return;

        var all = _trace.Events
            .Where(e => e.Time >= start && e.Time <= end && IsEventVisible(e))
            .OrderBy(e => e.Time)
            .ToList();
        if (all.Count == 0) return;

        int capacity = Math.Max(1, (int)((fieldWidth - 20) / LabelMinStep));
        var chosen = new List<TraceEventLabel>();
        if (all.Count <= capacity)
        {
            chosen.AddRange(all);
        }
        else
        {
            for (int i = 0; i < capacity; i++)
            {
                int index = capacity == 1 ? 0 :
                    (int)Math.Round(i * (all.Count - 1) /
                        (double)(capacity - 1));
                if (!chosen.Contains(all[index])) chosen.Add(all[index]);
            }
        }

        var placements = BuildLabelLayout(chosen, start, end, fieldWidth);
        AnimatePlacements(placements);
        var laneOf = new Dictionary<TraceActor, int>();
        for (int i = 0; i < actors.Count; i++) laneOf[actors[i]] = i;

        double slotY = _eventTop + LabelEdgeGap + LabelSlotPrimary;
        int shown = 0;
        foreach (var placement in placements)
        {
            var ev = placement.Event;
            if (!laneOf.TryGetValue(ev.Actor, out int lane)) continue;

            double eventX = MapX(ev.Time, start, end, _eventLeft, _eventRight);
            double labelX = MapX(placement.DisplayTime, start, end,
                _eventLeft, _eventRight);
            // Official collapse rule: labels never fly outside the field.
            if (labelX > _eventRight + 10 || labelX < _eventLeft - 10)
            {
                labelX = eventX;
            }

            SizeF textSize = g.MeasureString(ev.Text, _fontLabel);
            float boxWidth = (float)Math.Ceiling(textSize.Height) + 2;
            float boxHeight = (float)Math.Ceiling(textSize.Width) + 2;
            if (slotY + boxHeight > _eventBottom - 2) continue;

            var box = new RectangleF((float)labelX - 10, (float)slotY,
                boxWidth, boxHeight);

            bool focused = (_selection?.Label != null &&
                ReferenceEquals(ev, _selection.Label)) ||
                (_hoverLabel != null &&
                 ReferenceEquals(ev, _hoverLabel));

            // Connector starts at the actor fragment's bottom (official
            // ks.hh); without a fragment it falls back to the actor area.
            double connectorY = _dataBottom + 3;
            int laneTop = (int)_dataTop + lane * laneHeight;
            foreach (var fragment in ev.Actor.Fragments)
            {
                if (fragment.Start <= ev.Time && ev.Time <= fragment.End)
                {
                    double fragmentHeight = Math.Max(4, laneHeight - 8);
                    connectorY = laneTop + 4 + fragmentHeight - 3;
                    break;
                }
            }
            using (var connector = EventPen(ev.Kind, true, focused))
            {
                g.DrawLine(connector, (float)eventX, (float)connectorY,
                    (float)eventX, (float)_eventTop);
            }
            using (var leader = EventPen(ev.Kind, false, focused))
            {
                g.DrawBezier(leader,
                    (float)eventX, (float)_eventTop,
                    (float)eventX, (float)(_eventTop + LeaderTangent),
                    (float)labelX, (float)(slotY - LeaderTangent),
                    (float)labelX, (float)slotY);
            }

            DrawHorizontalLabelBox(g, box, ev.Text, ev, focused);
            if (focused) DrawBlueGlow(g, box);
            _labelHits.Add(new LabelHit(box, ev));
            shown++;
        }

        int hidden = Math.Max(0, all.Count - shown);
        if (hidden > 0)
        {
            DrawHorizontalHiddenSummary(g, hidden,
                SelectionEventCount(all));
            DrawHorizontalEventHotspots(g, start, end, all);
        }
    }

    private void DrawHorizontalLabelBox(Graphics g, RectangleF box, string text,
        TraceEventLabel ev, bool focused)
    {
        DrawEventLabelChrome(g, box, ev, focused);
        int width = Math.Max(1, (int)Math.Ceiling(box.Width));
        int height = Math.Max(1, (int)Math.Ceiling(box.Height));
        using var bitmap = new Bitmap(width, height,
            PixelFormat.Format32bppArgb);
        using (var bitmapGraphics = Graphics.FromImage(bitmap))
        {
            bitmapGraphics.Clear(Color.Transparent);
            bitmapGraphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            using var format = new StringFormat(
                StringFormatFlags.DirectionVertical |
                StringFormatFlags.NoWrap |
                StringFormatFlags.NoFontFallback);
            using var brush = new SolidBrush(Color.Black);
            bitmapGraphics.DrawString(text, _fontLabel, brush, 1f, 1f, format);
        }
        g.DrawImageUnscaled(bitmap, (int)box.X, (int)box.Y);
    }

    private void DrawHorizontalHiddenSummary(Graphics g, int hidden,
        int selected)
    {
        string text = $"Zoom in to show {hidden} events";
        if (selected > 0) text += $" ({selected} in selection)";
        using var format = new StringFormat(
            StringFormatFlags.DirectionVertical | StringFormatFlags.NoWrap);
        using var brush = new SolidBrush(Color.Gray);
        double x = _eventLeft + (_eventRight - _eventLeft) * 0.2;
        g.DrawString(text, _fontSmall, brush, (float)x,
            (float)(_eventTop + 10), format);
    }

    private void DrawHorizontalEventHotspots(Graphics g, double start,
        double end, List<TraceEventLabel> events)
    {
        if (!_showEventHotspots ||
            _fieldDisplayMode == TraceFieldDisplayMode.Compact)
        {
            return;
        }
        int width = (int)(_eventRight - _eventLeft);
        int height = (int)(_eventBottom - _eventTop);
        if (width <= 0 || height < 8) return;

        var counts = new int[width];
        foreach (var ev in events)
        {
            int x = (int)MapX(ev.Time, start, end, _eventLeft, _eventRight)
                    - (int)_eventLeft;
            if (x < 0 || x >= width) continue;
            counts[x]++;
        }
        for (int i = 0; i < width; i++)
        {
            int count = counts[i];
            if (count <= 0) continue;
            double length = 3 + Math.Log10(count);
            double level = 255.0 * Math.Min(0.7,
                Math.Max(0.0, 1.0 - (length - 2) / 5.0));
            if (level <= 0) continue;
            int gray = (int)level;
            using var brush = new SolidBrush(Color.FromArgb(gray, gray, gray));
            g.FillRectangle(brush, (float)(_eventLeft + i),
                (float)(_eventTop + 3), 2f, (float)length);
        }
    }

    private void DrawSelectionOverlay(Graphics g)
    {
        if (_selections.Count == 0) return;
        var actors = VisibleActors();
        var (start, end) = Window();
        var columns = _vertical ? BuildActorColumns() : null;
        for (int i = _selections.Count - 1; i >= 0; i--)
        {
            var sel = _selections[i];
            if (sel?.Actor == null || !sel.Actor.Visible) continue;
            int index = actors.IndexOf(sel.Actor);
            if (index < 0) continue;
            // Current selection = Blue; additional Ctrl selections = Coral.
            Color color = i == 0 ? Color.Blue : Color.Coral;
            double anchor = sel.Label != null ? sel.Label.Time
                : sel.Fragment != null ? sel.Fragment.Start
                : sel.Time;

            if (_vertical)
            {
                var column = columns.FirstOrDefault(c => c.Actor == sel.Actor);
                if (column == null) continue;
                double x = column.X;
                double y1, y2;
                if (sel.Fragment != null)
                {
                    y1 = MapY(Math.Max(sel.Fragment.Start, start), start, end);
                    y2 = MapY(Math.Min(sel.Fragment.End, end), start, end);
                }
                else
                {
                    y1 = y2 = MapY(sel.Time, start, end);
                }
                var rect = new RectangleF((float)(x - 3), (float)(y1 - 3),
                    (float)(column.Width + 1),
                    (float)Math.Max(2, y2 - y1 + 6));
                DrawGlow(g, rect, color);
                if (i > 0)
                {
                    using var tick = new SolidBrush(Color.DarkCyan);
                    g.FillRectangle(tick, (float)(x - 1),
                        (float)MapY(anchor, start, end) - 1,
                        (float)(column.Width + 2), 3f);
                }
            }
            else
            {
                int laneHeight = _laneHeight;
                int y = (int)_dataTop + index * laneHeight;
                if (sel.Fragment != null)
                {
                    double x1 = MapX(Math.Max(sel.Fragment.Start, start),
                        start, end, _scheduleLeft, _scheduleRight);
                    double x2 = MapX(Math.Min(sel.Fragment.End, end),
                        start, end, _scheduleLeft, _scheduleRight);
                    var rect = new RectangleF((float)x1, y + 3,
                        (float)Math.Max(2, x2 - x1),
                        Math.Max(4, laneHeight - 6));
                    DrawGlow(g, rect, color);
                }
                else
                {
                    double x = MapX(sel.Time, start, end,
                        _scheduleLeft, _scheduleRight);
                    DrawGlow(g, new RectangleF((float)x - 1, y + 3,
                        2f, Math.Max(4, laneHeight - 6)), color);
                }
                if (i > 0)
                {
                    using var tick = new SolidBrush(Color.DarkCyan);
                    g.FillRectangle(tick,
                        (float)MapX(anchor, start, end, _scheduleLeft,
                            _scheduleRight) - 1,
                        y + 3, 3f, Math.Max(4, laneHeight - 6));
                }
            }

            // Current label glow applies in both orientations.
            if (i == 0 && sel.Label != null)
            {
                foreach (var hit in _labelHits)
                {
                    if (!ReferenceEquals(hit.Event, sel.Label)) continue;
                    DrawGlow(g, hit.Rect, Color.Blue);
                    break;
                }
            }
        }
    }

    private static void DrawBlueGlow(Graphics g, RectangleF rect) =>
        DrawGlow(g, rect, Color.Blue);

    private static void DrawGlow(Graphics g, RectangleF rect, Color color)
    {
        using (var p1 = new Pen(Color.FromArgb(160, color), 1f))
            g.DrawRectangle(p1, rect.X - 1, rect.Y - 1,
                rect.Width + 2, rect.Height + 2);
        using (var p2 = new Pen(Color.FromArgb(128, color), 1f))
            g.DrawRectangle(p2, rect.X - 2, rect.Y - 2,
                rect.Width + 4, rect.Height + 4);
        using (var p3 = new Pen(Color.FromArgb(48, color), 1f))
            g.DrawRectangle(p3, rect.X - 3, rect.Y - 3,
                rect.Width + 6, rect.Height + 6);
        using (var solid = new Pen(color, 1f))
            g.DrawRectangle(solid, rect.X, rect.Y, rect.Width, rect.Height);
    }

    private void UpdateHover(Point p)
    {
        TraceEventLabel hover = null;
        foreach (var hit in _labelHits)
        {
            if (hit.Rect.Contains(p))
            {
                hover = hit.Event;
                break;
            }
        }
        if (!ReferenceEquals(hover, _hoverLabel))
        {
            _hoverLabel = hover;
            Cursor = hover != null ? Cursors.Hand : Cursors.Cross;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverLabel != null)
        {
            _hoverLabel = null;
            Cursor = Cursors.Cross;
            Invalidate();
        }
    }

    private ContextMenuStrip BuildLegendMenu(TraceActor actor)
    {
        var menu = new ContextMenuStrip();
        var all = new ToolStripMenuItem("Show All");
        all.Click += (_, _) => ShowAllActors();
        menu.Items.Add(all);
        var none = new ToolStripMenuItem("Show None");
        none.Click += (_, _) => ShowNoneActors();
        menu.Items.Add(none);
        if (actor != null)
        {
            menu.Items.Add(new ToolStripSeparator());
            var only = new ToolStripMenuItem("Show Only " + actor.Name);
            only.Click += (_, _) => ShowOnlyActor(actor);
            menu.Items.Add(only);
        }
        return menu;
    }

    private void ShowLegendContextMenu(Point location, TraceActor actor)
    {
        // Keep the menu alive instead of disposing it from Closed: the
        // drop-down infrastructure still walks closed menus when keyboard
        // focus moves, and disposing there throws ObjectDisposedException.
        // The previous menu is released when a new one is opened.
        _legendMenu?.Dispose();
        _legendMenu = BuildLegendMenu(actor);
        _legendMenu.Show(this, location);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (_trace == null) return;
        _ctrlAtMouseDown = (ModifierKeys & Keys.Control) != 0;
        if (e.Button == MouseButtons.Left) _legendMenuPending = false;
        if (e.Button == MouseButtons.Right)
        {
            // Official horizontal legend: right-clicking gives Show All /
            // Show None and, over an entry, Show Only <actor>
            // (TraceView_Horizontal help page).
            if (!_vertical && ShowDynamicLegend &&
                _horizontalLegendBounds.Contains(e.Location))
            {
                TraceActor legendActor = null;
                foreach (var row in _legendRows)
                {
                    if (!row.Rect.Contains(e.Location)) continue;
                    legendActor = row.Actor;
                    break;
                }
                // Show on mouse-up so the release does not close the menu.
                _legendMenuPending = true;
                _legendMenuPoint = e.Location;
                _legendMenuActor = legendActor;
                return;
            }
            // Official dynamic legend: right click finds the next instance.
            // The canvas context menu itself never changes the selection.
            foreach (var hit in _actorHits)
            {
                if (!hit.Rect.Contains(e.Location)) continue;
                SelectAdjacentInstance(hit.Actor, previous: false);
                return;
            }
            ShowViewContextMenu(e.Location);
            return;
        }
        if (e.Button == MouseButtons.Middle)
        {
            if (e.Clicks == 2)
            {
                // Official middle double-click: re-center on the clicked
                // time without changing the duration.
                _viewEnd = TimeAtPoint(e.Location) + _windowSeconds / 2.0;
                _follow = false;
                NormalizeWindow();
                Invalidate();
                ViewChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
            _middleDragging = true;
            _middleDragStart = e.Location;
            _middleDragEnd = _viewEnd;
            Capture = true;
            return;
        }
        if (e.Button == MouseButtons.XButton1)
        {
            ZoomAt(2.0, TimeFractionAt(e.Location), animate: true);
            return;
        }
        if (e.Button == MouseButtons.XButton2)
        {
            ZoomAt(0.5, TimeFractionAt(e.Location), animate: true);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        // Official Shift+click measurement: extend from the current
        // playhead/selection to the clicked event or timestamp.
        if ((ModifierKeys & Keys.Shift) != 0)
        {
            var hit = HitTestSelection(e.Location);
            MeasureTo(hit?.Time ?? TimeAtPoint(e.Location));
            return;
        }
        // Official left button: clear the interval, select the hit object,
        // or arm an interval drag when the background is hit.
        ClearTimeSelection();
        TraceBookmark bookmark = HitTestBookmark(e.Location);
        if (bookmark != null)
        {
            SelectBookmark(bookmark, ensureVisible: false);
            return;
        }
        if (HasHit(e.Location))
        {
            _dragging = true;
            _dragStart = e.Location;
            _dragStartEnd = _viewEnd;
            Capture = true;
            return;
        }
        if (_selections.Count > 0)
        {
            SetSelection(null, additive: _ctrlAtMouseDown);
        }
        _hasCurrentTime = false;
        _intervalArmed = true;
        _intervalDragging = false;
        _intervalPressPoint = e.Location;
        _intervalAnchorTime = TimeAtPoint(e.Location);
        Capture = true;
    }

    /// <summary>
    /// Official canvas hit test: the bookmark flag is a small target at the
    /// leading edge of the time axis (left in vertical, top in horizontal).
    /// </summary>
    private TraceBookmark HitTestBookmark(Point point)
    {
        if (!_showBookmarks || _trace == null || _bookmarks == null)
            return null;
        var (start, end) = Window();
        foreach (TraceBookmark bookmark in _bookmarks)
        {
            if (bookmark == null || bookmark.Time < start ||
                bookmark.Time > end)
            {
                continue;
            }
            if (_vertical)
            {
                double y = MapY(bookmark.Time, start, end);
                if (Math.Abs(point.Y - y) <= 6 && point.X <= 12)
                {
                    return bookmark;
                }
            }
            else
            {
                double x = MapX(bookmark.Time, start, end, _scheduleLeft,
                    _scheduleRight);
                if (Math.Abs(point.X - x) <= 6 &&
                    point.Y >= _dataTop - 2 && point.Y <= _dataTop + 12)
                {
                    return bookmark;
                }
            }
        }
        return null;
    }

    private bool HasHit(Point point)
    {
        foreach (var hit in _checkHits)
        {
            if (hit.Rect.Contains(point)) return true;
        }
        foreach (var hit in _labelHits)
        {
            if (hit.Rect.Contains(point)) return true;
        }
        foreach (var hit in _fragmentHits)
        {
            if (hit.Rect.Contains(point)) return true;
        }
        foreach (var hit in _actorHits)
        {
            if (hit.Rect.Contains(point)) return true;
        }
        return false;
    }

    /// <summary>
    /// Official canvas context menu. Right-click never changes the current
    /// selection; the menu targets the current selection when there is one,
    /// otherwise the object under the pointer.
    /// </summary>
    private void ShowViewContextMenu(Point point)
    {
        _viewMenu?.Dispose();
        _viewMenu = BuildViewContextMenu(point);
        if (_viewMenu != null) _viewMenu.Show(this, point);
    }

    /// <summary>
    /// Builds the official canvas context menu without showing it (also used
    /// by the UI probe to verify dynamic bookmark commands).
    /// </summary>
    private ContextMenuStrip BuildViewContextMenu(Point point)
    {
        if (_trace == null) return null;
        var menu = new ContextMenuStrip();
        var zoom = new ToolStripMenuItem("Zoom");
        zoom.DropDownItems.Add(new ToolStripMenuItem("Zoom In", null,
            (_, _) => ZoomIn(animate: true)));
        zoom.DropDownItems.Add(new ToolStripMenuItem("Zoom Out", null,
            (_, _) => ZoomOut(animate: true)));
        zoom.DropDownItems.Add(new ToolStripMenuItem(
            "Zoom Out - Show Full Trace", null, (_, _) => Fit()));
        menu.Items.Add(zoom);

        double time = Math.Max(_trace.Start,
            Math.Min(_trace.End, TimeAtPoint(point)));
        var timeMenu = new ToolStripMenuItem("Time");
        timeMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Scroll All Views to Timestamp", null,
            (_, _) => GoToTime(time)));
        timeMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Set as Relative Time Zero", null,
            (_, _) => RelativeTimeZeroRequested?.Invoke(this, time)));
        timeMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Add Bookmark", null,
            (_, _) => BookmarkRequested?.Invoke(this, time)));
        TraceBookmark bookmark = HitTestBookmark(point);
        if (bookmark != null)
        {
            timeMenu.DropDownItems.Add(new ToolStripMenuItem(
                "Remove Bookmark " + bookmark.Name, null,
                (_, _) => BookmarkRemoveRequested?.Invoke(this, bookmark)));
        }
        var showFlow = new ToolStripMenuItem("Show Communication Flow",
            null, (_, _) =>
            {
                if (TimeSelection is { } range)
                {
                    CommunicationFlowRequested?.Invoke(this,
                        new TraceRangeEventArgs(range.Start, range.End));
                }
            })
        {
            Enabled = TimeSelection.HasValue,
        };
        timeMenu.DropDownItems.Add(showFlow);
        timeMenu.DropDownItems.Add(new ToolStripSeparator());
        timeMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Measure...", null,
            (_, _) => MeasureRequested?.Invoke(this, EventArgs.Empty)));
        timeMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Clear Selected Interval", null,
            (_, _) => ClearTimeSelection())
        {
            Enabled = TimeSelection.HasValue,
        });
        menu.Items.Add(timeMenu);

        // Official View submenu (Application.decompiled.cs:485707+). Options
        // that need model data (Vertical Looping, fields) stay disabled.
        var viewMenu = new ToolStripMenuItem("View");
        var displaySize = new ToolStripMenuItem("Display Size");
        foreach (TraceDisplaySize size in new[]
                 {
                     TraceDisplaySize.Minimum, TraceDisplaySize.Small,
                     TraceDisplaySize.Medium, TraceDisplaySize.Large,
                 })
        {
            var item = new ToolStripMenuItem(size.ToString())
            {
                Checked = _displaySize == size,
                Tag = size,
            };
            item.Click += (s, _) => DisplaySize =
                (TraceDisplaySize)((ToolStripMenuItem)s).Tag;
            displaySize.DropDownItems.Add(item);
        }
        viewMenu.DropDownItems.Add(displaySize);

        var displayMode = new ToolStripMenuItem("Display Mode");
        foreach (TraceFieldDisplayMode mode in new[]
                 {
                     TraceFieldDisplayMode.Gantt,
                     TraceFieldDisplayMode.Compact,
                     TraceFieldDisplayMode.Merged,
                 })
        {
            var item = new ToolStripMenuItem(mode.ToString())
            {
                Checked = _fieldDisplayMode == mode,
                Enabled = mode != TraceFieldDisplayMode.Merged,
                Tag = mode,
            };
            item.Click += (s, _) => FieldDisplayMode =
                (TraceFieldDisplayMode)((ToolStripMenuItem)s).Tag;
            displayMode.DropDownItems.Add(item);
        }
        viewMenu.DropDownItems.Add(displayMode);
        viewMenu.DropDownItems.Add(new ToolStripSeparator());
        viewMenu.DropDownItems.Add(CheckItem("Show Actor Names",
            _showActorNames, v => ShowActorNames = v));
        viewMenu.DropDownItems.Add(CheckItem("Show Dynamic Legend",
            _showDynamicLegend, v => ShowDynamicLegend = v));
        viewMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Select Legend Mode...", null,
            (_, _) => LegendLayoutRequested?.Invoke(this,
                EventArgs.Empty)));
        viewMenu.DropDownItems.Add(CheckItem("Show Events",
            _showEvents, v => ShowEvents = v));
        viewMenu.DropDownItems.Add(CheckItem("Show Bookmarks",
            _showBookmarks, v => ShowBookmarks = v));
        viewMenu.DropDownItems.Add(CheckItem("Show Event Hotspots",
            _showEventHotspots, v => ShowEventHotspots = v));
        viewMenu.DropDownItems.Add(CheckItem("Small Fragment Markers",
            _showSmallFragmentMarkers, v => ShowSmallFragmentMarkers = v));
        viewMenu.DropDownItems.Add(CheckItem("Instance Lines",
            _showInstanceLines, v => ShowInstanceLines = v));
        viewMenu.DropDownItems.Add(new ToolStripSeparator());

        // Official box submenu order Auto / Never / Always; enabled only in
        // Gantt layouts.
        var hide = new ToolStripMenuItem("Hide Empty Actor Columns")
        {
            Enabled = _mode == TraceViewMode.Gantt,
        };
        foreach (var mode in new[]
        {
            HideInactiveMode.Auto, HideInactiveMode.Never,
            HideInactiveMode.Always,
        })
        {
            var item = new ToolStripMenuItem(mode.ToString())
            {
                Checked = _hideInactive == mode,
                Tag = mode,
            };
            item.Click += (s, _) =>
                HideInactiveActors =
                    (HideInactiveMode)((ToolStripMenuItem)s).Tag;
            hide.DropDownItems.Add(item);
        }
        viewMenu.DropDownItems.Add(hide);
        viewMenu.DropDownItems.Add(new ToolStripSeparator());
        viewMenu.DropDownItems.Add(
            new ToolStripMenuItem("Vertical Looping View")
            {
                Enabled = false,
            });
        var addField = new ToolStripMenuItem("Add Field...");
        addField.Click += (_, _) =>
            AddFieldRequested?.Invoke(this, EventArgs.Empty);
        viewMenu.DropDownItems.Add(addField);
        var setupFields = new ToolStripMenuItem("Setup Fields...");
        setupFields.Click += (_, _) =>
            FieldsSetupRequested?.Invoke(this, EventArgs.Empty);
        viewMenu.DropDownItems.Add(setupFields);
        viewMenu.DropDownItems.Add(
            new ToolStripMenuItem("Write Fields to Log...")
            {
                Enabled = false,
            });
        menu.Items.Add(viewMenu);

        var context = _selection ?? HitTestSelection(point);
        if (context?.Actor != null)
        {
            var objectMenu = new ToolStripMenuItem(context.Actor.Name);
            foreach (string label in new[]
            {
                "Instance Details", "Actor Overview", "Blocking Time Graph",
                "Object History", "Object Statistics",
            })
            {
                var item = new ToolStripMenuItem(label);
                TraceActor menuActor = context.Actor;
                if (label == "Object History")
                {
                    item.Click += (_, _) =>
                        ObjectHistoryRequested?.Invoke(this, menuActor);
                }
                else if (label == "Blocking Time Graph")
                {
                    item.Click += (_, _) =>
                        BlockingTimeRequested?.Invoke(this, menuActor);
                }
                else if (label == "Actor Overview")
                {
                    item.Click += (_, _) =>
                        ActorOverviewRequested?.Invoke(this, menuActor);
                }
                else if (label == "Instance Details")
                {
                    TraceSelectionEventArgs detail = context;
                    item.Click += (_, _) =>
                        InstanceDetailsRequested?.Invoke(this, detail);
                }
                else
                {
                    item.Enabled = false;
                }
                objectMenu.DropDownItems.Add(item);
            }
            menu.Items.Add(objectMenu);
        }

        return menu;
    }

    private static ToolStripMenuItem CheckItem(string text, bool isChecked,
        Action<bool> setter)
    {
        var item = new ToolStripMenuItem(text)
        {
            CheckOnClick = true,
            Checked = isChecked,
        };
        item.Click += (_, _) => setter(item.Checked);
        return item;
    }

    private TraceSelectionEventArgs HitTestSelection(Point point)
    {
        foreach (var hit in _labelHits)
        {
            if (!hit.Rect.Contains(point)) continue;
            var label = hit.Event;
            return new TraceSelectionEventArgs
            {
                Actor = label.Actor,
                Time = label.Time,
                Fragment = label.Actor.Fragments.FirstOrDefault(f =>
                    f.Start <= label.Time && label.Time <= f.End),
                Label = label,
                Source = TraceSelectionSource.Event,
            };
        }
        foreach (var hit in _fragmentHits)
        {
            if (!hit.Rect.Contains(point)) continue;
            double time = (hit.Fragment.Start + hit.Fragment.End) / 2;
            return new TraceSelectionEventArgs
            {
                Actor = hit.Actor,
                Time = time,
                Fragment = hit.Fragment,
                Label = NearestEvent(hit.Actor, time),
                Source = TraceSelectionSource.Fragment,
            };
        }
        foreach (var hit in _actorHits)
        {
            if (!hit.Rect.Contains(point)) continue;
            double time = TimeAtPoint(point);
            return new TraceSelectionEventArgs
            {
                Actor = hit.Actor,
                Time = time,
                Fragment = hit.Actor.Fragments.FirstOrDefault(f =>
                    f.Start <= time && time <= f.End),
                Label = null,
                Source = TraceSelectionSource.Actor,
            };
        }
        return null;
    }

    private double TimeAtPoint(Point point)
    {
        var (start, end) = Window();
        double span = Math.Max(1e-12, end - start);
        if (_vertical)
        {
            double height = Math.Max(1.0, _dataBottom - _dataTop);
            return start + (point.Y - _dataTop) / height * span;
        }
        double width = Math.Max(1.0, _scheduleRight - _scheduleLeft);
        return start + (point.X - _scheduleLeft) / width * span;
    }

    private double TimeFractionAt(Point point)
    {
        var (start, end) = Window();
        double span = Math.Max(1e-12, end - start);
        double fraction = (TimeAtPoint(point) - start) / span;
        return Math.Max(0, Math.Min(1, fraction));
    }

    private void SetCurrentTime(double time)
    {
        if (_trace == null) return;
        _currentTime = Math.Max(_trace.Start, Math.Min(_trace.End, time));
        _hasCurrentTime = true;
    }

    private double PixelDeltaToTime(Point current, Point origin)
    {
        var (start, end) = Window();
        double span = end - start;
        if (_vertical)
        {
            return (current.Y - origin.Y) /
                Math.Max(1.0, _dataBottom - _dataTop) * span;
        }
        return (current.X - origin.X) /
            Math.Max(1.0, _scheduleRight - _scheduleLeft) * span;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_trace == null) return;
        if (_middleDragging)
        {
            double delta = PixelDeltaToTime(e.Location, _middleDragStart);
            var (oldStart, oldEnd) = Window();
            _follow = false;
            _viewEnd = _middleDragEnd - delta;
            NormalizeWindow();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
            RequestEdgeBoundary(oldStart, oldEnd);
            return;
        }
        if (_intervalArmed)
        {
            double movement = _vertical
                ? Math.Abs(e.Y - _intervalPressPoint.Y)
                : Math.Abs(e.X - _intervalPressPoint.X);
            if (!_intervalDragging && movement <= 3)
            {
                UpdateHover(e.Location);
                return;
            }
            _intervalDragging = true;
            var (windowStart, windowEnd) = Window();
            double time = Math.Max(windowStart,
                Math.Min(windowEnd, TimeAtPoint(e.Location)));
            _timeSelStart = Math.Min(_intervalAnchorTime, time);
            _timeSelEnd = Math.Max(_intervalAnchorTime, time);
            _hasCurrentTime = false;
            Invalidate();
            TimeSelectionChanged?.Invoke(this, EventArgs.Empty);
            return;
        }
        if (!_dragging)
        {
            UpdateHover(e.Location);
            return;
        }
        double dragDelta = PixelDeltaToTime(e.Location, _dragStart);
        var (dragOldStart, dragOldEnd) = Window();
        _follow = false;
        _viewEnd = _dragStartEnd - dragDelta;
        NormalizeWindow();
        Invalidate();
        ViewChanged?.Invoke(this, EventArgs.Empty);
        RequestEdgeBoundary(dragOldStart, dragOldEnd);
    }

    private void RequestEdgeBoundary(double oldStart, double oldEnd)
    {
        if (_trace == null) return;
        var (start, end) = Window();
        if (end > oldEnd + 1e-12 &&
            end >= _trace.End + _windowSeconds / 5.0 - 1e-9)
            ViewBoundaryRequested?.Invoke(1);
        else if (start < oldStart - 1e-12 &&
                 start <= _trace.Start - _windowSeconds / 5.0 + 1e-9)
            ViewBoundaryRequested?.Invoke(-1);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_legendMenuPending)
        {
            _legendMenuPending = false;
            if (e.Button == MouseButtons.Right)
            {
                ShowLegendContextMenu(_legendMenuPoint,
                    _legendMenuActor);
            }
            _legendMenuActor = null;
            return;
        }
        if (_middleDragging)
        {
            _middleDragging = false;
            Capture = false;
            return;
        }
        if (_intervalArmed)
        {
            _intervalArmed = false;
            _intervalDragging = false;
            Capture = false;
            // A single background click clears the interval and playhead.
            _hasCurrentTime = false;
            Invalidate();
            return;
        }
        if (!_dragging) return;
        bool moved = Math.Abs(e.X - _dragStart.X) > 3 ||
                     Math.Abs(e.Y - _dragStart.Y) > 3;
        _dragging = false;
        Capture = false;
        if (!moved) HandleClick(e.Location);
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || _trace == null) return;
        if (HasHit(e.Location)) return;
        // Official double-click on the background sets the selected
        // timestamp (zero-length time selection).
        double time = Math.Max(_trace.Start,
            Math.Min(_trace.End, TimeAtPoint(e.Location)));
        _selection = null;
        SelectionChanged?.Invoke(this, null);
        SetTimeSelection(time, time);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_trace == null) return;
        if ((ModifierKeys & Keys.Control) != 0)
        {
            // Official Ctrl+wheel: x2 zoom anchored at the cursor time.
            ZoomAt(e.Delta > 0 ? 0.5 : 2.0,
                TimeFractionAt(e.Location), animate: true);
        }
        else
        {
            // Official plain wheel: 7.5% of the window per notch.
            double delta = _windowSeconds * 0.075 *
                (e.Delta > 0 ? -1 : 1);
            _follow = false;
            _viewEnd += delta;
            NormalizeWindow();
            Invalidate();
            ViewChanged?.Invoke(this, EventArgs.Empty);
            if (delta > 0 &&
                _viewEnd >= _trace.End + _windowSeconds / 5.0 - 1e-9)
                ViewBoundaryRequested?.Invoke(1);
            else if (delta < 0 &&
                     _viewEnd - _windowSeconds <=
                     _trace.Start - _windowSeconds / 5.0 + 1e-9)
                ViewBoundaryRequested?.Invoke(-1);
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_trace != null)
        {
            Keys key = keyData & Keys.KeyCode;
            switch (key)
            {
                case Keys.Add:
                    ZoomIn();
                    return true;
                case Keys.Oemplus:
                    if ((keyData & Keys.Control) != 0)
                    {
                        ZoomIn();
                        return true;
                    }
                    break;
                case Keys.Subtract:
                    ZoomOut();
                    return true;
                case Keys.OemMinus:
                    if ((keyData & Keys.Control) != 0)
                    {
                        ZoomOut();
                        return true;
                    }
                    break;
                case Keys.PageUp:
                    ZoomOut();
                    return true;
                case Keys.PageDown:
                    ZoomIn();
                    return true;
                // Official arrow rotation (i6.a): in the vertical view
                // Up/Down walk events and Left/Right zoom; the horizontal
                // view rotates those roles by 90 degrees.
                case Keys.Up:
                    if (_vertical) SelectAdjacentEvent(previous: true);
                    else ZoomOut();
                    return true;
                case Keys.Down:
                    if (_vertical) SelectAdjacentEvent(previous: false);
                    else ZoomIn();
                    return true;
                case Keys.Left:
                    if (_vertical) ZoomOut();
                    else SelectAdjacentEvent(previous: true);
                    return true;
                case Keys.Right:
                    if (_vertical) ZoomIn();
                    else SelectAdjacentEvent(previous: false);
                    return true;
                case Keys.Home:
                    _viewEnd = _trace.Start + _windowSeconds;
                    _follow = false;
                    NormalizeWindow();
                    Invalidate();
                    ViewChanged?.Invoke(this, EventArgs.Empty);
                    return true;
                case Keys.End:
                    _viewEnd = _trace.End;
                    _follow = false;
                    NormalizeWindow();
                    Invalidate();
                    ViewChanged?.Invoke(this, EventArgs.Empty);
                    return true;
                case Keys.L:
                    if ((keyData & (Keys.Control | Keys.Alt)) == 0)
                    {
                        ShowDynamicLegend = !ShowDynamicLegend;
                        return true;
                    }
                    break;
                case Keys.Escape:
                    if (_selections.Count > 0 || _hasCurrentTime)
                    {
                        _hasCurrentTime = false;
                        SetSelection(null, additive: false);
                        return true;
                    }
                    break;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void HandleClick(Point p)
    {
        if (_trace == null) return;

        foreach (var hit in _checkHits)
        {
            if (!hit.Rect.Contains(p)) continue;
            hit.Actor.Visible = !hit.Actor.Visible;
            VisibilityChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
            return;
        }

        foreach (var hit in _labelHits)
        {
            if (!hit.Rect.Contains(p)) continue;
            Select(hit.Event, additive: _ctrlAtMouseDown);
            return;
        }

        foreach (var hit in _fragmentHits)
        {
            if (!hit.Rect.Contains(p)) continue;
            double time = (hit.Fragment.Start + hit.Fragment.End) / 2;
            SetSelection(new TraceSelectionEventArgs
            {
                Actor = hit.Actor,
                Time = time,
                Fragment = hit.Fragment,
                Label = NearestEvent(hit.Actor, time),
                Source = TraceSelectionSource.Fragment,
            }, _ctrlAtMouseDown);
            return;
        }

        foreach (var hit in _actorHits)
        {
            if (!hit.Rect.Contains(p)) continue;
            // Dynamic legend left click finds the previous instance.
            SelectAdjacentInstance(hit.Actor, previous: true);
            return;
        }
    }

    private void Select(TraceEventLabel ev, bool ensureVisible = true,
        TraceSelectionSource source = TraceSelectionSource.Event,
        bool additive = false)
    {
        if (ev == null) return;
        SetCurrentTime(ev.Time);
        TraceFragment fragment = ev.Actor.Fragments
            .FirstOrDefault(f => f.Start <= ev.Time && ev.Time <= f.End);
        SetSelection(new TraceSelectionEventArgs
        {
            Actor = ev.Actor,
            Time = ev.Time,
            Fragment = fragment,
            Label = ev,
            Source = source,
        }, additive);
        if (ensureVisible) EnsureTimeVisible(ev.Time);
    }

    /// <summary>
    /// Arrow-key event walk: the previous/next visible event relative to the
    /// playhead, or the current selection when no playhead exists.
    /// </summary>
    private void SelectAdjacentEvent(bool previous)
    {
        if (_trace == null || _trace.Events.Count == 0) return;
        double reference = _hasCurrentTime
            ? _currentTime
            : (_selection?.Time ?? ViewStart + WindowSeconds / 2.0);
        TraceEventLabel target = null;
        foreach (TraceEventLabel ev in _trace.Events)
        {
            if (!IsEventVisible(ev)) continue;
            if (previous)
            {
                if (ev.Time < reference - 1e-12 &&
                    (target == null || ev.Time > target.Time))
                {
                    target = ev;
                }
            }
            else
            {
                if (ev.Time > reference + 1e-12 &&
                    (target == null || ev.Time < target.Time))
                {
                    target = ev;
                }
            }
        }
        if (target != null) Select(target);
    }

    private TraceEventLabel NearestEvent(TraceActor actor, double time)
    {
        return _trace.Events
            .Where(e => e.Actor == actor && IsEventVisible(e))
            .OrderBy(e => Math.Abs(e.Time - time))
            .FirstOrDefault();
    }

    private static Color Darken(Color color, double factor)
    {
        return Color.FromArgb(
            (int)(color.R * factor),
            (int)(color.G * factor),
            (int)(color.B * factor));
    }

    private static GraphicsPath RoundedRect(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Official 26-entry time-axis label ladder in ticks
    /// (Application.decompiled.cs:534344 / 506774). This is the axis label
    /// step, NOT a zoom-step table; zoom is always x2.
    /// </summary>
    private static readonly long[] TimeSteps =
    {
        1, 10, 100, 1000, 10000, 100000, 1000000,
        5000000, 10000000, 50000000, 100000000, 500000000,
        1000000000, 5000000000, 10000000000, 50000000000,
        100000000000, 500000000000, 1000000000000,
        5000000000000, 10000000000000, 50000000000000,
        100000000000000, 500000000000000, 1000000000000000,
        5000000000000000,
    };

    /// <summary>Choose the label step so 2..20 labels fit the span.</summary>
    private double ChooseTimeStep(double spanSeconds)
    {
        double tick = _trace?.TickSeconds ?? 1e-6;
        double spanTicks = Math.Max(1e-9, spanSeconds / tick);
        for (int i = 0; i < TimeSteps.Length; i++)
        {
            double labels = spanTicks / TimeSteps[i];
            if (labels > 20) continue;
            while (i > 0 && labels < 2)
            {
                double previous = spanTicks / TimeSteps[i - 1];
                if (previous > 20) break;
                i--;
                labels = previous;
            }
            return TimeSteps[i] * tick;
        }
        return TimeSteps[TimeSteps.Length - 1] * tick;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _labelAnimTimer.Stop();
            _labelAnimTimer.Dispose();
            _zoomAnimTimer.Stop();
            _zoomAnimTimer.Dispose();
            _font.Dispose();
            _fontSmall.Dispose();
            _fontTiny.Dispose();
            _fontBold.Dispose();
            _fontActor.Dispose();
            _fontLabel.Dispose();
            _fontClock.Dispose();
            _legendMenu?.Dispose();
            _legendMenu = null;
            _viewMenu?.Dispose();
            _viewMenu = null;
        }
        base.Dispose(disposing);
    }

    private sealed class ActorColumn
    {
        public TraceActor Actor;
        public double X;
        public double Width;
        public double Center => X + Width / 2.0;
    }

    private sealed class LabelCluster
    {
        public double B;
        public double C;
        public double D;
        public int Count;
        public readonly List<TraceEventLabel> Labels = new();
    }

    private sealed class PlacedLabel
    {
        public TraceEventLabel Event;
        public double DisplayTime;
    }

    private sealed class LabelAnimation
    {
        public double From;
        public double To;
        public DateTime Start;
    }

    private sealed class LabelHit
    {
        public RectangleF Rect;
        public TraceEventLabel Event;
        public LabelHit(RectangleF rect, TraceEventLabel ev)
        {
            Rect = rect;
            Event = ev;
        }
    }

    private sealed class FragmentHit
    {
        public RectangleF Rect;
        public TraceActor Actor;
        public TraceFragment Fragment;
        public FragmentHit(RectangleF rect, TraceActor actor, TraceFragment fragment)
        {
            Rect = rect;
            Actor = actor;
            Fragment = fragment;
        }
    }

    private sealed class ActorHit
    {
        public Rectangle Rect;
        public TraceActor Actor;
        public ActorHit(Rectangle rect, TraceActor actor)
        {
            Rect = rect;
            Actor = actor;
        }
    }

    private sealed class CheckHit
    {
        public Rectangle Rect;
        public TraceActor Actor;
        public CheckHit(Rectangle rect, TraceActor actor)
        {
            Rect = rect;
            Actor = actor;
        }
    }

    private sealed class LegendRowHit
    {
        public Rectangle Rect;
        public TraceActor Actor;
        public LegendRowHit(Rectangle rect, TraceActor actor)
        {
            Rect = rect;
            Actor = actor;
        }
    }

}

public enum TraceViewMode
{
    Gantt,
    Flat,
}

/// <summary>Official "Empty Columns" modes (jf.a); default Never.</summary>
public enum HideInactiveMode
{
    Never,
    Auto,
    Always,
}
