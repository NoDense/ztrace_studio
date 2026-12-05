using System;
using System.IO;
using System.Text;

namespace ZTraceStudio.Live;

/// <summary>
/// Minimal ELF32/ELF64 little-endian symbol lookup used to find the
/// _SEGGER_RTT control block in a firmware image (live configuration).
/// Only section-header symbol tables are supported; that is what Zephyr
/// produces in zephyr.elf.
/// </summary>
public static class ElfSymbolReader
{
    public static bool TryFindSymbol(string path, string symbol,
        out ulong value, out string error)
    {
        value = 0;
        error = "";
        try
        {
            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 52 || data[0] != 0x7F || data[1] != (byte)'E' ||
                data[2] != (byte)'L' || data[3] != (byte)'F')
            {
                error = "Not an ELF file.";
                return false;
            }
            int elfClass = data[4];
            int elfData = data[5];
            if (elfData != 1)
            {
                error = "Only little-endian ELF files are supported.";
                return false;
            }
            if (elfClass != 1 && elfClass != 2)
            {
                error = "Unsupported ELF class.";
                return false;
            }

            bool elf64 = elfClass == 2;
            ulong sectionOffset = elf64
                ? ReadU64(data, 40)
                : ReadU32(data, 32);
            int sectionEntrySize = elf64
                ? ReadU16(data, 58)
                : ReadU16(data, 46);
            int sectionCount = elf64
                ? ReadU16(data, 60)
                : ReadU16(data, 48);
            if (sectionEntrySize <= 0 || sectionCount <= 0)
            {
                error = "ELF has no section table.";
                return false;
            }

            for (int i = 0; i < sectionCount; i++)
            {
                long header = (long)sectionOffset +
                              (long)i * sectionEntrySize;
                if (header < 0 || header + sectionEntrySize > data.Length)
                {
                    break;
                }
                uint type = ReadU32(data, (int)header + 4);
                if (type != 2 && type != 11) continue; // SYMTAB / DYNSYM
                int link = (int)ReadU32(data, (int)header +
                    (elf64 ? 40 : 24));
                ulong symbolsOffset = elf64
                    ? ReadU64(data, (int)header + 24)
                    : ReadU32(data, (int)header + 16);
                ulong symbolsSize = elf64
                    ? ReadU64(data, (int)header + 32)
                    : ReadU32(data, (int)header + 20);
                ulong entrySize = elf64
                    ? ReadU64(data, (int)header + 56)
                    : ReadU32(data, (int)header + 36);
                if (entrySize == 0)
                {
                    entrySize = elf64 ? 24UL : 16UL;
                }
                if (link < 0 || link >= sectionCount) continue;

                long stringHeader = (long)sectionOffset +
                                    (long)link * sectionEntrySize;
                ulong stringsOffset = elf64
                    ? ReadU64(data, (int)stringHeader + 24)
                    : ReadU32(data, (int)stringHeader + 16);
                ulong stringsSize = elf64
                    ? ReadU64(data, (int)stringHeader + 32)
                    : ReadU32(data, (int)stringHeader + 20);

                ulong count = entrySize == 0
                    ? 0
                    : symbolsSize / entrySize;
                for (ulong s = 0; s < count; s++)
                {
                    long entry = (long)(symbolsOffset + s * entrySize);
                    if (entry < 0 || entry + (long)entrySize > data.Length)
                        break;
                    uint nameOffset = ReadU32(data, (int)entry);
                    if (nameOffset >= stringsSize) continue;
                    long namePos = (long)(stringsOffset + nameOffset);
                    if (namePos < 0 || namePos >= data.Length) continue;
                    string name = ReadCString(data, (int)namePos,
                        (int)Math.Min(stringsSize - nameOffset, 512));
                    if (!string.Equals(name, symbol,
                            StringComparison.Ordinal))
                    {
                        continue;
                    }
                    int sectionIndex = elf64
                        ? ReadU16(data, (int)entry + 6)
                        : ReadU16(data, (int)entry + 14);
                    if (sectionIndex == 0) continue;
                    value = elf64
                        ? ReadU64(data, (int)entry + 8)
                        : ReadU32(data, (int)entry + 4);
                    return value != 0;
                }
            }
            error = "Symbol " + symbol + " was not found.";
            return false;
        }
        catch (Exception ex)
        {
            error = "Could not read ELF file: " + ex.Message;
            return false;
        }
    }

    private static string ReadCString(byte[] data, int offset, int max)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < max && offset + i < data.Length; i++)
        {
            byte value = data[offset + i];
            if (value == 0) break;
            builder.Append((char)value);
        }
        return builder.ToString();
    }

    private static ushort ReadU16(byte[] data, int offset)
    {
        if (offset < 0 || offset + 2 > data.Length) return 0;
        return (ushort)(data[offset] | (data[offset + 1] << 8));
    }

    private static uint ReadU32(byte[] data, int offset)
    {
        if (offset < 0 || offset + 4 > data.Length) return 0;
        return (uint)(data[offset] |
                      (data[offset + 1] << 8) |
                      (data[offset + 2] << 16) |
                      (data[offset + 3] << 24));
    }

    private static ulong ReadU64(byte[] data, int offset)
    {
        if (offset < 0 || offset + 8 > data.Length) return 0;
        return ReadU32(data, offset) |
               ((ulong)ReadU32(data, offset + 4) << 32);
    }
}
