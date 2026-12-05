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
/// Official Memory Heap Utilization view (core/MemoryHeapUtilization.xml):
/// dynamic allocation over time. One step curve per heap; markers are
/// malloc/free events. The Y axis is the current allocated byte count.
/// </summary>
public sealed class HeapUtilizationPanel : Control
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
    private readonly HashSet<string> _hiddenHeaps =
        new(StringComparer.Ordinal);
    private readonly List<DrawnSample> _drawn = new();
    private readonly List<LegendHit> _legendHits = new();

    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _syncToView = true;
    private double _ownStart;
    private double _ownEnd;
    private double _rangeStart;
    private double _rangeEnd;
    private double _yMax = 1;
    private double _yStep = 1;
    private Rectangle _plot;
    private long _selectedSourceId;
    private DrawnSample _hover;
    private Point _hoverClient;

    public event EventHandler<TraceHeapSample> HeapSampleRequested;
    public event EventHandler RangeChanged;

    public HeapUtilizationPanel()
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

    public int HeapCount => _trace?.Heaps.Count ?? 0;

    public int VisibleSampleCount => _drawn.Count;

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
        // Always reset the owned range too, so turning Sync off after a
        // reset shows the full trace rather than the previous zoom.
        _ownStart = _trace.Start;
        _ownEnd = _trace.End;
        if (_syncToView && _viewer != null)
        {
            _viewer.Fit();
            return;
        }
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

    public bool IsHeapVisible(string name) =>
        !string.IsNullOrEmpty(name) && !_hiddenHeaps.Contains(name);

    /// <summary>Keeps the curve highlight in sync with the Trace View.</summary>
    public void HighlightEvent(long sourceId)
    {
        if (_selectedSourceId == sourceId) return;
        _selectedSourceId = sourceId;
        Invalidate();
    }

    public void ToggleHeap(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (!_hiddenHeaps.Remove(name)) _hiddenHeaps.Add(name);
        _tooltip.Hide(this);
        Invalidate();
    }

    public TraceHeapSample HitTestSample(Point location)
    {
        DrawnSample best = null;
        double bestDistance = 7 * 7;
        foreach (DrawnSample drawn in _drawn)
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
        return best?.Sample;
    }

    public void ActivateSampleAt(Point location)
    {
        DrawnSample hit = null;
        double bestDistance = 7 * 7;
        foreach (DrawnSample drawn in _drawn)
        {
            double dx = drawn.Rect.X + drawn.Rect.Width / 2.0 - location.X;
            double dy = drawn.Rect.Y + drawn.Rect.Height / 2.0 - location.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                hit = drawn;
            }
        }
        if (hit == null) return;
        _selectedSourceId = hit.Sample.SourceId;
        _tooltip.Hide(this);
        HeapSampleRequested?.Invoke(this, hit.Sample);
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
        const int left = 72;
        const int right = 158;
        const int top = 12;
        const int bottom = 28;
        _plot = new Rectangle(left, top,
            Math.Max(40, Width - left - right),
            Math.Max(40, Height - top - bottom));

        ComputeYRange();
        DrawGrid(g);
        DrawSeries(g);
        DrawLegend(g);

        if (HeapCount == 0)
        {
            using var gray = new SolidBrush(MutedColor);
            const string message =
                "No heap allocation events in this trace.";
            SizeF size = g.MeasureString(message, _font);
            g.DrawString(message, _font, gray,
                _plot.Left + (_plot.Width - size.Width) / 2,
                _plot.Top + (_plot.Height - size.Height) / 2);
        }
    }

    private void ComputeYRange()
    {
        double max = 0;
        foreach (TraceHeap heap in VisibleHeaps())
        {
            // Use the same carried-in sample that DrawSeries plots; a heap
            // allocated before the visible window must still get a Y axis
            // large enough for its plateau.
            foreach (TraceHeapSample sample in SamplesInRange(heap))
            {
                if (sample.Current > max) max = sample.Current;
            }
        }
        if (max <= 0) max = 1;
        _yStep = NiceStep(max / 4.0);
        _yMax = Math.Ceiling(max / _yStep) * _yStep;
        if (_yMax <= 0) _yMax = _yStep;
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0 || double.IsNaN(raw)) return 1;
        double exponent = Math.Floor(Math.Log10(raw));
        double baseValue = Math.Pow(10, exponent);
        double fraction = raw / baseValue;
        double nice = fraction <= 1 ? 1
            : fraction <= 2 ? 2
            : fraction <= 2.5 ? 2.5
            : fraction <= 5 ? 5 : 10;
        return nice * baseValue;
    }

    private IEnumerable<TraceHeap> VisibleHeaps()
    {
        if (_trace == null) yield break;
        foreach (TraceHeap heap in _trace.Heaps)
        {
            if (!_hiddenHeaps.Contains(heap.Name)) yield return heap;
        }
    }

    private void DrawGrid(Graphics g)
    {
        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var labelBrush = new SolidBrush(MutedColor);
        int steps = (int)Math.Round(_yMax / _yStep);
        if (steps < 1) steps = 1;
        if (steps > 10) steps = 10;
        for (int i = 0; i <= steps; i++)
        {
            double value = _yStep * i;
            float y = PlotY(value);
            g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
            string label = value.ToString("N0",
                CultureInfo.InvariantCulture);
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
        foreach (TraceHeap heap in VisibleHeaps())
        {
            List<TraceHeapSample> samples = SamplesInRange(heap);
            if (samples.Count == 0) continue;
            using var pen = new Pen(heap.Color, 1.4f);
            using var brush = new SolidBrush(heap.Color);
            float previousX = PlotX(samples[0].Time);
            float previousY = PlotY(samples[0].Current);
            foreach (TraceHeapSample sample in samples)
            {
                float x = PlotX(sample.Time);
                float y = PlotY(sample.Current);
                if (x > previousX + 0.01f)
                {
                    g.DrawLine(pen, previousX, previousY, x, previousY);
                }
                if (Math.Abs(y - previousY) > 0.01f)
                    g.DrawLine(pen, x, previousY, x, y);
                bool selected = sample.SourceId != 0 &&
                    sample.SourceId == _selectedSourceId;
                bool hovered = ReferenceEquals(sample, _hover?.Sample);
                var rect = selected || hovered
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
                else if (hovered)
                {
                    g.DrawRectangle(Pens.Black, (int)x - 3,
                        (int)y - 3, 6, 6);
                }
                // Initial/carry-in samples have no backing PSF record;
                // keep them out of hit testing so a click cannot select
                // an unrelated event at the window edge.
                if (sample.SourceId != 0)
                {
                    _drawn.Add(new DrawnSample
                    {
                        Heap = heap,
                        Sample = sample,
                        Rect = new RectangleF(x - 4, y - 4, 8, 8),
                    });
                }
                previousX = x;
                previousY = y;
            }
            g.DrawLine(pen, previousX, previousY, PlotX(_rangeEnd),
                previousY);
        }
        g.Restore(state);
    }

    private List<TraceHeapSample> SamplesInRange(TraceHeap heap)
    {
        var result = new List<TraceHeapSample>();
        TraceHeapSample before = null;
        foreach (TraceHeapSample sample in heap.Samples)
        {
            if (sample.Time < _rangeStart)
            {
                before = sample;
                continue;
            }
            if (sample.Time > _rangeEnd) break;
            result.Add(sample);
        }
        if (before != null)
        {
            result.Insert(0, new TraceHeapSample
            {
                Time = _rangeStart,
                Current = before.Current,
                HighWaterMark = before.HighWaterMark,
                Text = before.Text,
            });
        }
        return result;
    }

    private void DrawLegend(Graphics g)
    {
        int x = _plot.Right + 12;
        int y = _plot.Top + 2;
        using var labelBrush = new SolidBrush(TextColor);
        using var hiddenBrush = new SolidBrush(Color.FromArgb(150, TextColor));
        if (_trace == null) return;
        foreach (TraceHeap heap in _trace.Heaps)
        {
            if (y + 15 > _plot.Bottom) break;
            bool visible = !_hiddenHeaps.Contains(heap.Name);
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
            using (var chip = new SolidBrush(heap.Color))
            {
                g.FillRectangle(chip, x + 14, y + 4, 12, 8);
            }
            string name = string.IsNullOrEmpty(heap.Name)
                ? "(unnamed heap)"
                : heap.Name;
            g.DrawString(name, _fontSmall,
                visible ? labelBrush : hiddenBrush, x + 30, y);
            _legendHits.Add(new LegendHit
            {
                Name = heap.Name,
                Rect = new Rectangle(x, y,
                    Math.Max(20, _plot.Right + 150 - x), 15),
            });
            y += 16;
        }
        if (_trace.Heaps.Count == 0)
            g.DrawString("No heaps", _fontSmall, hiddenBrush, x, y);
    }

    private float PlotX(double time)
    {
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        return (float)(_plot.Left +
            (time - _rangeStart) / span * _plot.Width);
    }

    private float PlotY(double value)
    {
        double span = Math.Max(1e-12, _yMax);
        return (float)(_plot.Bottom - value / span * _plot.Height);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _trace == null) return;
        foreach (LegendHit hit in _legendHits)
        {
            if (!hit.Rect.Contains(e.Location)) continue;
            ToggleHeap(hit.Name);
            return;
        }
        ActivateSampleAt(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        DrawnSample hover = null;
        double bestDistance = 7 * 7;
        foreach (DrawnSample drawn in _drawn)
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
        DrawnSample hover = _hover;
        string text = hover.Heap.Name + "\n" +
            "Time: " + TraceFormat.Clock(hover.Sample.Time) + "\n" +
            "Current: " + hover.Sample.Current.ToString("N0",
                CultureInfo.InvariantCulture) + " bytes\n" +
            "High water mark: " + hover.Sample.HighWaterMark.ToString(
                "N0", CultureInfo.InvariantCulture) + " bytes";
        if (!string.IsNullOrEmpty(hover.Sample.Text))
            text += "\n" + hover.Sample.Text;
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

    private sealed class DrawnSample
    {
        public TraceHeap Heap;
        public TraceHeapSample Sample;
        public RectangleF Rect;
    }

    private sealed class LegendHit
    {
        public string Name;
        public Rectangle Rect;
    }
}
