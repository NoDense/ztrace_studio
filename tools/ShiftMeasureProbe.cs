using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ShiftMeasureProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static bool IsInterval(TraceViewerBox viewer, double start,
        double end)
    {
        var selection = viewer.TimeSelection;
        return selection.HasValue &&
               Math.Abs(selection.Value.Start - start) < 1e-9 &&
               Math.Abs(selection.Value.End - end) < 1e-9;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var viewer = new TraceViewerBox())
        {
            viewer.Size = new Size(900, 600);
            viewer.UpdateTrace(trace, preserveView: false);

            TraceEventLabel ev = trace.Events.First(e =>
                e.Time > trace.Start + 2 && e.Actor != null);
            viewer.SelectEvent(ev);
            viewer.MeasureTo(ev.Time + 1.0);
            Check("measure from event selection",
                IsInterval(viewer, ev.Time, ev.Time + 1.0),
                "selection=" + viewer.TimeSelection);

            double timestamp = trace.Start + 5.0;
            viewer.ClearSelection();
            viewer.SetTimeSelection(timestamp, timestamp);
            viewer.MeasureTo(timestamp + 0.5);
            Check("measure from playhead",
                IsInterval(viewer, timestamp, timestamp + 0.5),
                "selection=" + viewer.TimeSelection);

            viewer.ClearSelection();
            viewer.ClearTimeSelection();
            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            viewer.MeasureTo(trace.Start + 3.0);
            Check("measure from view start",
                IsInterval(viewer, trace.Start + 2.0,
                    trace.Start + 3.0),
                "selection=" + viewer.TimeSelection);

            viewer.ClearTimeSelection();
            viewer.MeasureTo(trace.Start + 1.0);
            Check("measure without anchor uses view start",
                IsInterval(viewer, trace.Start + 1.0,
                    trace.Start + 2.0),
                "selection=" + viewer.TimeSelection);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
