using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class Psf64FixtureProbe
{
    private static int _failures;
    private const int WordWidth = 8;
    private const ulong MainHandle = 0x1_0000_0000UL;
    private const ulong IdleHandle = 0x2_0000_0000UL;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static void WriteWord(BinaryWriter writer, ulong value)
    {
        writer.Write(value);
    }

    private static void WriteFixed(BinaryWriter writer, string text,
        int size)
    {
        var buffer = new byte[size];
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        Array.Copy(bytes, buffer, Math.Min(bytes.Length, size - 1));
        writer.Write(buffer);
    }

    private static void WriteEntry(BinaryWriter writer, ulong handle,
        string symbol)
    {
        WriteWord(writer, handle);
        WriteWord(writer, 0);             // one state
        writer.Write(0u);                 // options
        WriteFixed(writer, symbol, 8);
    }

    private static void WriteRecord(BinaryWriter writer, int code,
        ushort sequence, uint timestamp, params ulong[] parameters)
    {
        writer.Write((ushort)((parameters.Length << 12) | code));
        writer.Write(sequence);
        writer.Write(timestamp);
        foreach (ulong parameter in parameters)
        {
            WriteWord(writer, parameter);
        }
    }

    private static byte[] BuildFixture()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(0x50534600u);        // magic
        writer.Write((ushort)14);         // version
        writer.Write((ushort)0);          // platform
        writer.Write(8u);                 // options: 64-bit words
        writer.Write(1u);                 // cores=1, stream=0
        writer.Write(0u);                 // ISR threshold
        writer.Write((ushort)0);          // cfg patch
        writer.Write((byte)0);            // cfg minor
        writer.Write((byte)3);            // cfg major
        WriteFixed(writer, "Zephyr", 8);  // platform config
        writer.Write(1u);                 // timestamp type 1
        writer.Write(0u);                 // v>=13: period
        writer.Write(1000u);              // v>=13: frequency
        writer.Write(0u);                 // wraparounds
        writer.Write(0u);                 // os tick Hz
        writer.Write(250u);               // latest timestamp
        writer.Write(0u);                 // os tick count

        WriteWord(writer, 2);             // entry count
        WriteWord(writer, 8);             // symbol size
        WriteWord(writer, 1);             // state count
        WriteEntry(writer, MainHandle, "main");
        WriteEntry(writer, IdleHandle, "idle");

        WriteRecord(writer, 0x001, 0, 0, 2);              // TraceStart
        WriteRecord(writer, 0x010, 1, 0, MainHandle, 1024, 0);
        WriteRecord(writer, 0x010, 2, 0, IdleHandle, 512, 0);
        WriteRecord(writer, 0x030, 3, 10, MainHandle);    // TaskReady
        WriteRecord(writer, 0x037, 4, 10, MainHandle, 0); // switch main
        WriteRecord(writer, 0x02A, 5, 20, 100);           // k_sleep
        WriteRecord(writer, 0x02B, 6, 120, 100, 0);       // return
        WriteRecord(writer, 0x037, 7, 120, IdleHandle, 0); // switch idle
        WriteRecord(writer, 0x02A, 8, 130, 50);
        WriteRecord(writer, 0x02B, 9, 180, 50, 0);
        WriteRecord(writer, 0x037, 10, 180, MainHandle, 0);
        WriteRecord(writer, 0x02A, 11, 190, 60);
        WriteRecord(writer, 0x02B, 12, 250, 60, 0);
        writer.Flush();
        return stream.ToArray();
    }

    [STAThread]
    private static int Main()
    {
        byte[] bytes = BuildFixture();
        Directory.CreateDirectory("D:/CrawlerLab/output");
        string path = "D:/CrawlerLab/output/psf64_min.psf";
        File.WriteAllBytes(path, bytes);

        PsfDocument document = PsfReader.Parse(bytes);
        Check("header is 64-bit", document.Header.Is64Bit,
            "options=0x" + document.Header.Options.ToString("X"));
        Check("header word width", document.Header.WordWidth == 8,
            "width=" + document.Header.WordWidth);
        Check("header version/platform",
            document.Header.Version == 14 &&
            document.Header.PlatformVersion == "Zephyr-v3.0.0",
            document.Header.PlatformVersion);
        Check("timestamp config", document.Header.Timestamp.Type == 1 &&
            document.Header.Timestamp.Frequency == 1000,
            "type=" + document.Header.Timestamp.Type +
            " freq=" + document.Header.Timestamp.Frequency);
        Check("entry table handles",
            document.Entries.Count == 2 &&
            document.Entries[0].Handle == MainHandle &&
            document.Entries[0].Symbol == "main" &&
            document.Entries[1].Handle == IdleHandle,
            "entries=" + document.Entries.Count);

        List<PsfRecord> records = document.ReadRecords().ToList();
        Check("record count", records.Count == 13,
            "count=" + records.Count);
        Check("64-bit parameter",
            records.Count > 1 &&
            records[1].Code == 0x010 &&
            records[1].Params.Length == 3 &&
            records[1].Params[0] == MainHandle &&
            records[1].Params[1] == 1024,
            records.Count > 1
                ? "handle=0x" + records[1].Params[0].ToString("X")
                : "missing");

        PsfLoadResult loaded = PsfTraceLoader.Load(path);
        DemoTrace trace = loaded.Trace;
        Check("projector record count", loaded.RecordCount == 13,
            "records=" + loaded.RecordCount);
        Check("projector actors",
            trace.Actors.Count == 2 &&
            trace.Actors.Any(a => a.Name == "main") &&
            trace.Actors.Any(a => a.Name == "idle"),
            "actors=" + string.Join(",",
                trace.Actors.Select(a => a.Name)));
        Check("projector stack/prio",
            trace.Actors.Any(a => a.Name == "main" &&
                a.StackSize == 1024 && a.Priority == 0),
            "main stack=" +
            (trace.Actors.FirstOrDefault(a => a.Name == "main")
                ?.StackSize?.ToString() ?? "-"));
        Check("projector time range",
            Math.Abs(trace.Start) < 1e-9 &&
            Math.Abs(trace.End - 0.25) < 1e-9,
            "start=" + trace.Start.ToString("0.000000") +
            " end=" + trace.End.ToString("0.000000"));
        Check("projector fragments",
            trace.Actors.Any(a => a.Fragments.Count > 0),
            "fragments=" + trace.Actors.Sum(a => a.Fragments.Count));
        Check("context switches", trace.ContextSwitches.Count >= 2,
            "switches=" + trace.ContextSwitches.Count);

        Console.WriteLine("fixture=" + path + " bytes=" + bytes.Length);
        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
