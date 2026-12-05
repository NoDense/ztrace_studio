using System;
using System.Collections.Generic;
using System.Drawing;

namespace ZTraceStudio.Model;

public enum EventKind
{
    Call,
    Block,
    Return,
    Timeout,
    UserEvent,
    Notice,
    Delay,
    Error,
}

public sealed class TraceActor
{
    public string Name = "";
    public Color Color;
    public int Priority;
    public bool IsIsr;
    public bool Visible = true;
    public List<TraceFragment> Fragments = new();
    public List<TraceInstance> Instances = new();
    /// <summary>Stack high-water samples from 0x0EA; for Stack Usage.</summary>
    public List<TraceStackSample> StackSamples = new();
    /// <summary>Stack size from THREAD_INIT (0x010); for the Stack Usage view.</summary>
    public int? StackSize;
    /// <summary>Lowest unused-stack value from 0x0EA; for the Stack Usage view.</summary>
    public int? MinUnusedStack;
    /// <summary>PriorityChange / priority_set history for Selection Details.</summary>
    public List<TraceActorPriorityChange> PriorityHistory = new();
    /// <summary>
    /// Scheduling priority at trace start (PSF entry state / THREAD_INIT),
    /// before PriorityChange events; used by Priority Changes.
    /// </summary>
    public int? InitialPriority;
}

public sealed class TraceActorPriorityChange
{
    public double Time;
    public int Priority;
    /// <summary>PSF record offset for Trace View selection (0 = unknown).</summary>
    public long SourceId;
}

public enum TraceCommunicationKind
{
    Send,
    Receive,
    Lock,
    Unlock,
}

/// <summary>
/// One actor operation on a kernel communication object (queue, semaphore,
/// mutex, ...) for the Communication Flow graph.
/// </summary>
public sealed class TraceCommunicationEvent
{
    public double Time;
    public string ActorName = "";
    public Color ActorColor;
    public TraceCommunicationKind Kind;
    /// <summary>PSF record offset for Trace View selection (0 = unknown).</summary>
    public long SourceId;
}

/// <summary>One object event/state entry for Object History.</summary>
public sealed class TraceObjectEvent
{
    public double Time;
    public string Text = "";
}

/// <summary>
/// Kernel-object state sampled after a service call (StateAfter PSF
/// parameter), e.g. a semaphore count or memory-slab free blocks. Used by
/// Object Utilization for the official state step chart.
/// </summary>
public sealed class TraceObjectStateChange
{
    public double Time;
    public int Value;
    public string Text = "";
    /// <summary>PSF record offset for Trace View selection (0 = unknown).</summary>
    public long SourceId;
}

public sealed class TraceStackSample
{
    public double Time;
    public int Unused;
}

public sealed class TraceFragment
{
    public double Start;
    public double End;
    public TraceActor Actor;
    public int Core;
}

public sealed class TraceEventLabel
{
    public double Time;
    public TraceActor Actor;
    public string Text = "";
    public EventKind Kind;
    /// <summary>
    /// Kernel object involved in the event (first non-actor handle
    /// parameter), as produced by <see cref="TraceObjectKeys"/>. Empty when
    /// the record does not reference an object. Used by the Filter view's
    /// object groups.
    /// </summary>
    public string ObjectKey = "";
    /// <summary>User-event channel name; empty for non-user events.</summary>
    public string Channel = "";
    /// <summary>
    /// PSF record offset of the source record. Event Log rows and canvas
    /// labels are separate objects for the same record, so this is the
    /// shared identity used for selection sync (0 = unknown).
    /// </summary>
    public long SourceId;
}

/// <summary>
/// One row of the Event Log. Unlike <see cref="TraceEventLabel"/> this is
/// produced for every trace record (not just the ones the Trace View has a
/// label budget for), so the log can list the complete event stream.
/// </summary>
public sealed class TraceLogEntry
{
    public double Time;
    public TraceActor Actor;
    public string ActorName = "";
    public string Text = "";
    public EventKind Kind;
    public string Category = "";
    /// <summary>CPU/core that produced the record (single-core = 0).</summary>
    public int Cpu;
    /// <summary>
    /// User-event channel name (StringHandle usage Channel), used by the
    /// basic User Event Signal Plot. Empty for non-user events.
    /// </summary>
    public string Channel = "";
    /// <summary>
    /// First numeric user-event data argument for the basic signal plot;
    /// null when the event has no channel/value.
    /// </summary>
    public double? ChannelValue;
    /// <summary>Kernel object key (see <see cref="TraceObjectKeys"/>).</summary>
    public string ObjectKey = "";
    /// <summary>PSF record offset; shared with the canvas label.</summary>
    public long SourceId;
}

public sealed class StateInterval
{
    public double Start;
    public double End;
}

public sealed class StateTrack
{
    public string Name = "";
    public Color Color;
    public List<StateInterval> Intervals = new();
}

public sealed class ContextSwitchRow
{
    public double Time;
    public string From = "";
    public string To = "";
    public TraceActor FromActor;
    public TraceActor ToActor;
    public int Cpu;
}

/// <summary>Official bookmark: a named/comment location in the trace.</summary>
public sealed class TraceBookmark
{
    public double Time;
    public string Name = "";
    public string Comment = "";
}

public sealed class TraceWarning
{
    public double Time;
    public int Core;
    public long Offset;
    public string Text = "";
}

/// <summary>
/// One PSF record timestamp/index pair used by the Event Index time format.
/// Index is the 0-based record ordinal in the trace stream.
/// </summary>
public sealed class TraceRecordStamp
{
    public double Time;
    public int Index;
}

/// <summary>
/// One kernel object from the PSF object table (Object List view).
/// Type comes from the Zephyr event-table class when available.
/// </summary>
public sealed class TraceObject
{
    public string Type = "";
    public string Name = "";
    public ulong Handle;
    public int? Priority;
    public int? StackSize;
    /// <summary>Chronological object/priority events for Object History.</summary>
    public List<TraceObjectEvent> History = new();
    /// <summary>StateAfter samples for Object Utilization (semaphore, slab).</summary>
    public List<TraceObjectStateChange> States = new();
    /// <summary>Actor send/receive/lock operations for Communication Flow.</summary>
    public List<TraceCommunicationEvent> Communications = new();

    /// <summary>Filter identity, shared with <see cref="TraceEventLabel.ObjectKey"/>.</summary>
    public string Key => TraceObjectKeys.For(Type, Name, Handle);
}

/// <summary>
/// Stable key for a kernel object in the Filter view. The readable
/// "Type: Name" form is persisted in saved filters; unnamed objects fall
/// back to their handle so two entries never collapse by accident.
/// </summary>
public static class TraceObjectKeys
{
    public static string For(string type, string name, ulong handle)
    {
        if (string.IsNullOrEmpty(type)) type = "Object";
        string display = string.IsNullOrEmpty(name)
            ? "0x" + handle.ToString("X")
            : name;
        return type + ": " + display;
    }
}

/// <summary>
/// One heap's allocation over time, from heap entry states and heap API
/// events. Used by Memory Heap Utilization.
/// </summary>
public sealed class TraceHeap
{
    public string Name = "";
    public ulong Handle;
    /// <summary>Maximum heap size in bytes when known (entry state[2]).</summary>
    public long MaxSize;
    public long InitialCurrent;
    public long Current;
    public long HighWaterMark;
    public Color Color;
    public List<TraceHeapSample> Samples = new();
}

public sealed class TraceHeapSample
{
    public double Time;
    public long Current;
    public long HighWaterMark;
    public string Text = "";
    /// <summary>PSF record offset for Trace View selection (0 = initial).</summary>
    public long SourceId;
}

public sealed class DemoTrace
{
    public double Start;
    public double End;
    public string Name = "";
    public string SourcePath = "";
    public string PlatformVersion = "";
    public int PsfVersion;
    public int WordWidth = 4;
    public int RecordCount;
    public int SymbolCount;
    public int ObjectCount;
    public double TimestampFrequency;
    public int CoreCount = 1;
    /// <summary>Seconds per timestamp tick (1 / header frequency).</summary>
    public double TickSeconds = 1e-6;
    public List<TraceActor> Actors = new();
    /// <summary>PSF kernel objects for the Object List view.</summary>
    public List<TraceObject> Objects = new();
    /// <summary>Heap allocation series for Memory Heap Utilization.</summary>
    public List<TraceHeap> Heaps = new();
    /// <summary>Record time/index pairs for the Event Index time format.</summary>
    public List<TraceRecordStamp> RecordStamps = new();
    public List<TraceEventLabel> Events = new();
    public List<TraceLogEntry> Log = new();
    public List<StateTrack> States = new();
    public List<ContextSwitchRow> ContextSwitches = new();
    public List<TraceWarning> Warnings = new();
}

/// <summary>
/// Where a Trace View selection came from. Official Tracealyzer only syncs
/// data-event selections back to the Event Log; fragment/actor selections
/// (including context switches) have no backing log event there.
/// </summary>
public enum TraceSelectionSource
{
    None,
    Event,
    Fragment,
    Actor,
    ContextSwitch,
    Bookmark,
}

public sealed class TraceSelectionEventArgs : EventArgs
{
    public TraceActor Actor;
    public double Time;
    public TraceFragment Fragment;
    public TraceEventLabel Label;
    /// <summary>Selected bookmark (Source = Bookmark).</summary>
    public TraceBookmark Bookmark;
    public TraceSelectionSource Source = TraceSelectionSource.None;
    /// <summary>CPU Load Graph slice range when the selection is a slice.</summary>
    public double? SliceStart;
    public double? SliceEnd;
    public double SliceUsageSeconds;
}

/// <summary>Time interval used by "Show Communication Flow" requests.</summary>
public sealed class TraceRangeEventArgs : EventArgs
{
    public double Start { get; }
    public double End { get; }

    public TraceRangeEventArgs(double start, double end)
    {
        Start = start;
        End = end;
    }
}

/// <summary>Official View > Time Format modes (Application TimeFormatMode).</summary>
public enum TimeFormatMode
{
    HumanReadable,
    Ticks,
    Order,
    WallTime,
}

/// <summary>Official View > Time Offset modes.</summary>
public enum TimestampOffsetMode
{
    TraceStart,
    TraceEnd,
    Absolute,
    Offset,
}

public static class TraceFormat
{
    private static double _traceStart;
    private static double _traceEnd;
    private static double _tickSeconds = 1e-6;
    private static double _customOffset;
    private static List<TraceRecordStamp> _stamps = new();
    private static double[] _indexTimes = Array.Empty<double>();

    /// <summary>Human Readable / Native Ticks; Order/WallTime are reserved.</summary>
    public static TimeFormatMode Mode { get; set; } =
        TimeFormatMode.HumanReadable;

    /// <summary>Relative Earliest Event by default (official default).</summary>
    public static TimestampOffsetMode OffsetMode { get; set; } =
        TimestampOffsetMode.TraceStart;

    public static double CustomOffset
    {
        get => _customOffset;
        set => _customOffset = value;
    }

    public static double TickSeconds
    {
        get => _tickSeconds;
        set => _tickSeconds = value > 0 ? value : 1e-6;
    }

    /// <summary>Sets the trace time base used by offsets and Native Ticks.</summary>
    public static void Configure(double traceStart, double traceEnd,
        double tickSeconds)
    {
        Configure(traceStart, traceEnd, tickSeconds, null);
    }

    public static void Configure(double traceStart, double traceEnd,
        double tickSeconds, IReadOnlyList<TraceRecordStamp> stamps)
    {
        _traceStart = traceStart;
        _traceEnd = traceEnd;
        TickSeconds = tickSeconds;
        SetIndexSource(stamps);
    }

    /// <summary>
    /// Sets the record time/index source used by TimeFormatMode.Order.
    /// Stamps are sorted by time (ties by record index); the reverse array
    /// maps a record index back to its timestamp for TryParseClock.
    /// </summary>
    public static void SetIndexSource(
        IReadOnlyList<TraceRecordStamp> stamps)
    {
        _stamps = new List<TraceRecordStamp>();
        _indexTimes = Array.Empty<double>();
        if (stamps == null || stamps.Count == 0) return;
        int maxIndex = -1;
        foreach (TraceRecordStamp stamp in stamps)
        {
            if (stamp == null || stamp.Index < 0) continue;
            if (stamp.Index > maxIndex) maxIndex = stamp.Index;
        }
        if (maxIndex < 0) return;
        var times = new double[maxIndex + 1];
        for (int i = 0; i < times.Length; i++) times[i] = double.NaN;
        foreach (TraceRecordStamp stamp in stamps)
        {
            if (stamp == null || stamp.Index < 0) continue;
            times[stamp.Index] = stamp.Time;
            _stamps.Add(stamp);
        }
        _stamps.Sort((a, b) =>
        {
            int byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Index.CompareTo(b.Index);
        });
        _indexTimes = times;
    }

    public static bool HasEventIndex => _stamps.Count > 0;

    public static double TraceStart => _traceStart;

    public static double TraceEnd => _traceEnd;

    /// <summary>Seconds subtracted before formatting/parsing a timestamp.</summary>
    public static double OffsetSeconds
    {
        get
        {
            switch (OffsetMode)
            {
                case TimestampOffsetMode.TraceStart:
                    return _traceStart;
                case TimestampOffsetMode.TraceEnd:
                    // Official Relative Last Event subtracts endTick - 1,
                    // leaving the final event one tick after the origin.
                    return _traceEnd - TickSeconds;
                case TimestampOffsetMode.Offset:
                    return _customOffset;
                default:
                    return 0;
            }
        }
    }

    public static string Clock(double seconds)
    {
        if (Mode == TimeFormatMode.Order)
        {
            int index = IndexAtTime(seconds);
            if (index >= 0)
            {
                return index.ToString(
                    System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        double value = seconds - OffsetSeconds;
        if (Mode == TimeFormatMode.Ticks)
        {
            double ticks = Math.Round(value / TickSeconds);
            return ticks.ToString("0",
                System.Globalization.CultureInfo.InvariantCulture);
        }
        return HumanClock(value);
    }

    /// <summary>
    /// Record index whose timestamp is the last one at or before the given
    /// time (Event Index mode); -1 when no record stamps are loaded.
    /// </summary>
    private static int IndexAtTime(double seconds)
    {
        if (_stamps.Count == 0) return -1;
        if (seconds >= _stamps[_stamps.Count - 1].Time)
        {
            return _stamps[_stamps.Count - 1].Index;
        }
        // Upper bound of times <= seconds, then walk back to the first
        // record with that exact timestamp (several records can share one
        // timestamp; the trace-start boundary should show index 0).
        int lo = 0;
        int hi = _stamps.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_stamps[mid].Time <= seconds) lo = mid + 1;
            else hi = mid;
        }
        int pos = Math.Max(0, lo - 1);
        double time = _stamps[pos].Time;
        while (pos > 0 && _stamps[pos - 1].Time == time) pos--;
        return _stamps[pos].Index;
    }

    private static string HumanClock(double total)
    {
        if (total < 0)
        {
            return "-" + HumanClock(-total);
        }
        int minutes = (int)(total / 60.0);
        double rest = total - minutes * 60.0;
        int whole = (int)rest;
        int millis = (int)((rest - whole) * 1000.0);
        int micros = (int)Math.Round((((rest - whole) * 1000.0) - millis) * 1000.0);
        if (micros >= 1000)
        {
            micros -= 1000;
            millis++;
        }
        if (millis >= 1000)
        {
            millis -= 1000;
            whole++;
        }
        return $"{minutes}:{whole:00}.{millis:000}.{micros:000}";
    }

    /// <summary>
    /// Absolute trace-time clock (HumanReadable, no offset) used by the
    /// official bookmark fmt-abs XML format.
    /// </summary>
    public static string AbsoluteClock(double seconds) =>
        HumanClock(seconds);

    public static bool TryParseAbsoluteClock(string text,
        out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        return TryParseHumanClock(text.Trim(), out seconds);
    }

    public static string Span(double seconds)
    {
        if (seconds >= 1) return $"{seconds:0.###} s";
        if (seconds >= 0.001) return $"{seconds * 1000:0.###} ms";
        return $"{seconds * 1_000_000:0} us";
    }

    public static string Duration(double seconds)
    {
        if (seconds >= 0.001) return $"{seconds * 1000:0.###} ms";
        return $"{seconds * 1_000_000:0} us";
    }

    /// <summary>
    /// Precise measurement duration (ns/us/ms/s) for the Measure tool and
    /// interval band; unlike Duration it never rounds sub-microsecond values
    /// to zero.
    /// </summary>
    public static string MeasureDuration(double seconds)
    {
        double value = Math.Abs(seconds);
        string sign = seconds < 0 ? "-" : "";
        if (value < 1e-6)
        {
            return sign + (value * 1e9).ToString("0.###",
                System.Globalization.CultureInfo.InvariantCulture) + " ns";
        }
        if (value < 1e-3)
        {
            return sign + (value * 1e6).ToString("0.###",
                System.Globalization.CultureInfo.InvariantCulture) + " us";
        }
        if (value < 1)
        {
            return sign + (value * 1e3).ToString("0.###",
                System.Globalization.CultureInfo.InvariantCulture) + " ms";
        }
        if (value < 60)
        {
            return sign + value.ToString("0.###",
                System.Globalization.CultureInfo.InvariantCulture) + " s";
        }
        int minutes = (int)(value / 60);
        double rest = value - minutes * 60;
        return sign + minutes + ":" + rest.ToString("00.###",
            System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Parses a timestamp in the current display mode/offset. Native Ticks
    /// accepts a tick count; Human Readable accepts "m:ss.fff.uuu",
    /// "ss.fff.uuu", or plain fractional seconds.
    /// </summary>
    public static bool TryParseClock(string text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();
        if (Mode == TimeFormatMode.Order)
        {
            text = text.Replace(",", "").Replace(" ", "");
            if (!long.TryParse(text,
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out long index))
            {
                return false;
            }
            if (index < 0 || index >= _indexTimes.Length ||
                !IsFinite(_indexTimes[index]))
            {
                return false;
            }
            seconds = _indexTimes[index];
            return true;
        }
        if (Mode == TimeFormatMode.Ticks)
        {
            text = text.Replace(",", "").Replace(" ", "");
            if (!double.TryParse(text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double ticks) || !IsFinite(ticks))
            {
                return false;
            }
            seconds = ticks * TickSeconds + OffsetSeconds;
            return IsFinite(seconds);
        }
        if (!TryParseHumanClock(text, out double value)) return false;
        seconds = value + OffsetSeconds;
        return IsFinite(seconds);
    }

    private static bool IsFinite(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value);

    private static bool TryParseHumanClock(string text, out double seconds)
    {
        seconds = 0;
        double sign = 1;
        if (text.StartsWith("-", StringComparison.Ordinal))
        {
            sign = -1;
            text = text.Substring(1).Trim();
        }

        double minutes = 0;
        if (text.IndexOf(':') >= 0)
        {
            string[] clock = text.Split(':');
            if (clock.Length != 2 ||
                !double.TryParse(clock[0],
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out minutes))
            {
                return false;
            }
            text = clock[1].Trim();
        }

        string[] parts = text.Split('.');
        if (parts.Length > 3) return false;
        if (!double.TryParse(parts[0],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double whole))
        {
            return false;
        }
        double millis = 0;
        double micros = 0;
        if (parts.Length >= 2 && !double.TryParse(parts[1],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out millis))
        {
            return false;
        }
        if (parts.Length >= 3 && !double.TryParse(parts[2],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out micros))
        {
            return false;
        }
        if (parts.Length == 1)
        {
            // Plain seconds already parsed; dots absent.
            seconds = sign * (minutes * 60 + whole);
            return IsFinite(seconds);
        }
        if (parts.Length == 2)
        {
            // "4.042" is a decimal fraction of a second.
            seconds = sign * (minutes * 60 + whole + millis / Math.Pow(10,
                parts[1].Trim().Length));
            return IsFinite(seconds);
        }
        // "4.042.816" = seconds + milliseconds + microseconds.
        seconds = sign * (minutes * 60 + whole + millis / 1000.0 +
            micros / 1_000_000.0);
        return IsFinite(seconds);
    }
}
