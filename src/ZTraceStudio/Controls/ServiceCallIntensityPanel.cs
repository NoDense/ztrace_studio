using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

public enum ServiceCallMetric
{
    Intensity,
    BlockTime,
}

/// <summary>
/// Service Call Intensity: number of kernel service events (Call/Block/
/// Return/Timeout/Error) per time slice. The official view uses a density
/// painting per object/actor; this internal view is a simple histogram of
/// the service events already present in the Event Log stream (recorded
/// approximation).
/// </summary>
public sealed class ServiceCallIntensityPanel : Control
{
    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _sync;
    private double _ownStart;
    private double _ownEnd;
    private double _rangeStart;
    private double _rangeEnd;
    private int _slices = 50;
    private ServiceCallMetric _metric = ServiceCallMetric.Intensity;
    private double[] _counts = Array.Empty<double>();
    private double _maxCount = 1;

    public event EventHandler RangeChanged;

    public ServiceCallIntensityPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Cursor = Cursors.Cross;
    }

    public ServiceCallMetric Metric
    {
        get => _metric;
        set
        {
            if (_metric == value) return;
            _metric = value;
            Recompute();
            Invalidate();
        }
    }

    public bool SyncToView
    {
        get => _sync;
        set
        {
            if (_sync == value) return;
            _sync = value;
            if (_trace != null) ComputeRange();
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

    public int TotalCalls
    {
        get
        {
            int total = 0;
            if (_metric != ServiceCallMetric.Intensity) return total;
            foreach (double count in _counts) total += (int)count;
            return total;
        }
    }

    public double TotalSeconds
    {
        get
        {
            double total = 0;
            if (_metric != ServiceCallMetric.BlockTime) return total;
            foreach (double count in _counts) total += count;
            return total;
        }
    }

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
        if (trace != null && !preserveState)
        {
            _ownStart = trace.Start;
            _ownEnd = trace.End;
        }
        else if (trace != null)
        {
            _ownEnd = trace.End;
            if (_ownStart < trace.Start) _ownStart = trace.Start;
            if (_ownEnd <= _ownStart)
            {
                _ownStart = trace.Start;
                _ownEnd = trace.End;
            }
        }
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FitToFull()
    {
        if (_trace == null) return;
        // Fit intentionally leaves Sync so the full trace stays visible.
        _sync = false;
        _ownStart = _trace.Start;
        _ownEnd = _trace.End;
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        if (!_sync || _trace == null) return;
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ComputeRange()
    {
        if (_trace == null)
        {
            _rangeStart = _rangeEnd = 0;
            _counts = Array.Empty<double>();
            _maxCount = 1;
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
        _rangeEnd = Math.Min(_trace.End, Math.Max(_rangeStart,
            _rangeEnd));
        Recompute();
    }

    private static bool IsServiceCall(TraceLogEntry entry)
    {
        switch (entry.Kind)
        {
            case EventKind.Call:
            case EventKind.Block:
            case EventKind.Return:
            case EventKind.Timeout:
            case EventKind.Error:
                return true;
            default:
                return false;
        }
    }

    private void Recompute()
    {
        if (_trace == null || _rangeEnd <= _rangeStart)
        {
            _counts = Array.Empty<double>();
            _maxCount = 1;
            return;
        }
        _counts = new double[_slices];
        double span = _rangeEnd - _rangeStart;
        if (_metric == ServiceCallMetric.Intensity)
        {
            foreach (TraceLogEntry entry in _trace.Log)
            {
                if (entry.Time < _rangeStart || entry.Time > _rangeEnd)
                    continue;
                if (!IsServiceCall(entry)) continue;
                int index = (int)((entry.Time - _rangeStart) / span *
                                  _slices);
                if (index < 0) index = 0;
                if (index >= _slices) index = _slices - 1;
                _counts[index]++;
            }
        }
        else
        {
            foreach (TraceActor actor in _trace.Actors)
            {
                foreach (TraceInstance instance in
                             TraceInstanceQueries.ForActor(actor))
                {
                    if (instance.Start < _rangeStart ||
                        instance.Start > _rangeEnd)
                    {
                        continue;
                    }
                    double blocked = Math.Max(0.0,
                        instance.Response - instance.Execution);
                    if (blocked <= 0) continue;
                    int index = (int)((instance.Start - _rangeStart) /
                                      span * _slices);
                    if (index < 0) index = 0;
                    if (index >= _slices) index = _slices - 1;
                    _counts[index] += blocked;
                }
            }
        }
        _maxCount = 1;
        foreach (double count in _counts)
        {
            if (count > _maxCount) _maxCount = count;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.White);
        if (_trace == null)
        {
            using var empty = new SolidBrush(Color.Gray);
            g.DrawString("No trace loaded", Font, empty, 20, 20);
            return;
        }
        if (_counts.Length == 0)
        {
            using var empty = new SolidBrush(Color.Gray);
            g.DrawString(_metric == ServiceCallMetric.Intensity
                ? "No service calls in the visible range"
                : "No blocked instances in the visible range", Font,
                empty, 20, 20);
            return;
        }

        int left = 56;
        int right = Math.Max(left + 10, ClientSize.Width - 24);
        int top = 24;
        int bottom = Math.Max(top + 10, ClientSize.Height - 42);
        using var axis = new Pen(Color.FromArgb(0xB8, 0xC0, 0xC8));
        using var grid = new Pen(Color.FromArgb(0xE8, 0xEC, 0xF0));
        using var ink = new SolidBrush(Color.FromArgb(0x33, 0x33, 0x33));
        using var fill = new SolidBrush(Color.FromArgb(0x4A, 0x7E, 0xB8));
        using var font = new Font("Segoe UI", 8f);

        bool blockTime = _metric == ServiceCallMetric.BlockTime;
        for (int i = 0; i <= 4; i++)
        {
            double value = _maxCount * i / 4.0;
            float y = (float)(bottom - (bottom - top) * i / 4.0);
            g.DrawLine(grid, left, y, right, y);
            string label = blockTime
                ? Math.Round(value * 1e6).ToString("N0")
                : ((int)Math.Round(value)).ToString();
            SizeF size = g.MeasureString(label, font);
            g.DrawString(label, font, ink, left - size.Width - 6,
                y - size.Height / 2);
        }
        g.DrawLine(axis, left, top, left, bottom);
        g.DrawLine(axis, left, bottom, right, bottom);

        double barWidth = (right - left) / (double)_counts.Length;
        for (int i = 0; i < _counts.Length; i++)
        {
            if (_counts[i] <= 0) continue;
            float x = (float)(left + i * barWidth);
            float height = (float)((bottom - top) *
                (_counts[i] / (double)_maxCount));
            g.FillRectangle(fill, x + 1, bottom - height,
                Math.Max(1f, (float)barWidth - 2), height);
        }

        int labels = Math.Min(6, Math.Max(2,
            (right - left) / 120));
        for (int i = 0; i <= labels; i++)
        {
            double time = _rangeStart +
                (_rangeEnd - _rangeStart) * i / labels;
            string label = TraceFormat.Clock(time);
            SizeF size = g.MeasureString(label, font);
            float x = (float)(left + (right - left) *
                i / (double)labels);
            float drawX = Math.Max(left, Math.Min(right - size.Width,
                x - size.Width / 2));
            g.DrawString(label, font, ink, drawX, bottom + 4);
        }

        string title = blockTime
            ? "Blocked time per slice (µs, " + _slices + " slices, " +
              TraceFormat.Duration(TotalSeconds) + " total)"
            : "Service calls per slice (" + _slices + " slices, " +
              TotalCalls + " calls)";
        g.DrawString(title, Font, ink, left, 2);
    }
}
