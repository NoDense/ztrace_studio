using System;
using System.Collections.Generic;
using System.IO;

namespace ZTraceStudio.Psf;

/// <summary>
/// Incremental record scanner for a flat PSF that is still growing. It reads
/// bounded chunks from disk, reuses PsfDocument's record parser, and keeps
/// only the incomplete tail bytes between calls. This is the streaming
/// counterpart of PsfReader.Parse + PsfDocument.ReadRecordsFrom for files that
/// must not be materialised as one byte[] (multi-GB archives, live capture).
/// </summary>
public sealed class PsfRecordStream : IDisposable
{
    private const int ReadChunkBytes = 1024 * 1024;
    private const int PrefixBytes = 256 * 1024;
    private readonly string _path;
    private readonly PsfHeader _header;
    private readonly List<PsfEntry> _entries;
    private byte[] _pending = Array.Empty<byte>();

    /// <summary>Absolute file offset of the next unparsed byte.</summary>
    public long NextOffset { get; private set; }

    public PsfHeader Header => _header;
    public IReadOnlyList<PsfEntry> Entries => _entries;
    public int EventDataOffset { get; }

    /// <summary>
    /// Moves to a known record boundary (used when resuming a partial
    /// live-index snapshot).
    /// </summary>
    public void Seek(long offset)
    {
        if (offset < EventDataOffset)
            throw new ArgumentOutOfRangeException(nameof(offset));
        NextOffset = offset;
        _pending = Array.Empty<byte>();
    }

    private PsfRecordStream(string path, PsfHeader header,
        List<PsfEntry> entries, int eventDataOffset)
    {
        _path = path;
        _header = header;
        _entries = entries;
        EventDataOffset = eventDataOffset;
        NextOffset = eventDataOffset;
    }

    public static PsfRecordStream Open(string path)
    {
        // Try progressively larger prefixes until header + entry table fit.
        // In practice the prefix is tiny; this avoids reading a multi-GB file
        // just to discover EventDataOffset.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        long length = stream.Length;
        if (length < 0x48) throw new InvalidDataException("PSF file too small");
        long size = Math.Min(length, PrefixBytes);
        while (true)
        {
            var prefix = new byte[(int)size];
            stream.Position = 0;
            ReadExactly(stream, prefix, 0, prefix.Length);
            try
            {
                PsfDocument document = PsfReader.Parse(prefix);
                return new PsfRecordStream(path, document.Header,
                    new List<PsfEntry>(document.Entries),
                    document.EventDataOffset);
            }
            catch (Exception ex) when (ex is InvalidOperationException ||
                                       ex is NotSupportedException)
            {
                if (size >= length) throw;
                size = Math.Min(length, size * 2);
            }
        }
    }

    /// <summary>
    /// Reads and parses all complete records currently present in the file.
    /// Records are delivered in file order; an incomplete trailing record is
    /// left in the pending buffer for the next call. The caller should only
    /// consume the stream from one thread at a time.
    /// </summary>
    public void ReadAvailable(Action<PsfRecord> sink)
    {
        using var stream = new FileStream(_path, FileMode.Open,
            FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = stream.Length;
        while (NextOffset + _pending.Length < length)
        {
            long remaining = length - (NextOffset + _pending.Length);
            int count = (int)Math.Min(ReadChunkBytes, remaining);
            var append = new byte[count];
            stream.Position = NextOffset + _pending.Length;
            ReadExactly(stream, append, 0, count);
            AppendPending(append, count);
            ParsePending(sink);
        }
    }

    private void AppendPending(byte[] bytes, int count)
    {
        if (_pending.Length == 0)
        {
            _pending = new byte[count];
            Array.Copy(bytes, _pending, count);
            return;
        }
        var merged = new byte[_pending.Length + count];
        Array.Copy(_pending, merged, _pending.Length);
        Array.Copy(bytes, 0, merged, _pending.Length, count);
        _pending = merged;
    }

    private void ParsePending(Action<PsfRecord> sink)
    {
        if (_pending.Length == 0) return;
        // PsfDocument only needs the event bytes when an explicit start/end
        // offset is used; its header/entries are not re-parsed here.
        var document = new PsfDocument(_pending, _header, _entries, 0);
        List<PsfRecord> records = document.ReadRecordsFrom(0, out int end);
        foreach (PsfRecord record in records)
        {
            record.Offset += NextOffset;
            sink(record);
        }
        if (end > 0)
        {
            int remain = _pending.Length - end;
            if (remain > 0) Array.Copy(_pending, end, _pending, 0, remain);
            _pending = remain == 0
                ? Array.Empty<byte>()
                : Slice(_pending, remain);
            NextOffset += end;
        }
        // A corrupt/huge partial record must not grow memory forever.
        if (_pending.Length > 16 * 1024 * 1024)
            throw new InvalidDataException("PSF record exceeds the pending buffer limit.");
    }

    private static byte[] Slice(byte[] data, int length)
    {
        var copy = new byte[length];
        Array.Copy(data, copy, length);
        return copy;
    }

    private static void ReadExactly(Stream stream, byte[] buffer, int offset,
        int count)
    {
        while (count > 0)
        {
            int read = stream.Read(buffer, offset, count);
            if (read <= 0) throw new EndOfStreamException("Unexpected end of PSF");
            offset += read;
            count -= read;
        }
    }

    public void Dispose()
    {
        _pending = Array.Empty<byte>();
    }
}
