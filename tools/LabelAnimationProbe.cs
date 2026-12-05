using System;
using System.Collections;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class LabelAnimationProbe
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

        using (var form = new Form
               {
                   ClientSize = new Size(940, 700),
                   Text = "Label Animation Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.SetView(trace.Start + 4.0, trace.Start + 5.0);
            viewer.Refresh();
            Application.DoEvents();

            var animations = (IDictionary)Field(viewer, "_labelAnim");
            var last = (IDictionary)Field(viewer, "_labelLast");
            var timer = (System.Windows.Forms.Timer)Field(viewer,
                "_labelAnimTimer");
            Check("initial layout settles immediately",
                animations.Count == 0 && last.Count > 0 &&
                !timer.Enabled,
                "anim=" + animations.Count + " last=" + last.Count);

            viewer.SetView(trace.Start + 4.2, trace.Start + 5.2);
            viewer.Refresh();
            Application.DoEvents();
            Check("view change starts animation",
                animations.Count > 0 && timer.Enabled,
                "anim=" + animations.Count + " timer=" + timer.Enabled);

            object key = null;
            foreach (object candidate in animations.Keys)
            {
                key = candidate;
                break;
            }
            double mid = key == null ? 0 : (double)last[key];
            Thread.Sleep(850);
            viewer.Refresh();
            Application.DoEvents();
            double settled = key == null ? 0 : (double)last[key];
            Check("animation completes after 750 ms",
                animations.Count == 0 && !timer.Enabled,
                "anim=" + animations.Count + " timer=" + timer.Enabled);
            Check("label moved to target",
                key != null && Math.Abs(mid - settled) > 1e-9,
                "mid=" + mid.ToString("0.000000") + " settled=" +
                settled.ToString("0.000000"));

            // Hiding the view must stop the 16 ms timer and clear state.
            viewer.SetView(trace.Start + 4.0, trace.Start + 5.0);
            viewer.Refresh();
            Application.DoEvents();
            bool startedHide = animations.Count > 0;
            viewer.Visible = false;
            Check("hiding stops animation",
                startedHide && animations.Count == 0 &&
                last.Count == 0 && !timer.Enabled,
                "started=" + startedHide + " anim=" +
                animations.Count + " timer=" + timer.Enabled);
            viewer.Visible = true;
            Application.DoEvents();

            // Starting another animation and switching orientation must
            // discard the per-label state.
            viewer.SetView(trace.Start + 4.2, trace.Start + 5.2);
            viewer.Refresh();
            Application.DoEvents();
            bool started = animations.Count > 0;
            viewer.Vertical = false;
            Check("orientation switch clears animation",
                started && animations.Count == 0 && last.Count == 0,
                "started=" + started + " anim=" + animations.Count +
                " last=" + last.Count);
            viewer.Vertical = true;
            viewer.SetView(trace.Start + 4.0, trace.Start + 5.0);
            viewer.SelectEvent(trace.Events.FirstOrDefault(e =>
                e.Time >= trace.Start + 4.0 &&
                e.Time <= trace.Start + 5.0), ensureVisible: false);
            viewer.Refresh();
            Application.DoEvents();

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/label-animation.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("screenshot written", File.Exists(png) &&
                new FileInfo(png).Length > 0, png);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
