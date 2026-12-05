using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Object Utilization: activity of the selected kernel object over time,
/// derived from its object-history event count per slice. The official view
/// charts object state/utilization; this internal view is an activity
/// approximation built from the events the projector already records.
/// </summary>
public sealed class ObjectUtilizationPanel : Control
{
    private DemoTrace _trace;
    private TraceObject _object;
    private int _slices = 50;
    private double[] _counts = Array.Empty<double>();
    private double _maxCount = 1;

    public ObjectUtilizationPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
    }

    public TraceObject SelectedObject => _object;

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

    public int EventCount
    {
        get
        {
            int total = 0;
            foreach (double count in _counts) total += (int)count;
            return total;
        }
    }

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        if (_trace != null && _object != null &&
            !_trace.Objects.Contains(_object))
        {
            _object = null;
        }
        Recompute();
        Invalidate();
    }

    public void SetObject(TraceObject obj)
    {
        _object = obj;
        Recompute();
        Invalidate();
    }

    public void RefreshTimeFormat() => Invalidate();

    private void Recompute()
    {
        if (_trace == null || _object == null ||
            _trace.End <= _trace.Start)
        {
            _counts = Array.Empty<double>();
            _maxCount = 1;
            return;
        }
        _counts = new double[_slices];
        double span = _trace.End - _trace.Start;
        foreach (TraceObjectEvent entry in _object.History)
        {
            if (entry.Time < _trace.Start || entry.Time > _trace.End)
                continue;
            int index = (int)((entry.Time - _trace.Start) / span *
                              _slices);
            if (index < 0) index = 0;
            if (index >= _slices) index = _slices - 1;
            _counts[index]++;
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
        if (_trace == null || _object == null || _counts.Length == 0)
        {
            using var empty = new SolidBrush(Color.Gray);
            g.DrawString(_object == null
                ? "Select an object with recorded history"
                : "No object activity in this trace", Font, empty,
                20, 20);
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

        for (int i = 0; i <= 4; i++)
        {
            double value = _maxCount * i / 4.0;
            float y = (float)(bottom - (bottom - top) * i / 4.0);
            g.DrawLine(grid, left, y, right, y);
            string label = ((int)Math.Round(value)).ToString();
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
                (_counts[i] / _maxCount));
            g.FillRectangle(fill, x + 1, bottom - height,
                Math.Max(1f, (float)barWidth - 2), height);
        }

        int labels = Math.Min(6, Math.Max(2,
            (right - left) / 120));
        for (int i = 0; i <= labels; i++)
        {
            double time = _trace.Start +
                (_trace.End - _trace.Start) * i / labels;
            string label = TraceFormat.Clock(time);
            SizeF size = g.MeasureString(label, font);
            float x = (float)(left + (right - left) *
                i / (double)labels);
            float drawX = Math.Max(left, Math.Min(right - size.Width,
                x - size.Width / 2));
            g.DrawString(label, font, ink, drawX, bottom + 4);
        }

        g.DrawString("Object activity per slice · " + _object.Type +
            ": " + _object.Name + " (" + _object.History.Count +
            " events, " + _slices + " slices)", Font, ink, left, 2);
    }
}
