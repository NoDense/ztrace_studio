using System;
using System.Collections.Generic;
using System.IO;

namespace ZTraceStudio.Psf;

/// <summary>
/// Reads Percepio .psfs snapshot files: a PSF v14 ring-buffer memory image
/// with START/END markers around a TraceRingBuffer_t payload. The retained
/// per-core ring segments are unwrapped into a flat record stream and then
/// handed to the normal projector.
/// </summary>
public static class PsfSnapshotReader
{
    private static readonly byte[] StartMarkers =
        { 0x05, 0x06, 0x07, 0x08, 0x75, 0x76, 0x77, 0x78,
          0xF5, 0xF6, 0xF7, 0xF8 };
    private static readonly byte[] EndMarkers =
        { 0x0A, 0x0B, 0x0C, 0x0D, 0x71, 0x72, 0x73, 0x74,
          0xF1, 0xF2, 0xF3, 0xF4 };

    // TraceEventBuffer_t on a 32-bit target: ten u32 fields + pointer.
    private const int EventBufferHeaderSize = 44;

    public static bool HasFlatMagic(byte[] data)
    {
        if (data == null || data.Length < 4) return false;
        return ReadU32At(data, 0, false) == 0x50534600 ||
               ReadU32At(data, 0, true) == 0x50534600;
    }

    /// <summary>
    /// Finds a valid START marker with an END marker after it. Raw RAM dumps
    /// can contain stale copies, so every candidate header is validated and
    /// the largest plausible payload wins.
    /// </summary>
    public static bool TryLocate(byte[] data, out int start, out int end)
    {
        start = -1;
        end = -1;
        int bestLength = -1;
        if (data == null) return false;

        for (int i = 0; i + StartMarkers.Length + 0x48 <= data.Length; i++)
        {
            if (!Matches(data, i, StartMarkers)) continue;

            int payload = i + StartMarkers.Length;
            if (!LooksLikeHeader(data, payload)) continue;

            int endAt = FindMarker(data, EndMarkers, payload);
            if (endAt < 0) continue;

            int length = endAt - payload;
            if (length <= bestLength) continue;
            bestLength = length;
            start = i;
            end = endAt;
        }

        return start >= 0;
    }

    public static PsfDocument Read(byte[] data)
    {
        if (!TryLocate(data, out int start, out int end))
        {
            throw new InvalidDataException(
                "Not a Percepio PSF snapshot (no valid START/END markers)");
        }

        int payloadOffset = start + StartMarkers.Length;
        int payloadLength = end - payloadOffset;
        var payload = new byte[payloadLength];
        Array.Copy(data, payloadOffset, payload, 0, payloadLength);

        PsfDocument parsed = PsfReader.Parse(payload);
        PsfHeader header = parsed.Header;
        if (header.WordWidth == 8)
        {
            throw new NotSupportedException(
                "64-bit PSF snapshots are not supported yet");
        }
        if (header.Cores > 1)
        {
            throw new NotSupportedException(
                $"Multi-core snapshots are not supported yet " +
                $"({header.Cores} cores)");
        }

        var reader = new PsfBinaryReader(payload)
        {
            Position = parsed.EventDataOffset,
            Swap = header.Swap,
        };
        uint multiCoreSize = reader.U32();
        int flatStart = parsed.EventDataOffset + 4;
        int cores = Math.Max(1, header.Cores);
        long perCoreLong = (multiCoreSize / (uint)cores / 4u) * 4u;
        if (perCoreLong <= EventBufferHeaderSize ||
            perCoreLong > int.MaxValue)
        {
            throw new InvalidDataException(
                "Invalid PSF snapshot ring-buffer layout");
        }
        int perCore = (int)perCoreLong;
        // Compare in long: flatStart + perCore can overflow int for a
        // crafted MultiCoreBufferSize near int.MaxValue, which would make
        // the payload check pass and then allocate a multi-gigabyte ring.
        if ((long)flatStart + perCore > payload.Length)
        {
            throw new InvalidDataException(
                "Invalid PSF snapshot ring-buffer layout");
        }

        var snapshot = new PsfSnapshotInfo
        {
            StartMarkerOffset = start,
            EndMarkerOffset = end,
            PayloadOffset = payloadOffset,
            PayloadLength = payloadLength,
            MultiCoreBufferSize = (int)multiCoreSize,
            CoreCount = cores,
        };

        // Phase 1: the fixture and the Zephyr demo are single-core. The
        // per-core slice math is kept so multi-core can be enabled later.
        var core = ReadCore(payload, flatStart, perCore, 0, header.Swap);
        snapshot.Cores.Add(core);
        if (core.Empty || core.RetainedBytes == 0)
        {
            throw new InvalidDataException("PSF snapshot ring buffer is empty");
        }

        byte[] linear = UnwrapCore(payload, flatStart, perCore, core);

        TimestampScan scan = ScanRecords(linear, header.Swap,
            header.Timestamp.Type);
        if (scan.TrailingNonZero > 0)
        {
            throw new InvalidDataException(
                $"PSF snapshot stream has {scan.TrailingNonZero} trailing bytes");
        }

        uint ringWraps = Math.Max(core.TimerWraparounds,
            header.Timestamp.Wraparounds);
        uint observed = (uint)scan.Wraps;
        header.Timestamp.Wraparounds = ringWraps > observed
            ? ringWraps - observed
            : 0u;

        core.FirstSequence = scan.FirstSequence;
        core.LastSequence = scan.LastSequence;

        return new PsfDocument(linear, header,
            new List<PsfEntry>(parsed.Entries), 0, snapshot);
    }

    private static PsfSnapshotCoreInfo ReadCore(byte[] payload, int flatStart,
        int perCore, int coreIndex, bool swap)
    {
        var reader = new PsfBinaryReader(payload)
        {
            Position = flatStart + coreIndex * perCore,
            Swap = swap,
        };
        var info = new PsfSnapshotCoreInfo
        {
            Core = coreIndex,
            Head = reader.U32(),
            Tail = reader.U32(),
            Size = reader.U32(),
            Options = reader.U32(),
            DroppedEvents = reader.U32(),
            Free = reader.U32(),
            Slack = reader.U32(),
            NextHead = reader.U32(),
            TimerWraparounds = reader.U32(),
            Reserved = reader.U32(),
            Pointer = reader.U32(),
        };

        int dataCapacity = perCore - EventBufferHeaderSize;
        if (info.Size > (uint)dataCapacity) info.Size = (uint)dataCapacity;
        info.Empty = info.Head == info.Tail;
        info.Wrapped = info.Head < info.Tail;
        if (info.Head > info.Size || info.Tail > info.Size)
        {
            throw new InvalidDataException(
                "Invalid PSF snapshot ring head/tail");
        }

        if (info.Empty)
        {
            info.RetainedBytes = 0;
        }
        else if (!info.Wrapped)
        {
            info.RetainedBytes = (int)(info.Head - info.Tail);
        }
        else
        {
            uint end1 = info.Slack <= info.Size &&
                        info.Size - info.Slack > info.Tail
                ? info.Size - info.Slack
                : info.Size;
            info.RetainedBytes = (int)((end1 - info.Tail) + info.Head);
        }

        return info;
    }

    private static byte[] UnwrapCore(byte[] payload, int flatStart,
        int perCore, PsfSnapshotCoreInfo core)
    {
        if (core.Empty || core.RetainedBytes <= 0)
        {
            return Array.Empty<byte>();
        }

        int dataStart = flatStart + core.Core * perCore +
                        EventBufferHeaderSize;
        uint size = core.Size;
        var segments = new List<(uint Offset, uint Length)>();

        if (!core.Wrapped)
        {
            segments.Add((core.Tail, core.Head - core.Tail));
        }
        else
        {
            uint end1 = core.Slack <= size &&
                        size - core.Slack > core.Tail
                ? size - core.Slack
                : size;
            segments.Add((core.Tail, end1 - core.Tail));
            if (core.Head > 0)
            {
                segments.Add((0, core.Head));
            }
        }

        var linear = new byte[core.RetainedBytes];
        int write = 0;
        foreach (var segment in segments)
        {
            if (segment.Length == 0) continue;
            if (segment.Offset + segment.Length > size)
            {
                throw new InvalidDataException(
                    "PSF snapshot ring segment out of bounds");
            }
            Array.Copy(payload, dataStart + (int)segment.Offset,
                linear, write, (int)segment.Length);
            write += (int)segment.Length;
        }
        if (write != linear.Length)
        {
            Array.Resize(ref linear, write);
        }
        return linear;
    }

    private sealed class TimestampScan
    {
        public int Count;
        public int Wraps;
        public int FirstSequence;
        public int LastSequence;
        public int TrailingNonZero;
    }

    /// <summary>
    /// Walks the unwrapped records without allocating parameter arrays and
    /// counts timestamp wraps, so the dump-time wraparound count can be
    /// corrected for a window that starts mid-history.
    /// </summary>
    private static TimestampScan ScanRecords(byte[] data, bool swap,
        uint timestampType)
    {
        var scan = new TimestampScan();
        // Only free-running raw counters can be corrected from the visible
        // window. Decreasing counters wrap upward; OS-timer (3/4) and
        // periodic (5/6) values pack/cycle fields, so their wrap count must
        // stay at the header/ring value instead of being guessed here.
        bool countWraps = timestampType == 1 || timestampType == 2;
        bool decreasing = timestampType == 2;
        int offset = 0;
        uint previous = 0;
        bool seen = false;
        bool first = true;

        while (offset + 8 <= data.Length)
        {
            int recordStart = offset;
            ushort eventId = ReadU16At(data, offset, swap);
            if (eventId == 0)
            {
                while (offset < data.Length && data[offset] == 0) offset++;
                if (offset + 8 > data.Length) break;
                recordStart = offset;
                eventId = ReadU16At(data, offset, swap);
            }

            int paramWords = eventId >> 12;
            int recordSize = 8 + paramWords * 4;
            if (recordStart + recordSize > data.Length) break;

            ushort sequence = ReadU16At(data, recordStart + 2, swap);
            uint raw = ReadU32At(data, recordStart + 4, swap);
            if (first)
            {
                scan.FirstSequence = sequence;
                first = false;
            }
            scan.LastSequence = sequence;

            if (countWraps && seen &&
                (decreasing ? raw > previous : raw < previous))
            {
                scan.Wraps++;
            }
            previous = raw;
            seen = true;

            offset = recordStart + recordSize;
            scan.Count++;
        }

        for (int i = offset; i < data.Length; i++)
        {
            if (data[i] != 0) scan.TrailingNonZero++;
        }
        return scan;
    }

    private static bool LooksLikeHeader(byte[] data, int offset)
    {
        if (offset < 0 || (long)offset + 0x48 > data.Length) return false;
        bool swap = ReadU32At(data, offset, false) != 0x50534600;
        if (ReadU32At(data, offset, swap) != 0x50534600) return false;

        ushort version = ReadU16At(data, offset + 4, swap);
        if (version < 10 || version > 14) return false;

        uint packed = ReadU32At(data, offset + 12, swap);
        int cores = (int)(packed & 0xFF);
        if (cores <= 0 || cores > 64) return false;

        int wordWidth = (ReadU32At(data, offset + 8, swap) & 8) != 0 ? 8 : 4;
        int entryBase = offset + 0x3C;
        if ((long)entryBase + 3L * wordWidth > data.Length) return false;
        ulong slotsRaw = ReadWordAt(data, entryBase, wordWidth, swap);
        ulong symbolSizeRaw = ReadWordAt(data, entryBase + wordWidth,
            wordWidth, swap);
        ulong statesRaw = ReadWordAt(data,
            entryBase + 2 * wordWidth, wordWidth, swap);
        if (slotsRaw > int.MaxValue || symbolSizeRaw > int.MaxValue ||
            statesRaw > int.MaxValue)
        {
            return false;
        }
        int slots = (int)slotsRaw;
        int symbolSize = (int)symbolSizeRaw;
        int states = (int)statesRaw;
        return slots > 0 && slots <= 1_000_000 &&
               symbolSize >= 0 && symbolSize <= 4096 &&
               states >= 0 && states <= 64;
    }

    private static bool Matches(byte[] data, int offset, byte[] marker)
    {
        if (offset + marker.Length > data.Length) return false;
        for (int i = 0; i < marker.Length; i++)
        {
            if (data[offset + i] != marker[i]) return false;
        }
        return true;
    }

    private static int FindMarker(byte[] data, byte[] marker, int from)
    {
        for (int i = from; i + marker.Length <= data.Length; i++)
        {
            if (Matches(data, i, marker)) return i;
        }
        return -1;
    }

    private static ulong ReadWordAt(byte[] data, int offset, int width,
        bool swap)
    {
        return width == 8
            ? ReadU64At(data, offset, swap)
            : ReadU32At(data, offset, swap);
    }

    private static ushort ReadU16At(byte[] data, int offset, bool swap)
    {
        if (offset + 2 > data.Length) throw new EndOfStreamException();
        ushort value = (ushort)(data[offset] | (data[offset + 1] << 8));
        return swap ? (ushort)((value >> 8) | (value << 8)) : value;
    }

    private static uint ReadU32At(byte[] data, int offset, bool swap)
    {
        if (offset + 4 > data.Length) throw new EndOfStreamException();
        uint value = (uint)(data[offset]
            | (data[offset + 1] << 8)
            | (data[offset + 2] << 16)
            | (data[offset + 3] << 24));
        if (!swap) return value;
        return (value >> 24) | ((value >> 8) & 0xFF00) |
               ((value << 8) & 0xFF0000) | (value << 24);
    }

    private static ulong ReadU64At(byte[] data, int offset, bool swap)
    {
        if (offset + 8 > data.Length) throw new EndOfStreamException();
        ulong value = 0;
        for (int i = 0; i < 8; i++)
        {
            value |= (ulong)data[offset + i] << (8 * i);
        }
        if (!swap) return value;
        ulong result = 0;
        for (int i = 0; i < 8; i++)
        {
            result = (result << 8) | (value & 0xFF);
            value >>= 8;
        }
        return result;
    }
}
