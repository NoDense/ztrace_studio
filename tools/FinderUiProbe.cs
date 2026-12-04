using System;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class FinderUiProbe
{
    private static int _failures;

    private static void Check(FinderForm form, string query, int expected)
    {
        form.SetQuery(query);
        int actual = form.TotalMatches;
        Console.WriteLine((actual == expected ? "PASS " : "FAIL ") +
                          query + " :: actual=" + actual +
                          " expected=" + expected +
                          " rows=" + form.ResultCount);
        if (actual != expected) _failures++;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        TraceFormat.Configure(loaded.Trace.Start, loaded.Trace.End,
            loaded.Trace.TickSeconds);

        using (var form = new FinderForm())
        {
            form.SetTrace(loaded.Trace);
            Check(form, "instance where execution > 1 ms", 71);
            Check(form, "event where kind = \"Context switch\"", 1648);
            Check(form,
                "instance Philosopher where response >= 1 ms and fragments > 1",
                53);
            Check(form, "event where time >= 1 ms and time < 2 ms", 130);
            Check(form, "instance where execution >", 0);
            Check(form, "time 1 ms", 1);
            Check(form, "event thread", 853);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
