using System;
using System.IO;
using ZTraceStudio.Psf;

internal static class SnapshotProbe
{
    private static int Main(string[] args)
    {
        var result = PsfTraceLoader.Load(File.ReadAllBytes(args[0]),
            Path.GetFileName(args[0]));
        var trace = result.Trace;
        var snapshot = result.Snapshot;

        Console.WriteLine(string.Format(
            "records={0} actors={1} labels={2} log={3} switches={4} warnings={5}",
            result.RecordCount, trace.Actors.Count, trace.Events.Count,
            trace.Log.Count, trace.ContextSwitches.Count,
            result.Warnings.Count));
        Console.WriteLine(string.Format("start={0:F6} end={1:F6} duration={2:F8}",
            trace.Start, trace.End, trace.End - trace.Start));

        if (snapshot == null)
        {
            Console.WriteLine("NOT A SNAPSHOT");
            return 2;
        }

        var core = snapshot.Cores[0];
        Console.WriteLine(string.Format(
            "markers start=0x{0:X} end=0x{1:X} payload={2} uxSize=0x{3:X} cores={4}",
            snapshot.StartMarkerOffset, snapshot.EndMarkerOffset,
            snapshot.PayloadLength, snapshot.MultiCoreBufferSize,
            snapshot.CoreCount));
        Console.WriteLine(string.Format(
            "core head=0x{0:X} tail=0x{1:X} size=0x{2:X} slack=0x{3:X} " +
            "retained={4} wrapped={5} firstSeq=0x{6:X} lastSeq=0x{7:X} " +
            "timerWraps={8}",
            core.Head, core.Tail, core.Size, core.Slack,
            core.RetainedBytes, core.Wrapped, core.FirstSequence,
            core.LastSequence, core.TimerWraparounds));
        return 0;
    }
}
