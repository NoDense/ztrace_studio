using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ServiceCallProbe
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

    private static double BlockedSeconds(DemoTrace trace, double start,
        double end)
    {
        double total = 0;
        foreach (TraceActor actor in trace.Actors)
        {
            foreach (TraceInstance instance in
                         TraceInstanceQueries.ForActor(actor))
            {
                if (instance.Start < start || instance.Start > end)
                    continue;
                total += Math.Max(0.0,
                    instance.Response - instance.Execution);
            }
        }
        return total;
    }

    private static bool IsService(TraceLogEntry entry)
    {
        switch (entry.Kind)
        {
            case EventKind.Call:
            case EventKind.Block:
            case EventKind.Return:
            case EventKind.Timeout:
            case EventKind.Error:
                return true;
            default:
                return false;
        }
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        int expected = trace.Log.Count(IsService);
        using (var view = new ServiceCallIntensityDocument())
        {
            view.Show();
            view.Size = new Size(900, 420);
            Application.DoEvents();
            view.SetTrace(trace);
            Application.DoEvents();
            Check("service call total",
                expected > 0 && view.Panel.TotalCalls == expected &&
                view.Panel.Slices == 50,
                "expected=" + expected + " actual=" +
                view.Panel.TotalCalls + " slices=" + view.Panel.Slices);

            view.Panel.Slices = 20;
            Check("slices preserve total",
                view.Panel.Slices == 20 &&
                view.Panel.TotalCalls == expected,
                "slices=" + view.Panel.Slices + " total=" +
                view.Panel.TotalCalls);
            view.Panel.Slices = 50;

            using (var viewer = new TraceViewerBox())
            {
                viewer.Size = new Size(900, 300);
                viewer.UpdateTrace(trace, preserveView: false);
                viewer.SetView(trace.Start + 1.0, trace.Start + 2.0);
                view.SetViewer(viewer);
                view.Panel.SyncToView = true;
                Application.DoEvents();
                var viewRange = viewer.ViewRange;
                int windowExpected = trace.Log.Count(e =>
                    e.Time >= viewRange.Item1 &&
                    e.Time <= viewRange.Item2 && IsService(e));
                Check("sync follows Trace View range",
                    Math.Abs(view.Panel.RangeStart -
                        viewRange.Item1) < 1e-9 &&
                    Math.Abs(view.Panel.RangeEnd -
                        viewRange.Item2) < 1e-9 &&
                    view.Panel.TotalCalls == windowExpected,
                    "range=" + view.Panel.RangeStart.ToString("0.000") +
                    ".." + view.Panel.RangeEnd.ToString("0.000") +
                    " calls=" + view.Panel.TotalCalls +
                    " expected=" + windowExpected);
            }

            view.Panel.FitToFull();
            Application.DoEvents();
            Check("fit restores full trace",
                Math.Abs(view.Panel.RangeStart - trace.Start) < 1e-9 &&
                Math.Abs(view.Panel.RangeEnd - trace.End) < 1e-9 &&
                view.Panel.TotalCalls == expected,
                "range=" + view.Panel.RangeStart.ToString("0.000") +
                ".." + view.Panel.RangeEnd.ToString("0.000") +
                " total=" + view.Panel.TotalCalls);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/service-call-intensity.png";
            using (var bitmap = new Bitmap(view.Width, view.Height))
            {
                view.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, view.Width, view.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("service call screenshot", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);
        }

        using (var block = new ServiceCallIntensityDocument(
                   "Service Call Block Time", "ServiceCallBlockTime",
                   ServiceCallMetric.BlockTime))
        {
            block.Show();
            block.Size = new Size(900, 420);
            Application.DoEvents();
            block.SetTrace(trace);
            Application.DoEvents();
            double expectedBlocked = BlockedSeconds(trace, trace.Start,
                trace.End);
            Check("block time total",
                block.Panel.Metric == ServiceCallMetric.BlockTime &&
                expectedBlocked > 0 &&
                Math.Abs(block.Panel.TotalSeconds - expectedBlocked) <
                    0.001 &&
                block.Panel.TotalCalls == 0,
                "expected=" + expectedBlocked.ToString("0.000") +
                " actual=" + block.Panel.TotalSeconds.ToString("0.000") +
                " calls=" + block.Panel.TotalCalls);

            using (var viewer = new TraceViewerBox())
            {
                viewer.Size = new Size(900, 300);
                viewer.UpdateTrace(trace, preserveView: false);
                viewer.SetView(trace.Start + 1.0, trace.Start + 2.0);
                block.SetViewer(viewer);
                block.Panel.SyncToView = true;
                Application.DoEvents();
                double windowExpected = BlockedSeconds(trace,
                    viewer.ViewRange.Item1, viewer.ViewRange.Item2);
                Check("block time sync range",
                    Math.Abs(block.Panel.TotalSeconds - windowExpected) <
                        0.001,
                    "range=" + block.Panel.RangeStart.ToString("0.000") +
                    ".." + block.Panel.RangeEnd.ToString("0.000") +
                    " actual=" +
                    block.Panel.TotalSeconds.ToString("0.000") +
                    " expected=" + windowExpected.ToString("0.000"));
            }

            block.Panel.FitToFull();
            Application.DoEvents();
            Check("block time fit full",
                Math.Abs(block.Panel.TotalSeconds - expectedBlocked) <
                    0.001,
                "total=" + block.Panel.TotalSeconds.ToString("0.000"));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png =
                "D:/CrawlerLab/output/service-call-block-time.png";
            using (var bitmap = new Bitmap(block.Width, block.Height))
            {
                block.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, block.Width, block.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("block time screenshot", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);
        }

        using (var main = new MainForm())
        {
            main.Show();
            Application.DoEvents();
            main.OpenPath(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            Application.DoEvents();
            var doc = (ServiceCallIntensityDocument)Field(main,
                "_serviceCallDoc");
            var blockDoc = (ServiceCallIntensityDocument)Field(main,
                "_serviceBlockDoc");
            ToolStripMenuItem menu = null;
            ToolStripMenuItem blockMenu = null;
            foreach (ToolStripItem top in main.MainMenuStrip.Items)
            {
                var item = top as ToolStripMenuItem;
                if (item == null || item.Text != "Vie&ws") continue;
                foreach (ToolStripItem sub in item.DropDownItems)
                {
                    var child = sub as ToolStripMenuItem;
                    if (child == null) continue;
                    if (child.Text == "Service Call Intensity")
                        menu = child;
                    if (child.Text == "Service Call Block Time")
                        blockMenu = child;
                }
            }
            Check("MainForm Service Call wiring",
                menu != null && doc != null &&
                doc.Panel.TotalCalls == expected &&
                blockMenu != null && blockDoc != null &&
                blockDoc.Panel.TotalSeconds > 0,
                "menu=" + (menu != null) + " total=" +
                (doc != null ? doc.Panel.TotalCalls : -1) +
                " blockMenu=" + (blockMenu != null) + " block=" +
                (blockDoc != null
                    ? blockDoc.Panel.TotalSeconds.ToString("0.000")
                    : "-"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
