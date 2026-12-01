using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class CpuLoadProbe
{
    private static void CallMouse(CpuLoadPanel panel, string name,
        int x, int y)
    {
        MethodInfo info = typeof(CpuLoadPanel).GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingMethodException(name);
        info.Invoke(panel, new object[]
        {
            new MouseEventArgs(MouseButtons.Left, 1, x, y, 0),
        });
    }

    private static void Capture(CpuLoadPanel panel, string name)
    {
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            string path = Path.Combine(Path.GetTempPath(), name);
            bitmap.Save(path,
                System.Drawing.Imaging.ImageFormat.Png);
            Console.WriteLine(name + "=" + path);
        }
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var result = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        TraceFormat.Configure(result.Trace.Start, result.Trace.End,
            result.Trace.TickSeconds);

        using (var panel = new CpuLoadPanel
        {
            Width = 900,
            Height = 420,
        })
        {
            panel.UpdateTrace(result.Trace, preserveState: false);
            panel.CreateControl();
            Application.DoEvents();

            panel.DisplayMode = CpuDisplayMode.Histogram;
            Capture(panel, "ztrace_cpu_histogram.png");
            panel.DisplayMode = CpuDisplayMode.Polygon;
            Capture(panel, "ztrace_cpu_polygon.png");
            panel.DisplayMode = CpuDisplayMode.PolygonPerChannel;
            Capture(panel, "ztrace_cpu_polygon_channel.png");
            panel.ManualYMaxPercent = 50;
            Capture(panel, "ztrace_cpu_yaxis50.png");
            Console.WriteLine("manual=" + panel.ManualYMaxPercent);
            panel.ManualYMaxPercent = null;
            Console.WriteLine("auto=" + (panel.ManualYMaxPercent == null));

            using (var viewer = new TraceViewerBox
            {
                Width = 900,
                Height = 420,
            })
            {
                viewer.Trace = result.Trace;
                panel.SetViewer(viewer);
                Capture(panel, "ztrace_cpu_drag_before.png");
                var plot = (Rectangle)typeof(CpuLoadPanel).GetField(
                    "_plot", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance).GetValue(panel);
                int x = plot.Left + plot.Width / 2;
                int y = plot.Top + 3;
                CallMouse(panel, "OnMouseDown", x, y);
                CallMouse(panel, "OnMouseMove", x + 120, y);
                CallMouse(panel, "OnMouseUp", x + 120, y);
                var range = viewer.TimeSelection;
                Console.WriteLine("drag selection=" +
                    (range.HasValue
                        ? range.Value.Item1.ToString("0.000000") + ".." +
                          range.Value.Item2.ToString("0.000000")
                        : "none"));
                CallMouse(panel, "OnMouseDown", x, y);
                CallMouse(panel, "OnMouseUp", x, y);
                Console.WriteLine("click clear=" +
                    (viewer.TimeSelection == null));
            }

            using (var axis = new CpuYAxisForm(false, 75))
            {
                axis.Show();
                Application.DoEvents();
                Console.WriteLine("axis auto=" + axis.Auto +
                                  " max=" + axis.MaxPercent);
                axis.Close();
            }
        }
        return 0;
    }
}
