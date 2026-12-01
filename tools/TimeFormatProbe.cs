using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class TimeFormatProbe
{
    private static object Call(object target, string name,
        params object[] args)
    {
        MethodInfo info = target.GetType().GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return info.Invoke(target, args);
    }

    private static void PrintClock(string label, double seconds)
    {
        Console.WriteLine(label + " = " + TraceFormat.Clock(seconds));
    }

    private static void Parse(string text)
    {
        double seconds;
        if (TraceFormat.TryParseClock(text, out seconds))
        {
            Console.WriteLine("parse '" + text + "' -> " +
                              seconds.ToString("0.000000000"));
        }
        else
        {
            Console.WriteLine("parse '" + text + "' FAILED");
        }
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var result = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = result.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);
        Console.WriteLine("trace start=" + trace.Start.ToString("0.000000000") +
                          " end=" + trace.End.ToString("0.000000000") +
                          " tick=" + trace.TickSeconds.ToString("0.000000000"));

        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        PrintClock("human start", trace.Start);
        PrintClock("human start+1ms", trace.Start + 0.001);
        Parse("0:00.000.000");
        Parse("0:00.001.000");

        TraceFormat.Mode = TimeFormatMode.Ticks;
        PrintClock("ticks start", trace.Start);
        PrintClock("ticks start+1tick", trace.Start + trace.TickSeconds);
        PrintClock("ticks end", trace.End);
        Parse("0");
        Parse("100");
        Parse("1,000");

        TraceFormat.OffsetMode = TimestampOffsetMode.TraceEnd;
        PrintClock("last-event offset (last)", trace.End);
        PrintClock("last-event offset (first)", trace.Start);

        TraceFormat.OffsetMode = TimestampOffsetMode.Absolute;
        PrintClock("absolute start", trace.Start);

        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.Offset;
        TraceFormat.CustomOffset = trace.Start + 1.0;
        PrintClock("custom zero start", trace.Start);
        PrintClock("custom zero +1s", trace.Start + 1.0);
        Parse("0:00.000.000");

        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        Console.WriteLine("reset=" + TraceFormat.Clock(trace.Start));

        var form = new MainForm();
        form.Show();
        Application.DoEvents();
        Call(form, "SetTimeFormat", TimeFormatMode.Ticks);
        Application.DoEvents();
        Console.WriteLine("ui format=" + TraceFormat.Mode +
                          " first event ticks=" +
                          TraceFormat.Clock(formTraceStart(form)));
        string ticksImage = Path.Combine(Path.GetTempPath(),
            "ztrace_time_ticks.png");
        Call(form, "ExportTraceViewImageTo", ticksImage);
        Console.WriteLine("ui screenshot=" + ticksImage);
        Call(form, "SetTimeOffset", TimestampOffsetMode.Absolute);
        Application.DoEvents();
        Console.WriteLine("ui offset=" + TraceFormat.OffsetMode +
                          " absolute start=" +
                          TraceFormat.Clock(formTraceStart(form)));
        Call(form, "SetTimeOffset", TimestampOffsetMode.TraceStart);
        Call(form, "SetTimeFormat", TimeFormatMode.HumanReadable);
        Application.DoEvents();
        form.Close();
        return 0;
    }

    private static double formTraceStart(MainForm form)
    {
        FieldInfo info = typeof(MainForm).GetField("_trace",
            BindingFlags.NonPublic | BindingFlags.Instance);
        var trace = (DemoTrace)info.GetValue(form);
        return trace.Start;
    }
}
