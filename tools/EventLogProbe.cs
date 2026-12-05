using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class EventLogProbe
{
    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name,
            BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.Instance);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    private static IList ListField(object target, string name)
    {
        return (IList)Field(target, name);
    }

    private static void PrintRow(string label, object row)
    {
        Console.WriteLine(label + ": time=" +
            ((double)Field(row, "Time")).ToString("0.000000") +
            " actor='" + Field(row, "Actor") + "'" +
            " text='" + Field(row, "Text") + "'" +
            " boundary=" + Field(row, "IsTraceBoundary"));
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var panel = new EventLogPanel();
        var result = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        TraceFormat.Configure(result.Trace.Start, result.Trace.End,
            result.Trace.TickSeconds);
        panel.SetTrace(result.Trace);

        Console.WriteLine("baseline visible=" + panel.VisibleRowCount +
                          " total=" + panel.TotalRowCount);
        IList visible = ListField(panel, "_visible");
        PrintRow("first", visible[0]);
        PrintRow("last", visible[visible.Count - 1]);

        panel.ShowStartEnd = false;
        Console.WriteLine("without boundaries=" + panel.VisibleRowCount);
        panel.ShowStartEnd = true;
        Console.WriteLine("with boundaries=" + panel.VisibleRowCount);

        var filter = (TextBox)Field(panel, "_filter");
        int beforePending = panel.VisibleRowCount;
        filter.Text = "queue";
        Console.WriteLine("pending queue=" + panel.VisibleRowCount +
                          " (before=" + beforePending + ")");
        panel.ApplyQuickFilter();
        Console.WriteLine("apply queue=" + panel.VisibleRowCount);
        filter.Text = "thread";
        panel.ApplyQuickFilter();
        Console.WriteLine("include thread=" + panel.VisibleRowCount);
        filter.Text = "";
        panel.ApplyQuickFilter();
        Console.WriteLine("reset=" + panel.VisibleRowCount);

        string error;
        var excludeMain = new EventLogFilterState
        {
            ExcludePatterns = "^main",
        };
        Console.WriteLine("exclude ^main=" +
            panel.ApplyAdvancedFilter(excludeMain, out error) +
            "/" + panel.VisibleRowCount + " err=" + error);

        var timeRange = new EventLogFilterState
        {
            ExcludeBefore = "1.0",
            ExcludeAfter = "1.5",
        };
        Console.WriteLine("time 1.0-1.5=" +
            panel.ApplyAdvancedFilter(timeRange, out error) +
            "/" + panel.VisibleRowCount + " err=" + error);

        var hideIdle = new EventLogFilterState();
        hideIdle.HiddenActors.Add("idle 00");
        Console.WriteLine("hide idle 00=" +
            panel.ApplyAdvancedFilter(hideIdle, out error) +
            "/" + panel.VisibleRowCount + " err=" + error);

        var hideContext = new EventLogFilterState();
        hideContext.HiddenCategories.Add("Context switches");
        Console.WriteLine("hide context=" +
            panel.ApplyAdvancedFilter(hideContext, out error) +
            "/" + panel.VisibleRowCount + " err=" + error);

        var clear = new EventLogFilterState();
        panel.ApplyAdvancedFilter(clear, out error);
        Console.WriteLine("advanced cleared=" + panel.VisibleRowCount);

        Console.WriteLine("eventTypeMarker=" + panel.ShowEventTypeMarker +
                          " actorMarker=" + panel.ShowActorMarker);

        string path = Path.Combine(Path.GetTempPath(),
            "ztrace_eventlog_probe.csv");
        int exported = panel.Export(path);
        string[] lines = File.ReadAllLines(path);
        Console.WriteLine("exported=" + exported + " lines=" + lines.Length);
        Console.WriteLine("header=" + lines[0]);
        Console.WriteLine("firstRow=" + lines[1]);
        Console.WriteLine("lastRow=" + lines[lines.Length - 1]);
        File.Delete(path);

        panel.Dispose();
        return 0;
    }
}
