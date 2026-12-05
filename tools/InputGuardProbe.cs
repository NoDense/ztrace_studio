using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class InputGuardProbe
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
        Application.EnableVisualStyles();
        DemoTrace trace = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds,
            trace.RecordStamps);

        double ignoredNaN, ignoredInf, ignoredNeg, normal;
        Check("NaN and infinity clocks rejected",
            !TraceFormat.TryParseClock("NaN", out ignoredNaN) &&
            !TraceFormat.TryParseClock("Infinity", out ignoredInf) &&
            !TraceFormat.TryParseClock("-Infinity", out ignoredNeg) &&
            TraceFormat.TryParseClock("1.5", out normal) &&
            Math.Abs(normal - (trace.Start + 1.5)) < 1e-9,
            "nan/inf rejected, normal parsed");

        using (var viewer = new TraceViewerBox())
        {
            viewer.Size = new Size(900, 600);
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.SetTimeSelection(trace.Start + 1.0, trace.Start + 1.5);
            var before = viewer.TimeSelection;
            viewer.SetTimeSelection(double.NaN, double.NaN);
            var after = viewer.TimeSelection;
            Check("NaN interval ignored",
                before.HasValue && after.HasValue &&
                Math.Abs(after.Value.Item1 - before.Value.Item1) < 1e-12 &&
                Math.Abs(after.Value.Item2 - before.Value.Item2) < 1e-12,
                "before=" + before + " after=" + after);

            var viewBefore = viewer.ViewRange;
            viewer.SetView(double.NaN, double.PositiveInfinity);
            var viewAfter = viewer.ViewRange;
            Check("NaN view ignored",
                Math.Abs(viewAfter.Item1 - viewBefore.Item1) < 1e-12 &&
                Math.Abs(viewAfter.Item2 - viewBefore.Item2) < 1e-12,
                "before=" + viewBefore + " after=" + viewAfter);

            TraceActor p0 = trace.Actors.First(a =>
                a.Name == "Philosopher 0");
            viewer.ShowOnlyActor(new TraceActor
            {
                Name = p0.Name,
                Color = Color.Red,
                Priority = p0.Priority,
            });
            Check("Show Only matches by name after reprojection",
                p0.Visible &&
                trace.Actors.Count(a => a.Visible) == 1,
                "visible=" + string.Join(",", trace.Actors
                    .Where(a => a.Visible).Select(a => a.Name).ToArray()));
            viewer.ShowAllActors();
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
