using System;
using System.Collections.Generic;
using System.Text;
using ZTraceStudio.Psf;

internal static class UserEventPrintfProbe
{
    private static int _failures;

    private static void Check(string label, string actual,
        string expected)
    {
        bool ok = string.Equals(actual, expected, StringComparison.Ordinal);
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label +
            " :: actual='" + Escape(actual) + "' expected='" +
            Escape(expected) + "'");
        if (!ok) _failures++;
    }

    private static string Escape(string value)
    {
        return (value ?? "").Replace("\r", "\\r")
            .Replace("\n", "\\n");
    }

    private static string F(string format, params ulong[] args)
    {
        return UserEventPrintf.Format(format, args,
            handle => handle == 5
                ? "queue"
                : "0x" + handle.ToString("X8"), 4);
    }

    private static ulong[] Words(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text + "\0");
        int count = (bytes.Length + 3) / 4;
        var words = new ulong[count];
        for (int i = 0; i < bytes.Length; i++)
        {
            words[i / 4] |= (ulong)bytes[i] << (8 * (i % 4));
        }
        return words;
    }

    private static PsfRecord Event(int code, ulong[] prefix, string format)
    {
        ulong[] tail = Words(format);
        var parameters = new ulong[prefix.Length + tail.Length];
        Array.Copy(prefix, parameters, prefix.Length);
        Array.Copy(tail, 0, parameters, prefix.Length, tail.Length);
        return new PsfRecord
        {
            Code = code,
            Params = parameters,
            ParamWordCount = parameters.Length,
        };
    }

    [STAThread]
    private static int Main()
    {
        Check("decimal", F("%d", 42), "42");
        Check("left align", F("%-6d|", 42), "42    |");
        Check("zero pad hex", F("%08X", 0x2A), "0000002A");
        Check("plus flag", F("%+d", 42), "+42");
        Check("space flag", F("% d", 42), " 42");
        Check("precision digits", F("%.3d", 7), "007");
        Check("alternate hex", F("%#x", 255), "0xff");
        Check("char", F("%c", 65), "A");
        Check("pointer", F("%p", 0x1234), "0x00001234");
        Check("long modifier", F("%ld", 42), "42");
        Check("long long modifier", F("%lld", 42), "42");
        Check("float", F("%f", 0x3F800000UL), "1.000000");
        Check("width float precision", F("%8.2f", 0x40490FDBUL),
            "    3.14");
        Check("negative zero pad", F("%05d", unchecked((ulong)-7)),
            "-0007");
        Check("string resolve", F("%s", 5), "queue");
        Check("string fallback", F("%s", 9), "0x00000009");
        Check("percent escape", F("100%% %d", 7), "100% 7");
        Check("unknown keeps later conversion", F("%q %d", 1, 2), "%q 2");
        Check("missing arg keeps literal", F("%d %d", 1), "1 %d");
        string wide = F("%999999999d", 7);
        Check("width capped", wide.Length + "|" +
            wide.Substring(wide.Length - 1), "4096|7");
        string precise = F("%.999999999d", 7);
        Check("precision capped", precise.Length.ToString(), "4096");
        Check("unsigned", F("%u", 0xFFFFFFFFUL), "4294967295");
        Check("octal", F("%o", 8), "10");

        var table = new PsfObjectTable(4);
        table.GetOrAdd(0x10).Name = "MyChannel";
        var formatter = new PsfEventFormatter(table, 4);
        PsfRecord one = Event(0x92, new ulong[] { 0x10, 42 },
            "value %d");
        Check("end-to-end one arg", formatter.Format(one),
            "[MyChannel] value 42");
        PsfRecord two = Event(0x93,
            new ulong[] { 0x10, 0x3F800000UL, 7 },
            "f=%f d=%d");
        Check("end-to-end two args", formatter.Format(two),
            "[MyChannel] f=1.000000 d=7");

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
