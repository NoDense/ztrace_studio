using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class StackZoomProbe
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

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        DemoTrace trace = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        var panel = new StackUsagePanel();
        var host = new Form { ClientSize = new Size(900, 460) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(trace, false);
        panel.SyncToView = false;
        int rangeEvents = 0;
        panel.RangeChanged += (sender, args) => rangeEvents++;
        double fullSpan = panel.RangeEnd - panel.RangeStart;
        Check("stack full range", Math.Abs(panel.RangeStart -
                trace.Start) < 1e-9 &&
            Math.Abs(panel.RangeEnd - trace.End) < 1e-9,
            "range=" + panel.RangeStart.ToString("F6") + ".." +
            panel.RangeEnd.ToString("F6"));

        panel.ZoomIn();
        double halfSpan = panel.RangeEnd - panel.RangeStart;
        Check("stack zoom in", Math.Abs(halfSpan - fullSpan / 2) < 1e-6 &&
            rangeEvents == 1,
            "span=" + halfSpan.ToString("F6") + " events=" +
            rangeEvents);
        double center = (panel.RangeStart + panel.RangeEnd) / 2;
        panel.ZoomOut();
        Check("stack zoom out",
            Math.Abs(panel.RangeEnd - panel.RangeStart - fullSpan) < 1e-6,
            "span=" + (panel.RangeEnd - panel.RangeStart)
                .ToString("F6"));

        panel.ZoomIn();
        double before = panel.RangeStart;
        panel.UpdateTrace(trace, true);
        Check("stack live preserves range",
            Math.Abs(panel.RangeStart - before) < 1e-9,
            "start=" + panel.RangeStart.ToString("F6") +
            " before=" + before.ToString("F6"));
        panel.FitToFull();
        Check("stack fit",
            Math.Abs(panel.RangeStart - trace.Start) < 1e-9 &&
            Math.Abs(panel.RangeEnd - trace.End) < 1e-9,
            "range=" + panel.RangeStart.ToString("F6") + ".." +
            panel.RangeEnd.ToString("F6"));
        panel.SyncToView = true;
        panel.ZoomIn();
        panel.FitToFull();
        panel.SyncToView = false;
        Check("stack fit clears own zoom",
            Math.Abs(panel.RangeStart - trace.Start) < 1e-9 &&
            Math.Abs(panel.RangeEnd - trace.End) < 1e-9,
            "range=" + panel.RangeStart.ToString("F6") + ".." +
            panel.RangeEnd.ToString("F6"));

        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }

        var doc = new StackUsageDocument();
        doc.ClientSize = new Size(900, 500);
        doc.Panel.UpdateTrace(trace, false);
        doc.Show();
        Application.DoEvents();
        ToolStripButton sync = (ToolStripButton)Field(doc, "_sync");
        ToolStripTextBox range = (ToolStripTextBox)Field(doc, "_range");
        Check("stack document toolbar", sync.Checked &&
            range.Text.Contains(" - ") &&
            range.Text.StartsWith("0:00.000.000"),
            "sync=" + sync.Checked + " range=" + range.Text);
        doc.Panel.SyncToView = false;
        doc.Panel.ZoomIn();
        Application.DoEvents();
        Check("stack toolbar range updates",
            !range.Text.EndsWith("0:13.958.313"),
            "range=" + range.Text);

        string output = "D:/CrawlerLab/output/stack-zoom.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(doc.Width, doc.Height))
        {
            doc.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, doc.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("stack screenshot", File.Exists(output), output);

        doc.Close();
        doc.Dispose();
        host.Close();
        host.Dispose();
        panel.Dispose();

        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }
}
