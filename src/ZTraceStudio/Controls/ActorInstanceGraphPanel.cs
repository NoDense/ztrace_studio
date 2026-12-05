using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

public enum ActorGraphMetric
{
    ExecutionTime,
    ResponseTime,
    Interference,
    Fragmentation,
    Separation,
    Period,
}

/// <summary>
/// Official Actor Instance Graphs (core/ActorGraphs.xml): one point per
/// actor instance, X = instance start time, Y = the selected timing
/// property. Points are colored by actor; the right-side legend filters
/// actors and clicking a point selects the instance in the Trace View.
/// </summary>
public sealed class ActorInstanceGraphPanel : Control
{
    private static readonly Color GridColor = Color.FromArgb(0xE2, 0xE6, 0xEB);
    private static readonly Color AxisColor = Color.FromArgb(0xB8, 0xC0, 0xC8);
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);
    private static readonly Color TextColor = Color.FromArgb(0x33, 0x33, 0x33);

    private readonly Font _font = new("Segoe UI", 8.5f);
    private readonly Font _fontSmall = new("Segoe UI", 7.5f);
    private readonly ToolTip _tooltip = new()
    {
        InitialDelay = 0,
        ReshowDelay = 0,
        AutoPopDelay = 6000,
    };
    private readonly Timer _tooltipTimer = new() { Interval = 400 };
    private readonly HashSet<string> _hiddenActors =
        new(StringComparer.Ordinal);
    private readonly List<GraphPoint> _points = new();
    private readonly List<LegendHit> _legendHits = new();

    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _syncToView = false;
    private ActorGraphMetric _metric = ActorGraphMetric.ExecutionTime;
    private double _ownStart;
    private double _ownEnd;
    private double _rangeStart;
    private double _rangeEnd;
    private double _yMax = 1;
    private Rectangle _plot;
    private GraphPoint _hover;
    private GraphPoint _selected;
    private Point _hoverClient;
    private string _primaryActorName;

    public event EventHandler<TraceInstance> InstanceRequested;
    public event EventHandler RangeChanged;
    public event EventHandler PrimaryActorChanged;

    public ActorInstanceGraphPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Cursor = Cursors.Cross;
        _tooltipTimer.Tick += (_, _) => ShowTooltip();
    }

    public ActorGraphMetric Metric
    {
        get => _metric;
        set
        {
            if (_metric == value) return;
            _metric = value;
            _selected = null;
            _tooltip.Hide(this);
            Invalidate();
        }
    }

    public bool SyncToView
    {
        get => _syncToView;
        set
        {
            if (_syncToView == value) return;
            _syncToView = value;
            _tooltip.Hide(this);
            if (_trace != null) ComputeRange();
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public double RangeStart => _rangeStart;
    public double RangeEnd => _rangeEnd;
    public double RangeSeconds =>
        Math.Max(0, _rangeEnd - _rangeStart);

    /// <summary>The actor whose instances the graph focuses on.</summary>
    public string PrimaryActorName => _primaryActorName;

    /// <summary>Focuses the graph on one actor (Blocking Time Graph).</summary>
    public void SelectPrimaryActor(TraceActor actor)
    {
        if (_trace == null || actor == null) return;
        _primaryActorName = actor.Name;
        _hiddenActors.Clear();
        foreach (TraceActor other in _trace.Actors)
        {
            if (!string.Equals(other.Name, actor.Name,
                    StringComparison.Ordinal))
            {
                _hiddenActors.Add(other.Name);
            }
        }
        _selected = null;
        _hover = null;
        _tooltip.Hide(this);
        PrimaryActorChanged?.Invoke(this, EventArgs.Empty);
        Invalidate();
    }

    public int VisiblePointCount => _points.Count;

    public void SetViewer(TraceViewerBox viewer)
    {
        if (ReferenceEquals(_viewer, viewer)) return;
        if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
        _viewer = viewer;
        if (_viewer != null) _viewer.ViewChanged += Viewer_ViewChanged;
        if (_trace != null) ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateTrace(DemoTrace trace, bool preserveState)
    {
        _trace = trace;
        _selected = null;
        _hover = null;
        _tooltip.Hide(this);
        if (trace != null)
        {
            if (!preserveState)
            {
                _ownStart = trace.Start;
                _ownEnd = trace.End;
                SelectDefaultPrimary(trace);
            }
            else
            {
                _ownEnd = trace.End;
                if (_ownStart < trace.Start) _ownStart = trace.Start;
                if (_ownEnd <= _ownStart)
                {
                    _ownStart = trace.Start;
                    _ownEnd = trace.End;
                }
                if (string.IsNullOrEmpty(_primaryActorName) ||
                    !trace.Actors.Any(a => string.Equals(a.Name,
                        _primaryActorName, StringComparison.Ordinal)))
                {
                    SelectDefaultPrimary(trace);
                }
            }
        }
        if (trace != null) ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Official views are created for one actor; the legend can then enable
    /// other actors. Pick the busiest non-idle thread so the initial Y scale
    /// is not dominated by the idle task or a whole-trace ISR.
    /// </summary>
    private void SelectDefaultPrimary(DemoTrace trace)
    {
        TraceActor primary = null;
        int best = -1;
        foreach (TraceActor actor in trace.Actors)
        {
            if (IsIdleName(actor.Name) || actor.IsIsr) continue;
            int count = TraceInstanceQueries.ForActor(actor).Count;
            if (count > best)
            {
                best = count;
                primary = actor;
            }
        }
        if (primary == null)
        {
            foreach (TraceActor actor in trace.Actors)
            {
                int count = TraceInstanceQueries.ForActor(actor).Count;
                if (count > best)
                {
                    best = count;
                    primary = actor;
                }
            }
        }
        if (primary == null) return;

        _primaryActorName = primary.Name;
        _hiddenActors.Clear();
        foreach (TraceActor actor in trace.Actors)
        {
            if (!string.Equals(actor.Name, primary.Name,
                StringComparison.Ordinal))
            {
                _hiddenActors.Add(actor.Name);
            }
        }
        PrimaryActorChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsIdleName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        return name.IndexOf("idle", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.Equals("NULLTASK", StringComparison.OrdinalIgnoreCase);
    }

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        if (!_syncToView || _trace == null) return;
        _tooltip.Hide(this);
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FitToFull()
    {
        if (_trace == null) return;
        if (_syncToView && _viewer != null)
        {
            _viewer.Fit();
        }
        else
        {
            _ownStart = _trace.Start;
            _ownEnd = _trace.End;
            ComputeRange();
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ZoomIn() => Zoom(0.5);

    public void ZoomOut() => Zoom(2.0);

    private void Zoom(double factor)
    {
        if (_trace == null) return;
        if (_syncToView && _viewer != null)
        {
            if (factor < 1) _viewer.ZoomIn();
            else _viewer.ZoomOut();
            return;
        }
        double span = Math.Max(MinSpan(), _ownEnd - _ownStart);
        double newSpan = Math.Max(MinSpan(), span * factor);
        double full = Math.Max(MinSpan(), _trace.End - _trace.Start);
        newSpan = Math.Min(newSpan, full);
        double center = (_ownStart + _ownEnd) / 2.0;
        _ownStart = center - newSpan / 2.0;
        _ownEnd = center + newSpan / 2.0;
        if (_ownStart < _trace.Start)
        {
            _ownEnd += _trace.Start - _ownStart;
            _ownStart = _trace.Start;
        }
        if (_ownEnd > _trace.End)
        {
            _ownStart -= _ownEnd - _trace.End;
            _ownEnd = _trace.End;
        }
        _ownStart = Math.Max(_trace.Start, _ownStart);
        _ownEnd = Math.Min(_trace.End, _ownEnd);
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private double MinSpan() =>
        Math.Max(1e-9, (_trace?.TickSeconds ?? 1e-6) * 10);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _points.Clear();
        _legendHits.Clear();

        if (_trace == null || _trace.Actors.Count == 0)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString("No trace loaded", _font, gray, 10, 10);
            return;
        }

        ComputeRange();
        const int left = 64;
        const int right = 132;
        const int top = 14;
        const int bottom = 28;
        _plot = new Rectangle(left, top,
            Math.Max(40, Width - left - right),
            Math.Max(40, Height - top - bottom));

        CollectPoints();

        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var labelBrush = new SolidBrush(MutedColor);
        for (int i = 0; i <= 4; i++)
        {
            double value = _yMax * i / 4.0;
            int y = _plot.Bottom - (int)(_plot.Height * i / 4.0);
            g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
            string label = FormatY(value);
            SizeF size = g.MeasureString(label, _fontSmall);
            g.DrawString(label, _fontSmall, labelBrush,
                4, (float)(y - size.Height / 2));
        }
        g.DrawLine(axis, _plot.Left, _plot.Top, _plot.Left, _plot.Bottom);
        g.DrawLine(axis, _plot.Left, _plot.Bottom, _plot.Right, _plot.Bottom);

        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        GraphicsState state = g.Save();
        g.SetClip(_plot);
        foreach (GraphPoint point in _points)
        {
            DrawPoint(g, point);
        }
        g.Restore(state);

        for (int i = 0; i <= 4; i++)
        {
            double t = _rangeStart + span * i / 4.0;
            double x = _plot.Left + _plot.Width * i / 4.0;
            string label = TraceFormat.Clock(t);
            SizeF size = g.MeasureString(label, _fontSmall);
            g.DrawString(label, _fontSmall, labelBrush,
                (float)(x - size.Width / 2), _plot.Bottom + 5);
        }

        DrawLegend(g, labelBrush);
    }

    private void ComputeRange()
    {
        if (_syncToView && _viewer != null)
        {
            var range = _viewer.ViewRange;
            _rangeStart = range.Start;
            _rangeEnd = range.End;
        }
        else
        {
            _rangeStart = _ownStart;
            _rangeEnd = _ownEnd;
        }
        _rangeStart = Math.Max(_trace.Start, _rangeStart);
        _rangeEnd = Math.Min(_trace.End, _rangeEnd);
        if (_rangeEnd <= _rangeStart)
        {
            _rangeStart = _trace.Start;
            _rangeEnd = _trace.End;
        }
        if (_rangeEnd <= _rangeStart)
        {
            _rangeEnd = _rangeStart + MinSpan();
        }
    }

    private void CollectPoints()
    {
        TraceInstance selectedInstance = _selected?.Instance;
        TraceInstance hoverInstance = _hover?.Instance;
        double max = 0;
        var actors = _trace.Actors
            .OrderByDescending(a => a.Priority)
            .ThenBy(a => a.Name, StringComparer.Ordinal)
            .ToList();
        foreach (TraceActor actor in actors)
        {
            if (_hiddenActors.Contains(actor.Name)) continue;
            List<TraceInstance> instances = TraceInstanceQueries.ForActor(actor);
            for (int i = 0; i < instances.Count; i++)
            {
                TraceInstance instance = instances[i];
                if (!TryMetric(actor, instances, i, out double raw,
                        out double display))
                {
                    continue;
                }
                if (instance.Start < _rangeStart ||
                    instance.Start > _rangeEnd)
                {
                    continue;
                }
                if (display > max) max = display;
                var point = new GraphPoint
                {
                    Actor = actor,
                    Instance = instance,
                    Time = instance.Start,
                    RawValue = raw,
                    DisplayValue = display,
                    Index = i,
                };
                _points.Add(point);
                if (selectedInstance != null &&
                    ReferenceEquals(instance, selectedInstance))
                {
                    _selected = point;
                }
                if (hoverInstance != null &&
                    ReferenceEquals(instance, hoverInstance))
                {
                    _hover = point;
                }
            }
        }
        if (_selected != null &&
            !_points.Exists(p => ReferenceEquals(p, _selected)))
        {
            _selected = null;
        }
        if (_hover != null && !_points.Exists(p => ReferenceEquals(p, _hover)))
        {
            _hover = null;
        }
        _yMax = NiceMax(max);
    }

    private bool TryMetric(TraceActor actor, List<TraceInstance> instances,
        int index, out double raw, out double display)
    {
        raw = 0;
        display = 0;
        TraceInstance instance = instances[index];
        switch (_metric)
        {
            case ActorGraphMetric.ExecutionTime:
                raw = instance.Execution;
                break;
            case ActorGraphMetric.ResponseTime:
                raw = instance.Response;
                break;
            case ActorGraphMetric.Interference:
                raw = Math.Max(0, instance.Response - instance.Execution);
                break;
            case ActorGraphMetric.Fragmentation:
                raw = instance.Fragmentation;
                display = raw;
                return true;
            case ActorGraphMetric.Separation:
                if (index == 0) return false;
                raw = Math.Max(0, instance.Start -
                    instances[index - 1].End);
                break;
            case ActorGraphMetric.Period:
                if (index == 0) return false;
                raw = instance.Start - instances[index - 1].Start;
                break;
        }
        display = raw * 1_000_000.0;
        return true;
    }

    private void DrawPoint(Graphics g, GraphPoint point)
    {
        float x = PlotX(point.Time);
        float y = PlotY(point.DisplayValue);
        var rect = new RectangleF(x - 2, y - 2, 4, 4);
        point.Rect = new RectangleF(x - 4, y - 4, 8, 8);
        using var brush = new SolidBrush(point.Actor.Color);
        if (ReferenceEquals(point, _selected))
        {
            g.FillRectangle(brush, x - 3, y - 3, 6, 6);
            g.DrawRectangle(Pens.White, (int)x - 3, (int)y - 3, 6, 6);
            g.DrawRectangle(Pens.Black, (int)x - 4, (int)y - 4, 8, 8);
        }
        else if (ReferenceEquals(point, _hover))
        {
            g.FillRectangle(brush, x - 3, y - 3, 6, 6);
            g.DrawRectangle(Pens.Black, (int)x - 4, (int)y - 4, 8, 8);
        }
        else
        {
            g.FillRectangle(brush, rect);
        }
    }

    private void DrawLegend(Graphics g, Brush labelBrush)
    {
        int x = _plot.Right + 10;
        int y = _plot.Top + 2;
        foreach (TraceActor actor in _trace.Actors
            .OrderByDescending(a => a.Priority)
            .ThenBy(a => a.Name, StringComparer.Ordinal))
        {
            if (y + 13 > _plot.Bottom) break;
            bool visible = !_hiddenActors.Contains(actor.Name);
            var box = new Rectangle(x, y + 2, 10, 10);
            g.DrawRectangle(Pens.Gray, box);
            if (visible)
            {
                using var check = new Pen(TextColor, 1.4f);
                g.DrawLine(check, box.Left + 2, box.Top + 5,
                    box.Left + 4, box.Top + 7);
                g.DrawLine(check, box.Left + 4, box.Top + 7,
                    box.Left + 8, box.Top + 2);
            }
            using (var chip = new SolidBrush(actor.Color))
            {
                g.FillRectangle(chip, x + 14, y + 3, 7, 7);
            }
            if (visible)
            {
                g.DrawString(actor.Name, _fontSmall, labelBrush, x + 24, y);
            }
            else
            {
                using var hiddenBrush = new SolidBrush(
                    Color.FromArgb(150, TextColor));
                g.DrawString(actor.Name, _fontSmall, hiddenBrush, x + 24, y);
            }
            _legendHits.Add(new LegendHit
            {
                Actor = actor,
                Rect = new Rectangle(x, y, _plot.Right + 122 - x, 14),
            });
            y += 15;
        }
    }

    private static string FormatY(double value)
    {
        if (Math.Abs(value) >= 1000)
        {
            return value.ToString("N0", CultureInfo.InvariantCulture);
        }
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private float PlotX(double time)
    {
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        return (float)(_plot.Left +
            (time - _rangeStart) / span * _plot.Width);
    }

    private float PlotY(double value)
    {
        return (float)(_plot.Bottom -
            value / _yMax * _plot.Height);
    }

    private static double NiceMax(double value)
    {
        if (value <= 0 || double.IsNaN(value)) return 1;
        double exponent = Math.Floor(Math.Log10(value));
        double baseValue = Math.Pow(10, exponent);
        double fraction = value / baseValue;
        double nice = fraction <= 1 ? 1
            : fraction <= 2 ? 2
            : fraction <= 5 ? 5 : 10;
        return nice * baseValue;
    }

    private GraphPoint FindPoint(Point location)
    {
        GraphPoint best = null;
        double bestDistance = 6 * 6;
        foreach (GraphPoint point in _points)
        {
            double dx = point.Rect.X + point.Rect.Width / 2 - location.X;
            double dy = point.Rect.Y + point.Rect.Height / 2 - location.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = point;
            }
        }
        return best;
    }

    private LegendHit FindLegend(Point location)
    {
        foreach (LegendHit hit in _legendHits)
        {
            if (hit.Rect.Contains(location)) return hit;
        }
        return null;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _trace == null) return;
        LegendHit legend = FindLegend(e.Location);
        if (legend != null)
        {
            if (!_hiddenActors.Remove(legend.Actor.Name))
            {
                _hiddenActors.Add(legend.Actor.Name);
            }
            _tooltip.Hide(this);
            Invalidate();
            return;
        }
        GraphPoint point = FindPoint(e.Location);
        _selected = point;
        if (point != null)
        {
            InstanceRequested?.Invoke(this, point.Instance);
        }
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        GraphPoint point = FindPoint(e.Location);
        if (!ReferenceEquals(point, _hover))
        {
            _hover = point;
            _tooltipTimer.Stop();
            _tooltip.Hide(this);
            if (point != null)
            {
                _hoverClient = e.Location;
                _tooltipTimer.Start();
            }
            Invalidate();
        }
        else if (point != null)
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
        Invalidate();
    }

    private void ShowTooltip()
    {
        _tooltipTimer.Stop();
        if (_hover == null) return;
        GraphPoint point = _hover;
        TraceInstance instance = point.Instance;
        string value = _metric == ActorGraphMetric.Fragmentation
            ? point.RawValue.ToString("0", CultureInfo.InvariantCulture)
            : TraceFormat.MeasureDuration(point.RawValue);
        string text = point.Actor.Name + "\n" +
            "Start: " + TraceFormat.Clock(instance.Start) + "\n" +
            "End: " + TraceFormat.Clock(instance.End) + "\n" +
            MetricLabel() + ": " + value + "\n" +
            "Execution: " + TraceFormat.MeasureDuration(
                instance.Execution) + "\n" +
            "Response: " + TraceFormat.MeasureDuration(
                instance.Response) + "\n" +
            "Fragmentation: " + instance.Fragmentation +
            (instance.Incomplete ? "\n(incomplete instance)" : "");
        _tooltip.Show(text, this, _hoverClient.X + 15,
            _hoverClient.Y - 5);
    }

    public static string MetricLabel(ActorGraphMetric metric)
    {
        switch (metric)
        {
            case ActorGraphMetric.ExecutionTime: return "Execution Time";
            case ActorGraphMetric.ResponseTime: return "Response Time";
            case ActorGraphMetric.Interference: return "Interference";
            case ActorGraphMetric.Fragmentation: return "Fragmentation";
            case ActorGraphMetric.Separation: return "Separation";
            case ActorGraphMetric.Period: return "Period";
            default: return "Value";
        }
    }

    private string MetricLabel() => MetricLabel(_metric);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
            _tooltipTimer.Stop();
            _tooltipTimer.Dispose();
            _tooltip.Dispose();
            _font.Dispose();
            _fontSmall.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class GraphPoint
    {
        public TraceActor Actor;
        public TraceInstance Instance;
        public int Index;
        public double Time;
        public double RawValue;
        public double DisplayValue;
        public RectangleF Rect;
    }

    private sealed class LegendHit
    {
        public TraceActor Actor;
        public Rectangle Rect;
    }
}
