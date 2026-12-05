using System;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ZoomAnimationProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;

    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name, Flags);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static void Pump(int milliseconds)
    {
        int elapsed = 0;
        while (elapsed < milliseconds)
        {
            Application.DoEvents();
            Thread.Sleep(20);
            elapsed += 20;
        }
        Application.DoEvents();
    }

    private static double Span(TraceViewerBox viewer)
    {
        var range = viewer.ViewRange;
        return range.Item2 - range.Item1;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var form = new Form { ClientSize = new Size(900, 500) })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            Application.DoEvents();

            viewer.ZoomIn();
            Application.DoEvents();
            double immediate = Span(viewer);
            Check("API zoom stays immediate",
                Math.Abs(immediate - 1.0) < 0.01 &&
                !(bool)Field(viewer, "_zoomAnimating"),
                "span=" + immediate.ToString("0.000") +
                " animating=" + Field(viewer, "_zoomAnimating"));

            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            Application.DoEvents();
            int events = 0;
            viewer.ViewChanged += (s, e) => events++;
            viewer.ZoomIn(animate: true);
            Application.DoEvents();
            double start = Span(viewer);
            bool animating = (bool)Field(viewer, "_zoomAnimating");
            Check("animated zoom starts from old range",
                animating && start <= 2.01 && start > 1.0,
                "span=" + start.ToString("0.000") +
                " animating=" + animating);

            Pump(150);
            double middle = Span(viewer);
            Check("animated zoom interpolates",
                middle < 2.0 && middle > 1.0 &&
                (bool)Field(viewer, "_zoomAnimating"),
                "span=" + middle.ToString("0.000") +
                " animating=" + Field(viewer, "_zoomAnimating"));

            Pump(350);
            double final = Span(viewer);
            Check("animated zoom completes",
                Math.Abs(final - 1.0) < 0.01 &&
                !(bool)Field(viewer, "_zoomAnimating") && events > 2,
                "span=" + final.ToString("0.000") +
                " animating=" + Field(viewer, "_zoomAnimating") +
                " events=" + events);

            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            viewer.ZoomOut(animate: true);
            Application.DoEvents();
            bool outStarted = (bool)Field(viewer, "_zoomAnimating");
            Pump(450);
            double outFinal = Span(viewer);
            Check("animated zoom out completes",
                outStarted && Math.Abs(outFinal - 4.0) < 0.01,
                "started=" + outStarted + " span=" +
                outFinal.ToString("0.000"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
