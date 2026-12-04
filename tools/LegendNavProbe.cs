using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class LegendNavProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static bool At(TraceViewerBox viewer, TraceInstance instance)
    {
        return viewer.Selection != null &&
               Math.Abs(viewer.Selection.Time - instance.Start) < 1e-12 &&
               ReferenceEquals(viewer.Selection.Actor, instance.Actor);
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

            TraceActor actor = trace.Actors.First(a =>
                a.Name.IndexOf("Philosopher",
                    StringComparison.OrdinalIgnoreCase) >= 0);
            var instances = TraceInstanceQueries.ForActor(actor);
            Console.WriteLine("actor=" + actor.Name +
                              " instances=" + instances.Count);
            if (instances.Count < 4)
            {
                Console.WriteLine("RESULT failures=1 (not enough instances)");
                return 1;
            }

            MethodInfo nav = typeof(TraceViewerBox).GetMethod(
                "SelectAdjacentInstance",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Action<bool> move = previous =>
                nav.Invoke(viewer, new object[] { actor, previous });

            viewer.SelectInstance(instances[2]);
            move(true);
            Check("previous from instance 3", At(viewer, instances[1]),
                "selected=" + viewer.Selection?.Time.ToString("0.000000") +
                " expected=" + instances[1].Start.ToString("0.000000"));

            move(false);
            Check("next from instance 2", At(viewer, instances[2]),
                "selected=" + viewer.Selection?.Time.ToString("0.000000") +
                " expected=" + instances[2].Start.ToString("0.000000"));

            viewer.SelectInstance(instances[0]);
            move(true);
            Check("previous clamps at first", At(viewer, instances[0]),
                "selected=" + viewer.Selection?.Time.ToString("0.000000"));

            int last = instances.Count - 1;
            viewer.SelectInstance(instances[last]);
            move(false);
            Check("next clamps at last", At(viewer, instances[last]),
                "selected=" + viewer.Selection?.Time.ToString("0.000000"));

            viewer.ClearSelection();
            double middle = (instances[5].Start + instances[6].Start) / 2.0;
            viewer.SetTimeSelection(middle, middle);
            move(true);
            Check("previous from view center", At(viewer, instances[5]),
                "selected=" + viewer.Selection?.Time.ToString("0.000000") +
                " expected=" + instances[5].Start.ToString("0.000000"));

            move(false);
            Check("next from selected center instance",
                At(viewer, instances[6]),
                "selected=" + viewer.Selection?.Time.ToString("0.000000") +
                " expected=" + instances[6].Start.ToString("0.000000"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
