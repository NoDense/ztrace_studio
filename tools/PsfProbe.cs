using System;
using System.IO;
using ZTraceStudio.Psf;

internal static class PsfProbe
{
    private static void Main(string[] args)
    {
        var result = PsfTraceLoader.Load(File.ReadAllBytes(args[0]), "probe.psf");
        Console.WriteLine(string.Format(
            "records={0} actors={1} labels={2} log={3} switches={4} warnings={5}",
            result.RecordCount, result.Trace.Actors.Count,
            result.Trace.Events.Count, result.Trace.Log.Count,
            result.Trace.ContextSwitches.Count, result.Warnings.Count));
        foreach (string warning in result.Warnings)
        {
            Console.WriteLine("  " + warning);
        }
    }
}
