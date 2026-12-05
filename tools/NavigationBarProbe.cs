using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class NavigationBarProbe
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
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var form = new Form
               {
                   ClientSize = new Size(940, 620),
                   Text = "Navigation Bar Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            var bar = new NavigationBar(viewer)
            {
                Dock = DockStyle.Bottom,
                Height = 52,
            };
            form.Controls.Add(viewer);
            form.Controls.Add(bar);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            bar.SetTrace(trace);
            Application.DoEvents();

            Check("bar visible and sized",
                bar.Visible && bar.Height == 52,
                "visible=" + bar.Visible + " height=" + bar.Height);

            double mid = (trace.Start + trace.End) / 2.0;
            bar.CenterAtFraction(0.5);
            Application.DoEvents();
            var range = viewer.ViewRange;
            Check("center at 0.5",
                Math.Abs((range.Start + range.End) / 2.0 - mid) < 1e-3,
                "center=" + ((range.Start + range.End) / 2.0)
                    .ToString("0.000000") +
                " expected=" + mid.ToString("0.000000"));

            double quarter = trace.Start +
                             (trace.End - trace.Start) * 0.25;
            bar.CenterAtFraction(0.25);
            Application.DoEvents();
            range = viewer.ViewRange;
            Check("center at 0.25",
                Math.Abs((range.Start + range.End) / 2.0 - quarter) < 1e-3,
                "center=" + ((range.Start + range.End) / 2.0)
                    .ToString("0.000000") +
                " expected=" + quarter.ToString("0.000000"));

            bar.CenterAtFraction(0.5);
            Application.DoEvents();
            Directory.CreateDirectory("D:/CrawlerLab/output");
            string path = "D:/CrawlerLab/output/navigation-bar.png";
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, form.Width, form.Height));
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
