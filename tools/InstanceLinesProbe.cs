using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class InstanceLinesProbe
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
                   ClientSize = new Size(940, 700),
                   Text = "Instance Lines Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            int optionEvents = 0;
            viewer.ViewOptionsChanged += (_, _) => optionEvents++;
            viewer.ShowInstanceLines = true;
            viewer.SetView(trace.Start + 2.0, trace.Start + 2.6);
            viewer.Refresh();
            Application.DoEvents();

            Check("property enabled", viewer.ShowInstanceLines,
                "value=" + viewer.ShowInstanceLines);
            Check("options event", optionEvents == 1,
                "events=" + optionEvents);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string path = "D:/CrawlerLab/output/instance-lines.png";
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

            viewer.ShowInstanceLines = false;
            Check("property disabled", !viewer.ShowInstanceLines &&
                optionEvents == 2, "events=" + optionEvents);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
