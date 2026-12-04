using System;
using System.Collections;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class EventLogCategoryProbe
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

    private static string AdvancedCategory(object row)
    {
        if ((bool)Field(row, "IsContext")) return "Context switches";
        var kind = (EventKind)Field(row, "Kind");
        if (kind == EventKind.UserEvent) return "User events";
        if (kind == EventKind.Notice) return "Info / notice";
        return "Service";
    }

    private static int CountCategory(IList rows, string category)
    {
        int count = 0;
        foreach (object row in rows)
        {
            if ((bool)Field(row, "IsTraceBoundary")) continue;
            if (AdvancedCategory(row) == category) count++;
        }
        return count;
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

        var panel = new EventLogPanel();
        panel.SetTrace(trace);
        int baseline = panel.VisibleRowCount;
        IList all = (IList)typeof(EventLogPanel)
            .GetField("_all", Flags).GetValue(panel);
        int user = CountCategory(all, "User events");
        int service = CountCategory(all, "Service");
        int info = CountCategory(all, "Info / notice");
        Console.WriteLine("baseline=" + baseline + " user=" + user +
                          " service=" + service + " info=" + info);

        Check("hide User events",
            panel.SetCategoryVisible("User events", false) &&
            panel.VisibleRowCount == baseline - user,
            "visible=" + panel.VisibleRowCount +
            " expected=" + (baseline - user));
        Check("state hides User events",
            panel.AdvancedFilterState.HiddenCategories.Contains(
                "User events"), "hidden=" + string.Join(",",
                panel.AdvancedFilterState.HiddenCategories));
        Check("show User events",
            panel.SetCategoryVisible("User events", true) &&
            panel.VisibleRowCount == baseline,
            "visible=" + panel.VisibleRowCount);

        Check("hide Service",
            panel.SetCategoryVisible("Service", false) &&
            panel.VisibleRowCount == baseline - service,
            "visible=" + panel.VisibleRowCount +
            " expected=" + (baseline - service));
        Check("show Service",
            panel.SetCategoryVisible("Service", true) &&
            panel.VisibleRowCount == baseline,
            "visible=" + panel.VisibleRowCount);

        Check("hide Info / notice",
            panel.SetCategoryVisible("Info / notice", false) &&
            panel.VisibleRowCount == baseline - info,
            "visible=" + panel.VisibleRowCount +
            " expected=" + (baseline - info));
        Check("show Info / notice",
            panel.SetCategoryVisible("Info / notice", true) &&
            panel.VisibleRowCount == baseline,
            "visible=" + panel.VisibleRowCount);

        var userButton = (CheckBox)typeof(EventLogPanel)
            .GetField("_userEventsButton", Flags).GetValue(panel);
        panel.SetCategoryVisible("User events", false);
        Check("User Events button unchecked", !userButton.Checked,
            "checked=" + userButton.Checked);
        userButton.Checked = true;
        Check("User Events button restores",
            panel.VisibleRowCount == baseline &&
            !panel.AdvancedFilterState.HiddenCategories.Contains(
                "User events"),
            "visible=" + panel.VisibleRowCount);

        using (var form = new EventLogFilterForm(panel))
        {
            EventLogFilterState state = panel.AdvancedFilterState.Clone();
            state.HiddenCategories.Add("Service");
            bool applied = panel.ApplyAdvancedFilter(state,
                out string error);
            var serviceButton = (CheckBox)typeof(EventLogPanel)
                .GetField("_serviceButton", Flags).GetValue(panel);
            Check("advanced apply unchecks Service",
                applied && !serviceButton.Checked,
                "applied=" + applied + " error='" + error +
                "' checked=" + serviceButton.Checked);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
