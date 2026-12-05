using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

public enum IntensityGraphMode
{
    Events,
    ContextSwitches,
}

/// <summary>One stacked series of an intensity graph.</summary>
public sealed class IntensitySeries
{
    public string Name = "";
    public Color Color;
    public bool Hatched;
    public double[] Counts = Array.Empty<double>();

    public double Total
    {
        get
        {
            double total = 0;
            foreach (double count in Counts) total += count;
            return total;
        }
    }
}

/// <summary>
/// Official Event Intensity / Context Switch Intensity graphs: the selected
/// interval is divided into slices and each slice is a stacked bar. Event
/// Intensity stacks User / Scheduling (context switches) / Notice / Service
/// counts (External and Section are kept as empty official legend entries);
/// Context Switch Intensity stacks the destination actor of each switch.
/// </summary>
public sealed class IntensityGraphPanel : Control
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
    private readonly Timer _tooltipTimer = new() { Interval = 300 };
    private readonly List<IntensitySeries> _series = new();
    private readonly List<LegendHit> _legendHits = new();

    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _sync;
    private double _ownStart;
    private double _ownEnd;
    private double _rangeStart;
    private double _rangeEnd;
    private int _slices = 50;
    private double _maxCount = 1;
    private Rectangle _plot;
    private int _hoverSlice = -1;
    private Point _hoverClient;

    public event EventHandler RangeChanged;

    public IntensityGraphPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Cursor = Cursors.Cross;
        _tooltipTimer.Tick += (_, _) => ShowTooltip();
    }

    public IntensityGraphMode Mode { get; set; } =
        IntensityGraphMode.Events;

    public bool SyncToView
    {
        get => _sync;
        set
        {
            if (_sync == value) return;
            _sync = value;
            if (_trace != null)
            {
                ComputeRange();
                Recompute();
            }
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public int Slices
    {
        get => _slices;
        set
        {
            int slices = Math.Max(5, Math.Min(200, value));
            if (_slices == slices) return;
            _slices = slices;
            Recompute();
            Invalidate();
        }
    }

    public double RangeStart => _rangeStart;
    public double RangeEnd => _rangeEnd;

    public IReadOnlyList<IntensitySeries> Series => _series;

    public double TotalCount
    {
        get
        {
            double total = 0;
            foreach (IntensitySeries series in _series)
                total += series.Total;
            return total;
        }
    }

    public void SetViewer(TraceViewerBox viewer)
    {
        if (ReferenceEquals(_viewer, viewer)) return;
        if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
        _viewer = viewer;
        if (_viewer != null) _viewer.ViewChanged += Viewer_ViewChanged;
        if (_trace != null)
        {
            ComputeRange();
            Recompute();
        }
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateTrace(DemoTrace trace, bool preserveState)
    {
        _trace = trace;
        _hoverSlice = -1;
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
        Recompute();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FitToFull()
    {
        if (_trace == null) return;
        _ownStart = _trace.Start;
        _ownEnd = _trace.End;
        if (_sync && _viewer != null)
        {
            _viewer.Fit();
            return;
        }
        ComputeRange();
        Recompute();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ZoomIn() => Zoom(0.5);

    public void ZoomOut() => Zoom(2.0);

    private void Zoom(double factor)
    {
        if (_trace == null) return;
        if (_sync && _viewer != null)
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
        Recompute();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private double MinSpan() =>
        Math.Max(1e-9, (_trace?.TickSeconds ?? 1e-6) * 10);

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        if (!_sync || _trace == null) return;
        _tooltip.Hide(this);
        ComputeRange();
        Recompute();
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
        if (_sync && _viewer != null)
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

    private void Recompute()
    {
        _series.Clear();
        if (_trace == null || _rangeEnd <= _rangeStart) return;

        if (Mode == IntensityGraphMode.ContextSwitches)
        {
            RecomputeContextSwitches();
        }
        else
        {
            RecomputeEvents();
        }

        _maxCount = 1;
        for (int i = 0; i < _slices; i++)
        {
            double total = 0;
            foreach (IntensitySeries series in _series)
            {
                if (i < series.Counts.Length) total += series.Counts[i];
            }
            if (total > _maxCount) _maxCount = total;
        }
    }

    private void RecomputeEvents()
    {
        IntensitySeries user = NewSeries("User Events",
            Color.FromArgb(0xFD, 0xD8, 0x35));
        IntensitySeries scheduling = NewSeries("Scheduling Events",
            Color.FromArgb(0x4A, 0x7E, 0xB8));
        IntensitySeries notice = NewSeries("Notice Events",
            Color.FromArgb(0x9D, 0xBC, 0xE0));
        IntensitySeries service = NewSeries("Service Events",
            Color.FromArgb(0xD9, 0xDD, 0xE2));
        IntensitySeries external = NewSeries("External Events",
            Color.White);
        IntensitySeries section = NewSeries("Section Events",
            Color.FromArgb(0x33, 0x33, 0x33));
        section.Hatched = true;

        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        foreach (TraceLogEntry entry in _trace.Log)
        {
            if (entry.Time < _rangeStart) continue;
            if (entry.Time > _rangeEnd) break;
            int index = SliceIndex(entry.Time, span);
            switch (entry.Kind)
            {
                case EventKind.UserEvent:
                    user.Counts[index]++;
                    break;
                case EventKind.Notice:
                    notice.Counts[index]++;
                    break;
                case EventKind.Call:
                case EventKind.Block:
                case EventKind.Return:
                case EventKind.Timeout:
                case EventKind.Delay:
                case EventKind.Error:
                    service.Counts[index]++;
                    break;
            }
        }
        foreach (ContextSwitchRow row in _trace.ContextSwitches)
        {
            if (row.Time < _rangeStart) continue;
            if (row.Time > _rangeEnd) break;
            scheduling.Counts[SliceIndex(row.Time, span)]++;
        }

        _series.Add(user);
        _series.Add(scheduling);
        _series.Add(notice);
        _series.Add(service);
        _series.Add(external);
        _series.Add(section);
    }

    private void RecomputeContextSwitches()
    {
        var byActor = new Dictionary<string, IntensitySeries>(
            StringComparer.Ordinal);
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        foreach (ContextSwitchRow row in _trace.ContextSwitches)
        {
            if (row.Time < _rangeStart) continue;
            if (row.Time > _rangeEnd) break;
            string name = row.ToActor?.Name ?? row.To;
            if (string.IsNullOrEmpty(name)) name = "(unknown)";
            if (!byActor.TryGetValue(name, out IntensitySeries series))
            {
                Color color = row.ToActor?.Color ?? Color.Gray;
                series = NewSeries(name, color);
                byActor[name] = series;
            }
            series.Counts[SliceIndex(row.Time, span)]++;
        }
        foreach (IntensitySeries series in byActor.Values
            .OrderByDescending(s => s.Total)
            .ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            _series.Add(series);
        }
    }

    private IntensitySeries NewSeries(string name, Color color) => new()
    {
        Name = name,
        Color = color,
        Counts = new double[_slices],
    };

    private int SliceIndex(double time, double span)
    {
        int index = (int)((time - _rangeStart) / span * _slices);
        if (index < 0) index = 0;
        if (index >= _slices) index = _slices - 1;
        return index;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint =
            System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _legendHits.Clear();

        if (_trace == null)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString("No trace loaded", _font, gray, 10, 10);
            return;
        }

        ComputeRange();
        const int left = 64;
        const int right = 190;
        const int top = 12;
        const int bottom = 28;
        _plot = new Rectangle(left, top,
            Math.Max(40, Width - left - right),
            Math.Max(40, Height - top - bottom));

        if (_series.Count == 0) Recompute();

        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var labelBrush = new SolidBrush(MutedColor);
        for (int i = 0; i <= 4; i++)
        {
            double value = _maxCount * i / 4.0;
            float y = (float)(_plot.Bottom - _plot.Height * i / 4.0);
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

        DrawBars(g);
        DrawTimeAxis(g, labelBrush);
        DrawLegend(g);
    }

    private void DrawBars(Graphics g)
    {
        float barWidth = _plot.Width / (float)Math.Max(1, _slices);
        for (int i = 0; i < _slices; i++)
        {
            double stack = 0;
            float x = _plot.Left + i * barWidth;
            foreach (IntensitySeries series in _series)
            {
                double count = i < series.Counts.Length
                    ? series.Counts[i] : 0;
                if (count <= 0) continue;
                float bottom = (float)(_plot.Bottom -
                    stack / _maxCount * _plot.Height);
                stack += count;
                float top = (float)(_plot.Bottom -
                    stack / _maxCount * _plot.Height);
                var rect = new RectangleF(x + 0.5f, top,
                    Math.Max(1f, barWidth - 1f), Math.Max(1f,
                        bottom - top));
                if (series.Hatched)
                {
                    using var hatch = new HatchBrush(
                        HatchStyle.ForwardDiagonal, Color.Black,
                        Color.White);
                    g.FillRectangle(hatch, rect);
                }
                else
                {
                    using var brush = new SolidBrush(series.Color);
                    g.FillRectangle(brush, rect);
                    if (series.Color.ToArgb() == Color.White.ToArgb())
                    {
                        using var border = new Pen(Color.Gray);
                        g.DrawRectangle(border, rect.X, rect.Y,
                            rect.Width, rect.Height);
                    }
                }
            }
        }
    }

    private void DrawTimeAxis(Graphics g, Brush labelBrush)
    {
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

    private void DrawLegend(Graphics g)
    {
        int x = _plot.Right + 12;
        int y = _plot.Top + 2;
        using var text = new SolidBrush(TextColor);
        foreach (IntensitySeries series in _series)
        {
            if (y + 15 > _plot.Bottom) break;
            var chip = new Rectangle(x, y + 2, 11, 11);
            if (series.Hatched)
            {
                using var hatch = new HatchBrush(
                    HatchStyle.ForwardDiagonal, Color.Black, Color.White);
                g.FillRectangle(hatch, chip);
            }
            else
            {
                using var brush = new SolidBrush(series.Color);
                g.FillRectangle(brush, chip);
            }
            using (var border = new Pen(Color.Gray))
                g.DrawRectangle(border, chip);
            g.DrawString(series.Name, _fontSmall, text, x + 16, y);
            _legendHits.Add(new LegendHit
            {
                Series = series,
                Rect = new Rectangle(x, y, 170, 15),
            });
            y += 16;
        }
        if (_series.Count == 0)
            g.DrawString("No events in this interval.", _fontSmall, text,
                x, y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int slice = -1;
        if (_plot.Contains(e.Location) && _slices > 0)
        {
            slice = (int)((e.X - _plot.Left) /
                (double)_plot.Width * _slices);
            if (slice < 0) slice = 0;
            if (slice >= _slices) slice = _slices - 1;
        }
        if (slice != _hoverSlice)
        {
            _hoverSlice = slice;
            _tooltipTimer.Stop();
            _tooltip.Hide(this);
            if (slice >= 0)
            {
                _hoverClient = e.Location;
                _tooltipTimer.Start();
            }
            Invalidate();
        }
        else if (slice >= 0)
        {
            _hoverClient = e.Location;
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverSlice = -1;
        _tooltipTimer.Stop();
        _tooltip.Hide(this);
        Invalidate();
    }

    private void ShowTooltip()
    {
        _tooltipTimer.Stop();
        if (_hoverSlice < 0 || _trace == null) return;
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        double start = _rangeStart + span * _hoverSlice / _slices;
        double end = _rangeStart + span * (_hoverSlice + 1) / _slices;
        var lines = new List<string>
        {
            TraceFormat.Clock(start) + " - " + TraceFormat.Clock(end),
        };
        double total = 0;
        foreach (IntensitySeries series in _series)
        {
            double count = _hoverSlice < series.Counts.Length
                ? series.Counts[_hoverSlice] : 0;
            if (count <= 0) continue;
            total += count;
            lines.Add(series.Name + ": " +
                count.ToString("N0", CultureInfo.InvariantCulture));
        }
        lines.Add("Total: " + total.ToString("N0",
            CultureInfo.InvariantCulture));
        _tooltip.Show(string.Join("\n", lines), this,
            _hoverClient.X + 15, _hoverClient.Y - 5);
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

    private sealed class LegendHit
    {
        public IntensitySeries Series;
        public Rectangle Rect;
    }
}
