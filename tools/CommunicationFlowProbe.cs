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

internal static class CommunicationFlowProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private const string Snapshot =
        "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs";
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
        DemoTrace demo = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        Check("model operations", demo.Objects.Count(o =>
                o.Communications.Count > 0) == 6 &&
            demo.Objects.First(o => o.Name == "Fork 0")
                .Communications.Count == 39,
            "objects=" + demo.Objects.Count(o =>
                o.Communications.Count > 0));

        RunDemo(demo);
        if (File.Exists(Snapshot))
        {
            DemoTrace snapshot = PsfTraceLoader.Load(Snapshot).Trace;
            RunSnapshot(snapshot);
        }
        RunMainForm(demo);
        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static void RunDemo(DemoTrace trace)
    {
        var panel = new CommunicationFlowPanel();
        var host = new Form { ClientSize = new Size(1000, 520) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(trace);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("demo graph", panel.NodeCount == 12 &&
            panel.EdgeCount == 12,
            "nodes=" + panel.NodeCount + " edges=" + panel.EdgeCount);
        IList nodes = (IList)Field(panel, "_nodes");
        object actor = null;
        object mutex = null;
        foreach (object node in nodes)
        {
            CommunicationFlowPanel.NodeKind kind =
                (CommunicationFlowPanel.NodeKind)Field(node, "Kind");
            if (kind == CommunicationFlowPanel.NodeKind.Actor &&
                actor == null)
                actor = node;
            if (kind == CommunicationFlowPanel.NodeKind.BiObject &&
                mutex == null)
                mutex = node;
        }
        Check("demo node kinds", actor != null && mutex != null,
            "actor=" + (actor != null) + " mutex=" + (mutex != null));

        if (actor != null)
        {
            RectangleF rect = (RectangleF)Field(actor, "Rect");
            var point = new Point((int)rect.X + 10, (int)rect.Y + 10);
            TraceCommunicationEvent activated = null;
            EventHandler<TraceCommunicationEvent> handler = (_, ev) =>
                activated = ev;
            panel.ActorActivated += handler;
            panel.ActivateNodeAt(point);
            panel.ActorActivated -= handler;
            Check("demo actor activation", activated != null &&
                activated.SourceId != 0,
                "source=" + (activated == null
                    ? "null" : activated.SourceId.ToString()));
        }
        if (mutex != null)
        {
            RectangleF rect = (RectangleF)Field(mutex, "Rect");
            var point = new Point((int)(rect.X + rect.Width / 2),
                (int)(rect.Y + rect.Height / 2));
            TraceObject activated = null;
            EventHandler<TraceObject> handler = (_, obj) =>
                activated = obj;
            panel.ObjectActivated += handler;
            panel.ActivateNodeAt(point);
            panel.ObjectActivated -= handler;
            Check("demo object activation", activated != null &&
                activated.Type == "Mutex",
                "object=" + (activated == null ? "null" :
                    activated.Type + ":" + activated.Name));
        }

        panel.ZoomIn();
        double zoom = (double)Field(panel, "_zoom");
        panel.UpdateTrace(trace, true);
        Check("demo live preserves zoom", zoom > 1.0 &&
            Math.Abs((double)Field(panel, "_zoom") - zoom) < 1e-9,
            "zoom=" + zoom + " after=" +
            Field(panel, "_zoom"));
        TraceActor philosopher = trace.Actors.First(a =>
            a.Name == "Philosopher 0");
        philosopher.Color = Color.Red;
        panel.UpdateTrace(trace, true);
        object recolored = null;
        foreach (object node in (IList)Field(panel, "_nodes"))
        {
            if (string.Equals((string)Field(node, "Name"),
                    philosopher.Name, StringComparison.Ordinal))
            {
                recolored = node;
                break;
            }
        }
        Check("demo actor color", recolored != null &&
            ((Color)Field(recolored, "Color")).ToArgb() ==
                Color.Red.ToArgb(),
            "node=" + (recolored == null ? "null" :
                ((Color)Field(recolored, "Color")).ToString()));
        panel.UpdateTrace(trace, false);

        panel.ActorsOnly = true;
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("demo actors only", panel.NodeCount == 0 &&
            panel.EdgeCount == 0,
            "nodes=" + panel.NodeCount + " edges=" + panel.EdgeCount);
        panel.ActorsOnly = false;

        string output =
            "D:/CrawlerLab/output/communication-flow.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("demo screenshot", File.Exists(output), output);

        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunSnapshot(DemoTrace trace)
    {
        var panel = new CommunicationFlowPanel();
        var host = new Form { ClientSize = new Size(1000, 420) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(trace);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("snapshot graph", panel.NodeCount == 4 &&
            panel.EdgeCount == 4,
            "nodes=" + panel.NodeCount + " edges=" + panel.EdgeCount);

        TraceObject unnamed = trace.Objects.First(o =>
            o.Type == "Semaphore");
        var history = new ObjectHistoryDocument();
        history.SetTrace(trace);
        history.SelectObject(unnamed);
        Check("unnamed object history selection",
            ReferenceEquals(history.SelectedObject, unnamed),
            "selected=" + (history.SelectedObject == null
                ? "null" : history.SelectedObject.Type));
        history.Dispose();

        panel.ActorsOnly = true;
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("snapshot actors only", panel.NodeCount == 2 &&
            panel.EdgeCount == 1,
            "nodes=" + panel.NodeCount + " edges=" + panel.EdgeCount);

        string output =
            "D:/CrawlerLab/output/communication-flow-actors.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("snapshot screenshot", File.Exists(output), output);

        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunMainForm(DemoTrace trace)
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
                .FirstOrDefault(menuItem => menuItem.Text == "Vie&ws");
            ToolStripMenuItem item = views == null ? null :
                views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(entry =>
                        entry.Text == "Communication Flow");
            Check("mainform menu", item != null,
                "menu=" + (item == null ? "missing" : item.Text));
            if (item != null) item.PerformClick();
            Application.DoEvents();

            CommunicationFlowDocument document =
                (CommunicationFlowDocument)Field(form,
                    "_communicationDoc");
            Check("mainform document", document.Visible &&
                document.Text == "Communication Flow" &&
                document.Panel.NodeCount == 12 &&
                document.Panel.EdgeCount == 12,
                "visible=" + document.Visible + " nodes=" +
                document.Panel.NodeCount + " edges=" +
                document.Panel.EdgeCount);

            document.SetActorsOnly(true);
            Check("mainform actors only", document.Panel.NodeCount == 0,
                "nodes=" + document.Panel.NodeCount);
            document.SetActorsOnly(false);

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
