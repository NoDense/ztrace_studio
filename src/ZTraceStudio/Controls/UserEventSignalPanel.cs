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
/// Official 4.12 User Event Signal Plot (advanced): each configured signal
/// is a regular-expression channel over user event strings. Curves use the
/// official steps line mode; user events that match no signal are shown in
/// the bottom "No Value" row. The right-side legend also acts as the
/// channel filter because the internal build has no per-view Filter pages.
/// </summary>
public sealed class UserEventSignalPanel : Control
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
    private readonly Timer _tooltipTimer = new() { Interval = 350 };
    private readonly HashSet<UserEventSignal> _hidden = new();
    private readonly Dictionary<string, UserEventSignal> _channelSignals =
        new(StringComparer.Ordinal);
    private readonly List<DrawnSample> _drawn = new();
    private readonly List<LegendHit> _legendHits = new();

    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private UserEventSignalStore _store;
    private UserEventSignalAnalysis _analysis = new();
    private bool _syncToView = true;
    private bool _basicMode;
    private double _ownStart;
    private double _ownEnd;
    private double _rangeStart;
    private double _rangeEnd;
    private double _yMin;
    private double _yMax = 1;
    private double _yStep = 1;
    private Rectangle _plot;
    private long _selectedSourceId;
    private UserEventSignalSample _hover;
    private Point _hoverClient;

    public event EventHandler<TraceLogEntry> EventRequested;
    public event EventHandler RangeChanged;

    public UserEventSignalPanel()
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

    public UserEventSignalAnalysis Analysis => _analysis;
    public int SampleCount => _analysis.Samples.Count;
    public int NoValueEventCount => _analysis.NoValue.Count;
    public int SignalCount => _basicMode
        ? _channelSignals.Count
        : _store?.Signals.Count ?? 0;

    /// <summary>
    /// Official basic channel mode: one curve per user-event channel using
    /// its first numeric argument, instead of regex-configured signals.
    /// </summary>
    public bool BasicMode
    {
        get => _basicMode;
        set
        {
            if (_basicMode == value) return;
            _basicMode = value;
            _hidden.Clear();
            ResetHover();
            Reanalyze();
            ComputeRange();
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public IEnumerable<UserEventSignal> ChannelSignals =>
        _channelSignals.Values;

    private IEnumerable<UserEventSignal> AllSignals
    {
        get
        {
            if (_basicMode)
            {
                foreach (UserEventSignal signal in _channelSignals.Values)
                {
                    if (Filter != null &&
                        !Filter.IsChannelVisible(signal.Name))
                    {
                        continue;
                    }
                    yield return signal;
                }
                yield break;
            }
            if (_store == null) yield break;
            foreach (UserEventSignal signal in _store.Signals)
                yield return signal;
        }
    }

    private void ResetHover()
    {
        _hover = null;
        _tooltip.Hide(this);
    }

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

    public void SetStore(UserEventSignalStore store)
    {
        if (ReferenceEquals(_store, store)) return;
        if (_store != null) _store.Changed -= Store_Changed;
        _store = store;
        if (_store != null) _store.Changed += Store_Changed;
        _hidden.Clear();
        Reanalyze();
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    public UserEventSignalStore Store => _store;

    /// <summary>Shared Filter view state (user-event channels).</summary>
    public TraceFilter Filter { get; set; }

    public void RefreshFilter()
    {
        Reanalyze();
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IncludeEntry(TraceLogEntry entry) =>
        Filter == null || Filter.IsChannelVisible(entry.Channel);

    public void UpdateTrace(DemoTrace trace, bool preserveState)
    {
        _trace = trace;
        if (!preserveState || trace == null)
        {
            _channelSignals.Clear();
            if (_basicMode) _hidden.Clear();
        }
        _hover = null;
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
        Reanalyze();
        ComputeRange();
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Keeps the curve highlight in sync with the Trace View.</summary>
    public void HighlightEvent(long sourceId)
    {
        if (_selectedSourceId == sourceId) return;
        _selectedSourceId = sourceId;
        Invalidate();
    }

    public void FitToFull()
    {
        if (_trace == null) return;
        _ownStart = _trace.Start;
        _ownEnd = _trace.End;
        if (_syncToView && _viewer != null)
        {
            _viewer.Fit();
        }
        else
        {
            ComputeRange();
            Invalidate();
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void ZoomIn() => Zoom(0.5);

    public void ZoomOut() => Zoom(2.0);

    public bool IsSignalVisible(UserEventSignal signal) =>
        signal != null && !_hidden.Contains(signal);

    public void ToggleSignal(UserEventSignal signal)
    {
        if (signal == null) return;
        if (!_hidden.Remove(signal)) _hidden.Add(signal);
        _tooltip.Hide(this);
        Invalidate();
    }

    public UserEventSignalSample HitTestSample(Point location)
    {
        UserEventSignalSample best = null;
        double bestDistance = 7 * 7;
        foreach (DrawnSample drawn in _drawn)
        {
            double dx = drawn.Rect.X + drawn.Rect.Width / 2.0 - location.X;
            double dy = drawn.Rect.Y + drawn.Rect.Height / 2.0 - location.Y;
            double distance = dx * dx + dy * dy;
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = drawn.Sample;
            }
        }
        return best;
    }

    /// <summary>Activation used by both the mouse and probes.</summary>
    public void ActivateSampleAt(Point location)
    {
        UserEventSignalSample sample = HitTestSample(location);
        if (sample == null) return;
        _selectedSourceId = sample.Entry.SourceId;
        _tooltip.Hide(this);
        EventRequested?.Invoke(this, sample.Entry);
        Invalidate();
    }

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

    private void Store_Changed(object sender, EventArgs e)
    {
        if (_basicMode) return;
        var present = new HashSet<UserEventSignal>(
            _store?.Signals ?? Array.Empty<UserEventSignal>());
        _hidden.RemoveWhere(signal => !present.Contains(signal));
        Reanalyze();
        ComputeRange();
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

    private void Reanalyze()
    {
        _analysis = _basicMode
            ? UserEventSignalParser.AnalyzeChannels(_trace,
                _channelSignals, IncludeEntry)
            : UserEventSignalParser.Analyze(_trace, _store?.Signals,
                IncludeEntry);
        _hover = null;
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
        const int left = 64;
        const int right = 168;
        const int top = 12;
        const int bottom = 46;
        const int noValueHeight = 13;
        _plot = new Rectangle(left, top,
            Math.Max(40, Width - left - right),
            Math.Max(40, Height - top - bottom - noValueHeight));
        var noValueRect = new Rectangle(_plot.Left, _plot.Bottom + 1,
            _plot.Width, noValueHeight);

        ComputeYRange();
        DrawGrid(g);
        DrawSamples(g);
        DrawNoValue(g, noValueRect);
        DrawTimeAxis(g, noValueRect);
        DrawLegend(g);

        if (_analysis.Samples.Count == 0)
        {
            string message = SignalCount == 0
                ? "No signals configured. Use View > Signal Setup..."
                : "No user event values in the visible range.";
            using var gray = new SolidBrush(MutedColor);
            SizeF size = g.MeasureString(message, _font);
            g.DrawString(message, _font, gray,
                _plot.Left + (_plot.Width - size.Width) / 2,
                _plot.Top + (_plot.Height - size.Height) / 2);
        }
    }

    private void ComputeYRange()
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        foreach (UserEventSignalSample sample in _analysis.Samples)
        {
            if (_hidden.Contains(sample.Signal)) continue;
            if (sample.Time < _rangeStart || sample.Time > _rangeEnd)
                continue;
            if (sample.Value < min) min = sample.Value;
            if (sample.Value > max) max = sample.Value;
        }
        if (double.IsInfinity(min) || double.IsInfinity(max))
        {
            _yMin = -1;
            _yMax = 1;
            _yStep = 0.5;
            return;
        }
        double range = max - min;
        if (!IsFinite(range))
        {
            // +/-1e308 samples: subtracting them overflows. Use a
            // symmetric axis so PlotY can normalize the scale.
            double magnitude = Math.Max(Math.Abs(min), Math.Abs(max));
            if (!IsFinite(magnitude) || magnitude <= 0)
            {
                _yMin = -1;
                _yMax = 1;
                _yStep = 0.5;
                return;
            }
            _yMin = -magnitude;
            _yMax = magnitude;
            _yStep = magnitude / 2.0;
            return;
        }
        if (min == max)
        {
            double pad = Math.Max(1, Math.Abs(min) * 0.1);
            min -= pad;
            max += pad;
            range = max - min;
        }
        double padding = range * 0.06;
        min -= padding;
        max += padding;
        _yStep = NiceStep((max - min) / 4.0);
        _yMin = Math.Floor(min / _yStep) * _yStep;
        _yMax = Math.Ceiling(max / _yStep) * _yStep;
        if (_yMax <= _yMin) _yMax = _yMin + _yStep;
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

    private void DrawGrid(Graphics g)
    {
        using var grid = new Pen(GridColor);
        using var axis = new Pen(AxisColor);
        using var labelBrush = new SolidBrush(MutedColor);
        int steps;
        double range = _yMax - _yMin;
        if (IsFinite(range) && _yStep > 0)
        {
            double rawSteps = range / _yStep;
            steps = IsFinite(rawSteps)
                ? (int)Math.Round(rawSteps) : 4;
        }
        else
        {
            steps = 4;
        }
        if (steps < 1) steps = 1;
        if (steps > 12) steps = 12;
        for (int i = 0; i <= steps; i++)
        {
            double t = i / (double)steps;
            double value = _yMin * (1 - t) + _yMax * t;
            float y = PlotY(value);
            if (y < _plot.Top - 1 || y > _plot.Bottom + 1) continue;
            g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
            string label = FormatAxis(value);
            SizeF size = g.MeasureString(label, _fontSmall);
            g.DrawString(label, _fontSmall, labelBrush,
                4, (float)(y - size.Height / 2));
        }
        g.DrawLine(axis, _plot.Left, _plot.Top, _plot.Left, _plot.Bottom);
        g.DrawLine(axis, _plot.Left, _plot.Bottom,
            _plot.Right, _plot.Bottom);
    }

    private void DrawSamples(Graphics g)
    {
        GraphicsState state = g.Save();
        g.SetClip(_plot);
        foreach (UserEventSignal signal in VisibleSignals())
        {
            List<UserEventSignalSample> samples = _analysis.Samples
                .Where(s => ReferenceEquals(s.Signal, signal) &&
                            s.Time >= _rangeStart &&
                            s.Time <= _rangeEnd)
                .ToList();
            if (samples.Count == 0) continue;
            using var pen = new Pen(signal.Color, 1.25f);
            using var brush = new SolidBrush(signal.Color);
            if (samples.Count > 1)
            {
                for (int i = 1; i < samples.Count; i++)
                {
                    float x0 = PlotX(samples[i - 1].Time);
                    float x1 = PlotX(samples[i].Time);
                    float y0 = PlotY(samples[i - 1].Value);
                    float y1 = PlotY(samples[i].Value);
                    g.DrawLine(pen, x0, y0, x1, y0);
                    if (Math.Abs(y1 - y0) > 0.01f)
                        g.DrawLine(pen, x1, y0, x1, y1);
                }
            }
            foreach (UserEventSignalSample sample in samples)
            {
                float x = PlotX(sample.Time);
                float y = PlotY(sample.Value);
                bool selected = sample.Entry.SourceId != 0 &&
                    sample.Entry.SourceId == _selectedSourceId;
                bool hovered = ReferenceEquals(sample, _hover);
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
                _drawn.Add(new DrawnSample
                {
                    Sample = sample,
                    Rect = new RectangleF(x - 4, y - 4, 8, 8),
                });
            }
        }
        g.Restore(state);
    }

    private IEnumerable<UserEventSignal> VisibleSignals()
    {
        foreach (UserEventSignal signal in AllSignals)
        {
            if (signal != null && !_hidden.Contains(signal))
                yield return signal;
        }
    }

    private void DrawNoValue(Graphics g, Rectangle band)
    {
        List<TraceLogEntry> entries = _analysis.NoValue
            .Where(entry => entry.Time >= _rangeStart &&
                            entry.Time <= _rangeEnd)
            .ToList();
        if (entries.Count == 0) return;
        float y = band.Top + band.Height / 2f;
        using var dash = new Pen(Color.Black)
        {
            DashStyle = DashStyle.Dash,
        };
        g.DrawLine(dash, _plot.Left, y, _plot.Right, y);
        using var tick = new Pen(Color.Black);
        using var brush = new SolidBrush(Color.Black);
        foreach (TraceLogEntry entry in entries)
        {
            float x = PlotX(entry.Time);
            g.DrawLine(tick, x, y - 4, x, y + 4);
            g.FillRectangle(brush, x - 1, y - 1, 2, 2);
        }
        using var labelBrush = new SolidBrush(TextColor);
        SizeF size = g.MeasureString("No Value", _fontSmall);
        g.DrawString("No Value", _fontSmall, labelBrush,
            _plot.Left - size.Width - 4,
            y - size.Height / 2);
    }

    private void DrawTimeAxis(Graphics g, Rectangle noValueRect)
    {
        using var labelBrush = new SolidBrush(MutedColor);
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        float labelY = noValueRect.Bottom + 3;
        for (int i = 0; i <= 4; i++)
        {
            double time = _rangeStart + span * i / 4.0;
            float x = _plot.Left + _plot.Width * i / 4f;
            string label = TraceFormat.Clock(time);
            SizeF size = g.MeasureString(label, _fontSmall);
            g.DrawString(label, _fontSmall, labelBrush,
                (float)(x - size.Width / 2), labelY);
        }
    }

    private void DrawLegend(Graphics g)
    {
        int x = _plot.Right + 12;
        int y = _plot.Top + 2;
        using var labelBrush = new SolidBrush(TextColor);
        using var hiddenBrush = new SolidBrush(Color.FromArgb(150, TextColor));
        if (_store != null || _basicMode)
        {
            foreach (UserEventSignal signal in AllSignals)
            {
                if (signal == null) continue;
                if (y + 15 > _plot.Bottom) break;
                bool visible = !_hidden.Contains(signal);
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
                using (var chip = new SolidBrush(signal.Color))
                {
                    g.FillRectangle(chip, x + 14, y + 4, 12, 8);
                }
                string name = string.IsNullOrEmpty(signal.Name)
                    ? "(unnamed signal)"
                    : signal.Name;
                g.DrawString(name, _fontSmall,
                    visible ? labelBrush : hiddenBrush, x + 30, y);
                _legendHits.Add(new LegendHit
                {
                    Signal = signal,
                    Rect = new Rectangle(x, y,
                        Math.Max(20, _plot.Right + 160 - x), 15),
                });
                y += 16;
            }
        }
        if (y == _plot.Top + 2)
        {
            g.DrawString("No signals", _fontSmall, hiddenBrush, x, y);
        }
    }

    private static string FormatAxis(double value)
    {
        if (Math.Abs(value) >= 1000)
            return value.ToString("N0", CultureInfo.InvariantCulture);
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private float PlotX(double time)
    {
        double span = Math.Max(1e-12, _rangeEnd - _rangeStart);
        return (float)(_plot.Left +
            (time - _rangeStart) / span * _plot.Width);
    }

    private static bool IsFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);

    private float PlotY(double value)
    {
        double min = _yMin;
        double max = _yMax;
        double sample = value;
        double span = max - min;
        if (!IsFinite(span))
        {
            double magnitude = Math.Max(Math.Abs(min), Math.Abs(max));
            if (IsFinite(magnitude) && magnitude > 0)
            {
                min /= magnitude;
                max /= magnitude;
                sample /= magnitude;
                span = max - min;
            }
        }
        if (!IsFinite(span) || span <= 0) span = 1e-12;
        double result = _plot.Bottom -
            (sample - min) / span * _plot.Height;
        if (!IsFinite(result)) return _plot.Bottom;
        return (float)result;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || _trace == null) return;
        foreach (LegendHit hit in _legendHits)
        {
            if (!hit.Rect.Contains(e.Location)) continue;
            ToggleSignal(hit.Signal);
            return;
        }
        ActivateSampleAt(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UserEventSignalSample sample = HitTestSample(e.Location);
        if (!ReferenceEquals(sample, _hover))
        {
            _hover = sample;
            _tooltipTimer.Stop();
            _tooltip.Hide(this);
            if (sample != null)
            {
                _hoverClient = e.Location;
                _tooltipTimer.Start();
            }
            Invalidate();
        }
        else if (sample != null)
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
        UserEventSignalSample sample = _hover;
        string name = string.IsNullOrEmpty(sample.Signal.Name)
            ? "(unnamed signal)"
            : sample.Signal.Name;
        string text = name + "\n" +
            "Time: " + TraceFormat.Clock(sample.Time) + "\n" +
            "Value: " + FormatAxis(sample.Value) + "\n" +
            "Event: " + (sample.Entry.Text ?? "");
        _tooltip.Show(text, this, _hoverClient.X + 15,
            _hoverClient.Y - 5);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_viewer != null) _viewer.ViewChanged -= Viewer_ViewChanged;
            if (_store != null) _store.Changed -= Store_Changed;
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
        public UserEventSignalSample Sample;
        public RectangleF Rect;
    }

    private sealed class LegendHit
    {
        public UserEventSignal Signal;
        public Rectangle Rect;
    }
}
