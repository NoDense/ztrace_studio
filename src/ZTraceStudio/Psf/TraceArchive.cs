using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ZTraceStudio.Psf;

/// <summary>A replayable time slice of an on-disk PSF archive.</summary>
public sealed class TraceSection
{
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public int RecordCount { get; set; }
    public double DisplayStartSeconds { get; set; }
    public double DisplayEndSeconds { get; set; }

    public string RangeText =>
        TraceArchive.FormatTime(DisplayStartSeconds) + " - " +
        TraceArchive.FormatTime(DisplayEndSeconds);

    public override string ToString() =>
        RangeText + "  (" + RecordCount.ToString("N0", CultureInfo.InvariantCulture) +
        " records)";
}

/// <summary>
/// Lightweight description of a recorded PSF used by the post-disconnect
/// Trace Preview. Stage 1 scans the file; a persisted checkpoint index is
/// the planned stage-2 optimisation (see docs/ztrace_label_paging_research.md).
/// </summary>
public sealed class TraceArchiveInfo
{
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public int RecordCount { get; set; }
    public double[] RecordTimes { get; set; } = Array.Empty<double>();

    public List<TraceSection> CreateSections(double seconds,
        int maxRecords = TraceArchive.DefaultSectionRecords)
    {
        const double minSectionSeconds = 0.1;
        double width = Math.Max(minSectionSeconds, seconds);
        var sections = new List<TraceSection>();
        if (RecordCount == 0 || EndSeconds <= StartSeconds)
        {
            sections.Add(new TraceSection
            {
                StartSeconds = StartSeconds,
                EndSeconds = Math.Max(StartSeconds, EndSeconds),
                RecordCount = RecordCount,
                DisplayStartSeconds = 0,
                DisplayEndSeconds = Math.Max(0, EndSeconds - StartSeconds),
            });
            return sections;
        }

        int index = 0;
        double start = StartSeconds;
        while (index < RecordTimes.Length)
        {
            int before = index;
            // Bound both wall time and record count. Function-level traces
            // can reach ~50k records in 10 s; a section that large overwhelms
            // the view. Capping records keeps the loaded model within the
            // same scale as the proven live tail (30k labels).
            while (index < RecordTimes.Length &&
                   index - before < Math.Max(1, maxRecords) &&
                   RecordTimes[index] <= start + width)
                index++;
            if (index == before) index++;

            double end;
            if (index >= RecordTimes.Length)
            {
                end = EndSeconds;
            }
            else
            {
                double last = RecordTimes[index - 1];
                double next = RecordTimes[index];
                end = last == next ? next : last + (next - last) * 0.5;
            }
            sections.Add(new TraceSection
            {
                StartSeconds = start,
                EndSeconds = end,
                RecordCount = index - before,
                DisplayStartSeconds = start - StartSeconds,
                DisplayEndSeconds = end - StartSeconds,
            });
            if (end >= EndSeconds) break;
            start = end;
        }
        if (sections.Count == 0)
        {
            sections.Add(new TraceSection
            {
                StartSeconds = StartSeconds,
                EndSeconds = EndSeconds,
                RecordCount = RecordCount,
                DisplayStartSeconds = 0,
                DisplayEndSeconds = EndSeconds - StartSeconds,
            });
        }
        return sections;
    }
}

/// <summary>
/// Read-only archive helpers for a finished PSF capture. Section loads reuse
/// the existing PsfTraceLoader/projector; the PSF stays the single source of
/// truth and no derived cache is required yet.
/// </summary>
public static class TraceArchive
{
    public const double DefaultSectionSeconds = 10.0;
    public const int DefaultSectionRecords = 20000;

    public static TraceArchiveInfo ReadInfo(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        PsfDocument document = PsfReader.Parse(data);
        var converter = new PsfTimestampConverter(document.Header.Timestamp);
        List<PsfRecord> records =
            document.ReadRecordsFrom(document.EventDataOffset, out _);
        if (records.Count == 0)
            throw new InvalidOperationException("PSF archive contains no events.");

        double[] times = new double[records.Count];
        double start = double.PositiveInfinity;
        double end = double.NegativeInfinity;
        for (int i = 0; i < records.Count; i++)
        {
            double t = converter.ToSeconds(records[i].RawTimestamp);
            times[i] = t;
            if (t < start) start = t;
            if (t > end) end = t;
        }
        return new TraceArchiveInfo
        {
            StartSeconds = start,
            EndSeconds = end,
            RecordCount = records.Count,
            RecordTimes = times,
        };
    }

    public static PsfLoadResult LoadSection(string path, double startSeconds,
        double endSeconds)
    {
        // The range projector only materialises events inside this window, so
        // its label budget can safely be unbounded for the loaded section.
        var options = new PsfLoadOptions
        {
            RangeStartSeconds = startSeconds,
            RangeEndSeconds = endSeconds,
            MaxEventLabels = int.MaxValue,
            MaxLogEntries = int.MaxValue,
        };
        return PsfTraceLoader.Load(path, options);
    }

    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return "--";
        TimeSpan time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0:0}:{1:00}:{2:00}.{3:000}",
                (int)time.TotalHours, time.Minutes, time.Seconds, time.Milliseconds)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}.{2:000}",
                (int)time.TotalMinutes, time.Seconds, time.Milliseconds);
    }
}
