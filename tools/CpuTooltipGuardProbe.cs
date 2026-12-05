using System;
using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class CpuTooltipGuardProbe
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
        DemoTrace first = PsfTraceLoader.Load(path).Trace;
        DemoTrace second = PsfTraceLoader.Load(path).Trace;
        TraceFormat.Configure(first.Start, first.End, first.TickSeconds);

        using (var form = new Form { ClientSize = new Size(900, 420) })
        {
            var panel = new CpuLoadPanel { Dock = DockStyle.Fill };
            form.Controls.Add(panel);
            form.Show();
            Application.DoEvents();
            panel.UpdateTrace(first, preserveState: false);
            Application.DoEvents();
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, panel.Width, panel.Height));
            }
            var segments = (IList)Field(panel, "_segments");
            if (segments.Count == 0)
            {
                Check("CPU segments painted", false, "segments=0");
            }
            else
            {
                object segment = segments[0];
                RectangleF rect = (RectangleF)segment.GetType()
                    .GetField("Rect", Flags).GetValue(segment);
                int x = (int)(rect.Left + rect.Width / 2);
                int y = (int)(rect.Top + rect.Height / 2);
                Call(panel, "OnMouseMove",
                    new MouseEventArgs(MouseButtons.None, 0, x, y, 0));
                object hover = Field(panel, "_hover");
                Check("hover set by mouse move", hover != null,
                    "hover=" + (hover != null) + " point=" + x + "," + y);

                panel.UpdateTrace(second, preserveState: true);
                var timer = (Timer)Field(panel, "_tooltipTimer");
                Check("trace update clears pending tooltip",
                    Field(panel, "_hover") == null && !timer.Enabled,
                    "hover=" + (Field(panel, "_hover") != null) +
                    " timer=" + timer.Enabled);
            }

            Type segmentType = typeof(CpuLoadPanel).GetNestedType(
                "CpuSegment", BindingFlags.NonPublic);
            object stale = Activator.CreateInstance(segmentType,
                nonPublic: true);
            segmentType.GetField("SliceIndex").SetValue(stale, 9999);
            segmentType.GetField("ActorIndex").SetValue(stale, 9999);
            FieldInfo hoverField = typeof(CpuLoadPanel).GetField("_hover",
                Flags);
            hoverField.SetValue(panel, stale);
            string error = null;
            try
            {
                Call(panel, "ShowTooltip");
            }
            catch (Exception ex)
            {
                error = ex.InnerException != null
                    ? ex.InnerException.GetType().Name + ": " +
                      ex.InnerException.Message
                    : ex.GetType().Name + ": " + ex.Message;
            }
            Check("stale hover indices are ignored",
                error == null && Field(panel, "_hover") == null,
                "error='" + error + "' hover=" +
                (Field(panel, "_hover") != null));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
