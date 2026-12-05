using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class BlockingTimeProbe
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

        using (var view = new BlockingTimeGraphDocument())
        {
            view.Show();
            view.Size = new Size(900, 520);
            Application.DoEvents();
            view.SetTrace(trace);
            Application.DoEvents();
            Check("blocking view uses Interference",
                view.Panel.Metric == ActorGraphMetric.Interference &&
                view.Panel.PrimaryActorName != null &&
                view.Panel.VisiblePointCount > 0 &&
                view.Text.StartsWith("Blocking Time Graph"),
                "metric=" + view.Panel.Metric + " actor=" +
                view.Panel.PrimaryActorName + " points=" +
                view.Panel.VisiblePointCount + " title='" +
                view.Text + "'");

            TraceActor philosopher = trace.Actors.First(a =>
                a.Name == "Philosopher 0");
            view.SetActor(philosopher);
            Application.DoEvents();
            Check("blocking view selects actor",
                view.Panel.PrimaryActorName == "Philosopher 0" &&
                view.Text == "Blocking Time Graph - Philosopher 0" &&
                view.Panel.VisiblePointCount > 0,
                "actor=" + view.Panel.PrimaryActorName +
                " points=" + view.Panel.VisiblePointCount +
                " title='" + view.Text + "'");

            view.Panel.FitToFull();
            Application.DoEvents();
            Check("blocking view fit range",
                view.Panel.RangeEnd > view.Panel.RangeStart,
                "range=" + view.Panel.RangeStart.ToString("0.000") +
                ".." + view.Panel.RangeEnd.ToString("0.000"));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/blocking-time.png";
            using (var bitmap = new Bitmap(view.Width, view.Height))
            {
                view.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, view.Width, view.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("blocking view screenshot", File.Exists(png) &&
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
            var blocking = (BlockingTimeGraphDocument)Field(main,
                "_blockingDoc");
            ToolStripMenuItem menu = null;
            foreach (ToolStripItem top in main.MainMenuStrip.Items)
            {
                var item = top as ToolStripMenuItem;
                if (item == null || item.Text != "Vie&ws") continue;
                foreach (ToolStripItem sub in item.DropDownItems)
                {
                    var child = sub as ToolStripMenuItem;
                    if (child != null &&
                        child.Text == "Blocking Time Graph")
                    {
                        menu = child;
                        break;
                    }
                }
            }
            Check("MainForm Blocking Time Graph wiring",
                menu != null && blocking != null &&
                blocking.Panel.PrimaryActorName != null,
                "menu=" + (menu != null) + " actor=" +
                (blocking != null
                    ? blocking.Panel.PrimaryActorName : "-"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
