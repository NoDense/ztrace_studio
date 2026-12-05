using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class TraceScrollbarProbe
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
                   Text = "Trace Scrollbar Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            Application.DoEvents();

            var scroll = (VScrollBar)Field(viewer, "_vScroll");
            Check("initial scrollbar visible", scroll.Visible,
                "visible=" + scroll.Visible + " max=" + scroll.Maximum +
                " large=" + scroll.LargeChange);
            Check("initial thumb at end",
                scroll.Value >= scroll.Maximum - scroll.LargeChange - 2,
                "value=" + scroll.Value + " max=" + scroll.Maximum +
                " large=" + scroll.LargeChange);

            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            Application.DoEvents();
            Check("2 s window maps to 2000 ms",
                Math.Abs(scroll.LargeChange - 2000) <= 2 &&
                Math.Abs(scroll.Value - 2000) <= 2,
                "value=" + scroll.Value + " large=" +
                scroll.LargeChange);
            Check("paint width reserves scrollbar",
                viewer.ClientSize.Width - scroll.Width ==
                (int)typeof(TraceViewerBox)
                    .GetProperty("SurfaceWidth", Flags)
                    .GetValue(viewer),
                "client=" + viewer.ClientSize.Width +
                " scroll=" + scroll.Width);

            scroll.Value = 5000;
            Application.DoEvents();
            var range = viewer.ViewRange;
            Check("scroll changes view start",
                Math.Abs(range.Start - (trace.Start + 5.0)) < 1e-3,
                "start=" + range.Start.ToString("0.000000") +
                " expected=" + (trace.Start + 5.0).ToString("0.000000"));

            viewer.WindowSeconds = 1.0;
            Application.DoEvents();
            Check("zoom in updates thumb size",
                Math.Abs(scroll.LargeChange - 1000) <= 2,
                "large=" + scroll.LargeChange);

            viewer.Fit();
            Application.DoEvents();
            Check("fit hides scrollbar", !scroll.Visible,
                "visible=" + scroll.Visible);

            viewer.SetView(trace.Start + 2.0, trace.Start + 4.0);
            viewer.Vertical = false;
            Application.DoEvents();
            Check("horizontal hides time scrollbar", !scroll.Visible,
                "visible=" + scroll.Visible);
            viewer.Vertical = true;
            Application.DoEvents();
            Check("vertical restores scrollbar", scroll.Visible,
                "visible=" + scroll.Visible);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string path = "D:/CrawlerLab/output/trace-scrollbar.png";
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
