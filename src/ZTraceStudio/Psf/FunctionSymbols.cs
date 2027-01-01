using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ZTraceStudio.Psf;

/// <summary>
/// Minimal 32-bit little-endian ELF symbol table lookup for turning the
/// function addresses carried by Percepio "fn" User Events into names.
/// </summary>
public sealed class FunctionSymbols
{
    private readonly (uint Address, uint Size, string Name)[] _symbols;
    private readonly Dictionary<uint, string> _cache = new Dictionary<uint, string>();

    public int Count => _symbols.Length;
    public string FilePath { get; }

    private FunctionSymbols((uint Address, uint Size, string Name)[] symbols,
        string path)
    {
        _symbols = symbols;
        FilePath = path;
    }

    public static FunctionSymbols Load(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        if (data.Length < 52 ||
            data[0] != 0x7f || data[1] != (byte)'E' ||
            data[2] != (byte)'L' || data[3] != (byte)'F')
            throw new InvalidDataException("Not an ELF file.");
        if (data[4] != 1)
            throw new InvalidDataException("Only 32-bit ELF files are supported.");
        if (data[5] != 1)
            throw new InvalidDataException("Only little-endian ELF files are supported.");

        uint sectionOffset = ReadU32(data, 32);
        ushort sectionEntrySize = ReadU16(data, 46);
        ushort sectionCount = ReadU16(data, 48);
        if (sectionEntrySize < 40 || sectionCount == 0 ||
            (long)sectionOffset + (long)sectionEntrySize * sectionCount > data.Length)
            throw new InvalidDataException("Invalid ELF section table.");

        uint symtabOffset = 0, symtabSize = 0, symtabEntrySize = 0;
        uint strtabOffset = 0, strtabSize = 0;
        for (int i = 0; i < sectionCount; i++)
        {
            long section = sectionOffset + (long)i * sectionEntrySize;
            if (ReadU32(data, (int)section + 4) != 2) continue; // SHT_SYMTAB

            symtabOffset = ReadU32(data, (int)section + 16);
            symtabSize = ReadU32(data, (int)section + 20);
            uint link = ReadU32(data, (int)section + 24);
            symtabEntrySize = ReadU32(data, (int)section + 36);
            if (link >= sectionCount) break;

            long strings = sectionOffset + (long)link * sectionEntrySize;
            strtabOffset = ReadU32(data, (int)strings + 16);
            strtabSize = ReadU32(data, (int)strings + 20);
            break;
        }

        if (symtabOffset == 0 || symtabSize == 0 || strtabOffset == 0 ||
            symtabEntrySize < 16 ||
            (long)symtabOffset + symtabSize > data.Length ||
            (long)strtabOffset + strtabSize > data.Length)
            throw new InvalidDataException("ELF has no usable .symtab.");

        var symbols = new List<(uint Address, uint Size, string Name)>();
        uint end = symtabOffset + symtabSize;
        for (uint offset = symtabOffset; offset + 16 <= end;
             offset += symtabEntrySize)
        {
            uint nameOffset = ReadU32(data, (int)offset);
            uint value = ReadU32(data, (int)offset + 4);
            uint size = ReadU32(data, (int)offset + 8);
            byte info = data[(int)offset + 12];
            ushort sectionIndex = ReadU16(data, (int)offset + 14);

            int type = info & 0xf;
            if (type != 2 && type != 10) continue; // STT_FUNC / STT_GNU_IFUNC
            if (sectionIndex == 0 || value == 0 || nameOffset >= strtabSize)
                continue;

            string name = ReadCString(data,
                (int)(strtabOffset + nameOffset),
                (int)(strtabSize - nameOffset));
            if (string.IsNullOrWhiteSpace(name)) continue;
            symbols.Add((value & ~1u, size, name)); // clear Thumb bit
        }

        // Aliases can share an address; keep the largest function.
        var unique = new Dictionary<uint, (uint Address, uint Size, string Name)>();
        foreach (var symbol in symbols)
        {
            if (!unique.TryGetValue(symbol.Address, out var existing) ||
                symbol.Size > existing.Size)
                unique[symbol.Address] = symbol;
        }

        return new FunctionSymbols(unique.Values.OrderBy(s => s.Address).ToArray(),
            path);
    }

    /// <summary>
    /// Resolve a code address to a function name, or null when no symbol
    /// contains it. A zero-sized symbol is accepted as the nearest preceding
    /// function (assembler/local functions commonly have no size).
    /// </summary>
    public string Resolve(ulong rawAddress)
    {
        uint address = (uint)rawAddress & ~1u;
        if (_cache.TryGetValue(address, out string cached)) return cached;

        int low = 0, high = _symbols.Length - 1, best = -1;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            if (_symbols[mid].Address <= address)
            {
                best = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        string name = null;
        for (int i = best; i >= 0 && i >= best - 8; i--)
        {
            var symbol = _symbols[i];
            bool inRange = symbol.Size == 0 ||
                (ulong)address < (ulong)symbol.Address + symbol.Size;
            if (inRange)
            {
                name = symbol.Name;
                break;
            }
        }

        _cache[address] = name;
        return name;
    }

    private static ushort ReadU16(byte[] data, int offset) =>
        (ushort)(data[offset] | (data[offset + 1] << 8));

    private static uint ReadU32(byte[] data, int offset) =>
        (uint)(data[offset] |
               (data[offset + 1] << 8) |
               (data[offset + 2] << 16) |
               (data[offset + 3] << 24));

    private static string ReadCString(byte[] data, int offset, int maxLength)
    {
        int end = offset;
        int limit = Math.Min(data.Length, offset + maxLength);
        while (end < limit && data[end] != 0) end++;
        return Encoding.UTF8.GetString(data, offset, end - offset);
    }
}
