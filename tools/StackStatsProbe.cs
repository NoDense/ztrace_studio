using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class StackStatsProbe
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

        Directory.CreateDirectory("D:/CrawlerLab/output");
        string path = "D:/CrawlerLab/output/stack-usage-stats.png";

        using (var form = new Form
               {
                   ClientSize = new Size(960, 520),
                   Text = "Stack Usage Stats Probe",
               })
        {
            var panel = new StackUsagePanel
            {
                Dock = DockStyle.Fill,
                Trace = trace,
            };
            form.Controls.Add(panel);
            form.Show();
            Application.DoEvents();
            panel.Refresh();
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, panel.Width, panel.Height));
                bitmap.Save(path, ImageFormat.Png);
            }
        }

        var sampled = trace.Actors
            .Where(a => a.StackSamples.Count > 0)
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (TraceActor actor in sampled)
        {
            int? free = actor.MinUnusedStack;
            if (!free.HasValue && actor.StackSamples.Count > 0)
                free = actor.StackSamples.Min(s => s.Unused);
            int? used = actor.StackSize.HasValue && free.HasValue
                ? Math.Max(0, actor.StackSize.Value - free.Value)
                : (int?)null;
            Console.WriteLine(actor.Name +
                ": stack=" + (actor.StackSize?.ToString() ?? "-") +
                " free=" + (free?.ToString() ?? "-") +
                " used=" + (used?.ToString() ?? "-") +
                " samples=" + actor.StackSamples.Count);
        }

        TraceActor idle = sampled.FirstOrDefault(a => a.Name == "idle 00");
        TraceActor tz = sampled.FirstOrDefault(a => a.Name == "TzCtrl");
        TraceActor phil = sampled.FirstOrDefault(
            a => a.Name == "Philosopher 0");
        Check("idle 00 min unused = 212",
            idle != null && idle.MinUnusedStack == 212,
            "actual=" + (idle?.MinUnusedStack?.ToString() ?? "missing"));
        Check("TzCtrl min unused = 72",
            tz != null && tz.MinUnusedStack == 72,
            "actual=" + (tz?.MinUnusedStack?.ToString() ?? "missing"));
        Check("Philosopher 0 min unused = 392",
            phil != null && phil.MinUnusedStack == 392,
            "actual=" + (phil?.MinUnusedStack?.ToString() ?? "missing"));
        Check("sampled actors = 8", sampled.Count == 8,
            "actual=" + sampled.Count);
        Check("screenshot written",
            File.Exists(path) && new FileInfo(path).Length > 0,
            path + " bytes=" +
            (File.Exists(path) ? new FileInfo(path).Length : 0));

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
