using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official "Stack Usage - Unused Stack" view. 0x0EA samples are drawn as
/// per-actor step lines (unused bytes) with sample markers and a per-actor
/// stack statistics table (size / minimum free / high-water used).
/// The time range follows the Trace View when Sync is enabled.
/// </summary>
public sealed class StackUsagePanel : Control
{
    private static readonly Color GridColor = Color.FromArgb(0xE2, 0xE6, 0xEB);
    private static readonly Color AxisColor = Color.FromArgb(0xB8, 0xC0, 0xC8);
    private static readonly Color TextColor = Color.FromArgb(0x33, 0x33, 0x33);
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);

    private readonly Font _font = new("Segoe UI", 8.5f);
    private readonly Font _fontTiny = new("Segoe UI", 7.5f);
    private readonly ToolTip _toolTip = new()
    {
        AutomaticDelay = 300,
        ReshowDelay = 100,
    };
    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _syncToView = true;
    private double _ownStart;
    private double _ownEnd;
    private Rectangle _plot;

    public event EventHandler RangeChanged;

    public double RangeStart
    {
        get
        {
            ComputeRange(out double start, out _);
            return start;
        }
    }

    public double RangeEnd
    {
        get
        {
            ComputeRange(out _, out double end);
            return end;
        }
    }
    private double _plotStart;
    private double _plotEnd;
    private int _plotMax;
    private string _toolTipText = "";

    public StackUsagePanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        SetStyle(ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.UserPaint, true);
    }

    public DemoTrace Trace
    {
        get => _trace;
        set
        {
            _trace = value;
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
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void UpdateTrace(DemoTrace trace, bool preserveState = false)
    {
        _trace = trace;
        if (trace != null &&
            (!preserveState || _ownEnd <= _ownStart))
        {
            _ownStart = trace.Start;
            _ownEnd = trace.End;
        }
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
        ComputeRange(out double start, out double end);
        double minSpan = Math.Max(1e-9, _trace.TickSeconds * 10);
        double span = Math.Max(minSpan, end - start);
        double newSpan = Math.Max(minSpan, span * factor);
        double full = Math.Max(minSpan, _trace.End - _trace.Start);
        newSpan = Math.Min(newSpan, full);
        double center = (start + end) / 2.0;
        start = center - newSpan / 2.0;
        end = center + newSpan / 2.0;
        if (start < _trace.Start)
        {
            end += _trace.Start - start;
            start = _trace.Start;
        }
        if (end > _trace.End)
        {
            start -= end - _trace.End;
            end = _trace.End;
        }
        _ownStart = Math.Max(_trace.Start, start);
        _ownEnd = Math.Min(_trace.End, end);
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ComputeRange(out double start, out double end)
    {
        if (_trace == null)
        {
            start = 0;
            end = 0;
            return;
        }
        if (_syncToView && _viewer != null)
        {
            start = _viewer.ViewStart;
            end = start + _viewer.WindowSeconds;
        }
        else
        {
            start = _ownStart;
            end = _ownEnd;
        }
        start = Math.Max(_trace.Start, start);
        end = Math.Min(_trace.End, end);
        if (end <= start)
        {
            start = _trace.Start;
            end = _trace.End;
        }
        if (end <= start)
            end = start + Math.Max(1e-9, _trace.TickSeconds * 10);
    }

    public void SetViewer(TraceViewerBox viewer)
    {
        if (_viewer != null)
        {
            _viewer.ViewChanged -= Viewer_ViewChanged;
        }
        _viewer = viewer;
        if (_viewer != null)
        {
            _viewer.ViewChanged += Viewer_ViewChanged;
        }
        Invalidate();
    }

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        if (!_syncToView) return;
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);
        using var text = new SolidBrush(TextColor);
        using var muted = new SolidBrush(MutedColor);

        if (_trace == null)
        {
            _plot = Rectangle.Empty;
            g.DrawString("No trace loaded.", _font, muted, 16f, 16f);
            return;
        }

        var actors = _trace.Actors
            .Where(a => a.StackSamples.Count > 0)
            .ToList();
        if (actors.Count == 0)
        {
            _plot = Rectangle.Empty;
            g.DrawString("No stack usage data in this trace.",
                _font, muted, 16f, 16f);
            return;
        }

        ComputeRange(out double start, out double end);

        int yMax = 0;
        foreach (TraceActor actor in actors)
        {
            if (actor.StackSize.HasValue)
            {
                yMax = Math.Max(yMax, actor.StackSize.Value);
            }
            foreach (TraceStackSample sample in actor.StackSamples)
            {
                if (sample.Time >= start && sample.Time <= end)
                {
                    yMax = Math.Max(yMax, sample.Unused);
                }
            }
        }
        if (yMax <= 0) yMax = 256;
        yMax = (int)Math.Ceiling(yMax * 1.1 / 50.0) * 50;
        if (yMax < 100) yMax = 100;

        const int left = 48;
        const int top = 26;
        const int bottom = 34;
        int legendWidth = Math.Min(250,
            Math.Max(150, ClientSize.Width / 2));
        int right = Math.Max(left + 100, ClientSize.Width - legendWidth);
        int plotBottom = Math.Max(top + 80, ClientSize.Height - bottom);
        var plot = new Rectangle(left, top, right - left, plotBottom - top);
        _plot = plot;
        _plotStart = start;
        _plotEnd = end;
        _plotMax = yMax;

        g.DrawString("Unused Stack", _fontTiny, muted,
            (float)left, 6f);

        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var label = new SolidBrush(MutedColor);

        // Horizontal grid / Y labels.
        const int ySteps = 5;
        for (int i = 0; i <= ySteps; i++)
        {
            int value = yMax * i / ySteps;
            float y = plot.Bottom - plot.Height * i / (float)ySteps;
            g.DrawLine(grid, plot.Left, y, plot.Right, y);
            string textValue = value.ToString();
            SizeF size = g.MeasureString(textValue, _fontTiny);
            g.DrawString(textValue, _fontTiny, label,
                plot.Left - size.Width - 4, y - size.Height / 2);
        }

        // Vertical time grid / labels. Keep them from colliding in a narrow
        // docked pane (the full clock label is wide).
        int xSteps = Math.Max(2, Math.Min(4, plot.Width / 150));
        for (int i = 0; i <= xSteps; i++)
        {
            float x = plot.Left + plot.Width * i / (float)xSteps;
            double time = start + (end - start) * i / xSteps;
            g.DrawLine(grid, x, plot.Top, x, plot.Bottom);
            string timeText = TraceFormat.Clock(time);
            SizeF size = g.MeasureString(timeText, _fontTiny);
            float labelX = Math.Min(x, plot.Right - size.Width);
            g.DrawString(timeText, _fontTiny, label,
                labelX, plot.Bottom + 4);
        }

        g.DrawRectangle(axis, plot);
        DrawSeries(g, actors, start, end, plot, yMax);
        g.DrawLine(axis, right + 4, plot.Top, right + 4, plot.Bottom);
        DrawStatsTable(g, actors, right + 10, plot.Top,
            Math.Max(110, ClientSize.Width - (right + 14)));
    }

    private void DrawSeries(Graphics g, List<TraceActor> actors,
        double start, double end, Rectangle plot, int yMax)
    {
        Region oldClip = g.Clip;
        g.SetClip(plot);
        try
        {
            DrawSeriesClipped(g, actors, start, end, plot, yMax);
        }
        finally
        {
            g.Clip = oldClip;
            oldClip.Dispose();
        }
    }

    private void DrawSeriesClipped(Graphics g, List<TraceActor> actors,
        double start, double end, Rectangle plot, int yMax)
    {
        foreach (TraceActor actor in actors)
        {
            List<TraceStackSample> samples = actor.StackSamples;
            int first = 0;
            while (first < samples.Count && samples[first].Time < start)
            {
                first++;
            }
            if (first > 0) first--;
            int last = first;
            while (last < samples.Count && samples[last].Time <= end)
            {
                last++;
            }
            if (last < samples.Count) last++;
            if (last <= first) continue;

            using var pen = new Pen(actor.Color, 1.5f);
            using var marker = new SolidBrush(actor.Color);
            PointF? previous = null;
            for (int i = first; i < last; i++)
            {
                TraceStackSample sample = samples[i];
                float x = MapX(sample.Time, start, end, plot.Left,
                    plot.Right);
                float y = MapY(sample.Unused, plot.Top, plot.Bottom,
                    yMax);
                if (previous.HasValue)
                {
                    // Step-after line: hold the previous value until this
                    // sample's timestamp, then step vertically.
                    g.DrawLine(pen, previous.Value.X, previous.Value.Y,
                        x, previous.Value.Y);
                    g.DrawLine(pen, x, previous.Value.Y, x, y);
                }
                if (sample.Time >= start && sample.Time <= end)
                {
                    g.FillRectangle(marker, x - 2, y - 2, 4, 4);
                }
                previous = new PointF(x, y);
            }
        }
    }

    private void DrawStatsTable(Graphics g, List<TraceActor> actors,
        int x, int top, int width)
    {
        width = Math.Max(110, width);
        float nameX = x + 15;
        float stackRight = x + width - 74;
        float freeRight = x + width - 40;
        float usedRight = x + width - 4;
        float nameWidth = Math.Max(36, stackRight - nameX - 8);
        const float rowHeight = 18f;

        using var header = new SolidBrush(MutedColor);
        using var text = new SolidBrush(TextColor);
        using var line = new Pen(GridColor);
        using var format = new StringFormat
        {
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };

        g.DrawString("Actor", _fontTiny, header, nameX, top);
        DrawRight(g, "Stack", _fontTiny, header, stackRight, top);
        DrawRight(g, "Free", _fontTiny, header, freeRight, top);
        DrawRight(g, "Used", _fontTiny, header, usedRight, top);
        g.DrawLine(line, x, top + 15, x + width, top + 15);

        float y = top + 18;
        int drawn = 0;
        foreach (TraceActor actor in actors)
        {
            if (y + rowHeight > ClientSize.Height - 4) break;
            using (var chip = new SolidBrush(actor.Color))
            {
                g.FillRectangle(chip, x, y + 3, 9, 9);
            }
            g.DrawString(actor.Name, _fontTiny, text,
                new RectangleF(nameX, y, nameWidth, rowHeight), format);

            int? free = actor.MinUnusedStack;
            if (!free.HasValue && actor.StackSamples.Count > 0)
            {
                free = actor.StackSamples.Min(s => s.Unused);
            }
            int? stack = actor.StackSize;
            int? used = stack.HasValue && free.HasValue
                ? Math.Max(0, stack.Value - free.Value)
                : (int?)null;

            DrawRight(g, stack.HasValue ? stack.Value.ToString() : "-",
                _fontTiny, text, stackRight, y);
            DrawRight(g, free.HasValue ? free.Value.ToString() : "-",
                _fontTiny, text, freeRight, y);
            DrawRight(g, used.HasValue ? used.Value.ToString() : "-",
                _fontTiny, text, usedRight, y);
            y += rowHeight;
            drawn++;
        }
        if (drawn < actors.Count)
        {
            g.DrawString("+" + (actors.Count - drawn) + " more",
                _fontTiny, header, nameX, y);
        }
    }

    private static void DrawRight(Graphics g, string text, Font font,
        Brush brush, float right, float y)
    {
        SizeF size = g.MeasureString(text, font);
        g.DrawString(text, font, brush, right - size.Width, y);
    }

    /// <summary>Hit-test a sample and select the actor in the Trace View.</summary>
    public bool SelectAt(Point point)
    {
        if (!TryFindNearest(point, out TraceActor actor,
                out TraceStackSample sample))
        {
            return false;
        }
        _viewer?.SelectActorAt(actor, sample.Time);
        return true;
    }

    private bool TryFindNearest(Point point, out TraceActor actor,
        out TraceStackSample sample)
    {
        actor = null;
        sample = null;
        if (_trace == null || _plotMax <= 0 || _plot.Width <= 0 ||
            _plot.Height <= 0 || !_plot.Contains(point))
        {
            return false;
        }
        double time = _plotStart +
                      (point.X - _plot.Left) / (double)_plot.Width *
                      (_plotEnd - _plotStart);
        double bestDistance = double.MaxValue;
        foreach (TraceActor candidate in _trace.Actors)
        {
            if (candidate.StackSamples.Count == 0) continue;
            TraceStackSample nearest = null;
            double timeDistance = double.MaxValue;
            foreach (TraceStackSample candidateSample in
                     candidate.StackSamples)
            {
                double distance = Math.Abs(candidateSample.Time - time);
                if (distance < timeDistance)
                {
                    timeDistance = distance;
                    nearest = candidateSample;
                }
            }
            if (nearest == null) continue;
            float x = MapX(nearest.Time, _plotStart, _plotEnd,
                _plot.Left, _plot.Right);
            float y = MapY(nearest.Unused, _plot.Top, _plot.Bottom,
                _plotMax);
            double dx = point.X - x;
            double dy = point.Y - y;
            double distanceSquared = dx * dx + dy * dy;
            if (distanceSquared < bestDistance)
            {
                bestDistance = distanceSquared;
                actor = candidate;
                sample = nearest;
            }
        }
        if (actor == null || bestDistance > 14 * 14)
        {
            actor = null;
            sample = null;
            return false;
        }
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (TryFindNearest(e.Location, out TraceActor actor,
                out TraceStackSample sample))
        {
            string text = actor.Name + "\r\n" +
                          TraceFormat.Clock(sample.Time) + "\r\n" +
                          "Unused stack: " + sample.Unused;
            if (text != _toolTipText)
            {
                _toolTipText = text;
                _toolTip.SetToolTip(this, text);
            }
            Cursor = Cursors.Hand;
        }
        else
        {
            if (_toolTipText.Length > 0)
            {
                _toolTipText = "";
                _toolTip.SetToolTip(this, "");
            }
            Cursor = Cursors.Default;
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_toolTipText.Length > 0)
        {
            _toolTipText = "";
            _toolTip.SetToolTip(this, "");
        }
        Cursor = Cursors.Default;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            SelectAt(e.Location);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _toolTip.Dispose();
            _font.Dispose();
            _fontTiny.Dispose();
        }
        base.Dispose(disposing);
    }

    private static float MapX(double time, double start, double end,
        float left, float right)
    {
        if (end <= start) return left;
        double fraction = (time - start) / (end - start);
        return (float)(left + fraction * (right - left));
    }

    private static float MapY(int value, float top, float bottom, int max)
    {
        if (max <= 0) return bottom;
        double fraction = Math.Max(0, Math.Min(1, value / (double)max));
        return (float)(bottom - fraction * (bottom - top));
    }
}
