using System;
using System.Collections.Generic;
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

internal static class ObjectHistoryProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;
    private static double _activatedTime;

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

    private static ToolStripMenuItem FindMenuItem(
        ToolStripItemCollection items, string text)
    {
        foreach (ToolStripItem item in items)
        {
            var menu = item as ToolStripMenuItem;
            if (menu == null) continue;
            if (menu.Text == text) return menu;
            ToolStripMenuItem nested = FindMenuItem(menu.DropDownItems, text);
            if (nested != null) return nested;
        }
        return null;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        TraceObject fork = trace.Objects.First(o => o.Name == "Fork 0");
        TraceActor philosopher = trace.Actors.First(a =>
            a.Name == "Philosopher 0");
        Check("object histories parsed",
            fork.History.Count == 52 &&
            trace.Objects.Count(o => o.History.Count > 0) == 11 &&
            philosopher.PriorityHistory.Count == 16 &&
            philosopher.Priority == 3,
            "fork0=" + fork.History.Count + " withHistory=" +
            trace.Objects.Count(o => o.History.Count > 0) +
            " prioChanges=" + philosopher.PriorityHistory.Count +
            " finalPrio=" + philosopher.Priority);

        using (var doc = new ObjectHistoryDocument())
        {
            doc.SetTrace(trace);
            doc.Show();
            doc.Size = new Size(700, 420);
            Application.DoEvents();
            var combo = (ComboBox)Field(doc, "_objects");
            var list = (ListView)Field(doc, "_list");
            var count = (Label)Field(doc, "_count");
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
            Check("Object History lists object events",
                forkIndex >= 0 && combo.Items.Count == 16 &&
                list.Items.Count == 52 &&
                count.Text == "Showing 52 event(s)",
                "objects=" + combo.Items.Count + " rows=" +
                list.Items.Count + " count='" + count.Text + "'");
            string firstText = list.Items.Count > 0
                ? list.Items[0].SubItems[1].Text : "";
            Check("history rows show service text",
                firstText.Contains("Fork 0") &&
                list.Items[0].SubItems[0].Text.Contains(":"),
                "first='" + firstText + "' time='" +
                (list.Items.Count > 0
                    ? list.Items[0].SubItems[0].Text : "") + "'");

            doc.TimeActivated += (_, time) => _activatedTime = time;
            if (list.Items.Count > 0)
            {
                list.Items[0].Selected = true;
                Call(doc, "ActivateSelected");
            }
            Check("history activation passes time",
                _activatedTime > 0 &&
                Math.Abs(_activatedTime - fork.History[0].Time) < 1e-12,
                "time=" + _activatedTime.ToString("0.000000") +
                " expected=" + fork.History[0].Time.ToString("0.000000"));

            TraceFormat.Mode = TimeFormatMode.Ticks;
            doc.RefreshTimeFormat();
            string ticks = list.Items.Count > 0
                ? list.Items[0].SubItems[0].Text : "";
            Check("history follows time format",
                ticks.Length > 0 && !ticks.Contains(":"),
                "ticks='" + ticks + "'");
            TraceFormat.Mode = TimeFormatMode.HumanReadable;
            doc.RefreshTimeFormat();
            string human = list.Items.Count > 0
                ? list.Items[0].SubItems[0].Text : "";
            Check("history restores human time",
                human.Contains(":"),
                "human='" + human + "'");

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/object-history.png";
            using (var bitmap = new Bitmap(doc.Width, doc.Height))
            {
                doc.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, doc.Width, doc.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("Object History screenshot", File.Exists(png) &&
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
            ToolStripMenuItem item = FindMenuItem(
                main.MainMenuStrip.Items, "Object History");
            var doc = (ObjectHistoryDocument)Field(main,
                "_objectHistoryDoc");
            var combo = (ComboBox)Field(doc, "_objects");
            Check("MainForm Object History wiring",
                item != null && doc != null && combo.Items.Count == 16,
                "menu=" + (item != null) + " items=" +
                combo.Items.Count);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
