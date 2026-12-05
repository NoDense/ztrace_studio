using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class KeyboardNavProbe
{
    private static int _failures;
    private static MethodInfo _processCmdKey;

    private static bool Send(TraceViewerBox viewer, Keys key)
    {
        object[] args = { new Message(), key };
        return (bool)_processCmdKey.Invoke(viewer, args);
    }

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        _processCmdKey = typeof(TraceViewerBox).GetMethod(
            "ProcessCmdKey",
            BindingFlags.NonPublic | BindingFlags.Instance);

        using (var viewer = new TraceViewerBox())
        {
            viewer.Size = new Size(900, 600);
            viewer.UpdateTrace(trace, preserveView: false);
            var visible = trace.Events
                .Where(e => e.Actor != null && e.Actor.Visible)
                .OrderBy(e => e.Time)
                .ToList();
            Console.WriteLine("visible events=" + visible.Count);
            int middle = visible.Count / 2;
            TraceEventLabel current = visible[middle];
            TraceEventLabel previous = visible.LastOrDefault(e =>
                e.Time < current.Time - 1e-12);
            if (previous == null)
            {
                Console.WriteLine("RESULT failures=1 (no previous event)");
                return 1;
            }

            viewer.SelectEvent(current);
            bool handled = Send(viewer, Keys.Up);
            Check("vertical Up handled", handled, "returned=" + handled);
            Check("vertical Up selects previous",
                ReferenceEquals(viewer.Selection?.Label, previous),
                "selected=" + viewer.Selection?.Label?.Time.ToString(
                    "0.000000") +
                " expected=" + previous.Time.ToString("0.000000"));

            TraceEventLabel next = visible.FirstOrDefault(e =>
                e.Time > previous.Time + 1e-12);
            Send(viewer, Keys.Down);
            Check("vertical Down selects next",
                ReferenceEquals(viewer.Selection?.Label, next),
                "selected=" + viewer.Selection?.Label?.Time.ToString(
                    "0.000000") +
                " expected=" + next?.Time.ToString("0.000000"));

            double width0 = viewer.WindowSeconds;
            Send(viewer, Keys.Left);
            double width1 = viewer.WindowSeconds;
            Check("vertical Left zooms out", width1 > width0 + 1e-9,
                "before=" + width0.ToString("0.000000") +
                " after=" + width1.ToString("0.000000"));

            Send(viewer, Keys.Right);
            double width2 = viewer.WindowSeconds;
            Check("vertical Right zooms in", width2 < width1 - 1e-9,
                "before=" + width1.ToString("0.000000") +
                " after=" + width2.ToString("0.000000"));

            viewer.Vertical = false;
            viewer.SelectEvent(current);
            Send(viewer, Keys.Left);
            Check("horizontal Left selects previous",
                ReferenceEquals(viewer.Selection?.Label, previous),
                "selected=" + viewer.Selection?.Label?.Time.ToString(
                    "0.000000") +
                " expected=" + previous.Time.ToString("0.000000"));

            double height0 = viewer.WindowSeconds;
            Send(viewer, Keys.Up);
            double height1 = viewer.WindowSeconds;
            Check("horizontal Up zooms out", height1 > height0 + 1e-9,
                "before=" + height0.ToString("0.000000") +
                " after=" + height1.ToString("0.000000"));

            Send(viewer, Keys.Down);
            double height2 = viewer.WindowSeconds;
            Check("horizontal Down zooms in", height2 < height1 - 1e-9,
                "before=" + height1.ToString("0.000000") +
                " after=" + height2.ToString("0.000000"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
