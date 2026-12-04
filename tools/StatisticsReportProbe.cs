using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class StatisticsReportProbe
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

        var bookmarks = new List<TraceBookmark>
        {
            new TraceBookmark
            {
                Time = trace.Start + 1.0,
                Name = "Startup",
                Comment = "First <mark> & note",
            },
            new TraceBookmark
            {
                Time = trace.Start + 2.5,
                Name = "Steady",
                Comment = "Second & final",
            },
        };

        string html = StatisticsReport.BuildHtml(trace, bookmarks);
        Directory.CreateDirectory("D:/CrawlerLab/output");
        string path = "D:/CrawlerLab/output/statistics-report.html";
        File.WriteAllText(path, html, new UTF8Encoding(false));

        Check("records 196,812", html.Contains("196,812"),
            "length=" + html.Length);
        Check("platform", html.Contains("Zephyr-v3.0.0"),
            "platform=Zephyr-v3.0.0");
        Check("actor names",
            html.Contains("Philosopher 0") && html.Contains("idle 00"),
            "actors");
        Check("warnings section", html.Contains("Recorder Warnings") &&
            html.Contains("None."), "warnings=0");
        Check("bookmark rows",
            html.Contains("Startup") && html.Contains("Steady"),
            "bookmarks=2");
        Check("html escaping",
            html.Contains("&lt;mark&gt;") && html.Contains("&amp;"),
            "escaped comment and ampersand");

        double span = Math.Max(0, trace.End - trace.Start);
        TraceActor idle = trace.Actors.FirstOrDefault(
            a => a.Name == "idle 00");
        double idleCpu = idle == null
            ? 0
            : 100.0 * TraceInstanceQueries.ForActor(idle)
                .Sum(i => i.Execution) / span;
        string idleText = idleCpu.ToString("0.00",
            CultureInfo.InvariantCulture) + " %";
        Check("idle CPU usage", html.Contains(idleText),
            "expected=" + idleText);

        using (var form = new StatisticsReportForm(trace, bookmarks))
        {
            form.Show();
            Application.DoEvents();
            Check("report viewer html",
                form.CurrentHtml.Contains("Philosopher 0") &&
                form.CurrentHtml.Length > 1000,
                "length=" + form.CurrentHtml.Length);
            Check("report viewer title",
                form.Text.Contains("Statistics Report"), form.Text);
            ToolStripButton print = form.Controls.OfType<ToolStrip>()
                .SelectMany(t => t.Items.OfType<ToolStripButton>())
                .FirstOrDefault(b => b.Text == "Print...");
            bool hasPrintMethod = typeof(StatisticsReportForm).GetMethod(
                "PrintReport",
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Instance) != null;
            Check("report print action",
                print != null && print.Enabled && hasPrintMethod,
                "button=" + (print != null) + " method=" +
                hasPrintMethod);
            form.Close();
        }

        Check("html file written", File.Exists(path) &&
            new FileInfo(path).Length > 0,
            path + " bytes=" +
            (File.Exists(path) ? new FileInfo(path).Length : 0));

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
