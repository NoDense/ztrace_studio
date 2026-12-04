using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class FilterPanelProbe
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

        var panel = new FilterPanel();
        panel.SetTrace(trace);
        Check("baseline actor count", panel.DisplayedActorCount == 10,
            "count=" + panel.DisplayedActorCount);
        Check("all visible baseline",
            trace.Actors.All(a => a.Visible), "visible=all");

        panel.SetActorSearch("Phil");
        Check("search filters actor list",
            panel.DisplayedActorCount == 6,
            "count=" + panel.DisplayedActorCount);
        panel.SetActorSearch("");
        Check("clear search restores list",
            panel.DisplayedActorCount == 10,
            "count=" + panel.DisplayedActorCount);

        panel.SetAll(false);
        Check("disable all",
            trace.Actors.All(a => !a.Visible) &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Service) &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice),
            "hidden=" + trace.Actors.Count(a => !a.Visible));
        panel.SetAll(true);
        Check("enable all",
            trace.Actors.All(a => a.Visible) &&
            panel.Filter.IsCategoryVisible(TraceEventCategory.Service) &&
            panel.Filter.IsCategoryVisible(TraceEventCategory.Notice),
            "visible=" + trace.Actors.Count(a => a.Visible));

        var state = new TraceFilterState();
        state.HiddenActors.Add("Philosopher 0");
        state.HiddenCategories.Add("Notice");
        panel.ApplyState(state);
        TraceActor philosopher = trace.Actors.First(
            a => a.Name == "Philosopher 0");
        Check("apply state hides actor",
            !philosopher.Visible &&
            trace.Actors.First(a => a.Name == "main").Visible,
            "philosopher=" + philosopher.Visible);
        Check("apply state hides category",
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice) &&
            panel.Filter.IsCategoryVisible(TraceEventCategory.Service),
            "notice=" + panel.Filter.IsCategoryVisible(
                TraceEventCategory.Notice));

        string path = Path.Combine(Path.GetTempPath(),
            "ztrace_filter_panel_probe.json");
        panel.SaveFilterTo(path);
        panel.SetAll(true);
        bool loadOk = panel.LoadFilterFrom(path, out string error);
        Check("save/load filter roundtrip",
            loadOk && !philosopher.Visible &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice),
            "loaded=" + loadOk + " error='" + error + "'");
        TraceFilterState captured = panel.CaptureState();
        Check("captured state contains hidden entries",
            captured.HiddenActors.Contains("Philosopher 0") &&
            captured.HiddenCategories.Contains("Notice"),
            "actors=" + collected(captured.HiddenActors) +
            " categories=" + collected(captured.HiddenCategories));

        try { File.Delete(path); } catch { }
        panel.Dispose();

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static string collected(System.Collections.Generic.List<string> list)
    {
        return string.Join(",", list);
    }
}
