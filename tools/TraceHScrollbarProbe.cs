using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class TraceHScrollbarProbe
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
                   ClientSize = new Size(940, 740),
                   Text = "Trace HScrollBar Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            viewer.Vertical = false;
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            Application.DoEvents();

            var h = (HScrollBar)Field(viewer, "_hScroll");
            var v = (VScrollBar)Field(viewer, "_vScroll");
            Check("horizontal bar visible, vertical hidden",
                h.Visible && !v.Visible,
                "h=" + h.Visible + " v=" + v.Visible + " max=" +
                h.Maximum + " large=" + h.LargeChange);
            Check("initial thumb at end",
                h.Value >= h.Maximum - h.LargeChange - 2,
                "value=" + h.Value + " max=" + h.Maximum +
                " large=" + h.LargeChange);

            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            Application.DoEvents();
            Check("2 s window maps to 2000 ms",
                Math.Abs(h.LargeChange - 2000) <= 2 &&
                Math.Abs(h.Value - 2000) <= 2,
                "value=" + h.Value + " large=" + h.LargeChange);
            int surfaceHeight = (int)typeof(TraceViewerBox)
                .GetProperty("SurfaceHeight", Flags)
                .GetValue(viewer);
            Check("paint height reserves horizontal bar",
                viewer.ClientSize.Height - h.Height == surfaceHeight,
                "client=" + viewer.ClientSize.Height +
                " bar=" + h.Height);

            h.Value = 5000;
            Application.DoEvents();
            var range = viewer.ViewRange;
            Check("horizontal scroll changes view start",
                Math.Abs(range.Start - (trace.Start + 5.0)) < 1e-3,
                "start=" + range.Start.ToString("0.000000") +
                " expected=" + (trace.Start + 5.0).ToString("0.000000"));

            viewer.WindowSeconds = 1.0;
            Application.DoEvents();
            Check("zoom in updates thumb size",
                Math.Abs(h.LargeChange - 1000) <= 2,
                "large=" + h.LargeChange);

            viewer.Fit();
            Application.DoEvents();
            Check("fit hides horizontal bar", !h.Visible,
                "visible=" + h.Visible);

            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            viewer.Vertical = true;
            Application.DoEvents();
            Check("vertical hides horizontal, shows vertical",
                !h.Visible && v.Visible,
                "h=" + h.Visible + " v=" + v.Visible);

            viewer.Vertical = false;
            Application.DoEvents();
            Check("horizontal restores bar", h.Visible && !v.Visible,
                "h=" + h.Visible + " v=" + v.Visible);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string path = "D:/CrawlerLab/output/trace-hscrollbar.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(path, ImageFormat.Png);
            }
            Check("screenshot written", File.Exists(path) &&
                new FileInfo(path).Length > 0,
                path + " bytes=" +
                (File.Exists(path) ? new FileInfo(path).Length : 0));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
