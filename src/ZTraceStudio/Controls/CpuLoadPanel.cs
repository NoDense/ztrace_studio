using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Tracealyzer 4.12 "CPU Load Graphs" view: stacked per-actor
/// rectangles over resolution slices, idle excluded, automatic Y axis,
/// tooltip/click/double-click, wheel zoom/pan and a gray rectangle showing
/// the Trace View time range.
/// </summary>
public sealed class CpuLoadPanel : Control
{
    private static readonly Color SurfaceColor = Color.White;
    private static readonly Color GridColor = Color.FromArgb(0xE2, 0xE6, 0xEB);
    private static readonly Color AxisColor = Color.FromArgb(0xB8, 0xC0, 0xC8);
    private static readonly Color TextColor = Color.FromArgb(0x33, 0x33, 0x33);
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);

    // Official idle-name heuristic (Application.decompiled.cs:1368849).
    private static readonly Regex IdleRegex = new(
        @"^(.*)Idle( Task)?[ ]?[0-9]*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly int[] ResolutionValues =
        { 10, 25, 50, 100, 200, 1 };
    public static readonly string[] ResolutionNames =
    {
        "Very Low (10)", "Low (25)", "Medium (50)",
        "High (100)", "Very High (200)", "Single (1)",
    };

    private readonly Font _font = new("Segoe UI", 8.5f);
    private readonly Font _fontTiny = new("Segoe UI", 7.5f);
    private readonly ToolTip _tooltip = new()
    {
        InitialDelay = 0,
        ReshowDelay = 0,
        AutoPopDelay = 5000,
    };
    private readonly Timer _tooltipTimer = new() { Interval = 500 };
    private readonly List<CpuSlice> _slices = new();
    private readonly List<CpuSegment> _segments = new();
    private readonly List<TraceActor> _stackActors = new();

    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _syncToView = true;
    private int _resolution = 50;
    private double _ownStart;
    private double _ownEnd;

    public double RangeStart
    {
        get
        {
            ResolveRange(out double start, out _);
            return start;
        }
    }

    public double RangeEnd
    {
        get
        {
            ResolveRange(out _, out double end);
            return end;
        }
    }

    /// <summary>
    /// Computes the effective range on demand; the cached _rangeStart/End
    /// fields are only refreshed during OnPaint and go stale while hidden.
    /// </summary>
    private void ResolveRange(out double start, out double end)
    {
        if (_trace == null)
        {
            start = 0;
            end = 0;
            return;
        }
        if (_syncToView && _viewer != null)
        {
            var range = _viewer.ViewRange;
            start = range.Start;
            end = range.End;
        }
        else
        {
            start = _ownStart;
            end = _ownEnd;
            if (end <= start)
            {
                start = _trace.Start;
                end = _trace.End;
            }
        }
        start = Math.Max(_trace.Start, start);
        end = Math.Min(_trace.End, end);
        if (end <= start)
        {
            start = _trace.Start;
            end = _trace.End;
        }
    }

    private double _rangeStart;
    private double _rangeEnd;
    private double _autoYMaxPercent = 100;
    private double _yMaxPercent = 100;
    private double? _manualYMaxPercent;
    private CpuDisplayMode _displayMode = CpuDisplayMode.Histogram;
    private bool _drawIntervals;
    private CpuSliceSelection _selection;
    private CpuSegment _hover;
    private Point _hoverClient;
    private Rectangle _plot;
    private int _dragStartX = -1;
    private bool _draggingInterval;

    /// <summary>Raised when a stacked slice segment is selected.</summary>
    public event EventHandler<TraceSelectionEventArgs> SelectionChanged;

    /// <summary>Requests Communication Flow for the selected interval.</summary>
    public event EventHandler<TraceRangeEventArgs>
        CommunicationFlowRequested;

    public CpuLoadPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = SurfaceColor;
        Cursor = Cursors.Cross;
        _tooltipTimer.Tick += (_, _) => ShowTooltip();
        BuildContextMenu();
    }

    public DemoTrace Trace
    {
        get => _trace;
        set => UpdateTrace(value, preserveState: false);
    }

    public bool SyncToView
    {
        get => _syncToView;
        set
        {
            if (_syncToView == value) return;
            _syncToView = value;
            Invalidate();
        }
    }

    /// <summary>Official Reset all views: full trace in this view's range.</summary>
    public void FitToFull()
    {
        if (_trace == null) return;
        _ownStart = _trace.Start;
        _ownEnd = _trace.End;
        Invalidate();
    }

    public int Resolution
    {
        get => _resolution;
        set
        {
            int clamped = Math.Max(1, Math.Min(200, value));
            if (_resolution == clamped) return;
            _resolution = clamped;
            Invalidate();
        }
    }

    public CpuDisplayMode DisplayMode
    {
        get => _displayMode;
        set
        {
            if (_displayMode == value) return;
            _displayMode = value;
            _selection = null;
            Invalidate();
        }
    }

    /// <summary>Null keeps the automatic peak-based Y axis.</summary>
    public double? ManualYMaxPercent
    {
        get => _manualYMaxPercent;
        set
        {
            _manualYMaxPercent = value.HasValue
                ? Math.Max(1, value.Value)
                : (double?)null;
            Invalidate();
        }
    }

    public void SetViewer(TraceViewerBox viewer)
    {
        if (ReferenceEquals(_viewer, viewer)) return;
        if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
        _viewer = viewer;
        if (_viewer != null) _viewer.ViewChanged += Viewer_ViewChanged;
        Invalidate();
    }

    /// <summary>Replaces the trace; live refreshes keep user view state.</summary>
    public void UpdateTrace(DemoTrace trace, bool preserveState)
    {
        _trace = trace;
        _hover = null;
        _tooltipTimer.Stop();
        _tooltip.Hide(this);
        if (!preserveState)
        {
            _selection = null;
            _ownStart = trace?.Start ?? 0;
            _ownEnd = trace?.End ?? 0;
        }
        Invalidate();
    }

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        if (_syncToView) Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(SurfaceColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _segments.Clear();

        if (_trace == null || _trace.Actors.Count == 0)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString("No trace loaded", _font, gray, 10, 10);
            return;
        }

        ComputeSlices();
        if (_slices.Count == 0)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString("No Data To Display", _font, gray, 10, 10);
            return;
        }

        const int left = 46;
        const int right = 118;
        const int top = 8;
        const int bottom = 26;
        _plot = new Rectangle(left, top,
            Math.Max(40, Width - left - right),
            Math.Max(40, Height - top - bottom));

        _yMaxPercent = _manualYMaxPercent ?? _autoYMaxPercent;
        if (_yMaxPercent < 1) _yMaxPercent = 1;

        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var labelBrush = new SolidBrush(MutedColor);
        for (int i = 0; i <= 4; i++)
        {
            double percent = _yMaxPercent * i / 4.0;
            int y = _plot.Bottom - (int)(_plot.Height * i / 4.0);
            g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
            string label = percent.ToString("0.##") + " %";
            var size = g.MeasureString(label, _fontTiny);
            g.DrawString(label, _fontTiny, labelBrush,
                4, (float)(y - size.Height / 2));
        }
        g.DrawLine(axis, _plot.Left, _plot.Top, _plot.Left, _plot.Bottom);
        g.DrawLine(axis, _plot.Left, _plot.Bottom, _plot.Right, _plot.Bottom);

        GraphicsState clip = g.Save();
        g.SetClip(_plot);
        if (_displayMode == CpuDisplayMode.Histogram)
        {
            DrawHistogram(g);
        }
        else
        {
            DrawPolygons(g, _displayMode == CpuDisplayMode.Polygon);
        }
        g.Restore(clip);

        DrawSelection(g);
        DrawViewportRectangle(g);

        // Right legend (idle excluded, actors that actually used CPU).
        int legendY = _plot.Top + 2;
        foreach (var actor in _stackActors)
        {
            if (!HasUsage(actor)) continue;
            using var chip = new SolidBrush(actor.Color);
            g.FillRectangle(chip, _plot.Right + 10, legendY, 8, 8);
            using var text = new SolidBrush(TextColor);
            g.DrawString(actor.Name, _fontTiny, text,
                _plot.Right + 22, legendY - 2);
            legendY += 13;
        }

        // Time labels across the current range.
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        for (int i = 0; i <= 4; i++)
        {
            double t = _rangeStart + span * i / 4.0;
            double x = _plot.Left + _plot.Width * i / 4.0;
            string label = TraceFormat.Clock(t);
            var size = g.MeasureString(label, _fontTiny);
            g.DrawString(label, _fontTiny, labelBrush,
                (float)(x - size.Width / 2), _plot.Bottom + 5);
        }
    }

    private void DrawHistogram(Graphics g)
    {
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        for (int s = 0; s < _slices.Count; s++)
        {
            var slice = _slices[s];
            double x0 = _plot.Left +
                (slice.Start - _rangeStart) / span * _plot.Width;
            double x1 = _plot.Left +
                (slice.End - _rangeStart) / span * _plot.Width;
            float barX = (float)x0 + 0.4f;
            float barWidth = (float)Math.Max(1, x1 - x0 - 0.8);
            double yBase = _plot.Bottom;
            for (int a = 0; a < _stackActors.Count; a++)
            {
                double value = slice.Values[a];
                if (value <= 0) continue;
                double height = value * 100.0 / _yMaxPercent * _plot.Height;
                if (height < 0.3) continue;
                var rect = new RectangleF(barX, (float)(yBase - height),
                    barWidth, (float)height);
                using var brush = new SolidBrush(_stackActors[a].Color);
                g.FillRectangle(brush, rect);
                _segments.Add(new CpuSegment
                {
                    Rect = rect,
                    SliceIndex = s,
                    ActorIndex = a,
                });
                yBase -= height;
            }
            if (_drawIntervals)
            {
                using var dash = new Pen(Color.FromArgb(0xB0, 0xB8, 0xC0))
                {
                    DashStyle = DashStyle.Dash,
                };
                g.DrawLine(dash, (float)x0, _plot.Top,
                    (float)x0, _plot.Bottom);
            }
        }
    }

    /// <summary>
    /// Official Polygon (StackedPolygon) and Polygon (Per Channel)
    /// (MergedPolygon) draw modes. Hit rectangles per slice keep the
    /// tooltip/selection behavior of the histogram.
    /// </summary>
    private void DrawPolygons(Graphics g, bool stacked)
    {
        int count = _slices.Count;
        int actorCount = _stackActors.Count;
        if (count == 0 || actorCount == 0) return;

        int pointCount = count + 2;
        double[] xs = new double[pointCount];
        xs[0] = _plot.Left;
        xs[pointCount - 1] = _plot.Right;
        for (int i = 0; i < count; i++)
        {
            xs[i + 1] = _plot.Left +
                (i + 0.5) / count * _plot.Width;
        }

        var polygons = new PointF[actorCount][];
        for (int a = 0; a < actorCount; a++)
        {
            var polygon = new PointF[pointCount * 2];
            for (int p = 0; p < pointCount; p++)
            {
                int slice = p == 0 ? 0
                    : p == pointCount - 1 ? count - 1
                    : p - 1;
                double bottom = stacked
                    ? Cumulative(slice, a)
                    : 0;
                double top = bottom + _slices[slice].Values[a];
                polygon[p] = new PointF((float)xs[p],
                    PlotY(top));
            }
            for (int p = pointCount - 1; p >= 0; p--)
            {
                int slice = p == 0 ? 0
                    : p == pointCount - 1 ? count - 1
                    : p - 1;
                double bottom = stacked
                    ? Cumulative(slice, a)
                    : 0;
                polygon[pointCount * 2 - 1 - p] =
                    new PointF((float)xs[p], PlotY(bottom));
            }
            polygons[a] = polygon;
        }

        if (stacked)
        {
            for (int a = 0; a < actorCount; a++)
            {
                using var brush = new SolidBrush(_stackActors[a].Color);
                g.FillPolygon(brush, polygons[a]);
            }
        }
        else
        {
            // Per-channel areas overlap: fill them translucently first so no
            // channel hides another, then draw each channel's top outline.
            for (int a = 0; a < actorCount; a++)
            {
                using var brush = new SolidBrush(Color.FromArgb(
                    90, _stackActors[a].Color));
                g.FillPolygon(brush, polygons[a]);
            }
            for (int a = 0; a < actorCount; a++)
            {
                using var pen = new Pen(_stackActors[a].Color, 1.4f);
                g.DrawLines(pen,
                    polygons[a].Take(pointCount).ToArray());
            }
        }

        for (int a = 0; a < actorCount; a++)
        {
            for (int i = 0; i < count; i++)
            {
                double leftX = i == 0
                    ? xs[0]
                    : (xs[i] + xs[i + 1]) / 2.0;
                double rightX = i == count - 1
                    ? xs[pointCount - 1]
                    : (xs[i + 1] + xs[i + 2]) / 2.0;
                double bottom = stacked
                    ? Cumulative(i, a)
                    : 0;
                double top = bottom + _slices[i].Values[a];
                float yTop = PlotY(top);
                float yBottom = PlotY(bottom);
                if (yBottom - yTop < 0.5) continue;
                _segments.Add(new CpuSegment
                {
                    Rect = new RectangleF((float)leftX, yTop,
                        (float)Math.Max(1, rightX - leftX),
                        yBottom - yTop),
                    SliceIndex = i,
                    ActorIndex = a,
                });
            }
        }

        if (_drawIntervals)
        {
            using var dash = new Pen(Color.FromArgb(0xB0, 0xB8, 0xC0))
            {
                DashStyle = DashStyle.Dash,
            };
            for (int i = 0; i < count; i++)
            {
                g.DrawLine(dash, (float)xs[i + 1], _plot.Top,
                    (float)xs[i + 1], _plot.Bottom);
            }
        }
    }

    private double Cumulative(int slice, int actor)
    {
        double total = 0;
        for (int i = 0; i < actor; i++)
        {
            total += _slices[slice].Values[i];
        }
        return total;
    }

    private float PlotY(double fraction) =>
        (float)(_plot.Bottom -
            fraction * 100.0 / _yMaxPercent * _plot.Height);

    private void DrawSelection(Graphics g)
    {
        if (_selection == null) return;
        foreach (var segment in _segments)
        {
            if (segment.SliceIndex != _selection.SliceIndex ||
                segment.ActorIndex != _selection.ActorIndex)
            {
                continue;
            }
            using var fill = new SolidBrush(
                Color.FromArgb(70, 0x33, 0x99, 0xFF));
            g.FillRectangle(fill, segment.Rect);
            g.DrawRectangle(Pens.White,
                (int)segment.Rect.X, (int)segment.Rect.Y,
                (int)segment.Rect.Width, (int)segment.Rect.Height);
            g.DrawRectangle(Pens.Black,
                (int)segment.Rect.X - 1, (int)segment.Rect.Y - 1,
                (int)segment.Rect.Width + 2, (int)segment.Rect.Height + 2);
            return;
        }
    }

    private void DrawViewportRectangle(Graphics g)
    {
        if (_viewer == null) return;
        var range = _viewer.ViewRange;
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        double a = Math.Max(range.Start, _rangeStart);
        double b = Math.Min(range.End, _rangeEnd);
        if (b <= a) return;
        float x1 = (float)(_plot.Left +
            (a - _rangeStart) / span * _plot.Width);
        float x2 = (float)(_plot.Left +
            (b - _rangeStart) / span * _plot.Width);
        using var pen = new Pen(Color.FromArgb(0x88, 0x88, 0x88));
        if (x2 - x1 < 1)
        {
            g.DrawLine(pen, x1, _plot.Top, x1, _plot.Bottom);
        }
        else
        {
            g.DrawRectangle(pen, x1, _plot.Top, x2 - x1, _plot.Height);
        }
    }

    private bool HasUsage(TraceActor actor)
    {
        int index = _stackActors.IndexOf(actor);
        if (index < 0) return false;
        foreach (var slice in _slices)
        {
            if (slice.Values[index] > 0) return true;
        }
        return false;
    }

    private void ComputeSlices()
    {
        _slices.Clear();
        _stackActors.Clear();
        if (_trace == null) return;

        double start;
        double end;
        if (_syncToView && _viewer != null)
        {
            var range = _viewer.ViewRange;
            start = range.Start;
            end = range.End;
        }
        else
        {
            start = _ownStart;
            end = _ownEnd;
            if (end <= start)
            {
                start = _trace.Start;
                end = _trace.End;
            }
        }
        start = Math.Max(_trace.Start, start);
        end = Math.Min(_trace.End, end);
        if (end <= start) return;
        _rangeStart = start;
        _rangeEnd = end;

        _stackActors.AddRange(_trace.Actors
            .Where(a => a.Visible && !IsIdleName(a.Name))
            .OrderByDescending(a => a.Priority));

        double step = NiceStep((end - start) / Math.Max(1, _resolution));
        if (step <= 0) step = Math.Max(1e-9, end - start);
        double sliceStart = Math.Floor(start / step) * step;
        if (sliceStart > start) sliceStart -= step;

        double peak = 0;
        double peakChannel = 0;
        while (sliceStart < end)
        {
            double sliceFrom = Math.Max(start, sliceStart);
            double sliceTo = Math.Min(end, sliceStart + step);
            if (sliceTo > sliceFrom)
            {
                var values = new double[_stackActors.Count];
                for (int a = 0; a < _stackActors.Count; a++)
                {
                    double busy = 0;
                    foreach (var fragment in _stackActors[a].Fragments)
                    {
                        if (fragment.End <= sliceFrom) continue;
                        if (fragment.Start >= sliceTo) break;
                        double overlap = Math.Min(sliceTo, fragment.End) -
                                         Math.Max(sliceFrom, fragment.Start);
                        if (overlap > 0) busy += overlap;
                    }
                    values[a] = busy / (sliceTo - sliceFrom);
                }
                double total = 0;
                for (int a = 0; a < values.Length; a++)
                {
                    total += values[a];
                    if (values[a] > peakChannel) peakChannel = values[a];
                }
                if (total > peak) peak = total;
                _slices.Add(new CpuSlice
                {
                    Start = sliceFrom,
                    End = sliceTo,
                    Values = values,
                });
            }
            sliceStart += step;
        }
        double autoPeak = _displayMode == CpuDisplayMode.PolygonPerChannel
            ? peakChannel
            : peak;
        _autoYMaxPercent = Math.Max(1, autoPeak * 100.0);
    }

    private static double NiceStep(double target)
    {
        if (target <= 0 || double.IsNaN(target)) return 1;
        double exponent = Math.Floor(Math.Log10(target));
        double baseValue = Math.Pow(10, exponent);
        double fraction = target / baseValue;
        double nice = fraction <= 1 ? 1
            : fraction <= 2 ? 2
            : fraction <= 5 ? 5 : 10;
        return nice * baseValue;
    }

    private static bool IsIdleName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.Equals("IDLE", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("idle", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Idle Task", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("NULLTASK", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return IdleRegex.IsMatch(name);
    }

    private CpuSegment HitTest(Point point)
    {
        // Per-channel polygons overlap, so the last painted band wins.
        for (int i = _segments.Count - 1; i >= 0; i--)
        {
            CpuSegment segment = _segments[i];
            if (segment.Rect.Contains(point)) return segment;
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStartX >= 0 && (e.Button & MouseButtons.Left) != 0)
        {
            if (Math.Abs(e.X - _dragStartX) > 3)
            {
                _draggingInterval = true;
            }
            if (_draggingInterval && _viewer != null)
            {
                double start = TimeAtX(_dragStartX);
                double end = TimeAtX(e.X);
                if (end < start)
                {
                    double swap = start;
                    start = end;
                    end = swap;
                }
                _viewer.SetTimeSelection(start, end);
            }
            return;
        }
        var hit = HitTest(e.Location);
        if (!ReferenceEquals(hit, _hover))
        {
            _hover = hit;
            _tooltipTimer.Stop();
            _tooltip.Hide(this);
            if (hit != null)
            {
                _hoverClient = e.Location;
                _tooltipTimer.Start();
            }
        }
        else if (hit != null)
        {
            _hoverClient = e.Location;
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        _tooltipTimer.Stop();
        _tooltip.Hide(this);
    }

    private void ShowTooltip()
    {
        _tooltipTimer.Stop();
        if (_hover == null) return;
        if (_hover.SliceIndex < 0 || _hover.SliceIndex >= _slices.Count ||
            _hover.ActorIndex < 0 ||
            _hover.ActorIndex >= _stackActors.Count)
        {
            _hover = null;
            return;
        }
        var slice = _slices[_hover.SliceIndex];
        var actor = _stackActors[_hover.ActorIndex];
        if (slice.Values == null ||
            _hover.ActorIndex >= slice.Values.Length)
        {
            _hover = null;
            return;
        }
        double length = Math.Max(1e-12, slice.End - slice.Start);
        double usage = slice.Values[_hover.ActorIndex] * length;
        double percent = 100.0 * slice.Values[_hover.ActorIndex];
        string text = TraceFormat.Clock(slice.Start) + " to " +
            TraceFormat.Clock(slice.End) + "\n" + actor.Name +
            ", Usage in slice: " + (usage * 1_000_000).ToString("0.##") +
            " us (P:" + percent.ToString("0.00") + " %)";
        _tooltip.Show(text, this, _hoverClient.X + 15,
            _hoverClient.Y - 5);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Middle)
        {
            if (_viewer != null && _plot.Width > 0)
            {
                _viewer.ZoomAtPoint(
                    (e.X - _plot.Left) / (double)_plot.Width, 1 / 1.35);
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        var hit = HitTest(e.Location);
        if (hit == null)
        {
            _selection = null;
            _dragStartX = _plot.Contains(e.Location) ? e.X : -1;
            _draggingInterval = false;
            Invalidate();
            return;
        }
        _dragStartX = -1;
        SelectSegment(hit);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || _dragStartX < 0) return;
        if (_draggingInterval && _viewer != null)
        {
            double start = TimeAtX(_dragStartX);
            double end = TimeAtX(e.X);
            if (end < start)
            {
                double swap = start;
                start = end;
                end = swap;
            }
            _viewer.SetTimeSelection(start, end);
        }
        else
        {
            _viewer?.ClearTimeSelection();
        }
        _dragStartX = -1;
        _draggingInterval = false;
        Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        var hit = HitTest(e.Location);
        if (hit == null) return;
        SelectSegment(hit);
        var slice = _slices[hit.SliceIndex];
        double length = Math.Max(1e-9, slice.End - slice.Start);
        _viewer?.SetView(slice.Start - 0.1 * length,
            slice.End + 0.1 * length);
    }

    private void SelectSegment(CpuSegment hit)
    {
        _selection = new CpuSliceSelection
        {
            SliceIndex = hit.SliceIndex,
            ActorIndex = hit.ActorIndex,
        };
        Invalidate();

        var slice = _slices[hit.SliceIndex];
        var actor = _stackActors[hit.ActorIndex];
        double length = Math.Max(1e-12, slice.End - slice.Start);
        double usage = slice.Values[hit.ActorIndex] * length;
        double middle = (slice.Start + slice.End) / 2.0;
        var fragment = actor.Fragments.FirstOrDefault(f =>
                f.Start <= middle && middle <= f.End) ??
            actor.Fragments.FirstOrDefault(f =>
                f.Start >= slice.Start && f.Start <= slice.End);
        SelectionChanged?.Invoke(this, new TraceSelectionEventArgs
        {
            Actor = actor,
            Time = middle,
            Fragment = fragment,
            Label = null,
            Source = TraceSelectionSource.Fragment,
            SliceStart = slice.Start,
            SliceEnd = slice.End,
            SliceUsageSeconds = usage,
        });
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_trace == null) return;
        if ((ModifierKeys & Keys.Control) != 0 && _viewer != null &&
            _plot.Width > 0)
        {
            _viewer.ZoomAtPoint(
                (e.X - _plot.Left) / (double)_plot.Width,
                e.Delta > 0 ? 1 / 1.35 : 1.35);
            return;
        }
        double range = Math.Max(1e-6, _rangeEnd - _rangeStart);
        double delta = range * 0.1 * (e.Delta > 0 ? -1 : 1);
        if (_viewer != null)
        {
            _viewer.PanBy(delta);
        }
        else
        {
            _ownStart += delta;
            _ownEnd += delta;
            Invalidate();
        }
    }

    private double TimeAtX(int x)
    {
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        double fraction = _plot.Width <= 0
            ? 0
            : (x - _plot.Left) / (double)_plot.Width;
        fraction = Math.Max(0, Math.Min(1, fraction));
        return _rangeStart + fraction * span;
    }

    private void ConfigureYAxis()
    {
        using var form = new CpuYAxisForm(
            _manualYMaxPercent.HasValue,
            _manualYMaxPercent ?? _autoYMaxPercent);
        if (form.ShowDialog(FindForm()) != DialogResult.OK) return;
        ManualYMaxPercent = form.Auto
            ? (double?)null
            : form.MaxPercent;
    }

    private void BuildContextMenu()
    {
        var menu = new ContextMenuStrip();
        var intervals = new ToolStripMenuItem("Draw Intervals")
        {
            CheckOnClick = true,
        };
        intervals.CheckedChanged += (_, _) =>
        {
            _drawIntervals = intervals.Checked;
            Invalidate();
        };
        menu.Items.Add(intervals);

        var showFlow = new ToolStripMenuItem("Show Communication Flow");
        showFlow.Click += (_, _) =>
        {
            if (_viewer?.TimeSelection is { } range)
            {
                CommunicationFlowRequested?.Invoke(this,
                    new TraceRangeEventArgs(range.Start, range.End));
            }
        };
        menu.Items.Add(showFlow);
        menu.Items.Add(new ToolStripSeparator());

        var display = new ToolStripMenuItem("Display Mode");
        var histogram = new ToolStripMenuItem("Histogram")
        {
            Tag = CpuDisplayMode.Histogram,
        };
        var polygon = new ToolStripMenuItem("Polygon")
        {
            Tag = CpuDisplayMode.Polygon,
        };
        var polygonChannel =
            new ToolStripMenuItem("Polygon (Per Channel)")
            {
                Tag = CpuDisplayMode.PolygonPerChannel,
            };
        foreach (var item in new[] { histogram, polygon, polygonChannel })
        {
            item.Click += (s, _) =>
                DisplayMode = (CpuDisplayMode)((ToolStripMenuItem)s).Tag;
            display.DropDownItems.Add(item);
        }
        display.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripItem item in display.DropDownItems)
            {
                if (item is ToolStripMenuItem entry &&
                    entry.Tag is CpuDisplayMode mode)
                {
                    entry.Checked = mode == _displayMode;
                }
            }
        };
        menu.Items.Add(display);

        menu.Items.Add(new ToolStripMenuItem("Configure Y-Axis...",
            null, (_, _) => ConfigureYAxis()));

        var resolution = new ToolStripMenuItem("Resolution");
        for (int i = 0; i < ResolutionNames.Length; i++)
        {
            int value = ResolutionValues[i];
            var item = new ToolStripMenuItem(ResolutionNames[i])
            {
                Tag = value,
            };
            item.Click += (s, _) =>
            {
                Resolution = (int)((ToolStripMenuItem)s).Tag;
            };
            resolution.DropDownItems.Add(item);
        }
        resolution.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripItem item in resolution.DropDownItems)
            {
                if (item is ToolStripMenuItem entry)
                {
                    entry.Checked = (int)entry.Tag == _resolution;
                }
            }
        };
        menu.Items.Add(resolution);

        var dataSource = new ToolStripMenuItem("Data Source");
        dataSource.DropDownItems.Add(new ToolStripMenuItem("CPU 0")
        {
            Checked = true,
            Enabled = false,
        });
        dataSource.DropDownItems.Add(new ToolStripMenuItem("All CPUs")
        {
            Enabled = false,
        });
        menu.Items.Add(dataSource);

        menu.Opening += (_, _) =>
            showFlow.Enabled = _viewer?.TimeSelection != null;
        ContextMenuStrip = menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
            _tooltipTimer.Stop();
            _tooltipTimer.Dispose();
            _tooltip.Dispose();
            _font.Dispose();
            _fontTiny.Dispose();
            ContextMenuStrip?.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class CpuSlice
    {
        public double Start;
        public double End;
        public double[] Values;
    }

    private sealed class CpuSegment
    {
        public RectangleF Rect;
        public int SliceIndex;
        public int ActorIndex;
    }

    private sealed class CpuSliceSelection
    {
        public int SliceIndex;
        public int ActorIndex;
    }
}

public enum CpuDisplayMode
{
    Histogram,
    Polygon,
    PolygonPerChannel,
}

/// <summary>Official CPU Load Graphs > Configure Y-Axis dialog.</summary>
public sealed class CpuYAxisForm : Form
{
    private readonly CheckBox _auto = new();
    private readonly NumericUpDown _max = new();

    public bool Auto => _auto.Checked;

    public double MaxPercent => (double)_max.Value;

    public CpuYAxisForm(bool auto, double maxPercent)
    {
        Text = "Configure Y-Axis";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(250, 132);
        Font = new Font("Segoe UI", 9f);

        _auto.Text = "Automatic (peak of visible range)";
        _auto.AutoSize = true;
        _auto.Checked = auto;
        _auto.Location = new Point(12, 12);
        _auto.CheckedChanged += (_, _) => _max.Enabled = !_auto.Checked;

        var label = new Label
        {
            Text = "Maximum (%)",
            AutoSize = true,
            Location = new Point(12, 44),
        };
        _max.Location = new Point(120, 42);
        _max.Width = 112;
        _max.Minimum = 1;
        _max.Maximum = 100000;
        _max.DecimalPlaces = 2;
        _max.Increment = 10;
        _max.Value = (decimal)Math.Max(1,
            Math.Min(100000, maxPercent));
        _max.Enabled = !auto;

        var ok = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(80, 92),
            Size = new Size(74, 24),
        };
        var cancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(162, 92),
            Size = new Size(74, 24),
        };

        Controls.Add(_auto);
        Controls.Add(label);
        Controls.Add(_max);
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
