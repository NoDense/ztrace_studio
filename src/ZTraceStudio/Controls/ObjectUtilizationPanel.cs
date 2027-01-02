using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Object Utilization: state of the selected kernel object over time.
/// Objects that report StateAfter values (semaphores, memory slabs) use the
/// official step chart; other objects fall back to the documented
/// object-history activity histogram.
/// </summary>
public sealed class ObjectUtilizationPanel : Control
{
    private static readonly Color StateColor =
        Color.FromArgb(0xC6, 0x28, 0x28);
    private static readonly Color[] StatePalette =
    {
        Color.FromArgb(0xC6, 0x28, 0x28),
        Color.FromArgb(0x1E, 0x88, 0xE5),
        Color.FromArgb(0x2E, 0x7D, 0x32),
        Color.FromArgb(0xFB, 0x8C, 0x00),
        Color.FromArgb(0x8E, 0x24, 0xAA),
        Color.FromArgb(0x00, 0x89, 0x7B),
    };

    private readonly ToolTip _tooltip = new()
    {
        InitialDelay = 0,
        ReshowDelay = 0,
        AutoPopDelay = 6000,
    };
    private readonly Timer _tooltipTimer = new() { Interval = 400 };
    private readonly List<StateHit> _hits = new();
    private readonly List<StateLegendHit> _legendHits = new();
    private readonly HashSet<string> _hiddenStateObjects =
        new(StringComparer.Ordinal);
    private readonly Dictionary<TraceObject, Color> _stateColors = new();

    private DemoTrace _trace;
    private TraceObject _object;
    private bool _allStateObjects;
    private int _slices = 50;
    private double[] _counts = Array.Empty<double>();
    private double _maxCount = 1;
    private StateHit _hover;
    private Point _hoverClient;

    public event EventHandler<double> TimeRequested;

    public ObjectUtilizationPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Cursor = Cursors.Cross;
        _tooltipTimer.Tick += (_, _) => ShowTooltip();
    }

    public TraceObject SelectedObject => _object;

    /// <summary>
    /// Draws every object with StateAfter samples simultaneously with a
    /// right-side legend, instead of only the selected object.
    /// </summary>
    public bool AllStateObjects
    {
        get => _allStateObjects;
        set
        {
            if (_allStateObjects == value) return;
            _allStateObjects = value;
            ResetHover();
            Invalidate();
        }
    }

    /// <summary>True when the selected object has StateAfter samples.</summary>
    public bool IsStateMode =>
        _allStateObjects
            ? AllStateObjectList().Any()
            : _object != null && _object.States.Count > 0;

    public int StateCount => _object?.States.Count ?? 0;

    public int VisibleStateObjectCount =>
        VisibleStateObjects.Count();

    public bool IsStateObjectVisible(TraceObject obj) =>
        obj != null && !_hiddenStateObjects.Contains(obj.Key);

    public void ToggleStateObject(TraceObject obj)
    {
        if (obj == null) return;
        string key = obj.Key;
        if (!_hiddenStateObjects.Remove(key))
            _hiddenStateObjects.Add(key);
        ResetHover();
        Invalidate();
    }

    public IEnumerable<TraceObject> VisibleStateObjects =>
        _allStateObjects
            ? AllStateObjectList().Where(obj =>
                !_hiddenStateObjects.Contains(obj.Key))
            : _object != null && _object.States.Count > 0
                ? new[] { _object }
                : Enumerable.Empty<TraceObject>();

    /// <summary>State changes drawn by the last paint (state mode).</summary>
    public int VisibleStateCount => _hits.Count;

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
        _stateColors.Clear();
        if (_trace != null && _object != null &&
            !_trace.Objects.Contains(_object))
        {
            _object = null;
        }
        ResetHover();
        Recompute();
        Invalidate();
    }

    public void SetObject(TraceObject obj)
    {
        _object = obj;
        ResetHover();
        Recompute();
        Invalidate();
    }

    private void ResetHover()
    {
        _hover = null;
        _hits.Clear();
        _tooltipTimer.Stop();
        _tooltip.Hide(this);
    }

    public void RefreshTimeFormat() => Invalidate();

    private List<TraceObject> AllStateObjectList()
    {
        if (_trace == null) return new List<TraceObject>();
        return _trace.Objects.Where(obj => obj.States.Count > 0)
            .ToList();
    }

    private Color StateColorFor(TraceObject obj)
    {
        if (obj == null) return StateColor;
        if (_stateColors.TryGetValue(obj, out Color color)) return color;
        int index = 0;
        if (_trace != null)
        {
            index = _trace.Objects.IndexOf(obj);
        }
        color = StatePalette[Math.Max(0, index) %
            StatePalette.Length];
        _stateColors[obj] = color;
        return color;
    }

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
        _hits.Clear();
        _legendHits.Clear();
        if (_trace == null || _object == null)
        {
            using var empty = new SolidBrush(Color.Gray);
            g.DrawString("Select an object with recorded history",
                Font, empty, 20, 20);
            return;
        }

        int left = 56;
        int right = Math.Max(left + 10, ClientSize.Width -
            (_allStateObjects ? 188 : 24));
        int top = 24;
        int bottom = Math.Max(top + 10, ClientSize.Height - 42);
        using var axis = new Pen(Color.FromArgb(0xB8, 0xC0, 0xC8));
        using var grid = new Pen(Color.FromArgb(0xE8, 0xEC, 0xF0));
        using var ink = new SolidBrush(Color.FromArgb(0x33, 0x33, 0x33));
        using var font = new Font("Segoe UI", 8f);

        if (IsStateMode)
        {
            DrawStateChart(g, left, right, top, bottom, axis, grid,
                ink, font);
            return;
        }

        if (_counts.Length == 0)
        {
            using var empty = new SolidBrush(Color.Gray);
            g.DrawString("No object activity in this trace", Font,
                empty, 20, 20);
            return;
        }

        using var fill = new SolidBrush(Color.FromArgb(0x4A, 0x7E, 0xB8));
        for (int i = 0; i <= 4; i++)
        {
            double value = _maxCount * i / 4.0;
            float y = (float)(bottom - (bottom - top) * i / 4.0);
            g.DrawLine(grid, left, y, right, y);
            string label = ((int)Math.Round(value)).ToString(
                System.Globalization.CultureInfo.InvariantCulture);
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

        DrawTimeLabels(g, left, right, bottom, ink, font);
        g.DrawString("Object activity per slice · " + _object.Type +
            ": " + _object.Name + " (" + _object.History.Count +
            " events, " + _slices + " slices)", Font, ink, left, 2);
    }

    /// <summary>
    /// Official Object Utilization chart: StateAfter values are drawn as a
    /// step curve with change markers (state at the trace start is assumed
    /// to be the first recorded value).
    /// </summary>
    private void DrawStateChart(Graphics g, int left, int right, int top,
        int bottom, Pen axis, Pen grid, Brush ink, Font font)
    {
        var objects = VisibleStateObjects.ToList();
        if (objects.Count == 0)
        {
            using var empty = new SolidBrush(Color.Gray);
            g.DrawString("No state objects selected", Font, empty,
                left, top);
            DrawStateLegend(g, right + 12, top, bottom, font);
            return;
        }
        int maxValue = 0;
        foreach (TraceObject obj in objects)
        {
            foreach (TraceObjectStateChange state in obj.States)
            {
                if (state.Value > maxValue) maxValue = state.Value;
            }
        }
        int rawStep = Math.Max(1,
            (int)Math.Ceiling((maxValue + 1) / 5.0));
        int step = NiceStep(rawStep);
        int yMax = Math.Max(step, (maxValue + step) / step * step);
        int ticks = Math.Min(8, yMax / step);
        for (int i = 0; i <= ticks; i++)
        {
            int value = i * step;
            float y = (float)(bottom -
                (bottom - top) * (value / (double)yMax));
            g.DrawLine(grid, left, y, right, y);
            string label = value.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            SizeF size = g.MeasureString(label, font);
            g.DrawString(label, font, ink, left - size.Width - 6,
                y - size.Height / 2);
        }
        g.DrawLine(axis, left, top, left, bottom);
        g.DrawLine(axis, left, bottom, right, bottom);

        double timeSpan = Math.Max(1e-12, _trace.End - _trace.Start);
        Func<double, float> xAt = time => (float)(left +
            (time - _trace.Start) / timeSpan * (right - left));
        Func<int, float> yAt = value => (float)(bottom -
            (bottom - top) * (value / (double)yMax));
        foreach (TraceObject obj in objects)
        {
            if (obj.States.Count == 0) continue;
            Color color = StateColorFor(obj);
            using var pen = new Pen(color, 1.4f);
            using var brush = new SolidBrush(color);
            List<TraceObjectStateChange> states = obj.States;
            float previousX = xAt(states[0].Time);
            float previousY = yAt(states[0].Value);
            g.DrawLine(pen, xAt(_trace.Start), previousY, previousX,
                previousY);
            foreach (TraceObjectStateChange state in states)
            {
                float x = xAt(state.Time);
                float y = yAt(state.Value);
                if (x > previousX + 0.01f)
                    g.DrawLine(pen, previousX, previousY, x, previousY);
                if (Math.Abs(y - previousY) > 0.01f)
                    g.DrawLine(pen, x, previousY, x, y);
                bool hovered = ReferenceEquals(state, _hover?.State);
                var rect = hovered
                    ? new RectangleF(x - 3, y - 3, 6, 6)
                    : new RectangleF(x - 1.5f, y - 1.5f, 3, 3);
                g.FillRectangle(brush, rect);
                if (hovered)
                    g.DrawRectangle(Pens.Black, (int)x - 3, (int)y - 3,
                        6, 6);
                _hits.Add(new StateHit
                {
                    State = state,
                    Object = obj,
                    Rect = new RectangleF(x - 4, y - 4, 8, 8),
                });
                previousX = x;
                previousY = y;
            }
            g.DrawLine(pen, previousX, previousY, xAt(_trace.End),
                previousY);
        }

        DrawTimeLabels(g, left, right, bottom, ink, font);
        if (_allStateObjects)
        {
            DrawStateLegend(g, right + 12, top, bottom, font);
            g.DrawString("Object states · " + objects.Count +
                " objects", Font, ink, left, 2);
        }
        else
        {
            TraceObject obj = objects[0];
            g.DrawString("Object state · " + obj.Type + ": " +
                obj.Name + " (" + obj.States.Count + " changes)",
                Font, ink, left, 2);
        }
    }

    private void DrawStateLegend(Graphics g, int left, int top,
        int bottom, Font font)
    {
        if (!_allStateObjects) return;
        using var ink = new SolidBrush(Color.FromArgb(0x33, 0x33, 0x33));
        int y = top;
        foreach (TraceObject obj in AllStateObjectList())
        {
            if (y + 16 > bottom) break;
            bool visible = !_hiddenStateObjects.Contains(obj.Key);
            var box = new Rectangle(left, y + 3, 10, 10);
            g.DrawRectangle(Pens.Gray, box);
            if (visible)
            {
                using var check = new Pen(ink, 1.4f);
                g.DrawLine(check, box.Left + 2, box.Top + 5,
                    box.Left + 4, box.Top + 7);
                g.DrawLine(check, box.Left + 4, box.Top + 7,
                    box.Left + 8, box.Top + 2);
            }
            using (var chip = new SolidBrush(StateColorFor(obj)))
            {
                g.FillRectangle(chip, left + 14, y + 4, 12, 8);
            }
            string name = string.IsNullOrEmpty(obj.Name)
                ? obj.Type + " 0x" + obj.Handle.ToString("X")
                : obj.Type + ": " + obj.Name;
            var textRect = new RectangleF(left + 30, y, 140, 16);
            using var format = new StringFormat
            {
                Trimming = StringTrimming.EllipsisCharacter,
                FormatFlags = StringFormatFlags.NoWrap,
            };
            g.DrawString(name, font, ink, textRect, format);
            _legendHits.Add(new StateLegendHit
            {
                Object = obj,
                Rect = new Rectangle(left, y, 168, 16),
            });
            y += 18;
        }
    }

    private void DrawTimeLabels(Graphics g, int left, int right,
        int bottom, Brush ink, Font font)
    {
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
    }

    private static int NiceStep(int raw)
    {
        if (raw <= 1) return 1;
        int exponent = 1;
        while (exponent * 10 < raw) exponent *= 10;
        int fraction = (raw + exponent - 1) / exponent;
        int nice = fraction <= 1 ? 1
            : fraction <= 2 ? 2
            : fraction <= 5 ? 5 : 10;
        return nice * exponent;
    }

    private StateHit HitTest(Point location)
    {
        StateHit best = null;
        double bestDistance = 7 * 7;
        foreach (StateHit hit in _hits)
        {
            double dx = hit.Rect.X + hit.Rect.Width / 2.0 - location.X;
            double dy = hit.Rect.Y + hit.Rect.Height / 2.0 - location.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = hit;
            }
        }
        return best;
    }

    private StateLegendHit HitTestLegend(Point location)
    {
        foreach (StateLegendHit hit in _legendHits)
        {
            if (hit.Rect.Contains(location)) return hit;
        }
        return null;
    }

    public TraceObjectStateChange HitTestState(Point location) =>
        HitTest(location)?.State;

    public void ActivateStateAt(Point location)
    {
        StateHit hit = HitTest(location);
        if (hit == null) return;
        TimeRequested?.Invoke(this, hit.State.Time);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsStateMode) return;
        if (HitTestLegend(e.Location) != null)
        {
            Cursor = Cursors.Hand;
            if (_hover != null)
            {
                _hover = null;
                _tooltipTimer.Stop();
                _tooltip.Hide(this);
                Invalidate();
            }
            return;
        }
        Cursor = Cursors.Cross;
        StateHit hover = HitTest(e.Location);
        if (ReferenceEquals(hover, _hover)) return;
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

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == null) return;
        _hover = null;
        _tooltipTimer.Stop();
        _tooltip.Hide(this);
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !IsStateMode) return;
        StateLegendHit legend = HitTestLegend(e.Location);
        if (legend != null)
        {
            string key = legend.Object.Key;
            if (!_hiddenStateObjects.Remove(key))
                _hiddenStateObjects.Add(key);
            ResetHover();
            Invalidate();
            return;
        }
        ActivateStateAt(e.Location);
    }

    private void ShowTooltip()
    {
        _tooltipTimer.Stop();
        if (_hover == null) return;
        TraceObjectStateChange state = _hover.State;
        string objectName = _hover.Object == null
            ? (_object == null ? "" : _object.Type + ": " + _object.Name)
            : _hover.Object.Type + ": " + _hover.Object.Name;
        _tooltip.Show((string.IsNullOrEmpty(objectName)
                ? "" : objectName + "\n") +
            "State: " + state.Value + "\nTime: " +
            TraceFormat.Clock(state.Time) +
            (string.IsNullOrEmpty(state.Text)
                ? "" : "\n" + state.Text),
            this, _hoverClient.X + 15, _hoverClient.Y - 5);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tooltipTimer.Stop();
            _tooltipTimer.Dispose();
            _tooltip.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class StateHit
    {
        public TraceObjectStateChange State;
        public TraceObject Object;
        public RectangleF Rect;
    }

    private sealed class StateLegendHit
    {
        public TraceObject Object;
        public Rectangle Rect;
    }
}
