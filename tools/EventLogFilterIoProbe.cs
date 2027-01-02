using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class EventLogFilterIoProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static void CheckState(string label, EventLogFilterState actual,
        EventLogFilterState expected)
    {
        bool ok = actual != null &&
                  actual.IncludePatterns == expected.IncludePatterns &&
                  actual.ExcludePatterns == expected.ExcludePatterns &&
                  actual.ExcludeBefore == expected.ExcludeBefore &&
                  actual.ExcludeAfter == expected.ExcludeAfter &&
                  actual.HiddenCategories.SetEquals(
                      expected.HiddenCategories) &&
                  actual.HiddenActors.SetEquals(expected.HiddenActors) &&
                  actual.HiddenChannels.SetEquals(
                      expected.HiddenChannels);
        Check(label, ok, actual == null
            ? "actual=null"
            : "include='" + actual.IncludePatterns.Replace("\n", "\\n") +
              "' exclude='" + actual.ExcludePatterns + "' before='" +
              actual.ExcludeBefore + "' after='" + actual.ExcludeAfter +
              "' categories=" + actual.HiddenCategories.Count +
              " actors=" + actual.HiddenActors.Count +
              " channels=" + actual.HiddenChannels.Count);
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);
        trace.Log.Add(new TraceLogEntry
        {
            Time = trace.End,
            Kind = EventKind.UserEvent,
            Category = "User events",
            ActorName = "main",
            Actor = trace.Actors.FirstOrDefault(actor =>
                actor.Name == "main"),
            Channel = "probe-channel",
            ChannelValue = 42,
            Text = "[probe-channel] 42",
        });

        var panel = new EventLogPanel();
        panel.SetTrace(trace);

        var expected = new EventLogFilterState
        {
            IncludePatterns = "thread\nqueue",
            ExcludePatterns = "^idle",
            ExcludeBefore = "0:01.000.000",
            ExcludeAfter = "0:02.000.000",
        };
        expected.HiddenCategories.Add("User events");
        expected.HiddenActors.Add("Philosopher 0");
        expected.HiddenChannels.Add("probe-channel");

        string path = Path.Combine(Path.GetTempPath(),
            "ztrace_event_log_filter_probe.json");
        string badPath = path + ".bad";

        using (var first = new EventLogFilterForm(panel))
        {
            first.SetState(expected);
            first.SaveStateTo(path);
            Check("saved file exists", File.Exists(path),
                "path=" + path + " bytes=" +
                (File.Exists(path) ? new FileInfo(path).Length : 0));
        }

        using (var second = new EventLogFilterForm(panel))
        {
            bool loadOk = second.LoadStateFrom(path, out string error);
            Check("load returns true", loadOk, "error='" + error + "'");
            CheckState("roundtrip dialog state", second.CurrentState,
                expected);
            CheckState("roundtrip applied state",
                panel.AdvancedFilterState, expected);

            File.WriteAllText(badPath, "{ not valid json");
            bool badLoaded = second.LoadStateFrom(badPath,
                out string badError);
            Check("invalid file rejected",
                !badLoaded && !string.IsNullOrEmpty(badError),
                "loaded=" + badLoaded + " error='" + badError + "'");
            CheckState("state unchanged after bad load",
                second.CurrentState, expected);
        }

        try { File.Delete(path); } catch { }
        try { File.Delete(badPath); } catch { }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
