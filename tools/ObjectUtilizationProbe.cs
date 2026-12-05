using System;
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

internal static class ObjectUtilizationProbe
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

        using (var view = new ObjectUtilizationDocument())
        {
            view.Show();
            view.Size = new Size(960, 560);
            Application.DoEvents();
            view.SetTrace(trace);
            Application.DoEvents();

            var combo = (ToolStripComboBox)Field(view, "_object");
            TraceObject selected = view.SelectedObject;
            Check("object combo lists the object table",
                combo.Items.Count == trace.Objects.Count &&
                combo.Items.Count == 16,
                "items=" + combo.Items.Count + " selected=" +
                (selected != null ? selected.Name : "-"));

            Check("default object has history",
                selected != null && selected.History.Count > 0 &&
                view.Panel.EventCount == selected.History.Count,
                "object=" + (selected != null
                    ? selected.Type + ":" + selected.Name : "-") +
                " count=" + view.Panel.EventCount + " history=" +
                (selected != null ? selected.History.Count : -1));

            int forkIndex = -1;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (Convert.ToString(combo.Items[i]).Contains("Fork 0"))
                {
                    forkIndex = i;
                    break;
                }
            }
            combo.SelectedIndex = forkIndex;
            Application.DoEvents();
            TraceObject fork = view.SelectedObject;
            Check("select Fork 0",
                forkIndex >= 0 && fork != null &&
                fork.Name == "Fork 0" && fork.Type == "Mutex" &&
                fork.History.Count == 52 &&
                view.Panel.EventCount == 52,
                "index=" + forkIndex + " object=" +
                (fork != null ? fork.Type + ":" + fork.Name : "-") +
                " count=" + view.Panel.EventCount + " history=" +
                (fork != null ? fork.History.Count : -1));

            view.Panel.Slices = 20;
            var counts = (double[])Field(view.Panel, "_counts");
            int buckets = counts.Count(c => c > 0);
            Check("slices rebucket history",
                counts.Length == 20 && buckets > 1 &&
                view.Panel.EventCount == 52,
                "buckets=" + counts.Length + " nonEmpty=" + buckets +
                " total=" + view.Panel.EventCount);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/object-utilization.png";
            using (var bitmap = new Bitmap(view.Width, view.Height))
            {
                view.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, view.Width, view.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("object utilization screenshot", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);
        }

        using (var main = new MainForm())
        {
            main.Show();
            Application.DoEvents();
            main.OpenPath(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            Application.DoEvents();
            var utilization = (ObjectUtilizationDocument)Field(main,
                "_objectUtilizationDoc");
            ToolStripMenuItem menu = null;
            foreach (ToolStripItem top in main.MainMenuStrip.Items)
            {
                var item = top as ToolStripMenuItem;
                if (item == null || item.Text != "Vie&ws") continue;
                foreach (ToolStripItem sub in item.DropDownItems)
                {
                    var child = sub as ToolStripMenuItem;
                    if (child != null &&
                        child.Text == "Object Utilization")
                    {
                        menu = child;
                        break;
                    }
                }
            }
            Check("MainForm Object Utilization wiring",
                menu != null && utilization != null &&
                utilization.SelectedObject != null &&
                utilization.Panel.EventCount > 0,
                "menu=" + (menu != null) + " object=" +
                (utilization != null &&
                 utilization.SelectedObject != null
                    ? utilization.SelectedObject.Name : "-") +
                " events=" + (utilization != null
                    ? utilization.Panel.EventCount : -1));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
