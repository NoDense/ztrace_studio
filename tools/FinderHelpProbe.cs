using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class FinderHelpProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;
    private static int _activations;
    private static TraceSearchResult _lastResult;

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

    private static object StaticCall(Type type, string name,
        params object[] args)
    {
        MethodInfo method = type.GetMethod(name,
            Flags | BindingFlags.Static);
        if (method == null) throw new MissingMethodException(
            type.Name, name);
        return method.Invoke(null, args);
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

        int viewTopics = TraceHelpCatalog.Topics.Count(t => t.IsView);
        int allTopics = TraceHelpCatalog.Topics.Count;

        using (var finder = new FinderForm())
        {
            finder.SetTrace(trace);
            finder.ResultActivated += (_, result) =>
            {
                _activations++;
                _lastResult = result;
            };

            finder.SetQuery("view");
            var response = (TraceSearchResponse)Field(finder, "_response");
            Check("view lists all view help topics",
                finder.TotalMatches == viewTopics &&
                finder.ResultCount == viewTopics &&
                response.Results.All(r =>
                    r.Kind == TraceSearchKind.Help && r.HelpIsView),
                "total=" + finder.TotalMatches + " views=" +
                viewTopics + " first=" +
                (response.Results.Count > 0
                    ? response.Results[0].HelpTitle : "-"));

            finder.SetQuery("helpall");
            response = (TraceSearchResponse)Field(finder, "_response");
            Check("helpall lists every topic",
                finder.TotalMatches == allTopics &&
                finder.ResultCount == allTopics,
                "total=" + finder.TotalMatches + " all=" +
                allTopics);

            finder.SetQuery("help");
            Check("bare help lists every topic",
                finder.TotalMatches == allTopics,
                "total=" + finder.TotalMatches);

            finder.SetQuery("help organizer");
            response = (TraceSearchResponse)Field(finder, "_response");
            TraceSearchResult bookmark = response.Results.Count > 0
                ? response.Results[0] : null;
            Check("help keyword match and formatting",
                finder.TotalMatches == 1 && bookmark != null &&
                bookmark.HelpTitle == "Bookmarks" &&
                Convert.ToString(StaticCall(typeof(FinderForm),
                    "TypeText", bookmark)) == "Help" &&
                Convert.ToString(StaticCall(typeof(FinderForm),
                    "DescriptionText", bookmark)) == "(help page)" &&
                Convert.ToString(StaticCall(typeof(FinderForm),
                    "FormatText", bookmark)) == "Bookmarks" &&
                Convert.ToString(StaticCall(typeof(FinderForm),
                    "Describe", bookmark)).Contains("fmt-abs"),
                "total=" + finder.TotalMatches + " title=" +
                (bookmark != null ? bookmark.HelpTitle : "-"));

            finder.SetQuery("view trace");
            response = (TraceSearchResponse)Field(finder, "_response");
            Check("view keyword match is a view help topic",
                response.Results.Count > 0 &&
                response.Results[0].HelpIsView &&
                Convert.ToString(StaticCall(typeof(FinderForm),
                    "DescriptionText", response.Results[0])) ==
                    "(view help)",
                "first=" + (response.Results.Count > 0
                    ? response.Results[0].HelpTitle : "-"));

            finder.SetQuery("help zzzz");
            Check("no help match", finder.TotalMatches == 0 &&
                finder.ResultCount == 0,
                "total=" + finder.TotalMatches);

            finder.SetQuery("help trace where time > 1 s");
            response = (TraceSearchResponse)Field(finder, "_response");
            Check("where rejected for help",
                finder.TotalMatches == 0 &&
                response.Note.Contains("not supported for help"),
                "note='" + response.Note + "'");

            finder.SetQuery("help organizer");
            bool moved = finder.FindNext();
            Application.DoEvents();
            Check("help result activation",
                moved && _activations == 1 && _lastResult != null &&
                _lastResult.Kind == TraceSearchKind.Help &&
                _lastResult.HelpTitle == "Bookmarks",
                "moved=" + moved + " title=" +
                (_lastResult != null ? _lastResult.HelpTitle : "-"));
        }

        using (var quick = new QuickFinderForm())
        {
            quick.SetTrace(trace);
            quick.SetQuery("help trace view");
            var response = (TraceSearchResponse)Field(quick, "_response");
            Check("Quick Finder shows help results",
                quick.TotalMatches > 0 &&
                quick.ResultCount == quick.TotalMatches &&
                response.Results.All(r =>
                    r.Kind == TraceSearchKind.Help),
                "total=" + quick.TotalMatches + " rows=" +
                quick.ResultCount);
        }

        using (var form = new MainForm())
        {
            form.Show();
            Application.DoEvents();
            form.OpenPath(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            Application.DoEvents();
            Call(form, "ShowFinder");
            Application.DoEvents();
            var finder = (FinderForm)Field(form, "_finder");
            finder.SetQuery("help organizer");
            finder.FindNext();
            Application.DoEvents();
            Form viewer = Application.OpenForms.Cast<Form>()
                .FirstOrDefault(f => f.Text == "Help - Bookmarks");
            Check("MainForm opens help viewer",
                viewer != null && viewer.Visible,
                "viewer=" + (viewer != null ? viewer.Text : "-"));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/finder-help.png";
            if (viewer != null)
            {
                using (var bitmap = new Bitmap(viewer.Width,
                           viewer.Height))
                {
                    viewer.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, viewer.Width,
                            viewer.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
            }
            Check("help viewer screenshot", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + (File.Exists(png)
                    ? new FileInfo(png).Length.ToString() : "0"));

            finder.SetQuery("help layouts");
            finder.FindNext();
            Application.DoEvents();
            List<Form> helpForms = Application.OpenForms.Cast<Form>()
                .Where(f => f.Text.StartsWith("Help - "))
                .ToList();
            Form reused = helpForms.FirstOrDefault();
            Check("MainForm reuses help viewer",
                helpForms.Count == 1 && ReferenceEquals(reused, viewer) &&
                reused.Text == "Help - Layouts",
                "count=" + helpForms.Count + " title=" +
                (reused != null ? reused.Text : "-"));
            if (viewer != null) viewer.Close();
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
