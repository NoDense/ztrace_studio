using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Priority Changes view (core/PriorityChanges.xml): X = time,
/// Y = the new scheduling priority, one step curve per actor. Explicit
/// priority changes and priority-inheritance updates both arrive as
/// PriorityChange / priority_set records in the PSF stream.
/// </summary>
public sealed class PriorityChangesPanel : Control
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
    private readonly List<DrawnChange> _drawn = new();
    private readonly List<LegendHit> _legendHits = new();

    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _syncToView = true;
    private double _ownStart;
    private double _ownEnd;
    private double _rangeStart;
    private double _rangeEnd;
    private int _yMin;
    private int _yMax = 4;
    private Rectangle _plot;
    private long _selectedSourceId;
    private DrawnChange _hover;
    private Point _hoverClient;

    public event EventHandler<TraceActorPriorityChange>
        PriorityChangeRequested;
    public event EventHandler RangeChanged;

    public PriorityChangesPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Cursor = Cursors.Cross;
        _tooltipTimer.Tick += (_, _) => ShowTooltip();
    }

    public bool SyncToView
    {
        get => _syncToView;
        set
        {
            if (_syncToView == value) return;
            _syncToView = value;
            _tooltip.Hide(this);
            ComputeRange();
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public double RangeStart => _rangeStart;
    public double RangeEnd => _rangeEnd;

    /// <summary>Priority changes inside the visible range.</summary>
    public int VisibleChangeCount => _drawn.Count;

    /// <summary>Actors with at least one priority change in the trace.</summary>
    public int ActorCount => _trace?.Actors.Count(
        actor => actor.PriorityHistory.Count > 0) ?? 0;

    public void SetViewer(TraceViewerBox viewer)
    {
        if (ReferenceEquals(_viewer, viewer)) return;
        if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
        _viewer = viewer;
        if (_viewer != null) _viewer.ViewChanged += Viewer_ViewChanged;
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateTrace(DemoTrace trace, bool preserveState)
    {
        _trace = trace;
        _hover = null;
        _selectedSourceId = 0;
        _tooltip.Hide(this);
        if (trace != null)
        {
            if (!preserveState)
            {
                _ownStart = trace.Start;
                _ownEnd = trace.End;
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
            }
        }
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
            return;
        }
        _ownStart = _trace.Start;
        _ownEnd = _trace.End;
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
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

    public bool IsActorVisible(string name) =>
        !string.IsNullOrEmpty(name) && !_hiddenActors.Contains(name);

    public void ToggleActor(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (!_hiddenActors.Remove(name)) _hiddenActors.Add(name);
        _tooltip.Hide(this);
        Invalidate();
    }

    public TraceActorPriorityChange HitTestChange(Point location)
    {
        DrawnChange best = null;
        double bestDistance = 7 * 7;
        foreach (DrawnChange drawn in _drawn)
        {
            double dx = drawn.Rect.X + drawn.Rect.Width / 2.0 - location.X;
            double dy = drawn.Rect.Y + drawn.Rect.Height / 2.0 - location.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = drawn;
            }
        }
        return best?.Change;
    }

    public void ActivateChangeAt(Point location)
    {
        TraceActorPriorityChange change = HitTestChange(location);
        if (change == null) return;
        _selectedSourceId = change.SourceId;
        _tooltip.Hide(this);
        PriorityChangeRequested?.Invoke(this, change);
        Invalidate();
    }

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        if (!_syncToView || _trace == null) return;
        _tooltip.Hide(this);
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ComputeRange()
    {
        if (_trace == null)
        {
            _rangeStart = 0;
            _rangeEnd = 0;
            return;
        }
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
            _rangeEnd = _rangeStart + MinSpan();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint =
            System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _drawn.Clear();
        _legendHits.Clear();

        if (_trace == null)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString("No trace loaded", _font, gray, 10, 10);
            return;
        }

        ComputeRange();
        const int left = 56;
        const int right = 150;
        const int top = 12;
        const int bottom = 28;
        _plot = new Rectangle(left, top,
            Math.Max(40, Width - left - right),
            Math.Max(40, Height - top - bottom));

        ComputeYRange();
        DrawGrid(g);
        DrawSeries(g);
        DrawTraceEnd(g);
        DrawLegend(g);

        if (ActorCount == 0)
        {
            using var gray = new SolidBrush(MutedColor);
            const string message = "No priority changes in this trace.";
            SizeF size = g.MeasureString(message, _font);
            g.DrawString(message, _font, gray,
                _plot.Left + (_plot.Width - size.Width) / 2,
                _plot.Top + (_plot.Height - size.Height) / 2);
        }
    }

    private void ComputeYRange()
    {
        int min = 0;
        int max = 0;
        bool any = false;
        foreach (TraceActor actor in VisibleActors())
        {
            int value = PriorityAt(actor, _rangeStart);
            min = any ? Math.Min(min, value) : value;
            max = any ? Math.Max(max, value) : value;
            any = true;
            foreach (TraceActorPriorityChange change in
                actor.PriorityHistory)
            {
                if (change.Time < _rangeStart) continue;
                if (change.Time > _rangeEnd) break;
                min = Math.Min(min, change.Priority);
                max = Math.Max(max, change.Priority);
            }
        }
        if (!any)
        {
            min = 0;
            max = 3;
        }
        // The official screenshot uses a 0-based priority axis with one
        // extra step above the highest priority.
        _yMin = Math.Min(0, min);
        _yMax = Math.Max(max + 1, _yMin + 1);
    }

    private IEnumerable<TraceActor> VisibleActors() =>
        (_trace?.Actors ?? new List<TraceActor>())
            .Where(actor => actor.PriorityHistory.Count > 0 &&
                            !_hiddenActors.Contains(actor.Name))
            .OrderByDescending(actor => actor.Priority)
            .ThenBy(actor => actor.Name, StringComparer.Ordinal);

    private static int PriorityAt(TraceActor actor, double time)
    {
        int value = actor.InitialPriority ?? actor.Priority;
        foreach (TraceActorPriorityChange change in actor.PriorityHistory)
        {
            if (change.Time > time) break;
            value = change.Priority;
        }
        return value;
    }

    private void DrawGrid(Graphics g)
    {
        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var labelBrush = new SolidBrush(MutedColor);
        int ySpan = _yMax - _yMin;
        if (ySpan < 1) ySpan = 1;
        int steps = Math.Min(6, ySpan);
        for (int i = 0; i <= steps; i++)
        {
            int value = (int)Math.Round(
                _yMin + ySpan * (double)i / steps);
            float y = PlotY(value);
            g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
            string label = value.ToString(CultureInfo.InvariantCulture);
            SizeF size = g.MeasureString(label, _fontSmall);
            g.DrawString(label, _fontSmall, labelBrush,
                4, (float)(y - size.Height / 2));
        }
        g.DrawLine(axis, _plot.Left, _plot.Top, _plot.Left, _plot.Bottom);
        g.DrawLine(axis, _plot.Left, _plot.Bottom,
            _plot.Right, _plot.Bottom);

        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        for (int i = 0; i <= 4; i++)
        {
            double time = _rangeStart + span * i / 4.0;
            float x = (float)(_plot.Left + _plot.Width * i / 4.0);
            string label = TraceFormat.Clock(time);
            SizeF size = g.MeasureString(label, _fontSmall);
            g.DrawString(label, _fontSmall, labelBrush,
                (float)(x - size.Width / 2), _plot.Bottom + 5);
        }
    }

    private void DrawSeries(Graphics g)
    {
        GraphicsState state = g.Save();
        g.SetClip(_plot);
        foreach (TraceActor actor in VisibleActors())
        {
            using var pen = new Pen(actor.Color, 1.4f);
            using var brush = new SolidBrush(actor.Color);
            int value = PriorityAt(actor, _rangeStart);
            float previousX = PlotX(_rangeStart);
            float previousY = PlotY(value);
            foreach (TraceActorPriorityChange change in
                actor.PriorityHistory)
            {
                if (change.Time <= _rangeStart) continue;
                if (change.Time > _rangeEnd) break;
                float x = PlotX(change.Time);
                float y = PlotY(change.Priority);
                g.DrawLine(pen, previousX, previousY, x, previousY);
                if (Math.Abs(y - previousY) > 0.01f)
                    g.DrawLine(pen, x, previousY, x, y);
                previousX = x;
                previousY = y;
                bool selected = change.SourceId != 0 &&
                    change.SourceId == _selectedSourceId;
                var rect = selected || ReferenceEquals(change, _hover?.Change)
                    ? new RectangleF(x - 3, y - 3, 6, 6)
                    : new RectangleF(x - 1.5f, y - 1.5f, 3, 3);
                g.FillRectangle(brush, rect);
                if (selected)
                {
                    g.DrawRectangle(Pens.White, (int)x - 3,
                        (int)y - 3, 6, 6);
                    g.DrawRectangle(Pens.Black, (int)x - 4,
                        (int)y - 4, 8, 8);
                }
                else if (ReferenceEquals(change, _hover?.Change))
                {
                    g.DrawRectangle(Pens.Black, (int)x - 3,
                        (int)y - 3, 6, 6);
                }
                _drawn.Add(new DrawnChange
                {
                    Actor = actor,
                    Change = change,
                    Rect = new RectangleF(x - 4, y - 4, 8, 8),
                });
            }
            g.DrawLine(pen, previousX, previousY,
                PlotX(_rangeEnd), previousY);
        }
        g.Restore(state);
    }

    private void DrawTraceEnd(Graphics g)
    {
        if (_trace == null) return;
        if (_trace.End < _rangeStart || _trace.End > _rangeEnd)
            return;
        float x = PlotX(_trace.End);
        if (x < _plot.Right - 2)
        {
            using var pen = new Pen(Color.Gray);
            g.DrawLine(pen, x, _plot.Top, x, _plot.Bottom);
        }
        using var brush = new SolidBrush(MutedColor);
        GraphicsState state = g.Save();
        g.TranslateTransform(_plot.Right - 4, _plot.Top + 4);
        g.RotateTransform(-90);
        g.DrawString("Trace End", _fontSmall, brush, 0, 0);
        g.Restore(state);
    }

    private void DrawLegend(Graphics g)
    {
        int x = _plot.Right + 12;
        int y = _plot.Top + 2;
        using var labelBrush = new SolidBrush(TextColor);
        using var hiddenBrush = new SolidBrush(Color.FromArgb(150, TextColor));
        bool any = false;
        foreach (TraceActor actor in (_trace?.Actors ??
                     new List<TraceActor>())
                 .Where(a => a.PriorityHistory.Count > 0)
                 .OrderByDescending(a => a.Priority)
                 .ThenBy(a => a.Name, StringComparer.Ordinal))
        {
            any = true;
            if (y + 15 > _plot.Bottom) break;
            bool visible = !_hiddenActors.Contains(actor.Name);
            var box = new Rectangle(x, y + 3, 10, 10);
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
                g.FillRectangle(chip, x + 14, y + 4, 7, 8);
            }
            g.DrawString(actor.Name, _fontSmall,
                visible ? labelBrush : hiddenBrush, x + 25, y);
            _legendHits.Add(new LegendHit
            {
                Name = actor.Name,
                Rect = new Rectangle(x, y,
                    Math.Max(20, _plot.Right + 144 - x), 15),
            });
            y += 16;
        }
        if (!any)
            g.DrawString("No changes", _fontSmall, hiddenBrush, x, y);
    }

    private float PlotX(double time)
    {
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        return (float)(_plot.Left +
            (time - _rangeStart) / span * _plot.Width);
    }

    private float PlotY(int priority)
    {
        double span = Math.Max(1, _yMax - _yMin);
        return (float)(_plot.Bottom -
            (priority - _yMin) / span * _plot.Height);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _trace == null) return;
        foreach (LegendHit hit in _legendHits)
        {
            if (!hit.Rect.Contains(e.Location)) continue;
            ToggleActor(hit.Name);
            return;
        }
        ActivateChangeAt(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        DrawnChange hover = null;
        double bestDistance = 7 * 7;
        foreach (DrawnChange drawn in _drawn)
        {
            double dx = drawn.Rect.X + drawn.Rect.Width / 2.0 - e.X;
            double dy = drawn.Rect.Y + drawn.Rect.Height / 2.0 - e.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                hover = drawn;
            }
        }
        if (!ReferenceEquals(hover, _hover))
        {
            _hover = hover;
            _tooltipTimer.Stop();
            _tooltip.Hide(this);
            if (hover != null)
            {
                _hoverClient = e.Location;
                _tooltipTimer.Start();
            }
            Invalidate();
        }
        else if (hover != null)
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
        DrawnChange hover = _hover;
        string text = hover.Actor.Name + "\n" +
            "Time: " + TraceFormat.Clock(hover.Change.Time) + "\n" +
            "Priority: " + hover.Change.Priority;
        _tooltip.Show(text, this, _hoverClient.X + 15,
            _hoverClient.Y - 5);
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
            _fontSmall.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class DrawnChange
    {
        public TraceActor Actor;
        public TraceActorPriorityChange Change;
        public RectangleF Rect;
    }

    private sealed class LegendHit
    {
        public string Name;
        public Rectangle Rect;
    }
}
