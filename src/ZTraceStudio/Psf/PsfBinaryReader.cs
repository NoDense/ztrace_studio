using System;
using System.Text;

namespace ZTraceStudio.Psf;

public sealed class PsfBinaryReader
{
    private readonly byte[] _data;

    public PsfBinaryReader(byte[] data)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
    }

    public bool Swap;
    public int Position;
    public int Length => _data.Length;
    public int Remaining => _data.Length - Position;

    public byte PeekByte() => _data[Position];
    public void Seek(int position) => Position = position;

    public byte U8()
    {
        if (Position >= _data.Length) throw new InvalidOperationException("PSF EOF");
        return _data[Position++];
    }

    public ushort U16()
    {
        if (Position + 2 > _data.Length) throw new InvalidOperationException("PSF EOF");
        ushort value = (ushort)(_data[Position] | (_data[Position + 1] << 8));
        Position += 2;
        return Swap ? (ushort)((value >> 8) | (value << 8)) : value;
    }

    public uint U32()
    {
        if (Position + 4 > _data.Length) throw new InvalidOperationException("PSF EOF");
        uint value = (uint)(_data[Position]
            | (_data[Position + 1] << 8)
            | (_data[Position + 2] << 16)
            | (_data[Position + 3] << 24));
        Position += 4;
        return Swap ? Reverse32(value) : value;
    }

    public ulong U64()
    {
        if (Position + 8 > _data.Length) throw new InvalidOperationException("PSF EOF");
        ulong value = 0;
        for (int i = 0; i < 8; i++)
        {
            value |= (ulong)_data[Position + i] << (8 * i);
        }
        Position += 8;
        return Swap ? Reverse64(value) : value;
    }

    public ulong Word(int width) => width == 8 ? U64() : U32();

    public byte[] Bytes(int count)
    {
        if (count < 0 || Position + count > _data.Length)
            throw new InvalidOperationException("PSF EOF");
        var bytes = new byte[count];
        Array.Copy(_data, Position, bytes, 0, count);
        Position += count;
        return bytes;
    }

    public string FixedUtf8(int count)
    {
        var bytes = Bytes(count);
        int len = Array.IndexOf(bytes, (byte)0);
        if (len < 0) len = bytes.Length;
        return Encoding.UTF8.GetString(bytes, 0, len);
    }

    private static uint Reverse32(uint value)
    {
        return (value >> 24) | ((value >> 8) & 0xFF00) |
               ((value << 8) & 0xFF0000) | (value << 24);
    }

    private static ulong Reverse64(ulong value)
    {
        return ((ulong)Reverse32((uint)value) << 32) |
               Reverse32((uint)(value >> 32));
    }
}
