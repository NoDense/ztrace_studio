using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
    public List<PsfObjectState> Objects { get; set; } = new();
    public PsfProjectorCheckpointState State { get; set; }
}

public sealed class TraceFragmentStartState
{
    public ulong Handle { get; set; }
    public double Start { get; set; }
}

/// <summary>
/// Scheduler context carried across a checkpoint. IsrStack is stored
/// bottom-to-top; FragmentStarts holds the open fragment's start for each
/// actor. Instance tracker/heap state is not part of this schema yet.
/// </summary>
public sealed class PsfProjectorCheckpointState
{
    public List<ulong> IsrStack { get; set; } = new();
    public List<TraceFragmentStartState> FragmentStarts { get; set; } = new();
    public TraceInstanceTrackerState Instances { get; set; }
    public TraceHeapTrackerState Heaps { get; set; }
}

public sealed class TraceSequenceState
{
    public int Core { get; set; }
    public int Sequence { get; set; }
}

/// <summary>
/// Builder state at the last completely consumed record of a live-capture
/// snapshot. A non-null Resume on TraceArchiveIndex marks a partial sidecar;
/// opening it lets the streaming builder continue from SourceLength instead
/// of rebuilding from the first PSF byte.
/// </summary>
public sealed class TraceArchiveResumeState
{
    public int RecordCount { get; set; }
    public double StartTime { get; set; }
    public double LastRecordTime { get; set; }
    public double SectionStartTime { get; set; }
    public int SectionStartRecordIndex { get; set; }
    public int SectionRecordCount { get; set; }
    public ulong CurrentHandle { get; set; }
    public double? StatsBusyStart { get; set; }
    public PsfTimestampState TimestampState { get; set; }
    public List<PsfObjectState> Objects { get; set; } = new();
    public PsfProjectorCheckpointState State { get; set; }
    public List<TraceSequenceState> LastSequence { get; set; } = new();
}

/// <summary>
/// Persisted sidecar for a finished PSF. It is disposable derived data:
/// delete it or change the PSF and it is rebuilt from the PSF itself.
/// </summary>
public sealed class TraceArchiveIndex
{
    public const int CurrentVersion = 8;

    public int Version { get; set; } = CurrentVersion;
    public long SourceLength { get; set; }
    public long SourceWriteUtcTicks { get; set; }
    public int EventDataOffset { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public int RecordCount { get; set; }
    public List<TraceSection> Sections { get; set; } = new();
    public List<TraceIndexCheckpoint> Checkpoints { get; set; } = new();
    public TraceArchiveResumeState Resume { get; set; }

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
        bool needsSave = false;
        if (index != null && index.Resume != null)
        {
            try
            {
                index = ResumeAndFinish(psfPath, index);
                needsSave = true;
            }
            catch (Exception ex) when (ex is IOException ||
                                       ex is InvalidDataException ||
                                       ex is InvalidOperationException ||
                                       ex is ArgumentException ||
                                       ex is JsonException ||
                                       ex is UnauthorizedAccessException)
            {
                // A truncated/hand-edited sidecar must never block the PSF.
                index = null;
            }
        }
        if (index == null)
        {
            index = Build(psfPath);
            needsSave = true;
        }
        if (needsSave)
        {
            try
            {
                SaveIndex(psfPath, index);
            }
            catch (IOException)
            {
                // The PSF remains readable without its disposable sidecar.
            }
            catch (UnauthorizedAccessException)
            {
                // Same: rebuild on the next request if the folder becomes writable.
            }
        }
        return index;
    }

    private static TraceArchiveIndex TryLoad(string psfPath)
    {
        string indexPath = IndexPathFor(psfPath);
        if (!File.Exists(indexPath)) return null;
        try
        {
            byte[] raw = File.ReadAllBytes(indexPath);
            string json;
            if (raw.Length >= 2 && raw[0] == 0x1f && raw[1] == 0x8b)
            {
                using var compressed = new MemoryStream(raw);
                using var gzip = new GZipStream(compressed,
                    CompressionMode.Decompress);
                using var reader = new StreamReader(gzip, Encoding.UTF8);
                json = reader.ReadToEnd();
            }
            else
            {
                json = Encoding.UTF8.GetString(raw);
            }
            TraceArchiveIndex index = JsonConvert.DeserializeObject<
                TraceArchiveIndex>(json);
            if (index == null || index.Version != TraceArchiveIndex.CurrentVersion ||
                index.Checkpoints == null ||
                index.Sections == null || index.Checkpoints.Count == 0 ||
                index.Checkpoints.Count != index.Sections.Count ||
                index.RecordCount <= 0 || index.EventDataOffset <= 0)
                return null;
            foreach (TraceIndexCheckpoint checkpoint in index.Checkpoints)
            {
                if (checkpoint == null || checkpoint.TimestampState == null ||
                    checkpoint.Objects == null || checkpoint.State == null ||
                    checkpoint.State.Instances == null ||
                    checkpoint.State.Heaps == null ||
                    checkpoint.FileOffset <= 0 ||
                    checkpoint.Time < 0)
                    return null;
            }
            if (index.Resume != null)
            {
                TraceArchiveResumeState r = index.Resume;
                if (r.TimestampState == null || r.Objects == null ||
                    r.State == null || r.State.Instances == null ||
                    r.State.Heaps == null || r.LastSequence == null)
                    return null;
            }

            var file = new FileInfo(psfPath);
            if (!file.Exists) return null;
            if (index.Resume != null)
            {
                // A periodic live snapshot stores only a consumed prefix.
                // The appended tail will be replayed from SourceLength.
                if (index.SourceLength < index.EventDataOffset ||
                    file.Length < index.SourceLength)
                    return null;
            }
            else if (file.Length != index.SourceLength ||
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

    private static TraceArchiveIndex ResumeAndFinish(string psfPath,
        TraceArchiveIndex partial)
    {
        using PsfRecordStream stream = PsfRecordStream.Open(psfPath);
        stream.Seek(partial.SourceLength);
        TraceArchiveIndexBuilder builder = TraceArchiveIndexBuilder.Resume(
            stream.Header, stream.Entries, stream.EventDataOffset, partial);
        stream.ReadAvailable(builder.Consume);
        TraceArchiveIndex index = builder.Finish();
        var file = new FileInfo(psfPath);
        file.Refresh();
        index.SourceLength = file.Length;
        index.SourceWriteUtcTicks = file.LastWriteTimeUtc.Ticks;
        return index;
    }

    public static void SaveIndex(string psfPath, TraceArchiveIndex index)
    {
        string indexPath = IndexPathFor(psfPath);
        string tempPath = indexPath + ".tmp";
        string json = JsonConvert.SerializeObject(index, Formatting.None);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        using (var file = File.Create(tempPath))
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
        {
            gzip.Write(bytes, 0, bytes.Length);
        }
        if (File.Exists(indexPath))
            File.Replace(tempPath, indexPath, null);
        else
            File.Move(tempPath, indexPath);
    }

    private static TraceArchiveIndex Build(string psfPath)
    {
        var file = new FileInfo(psfPath);
        using PsfRecordStream stream = PsfRecordStream.Open(psfPath);
        var builder = new TraceArchiveIndexBuilder(stream.Header, stream.Entries,
            stream.EventDataOffset);
        stream.ReadAvailable(builder.Consume);
        TraceArchiveIndex index = builder.Finish();
        // Capture the source identity after the scan; the final writer closes
        // before indexing in normal Disconnect flow.
        file.Refresh();
        index.SourceLength = file.Length;
        index.SourceWriteUtcTicks = file.LastWriteTimeUtc.Ticks;
        return index;
    }
}
