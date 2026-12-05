using System;
using System.Collections;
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

internal static class PriorityChangesProbe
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
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        string path =
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf";
        PsfLoadResult loaded = PsfTraceLoader.Load(path);
        DemoTrace trace = loaded.Trace;

        TraceActor philosopher = trace.Actors.First(a =>
            a.Name == "Philosopher 0");
        TraceActor[] changed = trace.Actors
            .Where(a => a.PriorityHistory.Count > 0).ToArray();
        int changes = changed.Sum(a => a.PriorityHistory.Count);
        Check("model history", philosopher.PriorityHistory.Count == 16 &&
            changed.Length == 5 && changes == 50,
            "philosopher=" + philosopher.PriorityHistory.Count +
            " actors=" + changed.Length + " changes=" + changes);
        Check("model initial priority",
            philosopher.InitialPriority.HasValue &&
            philosopher.InitialPriority.Value == 3,
            "initial=" + philosopher.InitialPriority +
            " final=" + philosopher.Priority);
        Check("model source ids",
            philosopher.PriorityHistory.All(c => c.SourceId != 0),
            "first=" + philosopher.PriorityHistory[0].SourceId);

        var panel = new PriorityChangesPanel();
        var host = new Form { ClientSize = new Size(940, 440) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(trace, false);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("panel visible count", panel.VisibleChangeCount == 50 &&
            panel.ActorCount == 5,
            "visible=" + panel.VisibleChangeCount +
            " actors=" + panel.ActorCount);

        IList drawn = (IList)Field(panel, "_drawn");
        Check("panel drawn", drawn.Count == 50,
            "drawn=" + drawn.Count);
        if (drawn.Count > 0)
        {
            object item = drawn[0];
            object change = Field(item, "Change");
            RectangleF rect = (RectangleF)Field(item, "Rect");
            var point = new Point(
                (int)Math.Round(rect.X + rect.Width / 2),
                (int)Math.Round(rect.Y + rect.Height / 2));
            TraceActorPriorityChange hit = panel.HitTestChange(point);
            Check("panel hit", hit != null &&
                ReferenceEquals(hit, change),
                "hit=" + (hit == null ? "null" : hit.Time.ToString()));

            TraceActorPriorityChange activated = null;
            EventHandler<TraceActorPriorityChange> handler = (_, change2) =>
                activated = change2;
            panel.PriorityChangeRequested += handler;
            panel.ActivateChangeAt(point);
            panel.PriorityChangeRequested -= handler;
            Check("panel activation", activated != null &&
                activated.SourceId ==
                    ((TraceActorPriorityChange)change).SourceId &&
                trace.Events.Any(ev =>
                    ev.SourceId == activated.SourceId),
                "source=" + (activated == null
                    ? "null" : activated.SourceId.ToString()));
        }

        panel.ToggleActor("Philosopher 0");
        Application.DoEvents();
        Check("panel legend hide",
            !panel.IsActorVisible("Philosopher 0"),
            "visible=" + panel.IsActorVisible("Philosopher 0"));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("panel hide redraw", panel.VisibleChangeCount == 34,
            "visible=" + panel.VisibleChangeCount);
        panel.ToggleActor("Philosopher 0");

        panel.FitToFull();
        Check("panel range", panel.RangeEnd > panel.RangeStart,
            panel.RangeStart.ToString("F3") + ".." +
            panel.RangeEnd.ToString("F3"));

        host.Close();
        host.Dispose();
        panel.Dispose();

        RunMainFormTest(trace);
        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static void RunMainFormTest(DemoTrace trace)
    {
        string appData = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio");
        string settingsPath = Path.Combine(appData, "settings.json");
        string autosavePath = Path.Combine(appData, "Layouts",
            "autosave.layout.xml");
        string settingsBackup = File.Exists(settingsPath)
            ? Path.GetTempFileName() : null;
        string autosaveBackup = File.Exists(autosavePath)
            ? Path.GetTempFileName() : null;
        if (settingsBackup != null)
            File.Copy(settingsPath, settingsBackup, true);
        if (autosaveBackup != null)
            File.Copy(autosavePath, autosaveBackup, true);
        try
        {
            var form = new MainForm();
            form.Show();
            Application.DoEvents();
            Call(form, "ApplyTrace", trace, 0, false);
            Application.DoEvents();

            MenuStrip menu = form.MainMenuStrip;
            ToolStripMenuItem views = menu.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Vie&ws");
            ToolStripMenuItem priorityItem = views == null
                ? null
                : views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(item =>
                        item.Text == "Priority Changes");
            Check("mainform menu", priorityItem != null,
                "menu=" + (priorityItem == null
                    ? "missing" : priorityItem.Text));
            if (priorityItem != null) priorityItem.PerformClick();
            Application.DoEvents();

            PriorityChangesDocument document =
                (PriorityChangesDocument)Field(form, "_priorityDoc");
            Check("mainform document", document.Visible &&
                document.Text == "Priority Changes",
                "visible=" + document.Visible +
                " title=" + document.Text);
            document.Panel.FitToFull();
            Application.DoEvents();
            Check("mainform visible changes",
                document.Panel.VisibleChangeCount == 50,
                "visible=" + document.Panel.VisibleChangeCount);

            string output =
                "D:/CrawlerLab/output/priority-changes.png";
            try
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(output));
                document.ClientSize = new Size(1000, 520);
                Application.DoEvents();
                using (var bitmap = new Bitmap(document.Width,
                    document.Height))
                {
                    document.DrawToBitmap(bitmap,
                        new Rectangle(Point.Empty, document.Size));
                    bitmap.Save(output, ImageFormat.Png);
                }
                Check("mainform screenshot", File.Exists(output),
                    output);
            }
            catch (Exception exception)
            {
                Check("mainform screenshot", false,
                    exception.Message);
            }

            form.Close();
            form.Dispose();
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
        }
    }

    private static void Restore(string path, string backup)
    {
        try
        {
            if (backup != null)
            {
                File.Copy(backup, path, true);
                File.Delete(backup);
            }
        }
        catch (Exception)
        {
        }
    }
}
