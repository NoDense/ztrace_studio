using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class StackHitProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance;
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
            using (var form = new Form
                   {
                       ClientSize = new Size(940, 560),
                   })
            {
                var panel = new StackUsagePanel
                {
                    Dock = DockStyle.Fill,
                    Trace = trace,
                    SyncToView = false,
                };
                panel.SetViewer(viewer);
                form.Controls.Add(panel);
                form.Show();
                Application.DoEvents();
                panel.Refresh();
                Application.DoEvents();

                var plot = (Rectangle)Field(panel, "_plot");
                double start = (double)Field(panel, "_plotStart");
                double end = (double)Field(panel, "_plotEnd");
                int yMax = (int)Field(panel, "_plotMax");
                TraceActor idle = trace.Actors.First(
                    a => a.Name == "idle 00");
                TraceStackSample sample = idle.StackSamples[10];
                float x = plot.Left + (float)((sample.Time - start) /
                    Math.Max(1e-12, end - start) * plot.Width);
                float y = plot.Bottom - (float)(sample.Unused /
                    (double)Math.Max(1, yMax) * plot.Height);
                bool selected = panel.SelectAt(
                    new Point((int)x, (int)y));
                Check("select sample", selected,
                    "point=" + (int)x + "," + (int)y +
                    " plot=" + plot);
                Check("trace view selection follows",
                    viewer.Selection != null &&
                    ReferenceEquals(viewer.Selection.Actor, idle) &&
                    Math.Abs(viewer.Selection.Time - sample.Time) < 1e-9,
                    "actor=" + viewer.Selection?.Actor?.Name +
                    " time=" + viewer.Selection?.Time.ToString(
                        "0.000000"));

                Check("outside plot misses",
                    !panel.SelectAt(new Point(1, 1)),
                    "point=1,1");
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
