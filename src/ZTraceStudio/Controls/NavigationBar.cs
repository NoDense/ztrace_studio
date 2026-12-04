using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Trace View navigation strip: a miniature of the whole trace (one line per
/// actor) with a draggable viewport rectangle. Clicking or dragging centers
/// the Trace View on the corresponding time while preserving the window.
/// Official Tracealyzer has a Navigation Bar; this geometry is an internal
/// approximation.
/// </summary>
public sealed class NavigationBar : Control
{
    private const int LeftPad = 6;
    private const int LaneTop = 16;
    private const int LaneBottomPad = 5;
    private static readonly Color MutedColor = Color.FromArgb(0x66, 0x66, 0x66);
    private static readonly Color ViewportFill =
        Color.FromArgb(48, 64, 128, 255);
    private static readonly Color ViewportBorder =
        Color.FromArgb(160, 64, 128, 255);

    private readonly TraceViewerBox _viewer;
    private readonly Font _fontTiny = new("Segoe UI", 7.5f);
    private DemoTrace _trace;
    private bool _dragging;

    public NavigationBar(TraceViewerBox viewer)
    {
        _viewer = viewer ?? throw new ArgumentNullException(nameof(viewer));
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        TabStop = false;
        Cursor = Cursors.Hand;
        _viewer.ViewChanged += Viewer_ViewChanged;
    }

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        Invalidate();
    }

    /// <summary>Centers the view on a fraction of the trace (0..1).</summary>
    public void CenterAtFraction(double fraction)
    {
        if (_trace == null || _trace.End <= _trace.Start) return;
        fraction = Math.Max(0, Math.Min(1, fraction));
        double time = _trace.Start +
                      fraction * (_trace.End - _trace.Start);
        double window = _viewer.WindowSeconds;
        _viewer.SetView(time - window / 2.0, time + window / 2.0);
    }

    private void Viewer_ViewChanged(object sender, EventArgs e)
    {
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.HighSpeed;
        g.Clear(Color.White);
        using var muted = new SolidBrush(MutedColor);
        if (_trace == null)
        {
            g.DrawString("No trace loaded.", _fontTiny, muted, 8f, 4f);
            return;
        }

        string startText = TraceFormat.Clock(_trace.Start);
        string endText = TraceFormat.Clock(_trace.End);
        g.DrawString(startText, _fontTiny, muted, LeftPad, 1f);
        SizeF endSize = g.MeasureString(endText, _fontTiny);
        g.DrawString(endText, _fontTiny, muted,
            Width - endSize.Width - LeftPad, 1f);

        int laneBottom = Math.Max(LaneTop + 4, Height - LaneBottomPad);
        int laneCount = Math.Max(1, _trace.Actors.Count);
        float laneHeight = (laneBottom - LaneTop) / (float)laneCount;

        for (int i = 0; i < _trace.Actors.Count; i++)
        {
            TraceActor actor = _trace.Actors[i];
            float y = LaneTop + laneHeight * i + laneHeight / 2f;
            using var pen = new Pen(
                actor.Visible
                    ? actor.Color
                    : Color.FromArgb(80, actor.Color),
                Math.Max(1f, Math.Min(2f, laneHeight)));
            foreach (TraceFragment fragment in actor.Fragments)
            {
                if (fragment.End < _trace.Start ||
                    fragment.Start > _trace.End)
                {
                    continue;
                }
                float x1 = MapX(Math.Max(fragment.Start, _trace.Start));
                float x2 = MapX(Math.Min(fragment.End, _trace.End));
                if (x2 <= x1) x2 = x1 + 1f;
                g.DrawLine(pen, x1, y, x2, y);
            }
        }

        var (viewStart, viewEnd) = _viewer.ViewRange;
        viewStart = Math.Max(_trace.Start, viewStart);
        viewEnd = Math.Min(_trace.End, viewEnd);
        if (viewEnd < viewStart) (viewStart, viewEnd) = (viewEnd, viewStart);
        float vx1 = MapX(viewStart);
        float vx2 = MapX(viewEnd);
        if (vx2 < vx1 + 2f) vx2 = vx1 + 2f;
        float vy = LaneTop - 2f;
        float vh = Math.Max(4f, Height - vy - 3f);
        using (var fill = new SolidBrush(ViewportFill))
        {
            g.FillRectangle(fill, vx1, vy, vx2 - vx1, vh);
        }
        using (var border = new Pen(ViewportBorder, 1f))
        {
            g.DrawRectangle(border, vx1, vy, vx2 - vx1, vh);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        Capture = true;
        CenterAtX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) CenterAtX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = false;
        Capture = false;
    }

    private void CenterAtX(int x)
    {
        double fraction = (x - LeftPad) /
                          (double)Math.Max(1, Width - 2 * LeftPad);
        CenterAtFraction(fraction);
    }

    private float MapX(double time)
    {
        double span = Math.Max(1e-12, _trace.End - _trace.Start);
        double fraction = (time - _trace.Start) / span;
        return (float)(LeftPad +
            fraction * Math.Max(1, Width - 2 * LeftPad));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _viewer.ViewChanged -= Viewer_ViewChanged;
            _fontTiny.Dispose();
        }
        base.Dispose(disposing);
    }
}
