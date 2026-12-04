using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class MeasureDebounceProbe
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

    private static object Call(object target, string name,
        params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(name, Flags);
        if (method == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return method.Invoke(target, args);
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
        double start = trace.Start + 1.0;
        double end = trace.Start + 2.0;

        using (var host = new Form
               {
                   ClientSize = new Size(940, 700),
                   Text = "Measure Debounce Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            host.Controls.Add(viewer);
            host.Show();
            Application.DoEvents();
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.SetTimeSelection(start, end);

            using var tool = new MeasureToolForm(viewer);
            tool.Show();
            Application.DoEvents();
            var startBox = (TextBox)Field(tool, "_startBox");
            var endBox = (TextBox)Field(tool, "_endBox");
            var startTimer = (System.Windows.Forms.Timer)Field(tool,
                "_startTimer");
            var endTimer = (System.Windows.Forms.Timer)Field(tool,
                "_endTimer");

            Check("debounce interval 250 ms",
                startTimer.Interval == 250 && endTimer.Interval == 250,
                "start=" + startTimer.Interval + " end=" +
                endTimer.Interval);
            Check("initial values",
                Math.Abs((double)Field(tool, "_start") - start) < 1e-9 &&
                Math.Abs((double)Field(tool, "_end") - end) < 1e-9,
                "start=" + Field(tool, "_start") + " end=" +
                Field(tool, "_end"));

            double newStart = trace.Start + 3.0;
            startBox.Text = TraceFormat.Clock(newStart);
            Check("edit starts timer without applying",
                startTimer.Enabled &&
                Math.Abs((double)Field(tool, "_start") - start) < 1e-9,
                "timer=" + startTimer.Enabled + " start=" +
                Field(tool, "_start"));
            Thread.Sleep(400);
            Application.DoEvents();
            Check("timer applies after 250 ms",
                !startTimer.Enabled &&
                Math.Abs((double)Field(tool, "_start") - newStart) < 1e-9 &&
                startBox.BackColor == SystemColors.Window,
                "timer=" + startTimer.Enabled + " start=" +
                Field(tool, "_start"));

            startBox.Text = "not a clock";
            Thread.Sleep(400);
            Application.DoEvents();
            Check("invalid clock turns salmon",
                startBox.BackColor == Color.Salmon &&
                Math.Abs((double)Field(tool, "_start") - newStart) < 1e-9,
                "color=" + startBox.BackColor + " start=" +
                Field(tool, "_start"));

            startBox.Text = TraceFormat.Clock(newStart);
            Thread.Sleep(400);
            Application.DoEvents();
            double newEnd = trace.Start + 4.0;
            endBox.Text = TraceFormat.Clock(newEnd);
            Call(tool, "Apply");
            Application.DoEvents();
            var range = viewer.TimeSelection;
            Check("Apply flushes pending end edit",
                range.HasValue &&
                Math.Abs(range.Value.Start - newStart) < 1e-9 &&
                Math.Abs(range.Value.End - newEnd) < 1e-9,
                "range=" + (range.HasValue
                    ? range.Value.Start.ToString("0.000000") + ".." +
                      range.Value.End.ToString("0.000000")
                    : "null"));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/measure-debounce.png";
            using (var bitmap = new Bitmap(tool.Width, tool.Height))
            {
                tool.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, tool.Width, tool.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("screenshot written", File.Exists(png) &&
                new FileInfo(png).Length > 0, png);
            tool.Close();
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
