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
        RunSemaphoreUsage();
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

        string actorKey = actor == null ? "" : (string)Field(actor, "Key");
        string mutexKey = mutex == null ? "" : (string)Field(mutex, "Key");
        Check("demo node keys",
            actorKey.StartsWith("Actor/") &&
            mutexKey.StartsWith("Object/"),
            "actor=" + actorKey + " mutex=" + mutexKey);

        panel.HideNode(mutexKey);
        bool mutexStillShown = panel.Nodes.Any(n =>
            string.Equals(n.Key, mutexKey, StringComparison.Ordinal));
        Check("demo hide node", panel.NodeCount == 11 &&
            panel.AllNodeCount == 12 && !mutexStillShown,
            "nodes=" + panel.NodeCount + " all=" +
            panel.AllNodeCount);
        panel.ShowAll();
        Check("demo show all", panel.NodeCount == 12 &&
            panel.EdgeCount == 12,
            "nodes=" + panel.NodeCount + " edges=" +
            panel.EdgeCount);

        var subset = new[] { actorKey, mutexKey };
        panel.SelectNodes(subset);
        Check("demo select objects", panel.NodeCount == 2 &&
            panel.AllNodeCount == 12 &&
            panel.Nodes.All(n => subset.Contains(n.Key)),
            "nodes=" + panel.NodeCount + " all=" +
            panel.AllNodeCount);
        panel.SelectNodes(null);

        panel.ShowConnected(actorKey, 1, only: true);
        bool onlyActorAndMutex = panel.Nodes.All(n =>
            n.Kind == CommunicationFlowPanel.NodeKind.Actor ||
            n.Kind == CommunicationFlowPanel.NodeKind.BiObject);
        Check("demo connected undirected", panel.NodeCount > 1 &&
            panel.EdgeCount == panel.NodeCount - 1 &&
            onlyActorAndMutex,
            "nodes=" + panel.NodeCount + " edges=" +
            panel.EdgeCount);
        panel.ShowAll();

        var allCommunications = trace.Objects
            .SelectMany(obj => obj.Communications)
            .OrderBy(ev => ev.Time).ToList();
        double rangeStart = allCommunications[0].Time;
        double rangeEnd = rangeStart;
        int rangeActors = allCommunications.Where(ev =>
                ev.Time >= rangeStart && ev.Time <= rangeEnd)
            .Select(ev => ev.ActorName).Distinct().Count();
        int rangeObjects = trace.Objects.Count(obj =>
            obj.Communications.Any(ev => ev.Time >= rangeStart &&
                ev.Time <= rangeEnd));
        panel.SetRange(rangeStart, rangeEnd);
        Check("demo interval graph", panel.Range.HasValue &&
            panel.NodeCount == rangeActors + rangeObjects &&
            panel.NodeCount == panel.AllNodeCount &&
            panel.NodeCount < 12,
            "range=" + panel.Range + " nodes=" + panel.NodeCount +
            " expected=" + (rangeActors + rangeObjects));
        int intervalNodes = panel.NodeCount;
        panel.UpdateTrace(trace, preserveState: true);
        Check("demo live preserves interval", panel.Range.HasValue &&
            panel.NodeCount == intervalNodes,
            "range=" + panel.Range + " nodes=" + panel.NodeCount);
        panel.SetRange(null, null);
        Check("demo full range restores graph",
            panel.NodeCount == 12 && panel.EdgeCount == 12 &&
            !panel.Range.HasValue,
            "nodes=" + panel.NodeCount + " range=" + panel.Range);
        panel.SetRange(trace.End, trace.End);
        Check("demo empty interval", panel.NodeCount == 0 &&
            panel.AllNodeCount == 0,
            "nodes=" + panel.NodeCount + " all=" +
            panel.AllNodeCount);
        panel.SetRange(null, null);
        panel.SetRange(double.NaN, trace.Start + 1.0);
        Check("demo invalid range ignored", panel.NodeCount == 12 &&
            !panel.Range.HasValue,
            "nodes=" + panel.NodeCount + " range=" + panel.Range);
        panel.SetRange(null, null);

        var menu = (ContextMenuStrip)Field(panel, "_nodeMenu");
        Call(panel, "BuildNodeMenu", mutex);
        string[] texts = menu.Items.OfType<ToolStripMenuItem>()
            .Select(item => item.Text).ToArray();
        ToolStripMenuItem hideItem = menu.Items
            .OfType<ToolStripMenuItem>().FirstOrDefault(item =>
                item.Text.StartsWith("Hide "));
        ToolStripMenuItem connectedItem = menu.Items
            .OfType<ToolStripMenuItem>().FirstOrDefault(item =>
                item.Text == "Show All Connected");
        ToolStripMenuItem connectedOnlyItem = menu.Items
            .OfType<ToolStripMenuItem>().FirstOrDefault(item =>
                item.Text == "Show All Connected Only");
        ToolStripMenuItem showAllItem = menu.Items
            .OfType<ToolStripMenuItem>().FirstOrDefault(item =>
                item.Text == "Show All");
        ToolStripMenuItem selectItem = menu.Items
            .OfType<ToolStripMenuItem>().FirstOrDefault(item =>
                item.Text == "Select Objects...");
        Check("demo context menu", hideItem != null &&
            connectedItem != null && connectedOnlyItem != null &&
            showAllItem != null && selectItem != null &&
            connectedItem.DropDownItems.Count == 3 &&
            connectedOnlyItem.DropDownItems.Count == 3,
            string.Join("|", texts));
        if (hideItem != null)
        {
            hideItem.PerformClick();
            Check("demo menu hide", panel.NodeCount == 11,
                "nodes=" + panel.NodeCount);
        }
        if (showAllItem != null)
        {
            showAllItem.PerformClick();
            Check("demo menu show all", panel.NodeCount == 12,
                "nodes=" + panel.NodeCount);
        }

        using (var selectForm = new CommunicationFlowSelectForm(
                   panel.AllNodes, null))
        {
            selectForm.Show();
            Application.DoEvents();
            var list = (CheckedListBox)Field(selectForm, "_list");
            Check("demo select dialog", list.Items.Count == 12 &&
                list.CheckedItems.Count == 12,
                "items=" + list.Items.Count + " checked=" +
                list.CheckedItems.Count);
            string dialogOutput =
                "D:/CrawlerLab/output/communication-select.png";
            using (var bitmap = new Bitmap(selectForm.Width,
                       selectForm.Height))
            {
                selectForm.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, selectForm.Size));
                bitmap.Save(dialogOutput, ImageFormat.Png);
            }
            Check("select dialog screenshot",
                File.Exists(dialogOutput), dialogOutput);
            selectForm.Close();
        }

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

    private static void RunSemaphoreUsage()
    {
        var trace = new DemoTrace();
        var signal = new TraceObject
        {
            Type = "Semaphore",
            Name = "Signal",
            Handle = 0x100,
        };
        signal.Communications.Add(new TraceCommunicationEvent
        {
            Kind = TraceCommunicationKind.Send,
            ActorName = "A",
            ActorColor = Color.Red,
        });
        signal.Communications.Add(new TraceCommunicationEvent
        {
            Kind = TraceCommunicationKind.Receive,
            ActorName = "B",
            ActorColor = Color.Blue,
        });
        var lockObject = new TraceObject
        {
            Type = "Semaphore",
            Name = "Lock",
            Handle = 0x200,
        };
        lockObject.Communications.Add(new TraceCommunicationEvent
        {
            Kind = TraceCommunicationKind.Send,
            ActorName = "A",
            ActorColor = Color.Red,
        });
        lockObject.Communications.Add(new TraceCommunicationEvent
        {
            Kind = TraceCommunicationKind.Receive,
            ActorName = "A",
            ActorColor = Color.Red,
        });
        trace.Objects.Add(signal);
        trace.Objects.Add(lockObject);
        var panel = new CommunicationFlowPanel();
        var host = new Form { ClientSize = new Size(800, 420) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(trace);
        CommunicationFlowPanel.GraphNode signalNode = panel.Nodes
            .FirstOrDefault(node => node.Name == "Signal");
        CommunicationFlowPanel.GraphNode lockNode = panel.Nodes
            .FirstOrDefault(node => node.Name == "Lock");
        Check("semaphore signal vs lock shape",
            signalNode != null && signalNode.Kind ==
                CommunicationFlowPanel.NodeKind.DirectionalObject &&
            lockNode != null && lockNode.Kind ==
                CommunicationFlowPanel.NodeKind.BiObject,
            "signal=" + signalNode?.Kind + " lock=" + lockNode?.Kind);
        panel.ActorsOnly = true;
        Check("lock semaphore hidden in actors only",
            panel.NodeCount == 2 && panel.EdgeCount == 1,
            "nodes=" + panel.NodeCount + " edges=" +
            panel.EdgeCount);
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

        CommunicationFlowPanel.GraphNode snapActor = panel.Nodes.First(
            n => n.Kind == CommunicationFlowPanel.NodeKind.Actor);
        panel.ShowConnected(snapActor.Key, 1, only: true);
        int oneStepActors = panel.Nodes.Count(n =>
            n.Kind == CommunicationFlowPanel.NodeKind.Actor);
        Check("snapshot connected 1 step", oneStepActors == 1 &&
            panel.NodeCount < panel.AllNodeCount,
            "nodes=" + panel.NodeCount + " actors=" + oneStepActors);
        panel.ShowConnected(snapActor.Key, 2, only: true);
        int twoStepActors = panel.Nodes.Count(n =>
            n.Kind == CommunicationFlowPanel.NodeKind.Actor);
        Check("snapshot connected 2 steps",
            twoStepActors == 2 && panel.NodeCount == panel.AllNodeCount,
            "nodes=" + panel.NodeCount + " actors=" + twoStepActors);
        panel.ShowAll();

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
            ToolStrip documentTools = document.Controls
                .OfType<ToolStrip>().FirstOrDefault();
            ToolStripDropDownButton viewButton = documentTools?.Items
                .OfType<ToolStripDropDownButton>().FirstOrDefault(button =>
                    button.Text == "View");
            bool hasSelectObjects = viewButton != null &&
                viewButton.DropDownItems.OfType<ToolStripMenuItem>()
                    .Any(entry => entry.Text == "Select Objects...");
            Check("mainform select objects menu", hasSelectObjects,
                "view=" + (viewButton != null) + " select=" +
                hasSelectObjects);

            var cpuDoc = (CpuLoadDocument)Field(form, "_cpuDoc");
            bool cpuFlowMenu = cpuDoc.Panel.ContextMenuStrip != null &&
                cpuDoc.Panel.ContextMenuStrip.Items
                    .OfType<ToolStripMenuItem>().Any(entry =>
                        entry.Text == "Show Communication Flow");
            Check("cpu load flow menu", cpuFlowMenu,
                "menu=" + cpuFlowMenu);

            var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
            traceDoc.Viewer.SetTimeSelection(trace.Start + 1.0,
                trace.Start + 2.0);
            ToolStripMenuItem viewerFlowItem = null;
            using (var viewerMenu = (ContextMenuStrip)Call(
                       traceDoc.Viewer, "BuildViewContextMenu",
                       new Point(20, 20)))
            {
                ToolStripMenuItem timeMenu = viewerMenu?.Items
                    .OfType<ToolStripMenuItem>().FirstOrDefault(entry =>
                        entry.Text == "Time");
                viewerFlowItem = timeMenu?.DropDownItems
                    .OfType<ToolStripMenuItem>().FirstOrDefault(entry =>
                        entry.Text == "Show Communication Flow");
                Check("viewer flow menu", viewerFlowItem != null &&
                    viewerFlowItem.Enabled,
                    "item=" + (viewerFlowItem != null) + " enabled=" +
                    viewerFlowItem?.Enabled);
            }
            traceDoc.Viewer.ClearTimeSelection();

            Call(form, "ShowCommunicationFlowRange",
                trace.Start + 1.0, trace.Start + 2.5);
            var rangeLabel = (ToolStripLabel)Field(document, "_rangeLabel");
            Check("mainform flow range", document.Panel.Range.HasValue &&
                rangeLabel.Text != "Full trace",
                "range=" + document.Panel.Range + " label=" +
                rangeLabel.Text);
            string rangeOutput =
                "D:/CrawlerLab/output/communication-flow-range.png";
            using (var bitmap = new Bitmap(document.Width,
                       document.Height))
            {
                document.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, document.Size));
                bitmap.Save(rangeOutput, ImageFormat.Png);
            }
            Check("mainform flow range screenshot",
                File.Exists(rangeOutput), rangeOutput);
            document.SetRange(null, null);
            Check("mainform flow range reset",
                !document.Panel.Range.HasValue &&
                rangeLabel.Text == "Full trace",
                "label=" + rangeLabel.Text);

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
