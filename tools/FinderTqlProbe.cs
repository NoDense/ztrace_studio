using System;
using System.Collections.Generic;
using System.Linq;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class FinderTqlProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " + detail);
        if (!ok) _failures++;
    }

    private static int CountInstances(DemoTrace trace,
        Func<TraceInstance, bool> predicate)
    {
        int count = 0;
        foreach (TraceActor actor in trace.Actors)
        {
            foreach (TraceInstance instance in
                     TraceInstanceQueries.ForActor(actor))
            {
                if (predicate(instance)) count++;
            }
        }
        return count;
    }

    private static int CountInstances(DemoTrace trace,
        Func<TraceActor, bool> actorFilter,
        Func<TraceInstance, bool> predicate)
    {
        int count = 0;
        foreach (TraceActor actor in trace.Actors)
        {
            if (!actorFilter(actor)) continue;
            foreach (TraceInstance instance in
                     TraceInstanceQueries.ForActor(actor))
            {
                if (predicate(instance)) count++;
            }
        }
        return count;
    }

    [STAThread]
    private static int Main()
    {
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        Console.WriteLine($"trace: {trace.RecordCount} records, " +
                          $"{trace.Actors.Count} actors, " +
                          $"{trace.Log.Count} log, " +
                          $"{trace.ContextSwitches.Count} switches, " +
                          $"start={trace.Start:0.000000}");

        int expected = CountInstances(trace,
            i => i.Execution > 0.001);
        TraceSearchResponse r = TraceSearchEngine.Search(trace,
            "instance where execution > 1 ms");
        Check("instance execution > 1 ms", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = CountInstances(trace,
            a => a.Name.IndexOf("Philosopher",
                StringComparison.OrdinalIgnoreCase) >= 0,
            i => i.Response >= 0.001 && i.Fragmentation > 1);
        r = TraceSearchEngine.Search(trace,
            "instance Philosopher where response >= 1 ms and fragments > 1");
        Check("instance Philosopher response/fragments",
            r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        double from = trace.Start + 0.001;
        double to = trace.Start + 0.002;
        expected = trace.Log.Count(e => e.Time >= from && e.Time < to) +
                   trace.ContextSwitches.Count(c => c.Time >= from &&
                                                     c.Time < to);
        r = TraceSearchEngine.Search(trace,
            "event where time >= 1 ms and time < 2 ms");
        Check("event time range with ms units", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace,
            "event where kind = \"Context switch\"");
        Check("event kind = Context switch",
            r.Total == trace.ContextSwitches.Count,
            $"actual={r.Total} expected={trace.ContextSwitches.Count} " +
            $"note='{r.Note}'");

        expected = trace.Log.Count(e =>
            (e.Text ?? "").IndexOf("queue",
                StringComparison.OrdinalIgnoreCase) >= 0 &&
            (((e.Text ?? "").IndexOf("thread",
                  StringComparison.OrdinalIgnoreCase) >= 0) ||
             ((e.ActorName ?? "").IndexOf("thread",
                  StringComparison.OrdinalIgnoreCase) >= 0)));
        r = TraceSearchEngine.Search(trace,
            "event thread where text contains \"queue\"");
        Check("event term + text contains", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = 0;
        foreach (TraceActor actor in trace.Actors)
        {
            List<TraceInstance> list = TraceInstanceQueries.ForActor(actor);
            for (int i = 1; i < list.Count; i++)
            {
                if (list[i].Start - list[i - 1].End > 0) expected++;
            }
        }
        r = TraceSearchEngine.Search(trace,
            "instance where separation > 0");
        Check("instance separation > 0", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = trace.Actors.Count(a =>
            TraceInstanceQueries.ForActor(a).Count > 0);
        r = TraceSearchEngine.Search(trace,
            "instance where index = 1");
        Check("instance index = 1", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = CountInstances(trace,
            i => i.Execution >= 0.001 && i.Execution <= 0.002);
        r = TraceSearchEngine.Search(trace,
            "instance where execution between 1 ms and 2 ms");
        Check("instance execution between", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = CountInstances(trace,
            a => a.Name.IndexOf("Philosopher",
                     StringComparison.OrdinalIgnoreCase) >= 0 ||
                 string.Equals(a.Name, "idle 00",
                     StringComparison.OrdinalIgnoreCase),
            i => i.Execution > 0);
        r = TraceSearchEngine.Search(trace,
            "instance where (actor contains \"Philosopher\" or " +
            "actor = \"idle 00\") and execution > 0");
        Check("instance parentheses/or", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = CountInstances(trace,
            a => a.Priority > 0, i => true);
        r = TraceSearchEngine.Search(trace,
            "instance where priority > 0");
        Check("instance priority > 0", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = trace.ContextSwitches.Count(c =>
            (c.To ?? "").IndexOf("Philosopher",
                StringComparison.OrdinalIgnoreCase) >= 0);
        r = TraceSearchEngine.Search(trace,
            "event where actor contains \"Philosopher\" and " +
            "kind = \"Context switch\"");
        Check("context switch actor/kind", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        expected = trace.Log.Count + trace.ContextSwitches.Count;
        r = TraceSearchEngine.Search(trace, "event where cpu = 0");
        Check("event cpu = 0", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace,
            "event where time >= 0 s");
        Check("event time >= 0 s (offset)", r.Total == expected,
            $"actual={r.Total} expected={expected} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace, "instance where execution >");
        Check("invalid where syntax",
            r.Total == 0 && r.Note.IndexOf("Invalid where clause",
                StringComparison.OrdinalIgnoreCase) >= 0,
            $"total={r.Total} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace,
            "event where execution > 1 ms");
        Check("scope error (event + execution)",
            r.Total == 0 && r.Note.IndexOf("only valid for instance",
                StringComparison.OrdinalIgnoreCase) >= 0,
            $"total={r.Total} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace, "time 1 ms");
        double expectedTime = trace.Start + 0.001;
        bool timeOk = r.Total == 1 && r.Results.Count == 1 &&
            Math.Abs(r.Results[0].Time - expectedTime) < 1e-9;
        Check("time query 1 ms uses offset", timeOk,
            $"total={r.Total} time={(r.Results.Count > 0 ? r.Results[0].Time : -1):0.000000000} " +
            $"expected={expectedTime:0.000000000} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace, "event thread");
        Console.WriteLine($"INFO event thread total={r.Total} " +
                          $"returned={r.Results.Count} note='{r.Note}'");

        TraceActor p0 = trace.Actors.First(a => a.Name == "Philosopher 0");
        int p0Instances = TraceInstanceQueries.ForActor(p0).Count;
        r = TraceSearchEngine.Search(trace, "actor Philosopher 0");
        Check("actor name ending in 0",
            r.Total == p0Instances,
            $"actual={r.Total} expected={p0Instances} note='{r.Note}'");

        TraceActor idle = trace.Actors.First(a => a.Name == "idle 00");
        int idleInstances = TraceInstanceQueries.ForActor(idle).Count;
        r = TraceSearchEngine.Search(trace, "instance idle 00");
        Check("instance actor name ending in 00",
            r.Total == idleInstances,
            $"actual={r.Total} expected={idleInstances} note='{r.Note}'");

        r = TraceSearchEngine.Search(trace, "time NaN");
        Check("NaN timestamp rejected",
            r.Total == 0 && r.Note.IndexOf("Invalid timestamp",
                StringComparison.OrdinalIgnoreCase) >= 0,
            $"total={r.Total} note='{r.Note}'");

        string deep = new string('(', 100) + "time >= 0 s" +
                      new string(')', 100);
        r = TraceSearchEngine.Search(trace, "event where " + deep);
        Check("deep nesting rejected",
            r.Total == 0 && r.Note.IndexOf("nested too deeply",
                StringComparison.OrdinalIgnoreCase) >= 0,
            $"total={r.Total} note='{r.Note}'");

        Console.WriteLine($"RESULT failures={_failures}");
        return _failures == 0 ? 0 : 1;
    }
}
