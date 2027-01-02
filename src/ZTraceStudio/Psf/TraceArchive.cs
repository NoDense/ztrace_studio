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
    public int ContextSwitchCount { get; set; }
    public int UserEventCount { get; set; }
    public int WarningCount { get; set; }
    public double BusySeconds { get; set; }

    public double BusyPercent
    {
        get
        {
            double duration = EndSeconds - StartSeconds;
            return duration > 1e-9
                ? Math.Max(0, Math.Min(100, 100.0 * BusySeconds / duration))
                : 0;
        }
    }

    /// <summary>Index of this section's first record in the source PSF.</summary>
    public int StartRecordIndex { get; set; }

    /// <summary>Seconds since trace start, used only for the preview list.</summary>
    public double DisplayStartSeconds { get; set; }
    public double DisplayEndSeconds { get; set; }

    public string RangeText =>
        TraceArchive.FormatTime(DisplayStartSeconds) + " - " +
        TraceArchive.FormatTime(DisplayEndSeconds);

    public override string ToString() =>
        RangeText + "  (" + RecordCount.ToString("N0", CultureInfo.InvariantCulture) +
        " records" +
        " · " + BusyPercent.ToString("0.0", CultureInfo.InvariantCulture) + "% busy" +
        (ContextSwitchCount > 0
            ? " · " + ContextSwitchCount.ToString("N0", CultureInfo.InvariantCulture) + " switches"
            : "") +
        (UserEventCount > 0
            ? " · " + UserEventCount.ToString("N0", CultureInfo.InvariantCulture) + " user"
            : "") +
        (WarningCount > 0
            ? " · " + WarningCount.ToString("N0", CultureInfo.InvariantCulture) + " warnings"
            : "") +
        ")";
}

/// <summary>
/// Lightweight description of a recorded PSF used by the post-disconnect
/// Trace Preview. The retained index (same folder, .zti) supplies sections,
/// checkpoints and object metadata without re-scanning the whole PSF.
/// </summary>
public sealed class TraceArchiveInfo
{
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public int RecordCount { get; set; }
    public double[] RecordTimes { get; set; } = Array.Empty<double>();
    public List<TraceSection> Sections { get; set; } = new();

    public List<TraceSection> CreateSections(double seconds,
        int maxRecords = TraceArchive.DefaultSectionRecords)
    {
        if (Sections.Count > 0) return Sections;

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
                StartRecordIndex = 0,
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
                StartRecordIndex = before,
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
                StartRecordIndex = 0,
                DisplayStartSeconds = 0,
                DisplayEndSeconds = EndSeconds - StartSeconds,
            });
        }
        return sections;
    }
}

/// <summary>
/// Archive helpers for a finished PSF capture. A small .zti sidecar in the
/// same directory caches section boundaries, checkpoint state and object
/// metadata. The PSF stays the single source of truth: a missing/stale
/// sidecar is rebuilt on demand from the file.
/// </summary>
public static class TraceArchive
{
    public const double DefaultSectionSeconds = 10.0;
    public const int DefaultSectionRecords = 20000;

    public static TraceArchiveInfo ReadInfo(string path)
    {
        TraceArchiveIndex index = TraceArchiveIndexStore.LoadOrBuild(path);
        return index.ToInfo();
    }

    public static PsfLoadResult LoadSection(string path, double startSeconds,
        double endSeconds, Func<ulong, string> functionSymbols = null)
    {
        TraceArchiveIndex index = TraceArchiveIndexStore.LoadOrBuild(path);
        int checkpointIndex = index.FindCheckpointIndex(startSeconds);
        TraceIndexCheckpoint checkpoint = index.Checkpoints[checkpointIndex];

        // Include every record of the requested window plus enough following
        // records for the range filter. The next section's checkpoint is a
        // clean record boundary, so stop there (or at EOF for the last one).
        int stopIndex = index.FindStopCheckpoint(checkpointIndex, endSeconds);
        long cutoff = stopIndex >= 0
            ? index.Checkpoints[stopIndex].FileOffset
            : index.SourceLength;
        byte[] slice = ReadSlice(path, index.EventDataOffset,
            checkpoint.FileOffset, cutoff);

        // The range projector only materialises events inside this window, so
        // its label budget can safely be unbounded for the loaded section.
        var options = new PsfLoadOptions
        {
            RangeStartSeconds = startSeconds,
            RangeEndSeconds = endSeconds,
            RangeEndInclusive = endSeconds >= index.EndSeconds - 1e-9,
            MaxEventLabels = int.MaxValue,
            MaxLogEntries = int.MaxValue,
            FunctionSymbols = functionSymbols,
            InitialState = new PsfProjectionSeed
            {
                CurrentHandle = checkpoint.CurrentHandle,
                TimestampState = checkpoint.TimestampState,
                Objects = checkpoint.Objects.ToArray(),
                State = checkpoint.State,
            },
        };
        PsfLoadResult result = PsfTraceLoader.Load(slice,
            Path.GetFileName(path), options);
        result.Trace.SourcePath = Path.GetFullPath(path);
        return result;
    }

    /// <summary>
    /// Reads the immutable header/entry table from the beginning of the file
    /// followed by only the requested record byte range, producing a valid
    /// in-memory flat PSF for the existing loader.
    /// </summary>
    private static byte[] ReadSlice(string path, int eventDataOffset,
        long from, long to)
    {
        if (from < eventDataOffset || to < from)
            throw new InvalidDataException("Invalid archive slice offsets.");
        long total = (long)eventDataOffset + (to - from);
        if (total > int.MaxValue)
            throw new NotSupportedException(
                "The selected archive slice is too large to load.");

        var data = new byte[(int)total];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read);
        ReadExactly(stream, data, 0, eventDataOffset);
        stream.Position = from;
        ReadExactly(stream, data, eventDataOffset, (int)(to - from));
        return data;
    }

    private static void ReadExactly(Stream stream, byte[] buffer, int offset,
        int count)
    {
        while (count > 0)
        {
            int read = stream.Read(buffer, offset, count);
            if (read <= 0) throw new EndOfStreamException(
                "The archive ended before the indexed section.");
            offset += read;
            count -= read;
        }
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
