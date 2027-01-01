using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace ZTraceStudio.Psf;

/// <summary>
/// State immediately before the record at FileOffset. A section load starts
/// from the nearest preceding checkpoint instead of reading the PSF prefix.
/// </summary>
public sealed class TraceIndexCheckpoint
{
    public double Time { get; set; }
    public long FileOffset { get; set; }
    public ulong CurrentHandle { get; set; } = 2;
    public PsfTimestampState TimestampState { get; set; }
}

/// <summary>
/// Persisted sidecar for a finished PSF. It is disposable derived data:
/// delete it or change the PSF and it is rebuilt from the PSF itself.
/// </summary>
public sealed class TraceArchiveIndex
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public long SourceLength { get; set; }
    public long SourceWriteUtcTicks { get; set; }
    public int EventDataOffset { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public int RecordCount { get; set; }
    public List<PsfObjectState> Objects { get; set; } = new();
    public List<TraceSection> Sections { get; set; } = new();
    public List<TraceIndexCheckpoint> Checkpoints { get; set; } = new();

    public TraceArchiveInfo ToInfo()
    {
        return new TraceArchiveInfo
        {
            StartSeconds = StartSeconds,
            EndSeconds = EndSeconds,
            RecordCount = RecordCount,
            Sections = Sections,
        };
    }

    public int FindCheckpointIndex(double startSeconds)
    {
        if (Checkpoints.Count == 0)
            throw new InvalidOperationException(
                "The archive index contains no checkpoints.");
        int lo = 0;
        int hi = Checkpoints.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Checkpoints[mid].Time <= startSeconds) lo = mid + 1;
            else hi = mid;
        }
        return Math.Max(0, lo - 1);
    }

    public int FindStopCheckpoint(int checkpointIndex, double endSeconds)
    {
        for (int i = checkpointIndex + 1; i < Checkpoints.Count; i++)
        {
            if (Checkpoints[i].Time >= endSeconds) return i;
        }
        return -1;
    }
}

/// <summary>
/// Builds/loads the .zti sidecar. The sidecar keeps to the same folder as
/// the PSF and is validated by file length and last-write time before use.
/// </summary>
public static class TraceArchiveIndexStore
{
    public static string IndexPathFor(string psfPath) =>
        Path.ChangeExtension(psfPath, ".zti");

    public static TraceArchiveIndex LoadOrBuild(string psfPath)
    {
        TraceArchiveIndex index = TryLoad(psfPath);
        if (index != null) return index;

        index = Build(psfPath);
        try
        {
            Save(psfPath, index);
        }
        catch (IOException)
        {
            // The PSF remains readable without its disposable sidecar.
        }
        catch (UnauthorizedAccessException)
        {
            // Same: rebuild on the next request if the folder becomes writable.
        }
        return index;
    }

    private static TraceArchiveIndex TryLoad(string psfPath)
    {
        string indexPath = IndexPathFor(psfPath);
        if (!File.Exists(indexPath)) return null;
        try
        {
            TraceArchiveIndex index = JsonConvert.DeserializeObject<
                TraceArchiveIndex>(File.ReadAllText(indexPath));
            if (index == null || index.Version != TraceArchiveIndex.CurrentVersion ||
                index.Checkpoints == null || index.Objects == null ||
                index.Sections == null || index.Checkpoints.Count == 0 ||
                index.Checkpoints.Count != index.Sections.Count ||
                index.RecordCount <= 0 || index.EventDataOffset <= 0)
                return null;
            foreach (TraceIndexCheckpoint checkpoint in index.Checkpoints)
            {
                if (checkpoint == null || checkpoint.TimestampState == null ||
                    checkpoint.FileOffset <= 0 || checkpoint.Time < 0)
                    return null;
            }
            if (index.Objects.Contains(null)) return null;

            var file = new FileInfo(psfPath);
            if (!file.Exists || file.Length != index.SourceLength ||
                file.LastWriteTimeUtc.Ticks != index.SourceWriteUtcTicks)
                return null;
            return index;
        }
        catch (Exception ex) when (ex is JsonException ||
                                   ex is IOException ||
                                   ex is UnauthorizedAccessException)
        {
            // Corrupt/stale sidecars must never prevent opening the PSF.
            return null;
        }
    }

    private static void Save(string psfPath, TraceArchiveIndex index)
    {
        string indexPath = IndexPathFor(psfPath);
        string tempPath = indexPath + ".tmp";
        string json = JsonConvert.SerializeObject(index, Formatting.None);
        File.WriteAllText(tempPath, json, new UTF8Encoding(false));
        if (File.Exists(indexPath))
            File.Replace(tempPath, indexPath, null);
        else
            File.Move(tempPath, indexPath);
    }

    private static TraceArchiveIndex Build(string psfPath)
    {
        var file = new FileInfo(psfPath);
        long sourceLength = file.Length;
        long sourceWriteUtcTicks = file.LastWriteTimeUtc.Ticks;
        byte[] data = File.ReadAllBytes(psfPath);
        PsfDocument document = PsfReader.Parse(data);
        List<PsfRecord> records =
            document.ReadRecordsFrom(document.EventDataOffset, out _);
        if (records.Count == 0)
            throw new InvalidOperationException("PSF archive contains no events.");

        // Pass 1: timestamps and the final object metadata. Using final
        // metadata for every checkpoint matches the whole-file projector
        // (which also observes all records before creating actors).
        var converter = new PsfTimestampConverter(document.Header.Timestamp);
        var times = new double[records.Count];
        double start = double.PositiveInfinity;
        double end = double.NegativeInfinity;
        var objects = new PsfObjectTable(document.Header.WordWidth);
        foreach (PsfEntry entry in document.Entries)
            objects.ObserveEntry(entry);
        for (int i = 0; i < records.Count; i++)
        {
            double t = converter.ToSeconds(records[i].RawTimestamp);
            times[i] = t;
            if (t < start) start = t;
            if (t > end) end = t;
            objects.Observe(records[i]);
        }
        objects.FillPrioritiesFromEntryStates();

        double[] recordTimes = times;
        TraceArchiveInfo infoForSections = new TraceArchiveInfo
        {
            StartSeconds = start,
            EndSeconds = end,
            RecordCount = records.Count,
            RecordTimes = recordTimes,
        };
        List<TraceSection> sections = infoForSections.CreateSections(
            TraceArchive.DefaultSectionSeconds, TraceArchive.DefaultSectionRecords);

        // Pass 2: capture the state before each section's first record. The
        // current actor follows the same lightweight switch rule as the
        // ranged projector; timestamp state captures wrap counters as well.
        var checkpoints = new List<TraceIndexCheckpoint>();
        var stateConverter = new PsfTimestampConverter(document.Header.Timestamp);
        ulong current = 2;
        int sectionIndex = 0;
        for (int i = 0; i < records.Count; i++)
        {
            while (sectionIndex < sections.Count &&
                   sections[sectionIndex].StartRecordIndex == i)
            {
                TraceSection section = sections[sectionIndex];
                checkpoints.Add(new TraceIndexCheckpoint
                {
                    Time = section.StartSeconds,
                    FileOffset = records[i].Offset,
                    CurrentHandle = current,
                    TimestampState = stateConverter.CaptureState(),
                });
                sectionIndex++;
            }

            stateConverter.ToSeconds(records[i].RawTimestamp);
            PsfRecord record = records[i];
            if ((record.Code == 0x033 || record.Code == 0x034 ||
                 record.Code == 0x035 || record.Code == 0x036 ||
                 record.Code == 0x037) && record.Params.Length > 0)
            {
                current = record.Params[0];
            }
        }
        if (checkpoints.Count != sections.Count)
            throw new InvalidOperationException(
                "Could not build archive checkpoints for every section.");

        return new TraceArchiveIndex
        {
            Version = TraceArchiveIndex.CurrentVersion,
            SourceLength = sourceLength,
            SourceWriteUtcTicks = sourceWriteUtcTicks,
            EventDataOffset = document.EventDataOffset,
            StartSeconds = start,
            EndSeconds = end,
            RecordCount = records.Count,
            Objects = objects.ExportMetadata().ToList(),
            Sections = sections,
            Checkpoints = checkpoints,
        };
    }
}
