using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class SelectActorsLiveProbe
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
        const string path =
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf";
        using (var main = new MainForm())
        {
            main.Show();
            Application.DoEvents();
            main.OpenPath(path);
            Application.DoEvents();
            DemoTrace first = (DemoTrace)Field(main, "_trace");
            List<TraceActor> old = first.Actors.Where(a =>
                a.Name == "idle 00" || a.Name == "TzCtrl").ToList();
            DemoTrace second = PsfTraceLoader.Load(path).Trace;
            Call(main, "ApplyTrace", second, 0, false);
            Application.DoEvents();
            Call(main, "ApplyActorSelection", new object[] { old });
            Application.DoEvents();
            DemoTrace current = (DemoTrace)Field(main, "_trace");
            var visible = current.Actors.Where(a => a.Visible)
                .Select(a => a.Name).OrderBy(n => n).ToList();
            Check("stale actor references match by name",
                visible.Count == 2 && visible.Contains("TzCtrl") &&
                visible.Contains("idle 00"),
                "visible=" + string.Join(",", visible.ToArray()));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
