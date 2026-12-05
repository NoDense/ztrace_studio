using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class FinderLargeProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;
    private static int _activations;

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

        using (var form = new FinderForm())
        {
            form.SetTrace(trace);
            form.ResultActivated += (_, result) => _activations++;

            var watch = Stopwatch.StartNew();
            form.SetQuery("event where cpu = 0");
            watch.Stop();
            Console.WriteLine("large search=" + watch.ElapsedMilliseconds +
                              " ms");
            Check("full result count beyond 5000",
                form.TotalMatches == 197204 &&
                form.ResultCount == 197204,
                "total=" + form.TotalMatches + " rows=" +
                form.ResultCount + " ms=" + watch.ElapsedMilliseconds);

            form.Show();
            Application.DoEvents();
            var results = (ListView)Field(form, "_results");
            Check("virtual ListView sized to full result set",
                results.VirtualMode &&
                results.VirtualListSize == 197204,
                "virtual=" + results.VirtualMode +
                " size=" + results.VirtualListSize);

            var status = (ToolStripStatusLabel)Field(form,
                "_statusLabel");
            Check("status shows full count without truncation",
                status.Text == "Found 197204 matches",
                "'" + status.Text + "'");

            int anchor = (int)Field(form, "_current");
            Check("search anchors the first virtual row",
                anchor == 0 &&
                results.SelectedIndices.Count == 1 &&
                results.SelectedIndices[0] == 0,
                "current=" + anchor + " selected=" +
                (results.SelectedIndices.Count > 0
                    ? results.SelectedIndices[0].ToString() : "-"));

            bool moved = form.FindNext();
            Application.DoEvents();
            Check("Find Next moves past the anchored row",
                moved && _activations == 1 &&
                results.SelectedIndices.Count == 1 &&
                results.SelectedIndices[0] == 1,
                "moved=" + moved + " activations=" + _activations +
                " selected=" + (results.SelectedIndices.Count > 0
                    ? results.SelectedIndices[0].ToString() : "-"));
            form.FindNext();
            Application.DoEvents();
            Check("Find Next advances in virtual list",
                _activations == 2 &&
                results.SelectedIndices.Count == 1 &&
                results.SelectedIndices[0] == 2,
                "activations=" + _activations + " selected=" +
                (results.SelectedIndices.Count > 0
                    ? results.SelectedIndices[0].ToString() : "-"));

            Call(form, "SelectResult", 150000, false);
            Application.DoEvents();
            int current = (int)Field(form, "_current");
            Check("select and scroll to high virtual index",
                current == 150000 &&
                results.SelectedIndices.Count == 1 &&
                results.SelectedIndices[0] == 150000,
                "current=" + current + " selected=" +
                (results.SelectedIndices.Count > 0
                    ? results.SelectedIndices[0].ToString() : "-"));

            form.SetQuery("event thread");
            Application.DoEvents();
            Check("small query still works",
                form.TotalMatches == 853 && form.ResultCount == 853 &&
                results.VirtualListSize == 853 &&
                status.Text == "Found 853 matches",
                "total=" + form.TotalMatches + " rows=" +
                form.ResultCount + " size=" +
                results.VirtualListSize + " status='" +
                status.Text + "'");

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/finder-large.png";
            form.SetQuery("event where cpu = 0");
            Application.DoEvents();
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, form.Width, form.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("large-result screenshot", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);

            using (var quick = new QuickFinderForm())
            {
                quick.SetTrace(trace);
                quick.SetQuery("event where cpu = 0");
                var count = (Label)Field(quick, "_count");
                Check("Quick Finder keeps 5000-result budget",
                    quick.TotalMatches == 197204 &&
                    quick.ResultCount == 5000 &&
                    count.Text ==
                        "Found 197204 matches (showing 5000)",
                    "total=" + quick.TotalMatches + " rows=" +
                    quick.ResultCount + " label='" + count.Text +
                    "'");
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
