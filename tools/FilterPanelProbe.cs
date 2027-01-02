using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class FilterPanelProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        var panel = new FilterPanel();
        panel.SetTrace(trace);
        Check("baseline actor count", panel.DisplayedActorCount == 10,
            "count=" + panel.DisplayedActorCount);
        Check("all visible baseline",
            trace.Actors.All(a => a.Visible), "visible=all");

        var tree = (TreeView)Field(panel, "_actorsTree");
        TreeNode tasks = tree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Tasks");
        TreeNode isrs = tree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "ISRs");
        TreeNode services = tree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Services");
        TreeNode mutexGroup = services?.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Mutex");
        Check("actor groups",
            tree.Nodes.Count == 3 && tasks != null && isrs != null &&
            services != null &&
            tasks.Nodes.Count == 9 && isrs.Nodes.Count == 1 &&
            tasks.Checked && isrs.Checked,
            "roots=" + string.Join("/", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text + ":" +
                    n.Nodes.Count).ToArray()));
        Check("object groups",
            panel.DisplayedObjectCount == 6 && mutexGroup != null &&
            mutexGroup.Nodes.Count == 6 &&
            mutexGroup.Nodes.Cast<TreeNode>().All(n =>
                n.Text.StartsWith("Fork ")),
            "objects=" + panel.DisplayedObjectCount + " mutex=" +
            (mutexGroup?.Nodes.Count));

        TraceObject fork0 = trace.Objects.First(o =>
            o.Type == "Mutex" && o.Name == "Fork 0");
        int forkLogCount = trace.Log.Count(e => e.ObjectKey == fork0.Key);
        int forkLabelCount = trace.Events.Count(e =>
            e.ObjectKey == fork0.Key);
        Check("projector sets label object keys", forkLabelCount > 0,
            "labels=" + forkLabelCount);
        int visibleLogBefore = trace.Log.Count(e =>
            panel.Filter.IsLogEntryVisible(e));
        TreeNode fork0Node = mutexGroup.Nodes.Cast<TreeNode>()
            .First(n => n.Text == "Fork 0");
        fork0Node.Checked = false;
        int visibleLogAfter = trace.Log.Count(e =>
            panel.Filter.IsLogEntryVisible(e));
        Check("object filter hides its log entries",
            forkLogCount > 0 &&
            !panel.Filter.IsObjectVisible(fork0.Key) &&
            visibleLogAfter == visibleLogBefore - forkLogCount,
            "key=" + fork0.Key + " events=" + forkLogCount +
            " before=" + visibleLogBefore + " after=" + visibleLogAfter);
        var partial = (System.Collections.IEnumerable)Field(panel,
            "_partialNodes");
        var partialNodes = partial.Cast<TreeNode>().ToList();
        Check("partial group tri-state",
            partialNodes.Contains(mutexGroup) &&
            partialNodes.Contains(services) && mutexGroup.Checked &&
            services.Checked,
            "partial=" + partialNodes.Count);

        // Clicking a partially checked group checks all of its children.
        mutexGroup.Checked = false;
        var afterPartial = ((System.Collections.IEnumerable)Field(panel,
            "_partialNodes")).Cast<TreeNode>().ToList();
        Check("partial group click checks all",
            panel.Filter.IsObjectVisible(fork0.Key) &&
            trace.Objects.Where(o => o.Type == "Mutex").All(o =>
                panel.Filter.IsObjectVisible(o.Key)) &&
            !afterPartial.Contains(mutexGroup),
            "partial=" + afterPartial.Count);

        mutexGroup.Checked = false;
        int mutexEvents = trace.Log.Count(e =>
            e.ObjectKey.Length > 0 && e.ObjectKey.StartsWith("Mutex: "));
        int visibleWhileMutexHidden = trace.Log.Count(e =>
            panel.Filter.IsLogEntryVisible(e));
        Check("unchecked group hides all mutex events",
            visibleWhileMutexHidden == visibleLogBefore - mutexEvents,
            "mutexEvents=" + mutexEvents + " visible=" +
            visibleWhileMutexHidden);
        mutexGroup.Checked = true;
        Check("checking group restores mutex events",
            trace.Log.Count(e => panel.Filter.IsLogEntryVisible(e)) ==
            visibleLogBefore, "visible=" + trace.Log.Count(e =>
                panel.Filter.IsLogEntryVisible(e)));

        panel.SetActorSearch("Fork");
        Check("search finds object groups",
            panel.DisplayedObjectCount == 6 &&
            panel.DisplayedActorCount == 0 &&
            tree.Nodes.Count == 1 &&
            tree.Nodes[0].Text == "Services",
            "actors=" + panel.DisplayedActorCount +
            " objects=" + panel.DisplayedObjectCount);
        panel.SetActorSearch("");

        tasks = tree.Nodes.Cast<TreeNode>()
            .First(t => t.Text == "Tasks");
        isrs = tree.Nodes.Cast<TreeNode>()
            .First(t => t.Text == "ISRs");
        bool tasksBefore = tasks.Checked;
        tasks.Checked = false;
        Check("group uncheck hides tasks",
            trace.Actors.Where(a => !a.IsIsr).All(a => !a.Visible) &&
            trace.Actors.Where(a => a.IsIsr).All(a => a.Visible),
            "visible=" + trace.Actors.Count(a => a.Visible) +
            " before=" + tasksBefore + " after=" + tasks.Checked +
            " tag=" + tasks.Tag?.GetType().Name +
            " syncing=" + Field(panel, "_syncing"));
        tasks.Checked = true;
        Check("group check restores tasks",
            trace.Actors.All(a => a.Visible),
            "visible=" + trace.Actors.Count(a => a.Visible));

        TreeNode philosopherNode = tasks.Nodes.Cast<TreeNode>()
            .First(n => n.Text == "Philosopher 0");
        philosopherNode.Checked = false;
        TraceActor philosopher0 = trace.Actors.First(
            a => a.Name == "Philosopher 0");
        Check("child check updates actor and group",
            !philosopher0.Visible && tasks.Checked &&
            isrs.Checked,
            "actor=" + philosopher0.Visible +
            " group=" + tasks.Checked);
        panel.SetAll(true);

        panel.SetActorSearch("Phil");
        Check("search filters actor list",
            panel.DisplayedActorCount == 6,
            "count=" + panel.DisplayedActorCount);
        tasks = tree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Tasks");
        Check("search prunes tree groups",
            tree.Nodes.Count == 1 && tasks != null &&
            tasks.Nodes.Count == 6,
            "roots=" + string.Join("/", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text + ":" +
                    n.Nodes.Count).ToArray()));
        panel.SetActorSearch("Zephyr");
        Check("search keeps ISR group",
            panel.DisplayedActorCount == 1 &&
            tree.Nodes.Count == 1 &&
            tree.Nodes[0].Text == "ISRs",
            "roots=" + string.Join("/", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text).ToArray()));
        panel.SetActorSearch("");
        tasks = tree.Nodes.Cast<TreeNode>()
            .First(t => t.Text == "Tasks");
        Check("clear search restores list",
            panel.DisplayedActorCount == 10,
            "count=" + panel.DisplayedActorCount);

        panel.SetAll(false);
        Check("disable all",
            trace.Actors.All(a => !a.Visible) &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Service) &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice),
            "hidden=" + trace.Actors.Count(a => !a.Visible));
        panel.SetAll(true);
        Check("enable all",
            trace.Actors.All(a => a.Visible) &&
            panel.Filter.IsCategoryVisible(TraceEventCategory.Service) &&
            panel.Filter.IsCategoryVisible(TraceEventCategory.Notice),
            "visible=" + trace.Actors.Count(a => a.Visible));

        var state = new TraceFilterState();
        state.HiddenActors.Add("Philosopher 0");
        state.HiddenCategories.Add("Notice");
        TraceObject fork2 = trace.Objects.First(o =>
            o.Type == "Mutex" && o.Name == "Fork 2");
        state.HiddenObjects.Add(fork2.Key);
        panel.ApplyState(state);
        TraceActor philosopher = trace.Actors.First(
            a => a.Name == "Philosopher 0");
        Check("apply state hides actor",
            !philosopher.Visible &&
            trace.Actors.First(a => a.Name == "main").Visible,
            "philosopher=" + philosopher.Visible);
        Check("apply state hides object",
            !panel.Filter.IsObjectVisible(fork2.Key) &&
            panel.Filter.IsObjectVisible(fork0.Key),
            "fork2=" + panel.Filter.IsObjectVisible(fork2.Key));
        Check("apply state hides category",
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice) &&
            panel.Filter.IsCategoryVisible(TraceEventCategory.Service),
            "notice=" + panel.Filter.IsCategoryVisible(
                TraceEventCategory.Notice));
        tasks = tree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Tasks");
        TreeNode hiddenNode = tasks?.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Philosopher 0");
        Check("apply state updates tree checks",
            hiddenNode != null && !hiddenNode.Checked &&
            tasks != null && tasks.Checked,
            "node=" + (hiddenNode?.Checked) +
            " group=" + (tasks?.Checked));

        var logPanel = new EventLogPanel { Filter = panel.Filter };
        logPanel.SetTrace(trace);
        int expectedLogRows = trace.Log.Count(e =>
            panel.Filter.IsLogEntryVisible(e)) +
            trace.ContextSwitches.Count(cs =>
                panel.Filter.IsContextSwitchVisible(cs)) + 2;
        Check("event log applies object/actor filters",
            logPanel.VisibleRowCount == expectedLogRows,
            "visible=" + logPanel.VisibleRowCount +
            " expected=" + expectedLogRows);
        logPanel.Dispose();

        string path = Path.Combine(Path.GetTempPath(),
            "ztrace_filter_panel_probe.json");
        panel.SaveFilterTo(path);
        panel.SetAll(true);
        bool loadOk = panel.LoadFilterFrom(path, out string error);
        Check("save/load filter roundtrip",
            loadOk && !philosopher.Visible &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice) &&
            !panel.Filter.IsObjectVisible(fork2.Key),
            "loaded=" + loadOk + " error='" + error + "'");
        TraceFilterState captured = panel.CaptureState();
        Check("captured state contains hidden entries",
            captured.HiddenActors.Contains("Philosopher 0") &&
            captured.HiddenCategories.Contains("Notice") &&
            captured.HiddenObjects.Contains(fork2.Key),
            "actors=" + collected(captured.HiddenActors) +
            " categories=" + collected(captured.HiddenCategories) +
            " objects=" + collected(captured.HiddenObjects));

        try { File.Delete(path); } catch { }

        panel.Size = new Size(360, 640);
        panel.Show();
        Application.DoEvents();
        Directory.CreateDirectory("D:/CrawlerLab/output");
        string png = "D:/CrawlerLab/output/filter-panel-tree.png";
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(0, 0, panel.Width, panel.Height));
            bitmap.Save(png, ImageFormat.Png);
        }
        Check("tree screenshot", File.Exists(png) &&
            new FileInfo(png).Length > 0, png);
        panel.Dispose();

        var snapshotPanel = new FilterPanel();
        PsfLoadResult snapshot = PsfTraceLoader.Load(
            "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs");
        snapshotPanel.SetTrace(snapshot.Trace);
        var snapshotTree = (TreeView)Field(snapshotPanel, "_actorsTree");
        TreeNode snapshotServices = snapshotTree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(n => n.Text == "Services");
        int snapshotObjects = snapshot.Trace.Objects.Count(o =>
            o.Type != "Thread" && o.Type != "ISR");
        bool hasSemaphore = snapshotServices != null &&
            snapshotServices.Nodes.Cast<TreeNode>().Any(n =>
                n.Text == "Semaphore");
        Check("snapshot object groups",
            snapshotPanel.DisplayedObjectCount == snapshotObjects &&
            snapshotObjects > 0 && hasSemaphore,
            "objects=" + snapshotPanel.DisplayedObjectCount +
            "/" + snapshotObjects +
            " groups=" + string.Join("/", snapshotServices == null
                ? Array.Empty<string>()
                : snapshotServices.Nodes.Cast<TreeNode>()
                    .Select(n => n.Text + ":" + n.Nodes.Count)
                    .ToArray()));
        snapshotPanel.Dispose();

        var refreshPanel = new FilterPanel();
        refreshPanel.SetTrace(trace);
        var refreshTree = (TreeView)Field(refreshPanel, "_actorsTree");
        TreeNode refreshFork0 = refreshTree.Nodes
            .Cast<TreeNode>().First(n => n.Text == "Services").Nodes
            .Cast<TreeNode>().First(n => n.Text == "Mutex").Nodes
            .Cast<TreeNode>().First(n => n.Text == "Fork 0");
        refreshFork0.Checked = false;
        PsfLoadResult reloaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        refreshPanel.SetTrace(reloaded.Trace);
        refreshTree = (TreeView)Field(refreshPanel, "_actorsTree");
        TreeNode reloadedFork0 = refreshTree.Nodes
            .Cast<TreeNode>().First(n => n.Text == "Services").Nodes
            .Cast<TreeNode>().First(n => n.Text == "Mutex").Nodes
            .Cast<TreeNode>().First(n => n.Text == "Fork 0");
        Check("hidden object survives trace refresh",
            !reloadedFork0.Checked &&
            !refreshPanel.Filter.IsObjectVisible(fork0.Key) &&
            reloaded.Trace.Log.Count(e => e.ObjectKey == fork0.Key &&
                refreshPanel.Filter.IsLogEntryVisible(e)) == 0,
            "node=" + reloadedFork0.Checked + " hidden=" +
            refreshPanel.Filter.HiddenObjects.Count);
        refreshPanel.Dispose();

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static string collected(System.Collections.Generic.List<string> list)
    {
        return string.Join(",", list);
    }
}
