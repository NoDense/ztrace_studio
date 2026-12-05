using System;
using System.Diagnostics;
using System.IO;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class IncrementalParseProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static PsfLoadResult Load(byte[] data, PsfRecordCache cache)
    {
        var options = new PsfLoadOptions();
        if (cache != null) options.RecordCache = cache;
        return PsfTraceLoader.Load(data, "demo_zephyr.psf", options);
    }

    private static void Compare(string label, DemoTrace trace,
        DemoTrace expected)
    {
        Check(label,
            trace.RecordCount == expected.RecordCount &&
            trace.Actors.Count == expected.Actors.Count &&
            trace.Events.Count == expected.Events.Count &&
            trace.ContextSwitches.Count == expected.ContextSwitches.Count &&
            trace.Log.Count == expected.Log.Count,
            "records=" + trace.RecordCount + "/" +
            expected.RecordCount + " actors=" + trace.Actors.Count +
            "/" + expected.Actors.Count + " labels=" +
            trace.Events.Count + "/" + expected.Events.Count +
            " log=" + trace.Log.Count + "/" + expected.Log.Count);
    }

    [STAThread]
    private static int Main()
    {
        byte[] data = File.ReadAllBytes(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        var watch = Stopwatch.StartNew();
        PsfLoadResult baseline = Load(data, null);
        watch.Stop();
        long baselineMs = watch.ElapsedMilliseconds;
        Check("baseline demo counts",
            baseline.Trace.RecordCount == 196812 &&
            baseline.Trace.Actors.Count == 10 &&
            baseline.Trace.Events.Count == 2851 &&
            baseline.Trace.ContextSwitches.Count == 1648,
            "records=" + baseline.Trace.RecordCount + " actors=" +
            baseline.Trace.Actors.Count + " labels=" +
            baseline.Trace.Events.Count + " switches=" +
            baseline.Trace.ContextSwitches.Count);

        var cache = new PsfRecordCache();
        watch = Stopwatch.StartNew();
        PsfLoadResult first = Load(data, cache);
        watch.Stop();
        long firstMs = watch.ElapsedMilliseconds;
        Compare("cached first parse matches", first.Trace,
            baseline.Trace);
        Check("cache populated",
            cache.Records.Count == baseline.Trace.RecordCount &&
            cache.ParsedLength > 0,
            "records=" + cache.Records.Count + " parsedLength=" +
            cache.ParsedLength);

        watch = Stopwatch.StartNew();
        PsfLoadResult second = Load(data, cache);
        watch.Stop();
        long secondMs = watch.ElapsedMilliseconds;
        Compare("cached reparse matches", second.Trace,
            baseline.Trace);
        Console.WriteLine("timing baseline=" + baselineMs +
                          " ms first=" + firstMs + " ms second=" +
                          secondMs + " ms");

        // Simulated live growth: parse a truncated stream with the cache,
        // then the full stream. Only the suffix after the truncated parse
        // is read the second time.
        int cut = data.Length * 3 / 4;
        var truncated = new byte[cut];
        Array.Copy(data, truncated, cut);
        var growthCache = new PsfRecordCache();
        PsfLoadResult partial = Load(truncated, growthCache);
        int partialRecords = partial.Trace.RecordCount;
        int partialLength = growthCache.ParsedLength;
        Check("truncated stream parses",
            partialRecords > 0 &&
            partialRecords < baseline.Trace.RecordCount &&
            partialLength > 0 && partialLength <= cut,
            "records=" + partialRecords + " parsedLength=" +
            partialLength + "/" + cut);

        watch = Stopwatch.StartNew();
        PsfLoadResult grown = Load(data, growthCache);
        watch.Stop();
        long grownMs = watch.ElapsedMilliseconds;
        Compare("incremental growth matches baseline", grown.Trace,
            baseline.Trace);
        Check("growth cache reused prefix",
            growthCache.Records.Count ==
                baseline.Trace.RecordCount &&
            growthCache.ParsedLength > partialLength,
            "records=" + growthCache.Records.Count + " parsedLength=" +
            growthCache.ParsedLength + " partial=" +
            partialLength);
        Console.WriteLine("growth timing=" + grownMs + " ms (partial " +
                          partialRecords + " -> " + grown.Trace.RecordCount +
                          " records)");

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
