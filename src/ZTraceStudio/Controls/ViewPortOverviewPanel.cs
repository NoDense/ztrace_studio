using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>One distinct view port range shown in the overview.</summary>
public sealed class ViewPortInfo
{
    public string Name = "";
    public double Start;
    public double End;
    public Color Color;
}

/// <summary>
/// Official View Port Overview: a timeline of the trace with one rectangle
/// per distinct view port range. Views sharing a range are merged into one
/// entry (the provider appends "+N"). The legend lists the ranges/colors.
/// </summary>
public sealed class ViewPortOverviewPanel : Control
{
    private static readonly Color AxisColor = Color.FromArgb(0x88, 0x88, 0x88);
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);
    private static readonly Color TextColor = Color.FromArgb(0x33, 0x33, 0x33);

    private readonly Font _font = new("Segoe UI", 8.5f);
    private readonly Font _fontSmall = new("Segoe UI", 8f);
    private readonly List<ViewPortInfo> _ports = new();
    private DemoTrace _trace;

    public ViewPortOverviewPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
    }

    public IReadOnlyList<ViewPortInfo> Ports => _ports;

    public void SetContent(DemoTrace trace, IReadOnlyList<ViewPortInfo> ports)
    {
        _trace = trace;
        _ports.Clear();
        if (ports != null) _ports.AddRange(ports);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.Clear(Color.White);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint =
            System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        if (_trace == null)
        {
            using var gray = new SolidBrush(MutedColor);
            g.DrawString("No trace loaded", _font, gray, 12, 12);
            return;
        }

        int left = 20;
        int right = Math.Max(left + 20, Width - 190);
        int timelineY = 28;
        using var axis = new Pen(AxisColor);
        using var text = new SolidBrush(TextColor);
        using var muted = new SolidBrush(MutedColor);

        g.DrawLine(axis, left, timelineY, right, timelineY);
        g.DrawLine(axis, left, timelineY - 4, left,
            timelineY + 4);
        g.DrawLine(axis, right, timelineY - 4, right,
            timelineY + 4);
        string startLabel = TraceFormat.Clock(_trace.Start);
        string endLabel = TraceFormat.Clock(_trace.End);
        SizeF startSize = g.MeasureString(startLabel, _fontSmall);
        SizeF endSize = g.MeasureString(endLabel, _fontSmall);
        if (startSize.Width + endSize.Width + 12 <= right - left)
        {
            g.DrawString(startLabel, _fontSmall, muted, left,
                timelineY + 5);
            g.DrawString(endLabel, _fontSmall, muted,
                right - endSize.Width, timelineY + 5);
        }
        else
        {
            // Narrow window: keep the end time readable and omit the
            // overlapping start label.
            g.DrawString(endLabel, _fontSmall, muted,
                right - endSize.Width, timelineY + 5);
        }

        double span = Math.Max(1e-12, _trace.End - _trace.Start);
        int y = timelineY + 26;
        int legendX = right + 14;
        int legendY = 20;
        foreach (ViewPortInfo port in _ports)
        {
            if (y + 18 > Height - 8) break;
            double start = Math.Max(_trace.Start, port.Start);
            double end = Math.Min(_trace.End, port.End);
            if (end < start) continue;
            float x0 = (float)(left +
                (start - _trace.Start) / span * (right - left));
            float x1 = (float)(left +
                (end - _trace.Start) / span * (right - left));
            if (x1 - x0 < 2) x1 = x0 + 2;
            var rect = new RectangleF(x0, y, x1 - x0, 16);
            using (var fill = new SolidBrush(Color.FromArgb(
                140, port.Color)))
            {
                g.FillRectangle(fill, rect);
            }
            using (var border = new Pen(port.Color))
                g.DrawRectangle(border, rect.X, rect.Y,
                    rect.Width, rect.Height);
            using (var chip = new SolidBrush(port.Color))
            {
                g.FillRectangle(chip, legendX, legendY + 2, 11, 11);
            }
            using (var border = new Pen(Color.Gray))
            {
                g.DrawRectangle(border, legendX, legendY + 2,
                    11, 11);
            }
            g.DrawString(port.Name, _fontSmall, text,
                legendX + 17, legendY);
            legendY += 17;
            y += 24;
        }

        if (_ports.Count == 0)
        {
            g.DrawString("No view ports", _fontSmall, muted,
                legendX, legendY);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _fontSmall.Dispose();
        }
        base.Dispose(disposing);
    }
}
