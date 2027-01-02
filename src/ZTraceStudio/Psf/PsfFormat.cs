using System;
using System.Collections.Generic;

namespace ZTraceStudio.Psf;

public enum PsfParamDataType
{
    Handle,
    TimeoutInOsTicks,
    TimestampInOsTicks,
    Int32,
    UInt32,
    NegInt32,
    StringHandle,
    String,
    SpecialHandle,
    IPv4Address,
    IPv4AddressNO,
    KnownObjectId,
}

public enum PsfParamUsage
{
    Arg,
    Return,
    StateAfter,
    Channel,
    Message,
    PrintfArgStart,
    Actor,
    Priority,
    Timestamp,
    ReturnStatus,
    ObjectName,
}

public enum PsfObjectKind
{
    Unknown,
    Thread,
    Isr,
    Mutex,
    Semaphore,
    MessageQueue,
    Other,
}

public sealed class PsfTimestampConfig
{
    public uint Type;
    public uint Frequency;
    public uint Period;
    public uint Wraparounds;
    public uint OsTickHz;
    public uint LatestTimestamp;
    public uint OsTickCount;
}

public sealed class PsfHeader
{
    public uint Magic;
    public ushort Version;
    public ushort Platform;
    public uint Options;
    public int Cores = 1;
    public int StreamType;
    public uint IsrThreshold;
    public string PlatformCfg = "";
    public ushort CfgPatch;
    public byte CfgMinor;
    public byte CfgMajor;
    public PsfTimestampConfig Timestamp = new();
    public bool Swap;

    public bool Is64Bit => (Options & 8) != 0;
    public int WordWidth => Is64Bit ? 8 : 4;
    public string PlatformVersion =>
        $"{PlatformCfg}-v{CfgMajor}.{CfgMinor}.{CfgPatch}";
}

public sealed class PsfEntry
{
    public ulong Handle;
    public ulong[] States = Array.Empty<ulong>();
    public uint Options;
    public string Symbol = "";

    public bool IsExtension => (Options & 0x40000000) != 0;
}

public sealed class PsfRecord
{
    public long Offset;
    public int Code;
    public int ParamWordCount;
    public ushort EventCount;
    public int Core;
    public int Sequence;
    public uint RawTimestamp;
    public ulong[] Params = Array.Empty<ulong>();
}

/// <summary>
/// Actor identity retained across live-buffer trims. The entry table and
/// thread-init records may be cut; seeding the object table with this cache
/// keeps every actor lane in the model.
/// </summary>
public sealed class PsfActorInfo
{
    public ulong Handle;
    public string Name = "";
    public PsfObjectKind Kind;
    public int? Priority;
    public int? StackSize;
}

/// <summary>
/// Parsed-record cache for live incremental parsing. When the retained byte
/// prefix is unchanged (same header/entry table and records), a refresh only
/// parses records after <see cref="ParsedLength"/>; a session restart or
/// history trim changes the prefix and invalidates the cache.
/// </summary>
public sealed class PsfRecordCache
{
    public List<PsfRecord> Records = new();
    public int ParsedLength;
    public ulong PrefixHash;
    public int EventDataOffset;

    public void Clear()
    {
        Records = new List<PsfRecord>();
        ParsedLength = 0;
        PrefixHash = 0;
        EventDataOffset = 0;
    }
}

public sealed class PsfLoadOptions
{
    public bool IncludeBusyWaitEvents;
    public bool IncludeGenericSyscallEvents;
    public int MaxEventLabels = 20000;

    // Live capture follows the newest data, so when the label budget is
    // reached the oldest labels are dropped instead of the newest.
    public bool KeepLatestLabels;

    // Live history trimming drops the session's thread-name events; the
    // session fills this cache after each parse and feeds it back in.
    public IDictionary<ulong, string> ActorNameCache;

    // Full actor identity (kind/priority/stack) retained across live trims.
    public IDictionary<ulong, PsfActorInfo> ActorCache;

    // Event Log rows are built for every record, independently of the
    // Trace View label budget above.
    public int MaxLogEntries = 500000;
    public bool KeepLatestLogEntries;
    public bool Strict;

    // Optional live record cache; file loads leave this null.
    public PsfRecordCache RecordCache;

    // Optional inclusive time window in seconds. The projector still scans
    // the PSF (stage 1), but only retains labels, fragments, instances and
    // logs for this window. Used by TraceArchive for section replay.
    public double? RangeStartSeconds;
    public double? RangeEndSeconds;
    // Non-final archive sections use a half-open end: the first record of the
    // next section has exactly that timestamp and belongs to the next section.
    public bool RangeEndInclusive = true;

    // Resolves function addresses carried by Percepio "fn" user events to
    // names from the firmware ELF. Null keeps the raw hex addresses visible.
    public Func<ulong, string> FunctionSymbols;

    // Seeded by TraceArchive when loading a slice whose first record starts
    // at an index checkpoint. Null keeps normal whole-file semantics.
    public PsfProjectionSeed InitialState;
}

/// <summary>
/// State needed to continue projection at an index checkpoint without
/// scanning the records before it: the running actor, timestamp converter
/// wraps and object metadata.
/// </summary>
public sealed class PsfProjectionSeed
{
    public ulong CurrentHandle { get; set; } = 2;
    public PsfTimestampState TimestampState { get; set; }
    public PsfObjectState[] Objects { get; set; }
    public PsfProjectorCheckpointState State { get; set; }
}

public sealed class PsfLoadResult
{
    public Model.DemoTrace Trace;
    public List<string> Warnings = new();
    public int RecordCount;
    public int LabelCount;

    // Original PSF bytes when the result came from a file or a byte buffer;
    // File > Save Trace As writes these back unchanged.
    public byte[] RawBytes;

    // Non-null when the source was a .psfs snapshot ring buffer.
    public PsfSnapshotInfo Snapshot;

    // Handle -> actor name learned while projecting, for live name caching.
    public Dictionary<ulong, string> ActorNames = new();

    // Handle -> full actor identity, for live-buffer trim retention.
    public Dictionary<ulong, PsfActorInfo> ActorInfo = new();
}

public sealed class PsfSnapshotCoreInfo
{
    public int Core;
    public uint Head;
    public uint Tail;
    public uint Size;
    public uint Options;
    public uint DroppedEvents;
    public uint Free;
    public uint Slack;
    public uint NextHead;
    public uint TimerWraparounds;
    public uint Reserved;
    public uint Pointer;
    public int RetainedBytes;
    public int FirstSequence;
    public int LastSequence;
    public bool Wrapped;
    public bool Empty;
}

public sealed class PsfSnapshotInfo
{
    public int StartMarkerOffset;
    public int EndMarkerOffset;
    public int PayloadOffset;
    public int PayloadLength;
    public int MultiCoreBufferSize;
    public int CoreCount;
    public List<PsfSnapshotCoreInfo> Cores = new();
}
