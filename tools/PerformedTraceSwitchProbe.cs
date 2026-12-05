using System;
using System.Linq;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class PerformedTraceSwitchProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    [STAThread]
    private static int Main()
    {
        const string path =
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf";
        DemoTrace first = PsfTraceLoader.Load(path).Trace;
        DemoTrace second = PsfTraceLoader.Load(path).Trace;
        TraceFormat.Configure(second.Start, second.End, second.TickSeconds,
            second.RecordStamps);

        using (var panel = new PerformedEventsDocument())
        {
            panel.SetTrace(first);
            TraceActor actor = first.Actors.First(a =>
                a.Name == "Philosopher 0");
            panel.SetActor(actor);
            bool populated = panel.TotalEventCount > 0 &&
                             panel.Actor != null;
            // MainForm ordering: Viewer.UpdateTrace fires SelectionChanged
            // (null) before SetTrace on the new trace.
            panel.UpdateSelection(null, second);
            panel.SetTrace(second);
            Check("trace switch clears stale rows",
                populated && panel.TotalEventCount == 0 &&
                panel.EventCount == 0 && panel.Actor == null,
                "before=" + populated + " total=" +
                panel.TotalEventCount + " visible=" + panel.EventCount +
                " actor=" + (panel.Actor != null
                    ? panel.Actor.Name : "-"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
