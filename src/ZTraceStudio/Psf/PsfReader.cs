using System;
using System.Collections.Generic;
using System.IO;

namespace ZTraceStudio.Psf;

public sealed class PsfDocument
{
    private readonly byte[] _data;

    public PsfDocument(byte[] data, PsfHeader header,
        List<PsfEntry> entries, int eventDataOffset,
        PsfSnapshotInfo snapshot = null)
    {
        _data = data;
        Header = header;
        Entries = entries;
        EventDataOffset = eventDataOffset;
        Snapshot = snapshot;
    }

    public PsfHeader Header { get; }
    public IReadOnlyList<PsfEntry> Entries { get; }
    public int EventDataOffset { get; }
    public PsfSnapshotInfo Snapshot { get; }
    public byte[] Data => _data;

    public IEnumerable<PsfRecord> ReadRecords() =>
        ReadRecordsFrom(EventDataOffset, out _);

    /// <summary>
    /// Parses complete records starting at <paramref name="position"/> and
    /// returns the byte offset after the last complete record. The live
    /// session uses this to append only newly arrived records when the
    /// retained prefix is unchanged.
    /// </summary>
    public List<PsfRecord> ReadRecordsFrom(int position,
        out int endPosition)
    {
        var records = new List<PsfRecord>();
        endPosition = position;
        var r = new PsfBinaryReader(_data)
        {
            Position = position,
            Swap = Header.Swap,
        };
        int wordWidth = Header.WordWidth;

        while (r.Position + 8 <= r.Length)
        {
            int offset = r.Position;
            ushort eventId = r.U16();

            if (eventId == 0)
            {
                // Zero padding between blocks (not present in the demo .psf,
                // but supported by the official reader).
                while (r.Position < r.Length && r.PeekByte() == 0)
                {
                    r.Position++;
                }
                if (r.Position + 8 > r.Length) return records;
                offset = r.Position;
                eventId = r.U16();
            }

            int code = eventId & 0x0FFF;
            int paramCount = eventId >> 12;
            int recordEnd = r.Position + 2 + 4 + paramCount * wordWidth;
            if (recordEnd > r.Length) return records;

            ushort count = r.U16();
            uint rawTimestamp = r.U32();
            var parameters = new ulong[paramCount];
            for (int i = 0; i < paramCount; i++)
            {
                parameters[i] = r.Word(wordWidth);
            }

            int core = 0;
            int sequence = count;
            if (Header.Cores > 1)
            {
                core = count >> 12;
                sequence = count & 0x0FFF;
            }

            records.Add(new PsfRecord
            {
                Offset = offset,
                Code = code,
                ParamWordCount = paramCount,
                EventCount = count,
                Core = core,
                Sequence = sequence,
                RawTimestamp = rawTimestamp,
                Params = parameters,
            });
            endPosition = r.Position;
        }
        return records;
    }
}

public static class PsfReader
{
    public static PsfDocument Parse(byte[] data)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (data.Length < 0x48) throw new InvalidDataException("PSF file too small");

        var r = new PsfBinaryReader(data);
        uint rawMagic = r.U32();
        if (rawMagic == 0x00465350)
        {
            r.Swap = true;
            r.Seek(0);
            rawMagic = r.U32();
        }
        if (rawMagic != 0x50534600)
            throw new InvalidDataException("Not a Percepio PSF stream");

        var header = new PsfHeader { Magic = rawMagic };
        header.Version = r.U16();
        header.Platform = r.U16();
        header.Options = r.U32();
        if (header.Version > 14)
            throw new NotSupportedException($"PSF v{header.Version}");
        if (header.Version < 10)
            throw new NotSupportedException("PSF v<10 is not supported");

        uint packed = r.U32();
        header.Cores = (int)(packed & 0xFF);
        if (header.Cores <= 0) header.Cores = 1;
        header.StreamType = (int)((packed >> 8) & 0xFF);
        header.IsrThreshold = r.U32();

        if (header.Version < 13)
        {
            header.PlatformCfg = r.FixedUtf8(8);
            header.CfgPatch = r.U16();
            header.CfgMinor = r.U8();
            header.CfgMajor = r.U8();
        }
        else
        {
            header.CfgPatch = r.U16();
            header.CfgMinor = r.U8();
            header.CfgMajor = r.U8();
            header.PlatformCfg = r.FixedUtf8(8);
        }
        header.Swap = r.Swap;

        header.Timestamp = ReadTimestamp(r, header.Version);
        var entries = ReadEntryTable(r, header);
        return new PsfDocument(data, header, entries, r.Position);
    }

    private static PsfTimestampConfig ReadTimestamp(PsfBinaryReader r,
        ushort version)
    {
        uint type = r.U32();
        uint a = r.U32();
        uint b = r.U32();
        return new PsfTimestampConfig
        {
            Type = type,
            Frequency = version < 13 ? a : b,
            Period = version < 13 ? b : a,
            Wraparounds = r.U32(),
            OsTickHz = r.U32(),
            LatestTimestamp = r.U32(),
            OsTickCount = r.U32(),
        };
    }

    private static List<PsfEntry> ReadEntryTable(PsfBinaryReader r,
        PsfHeader header)
    {
        int wordWidth = header.WordWidth;
        int count = checked((int)r.Word(wordWidth));
        int symbolSize = checked((int)r.Word(wordWidth));
        int stateCount = checked((int)r.Word(wordWidth));

        if (count < 0 || count > 1_000_000)
            throw new InvalidDataException("Invalid PSF entry count");
        if (symbolSize < 0 || symbolSize > 4096)
            throw new InvalidDataException("Invalid PSF symbol size");
        if (stateCount < 0 || stateCount > 64)
            throw new InvalidDataException("Invalid PSF state count");
        long minEntryBytes = (long)wordWidth * (1 + stateCount) + 4;
        if (count > 0 && minEntryBytes * count > r.Remaining)
        {
            // The announced entry count must fit the remaining bytes;
            // otherwise a malformed header can force a huge allocation.
            throw new InvalidDataException(
                "PSF entry table exceeds the file size");
        }

        var entries = new List<PsfEntry>(count);
        for (int i = 0; i < count; i++)
        {
            var entry = new PsfEntry
            {
                Handle = r.Word(wordWidth),
                States = new ulong[stateCount],
            };
            for (int j = 0; j < stateCount; j++)
            {
                entry.States[j] = r.Word(wordWidth);
            }
            entry.Options = r.U32();
            entry.Symbol = r.FixedUtf8(symbolSize);
            entries.Add(entry);
        }
        return entries;
    }
}
