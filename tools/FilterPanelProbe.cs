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
        Check("actor groups",
            tree.Nodes.Count == 2 && tasks != null && isrs != null &&
            tasks.Nodes.Count == 9 && isrs.Nodes.Count == 1 &&
            tasks.Checked && isrs.Checked,
            "roots=" + string.Join("/", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text + ":" +
                    n.Nodes.Count).ToArray()));

        tasks.Checked = false;
        Check("group uncheck hides tasks",
            trace.Actors.Where(a => !a.IsIsr).All(a => !a.Visible) &&
            trace.Actors.Where(a => a.IsIsr).All(a => a.Visible),
            "visible=" + trace.Actors.Count(a => a.Visible));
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
            !philosopher0.Visible && !tasks.Checked &&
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
        panel.ApplyState(state);
        TraceActor philosopher = trace.Actors.First(
            a => a.Name == "Philosopher 0");
        Check("apply state hides actor",
            !philosopher.Visible &&
            trace.Actors.First(a => a.Name == "main").Visible,
            "philosopher=" + philosopher.Visible);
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
            tasks != null && !tasks.Checked,
            "node=" + (hiddenNode?.Checked) +
            " group=" + (tasks?.Checked));

        string path = Path.Combine(Path.GetTempPath(),
            "ztrace_filter_panel_probe.json");
        panel.SaveFilterTo(path);
        panel.SetAll(true);
        bool loadOk = panel.LoadFilterFrom(path, out string error);
        Check("save/load filter roundtrip",
            loadOk && !philosopher.Visible &&
            !panel.Filter.IsCategoryVisible(TraceEventCategory.Notice),
            "loaded=" + loadOk + " error='" + error + "'");
        TraceFilterState captured = panel.CaptureState();
        Check("captured state contains hidden entries",
            captured.HiddenActors.Contains("Philosopher 0") &&
            captured.HiddenCategories.Contains("Notice"),
            "actors=" + collected(captured.HiddenActors) +
            " categories=" + collected(captured.HiddenCategories));

        try { File.Delete(path); } catch { }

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

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static string collected(System.Collections.Generic.List<string> list)
    {
        return string.Join(",", list);
    }
}
