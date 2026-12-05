using System;
using System.IO;
using ZTraceStudio.Psf;

internal static class SnapshotGuardProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static void WriteU32(byte[] data, int offset, uint value)
    {
        data[offset] = (byte)value;
        data[offset + 1] = (byte)(value >> 8);
        data[offset + 2] = (byte)(value >> 16);
        data[offset + 3] = (byte)(value >> 24);
    }

    private static int Main()
    {
        string fixture = "D:/tracealyzer_analysis/extracted/Zephyr/" +
                         "demo_zephyr.psfs";
        if (!File.Exists(fixture))
        {
            Console.WriteLine("SKIP fixture missing: " + fixture);
            return 0;
        }
        byte[] original = File.ReadAllBytes(fixture);
        int start;
        int end;
        if (!PsfSnapshotReader.TryLocate(original, out start, out end))
        {
            Console.WriteLine("RESULT failures=1 (fixture not located)");
            return 1;
        }
        int payloadOffset = start + 12;
        var payload = new byte[end - payloadOffset];
        Array.Copy(original, payloadOffset, payload, 0, payload.Length);
        PsfDocument document = PsfReader.Parse(payload);
        int sizeOffset = document.EventDataOffset;

        byte[] oversized = (byte[])original.Clone();
        WriteU32(oversized, payloadOffset + sizeOffset, 0x7FFFFFFC);
        string error = null;
        try
        {
            PsfTraceLoader.Load(oversized, "crafted.psfs");
        }
        catch (InvalidDataException ex)
        {
            error = ex.Message;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
        }
        Check("crafted ring size rejected without OOM",
            error != null && error.IndexOf("ring-buffer layout",
                StringComparison.OrdinalIgnoreCase) >= 0,
            "error='" + error + "'");

        // A truncated 64-bit header must make TryLocate return false, not
        // throw EndOfStreamException/OverflowException from the probe.
        var truncated = new byte[12 + 0x48];
        byte[] markers = { 0x05, 0x06, 0x07, 0x08, 0x75, 0x76, 0x77, 0x78,
                           0xF5, 0xF6, 0xF7, 0xF8 };
        Array.Copy(markers, truncated, markers.Length);
        int header = 12;
        truncated[header + 0] = 0x00;
        truncated[header + 1] = 0x46;
        truncated[header + 2] = 0x53;
        truncated[header + 3] = 0x50;
        truncated[header + 4] = 14;
        WriteU32(truncated, header + 8, 8);       // 64-bit word width
        WriteU32(truncated, header + 12, 1);      // one core
        bool located = true;
        string locateError = null;
        try
        {
            int dummyStart;
            int dummyEnd;
            located = PsfSnapshotReader.TryLocate(truncated,
                out dummyStart, out dummyEnd);
        }
        catch (Exception ex)
        {
            locateError = ex.GetType().Name + ": " + ex.Message;
        }
        Check("truncated 64-bit header is a non-match",
            locateError == null && !located,
            "located=" + located + " error='" + locateError + "'");

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
