using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class MultiSelectionDetailsProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static TraceSelectionEventArgs EventSelection(
        TraceEventLabel label)
    {
        return new TraceSelectionEventArgs
        {
            Actor = label.Actor,
            Time = label.Time,
            Label = label,
            Fragment = label.Actor?.Fragments.FirstOrDefault(f =>
                f.Start <= label.Time && label.Time <= f.End),
            Source = TraceSelectionSource.Event,
        };
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        DemoTrace trace = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds,
            trace.RecordStamps);

        TraceEventLabel first = trace.Events.First(e =>
            e.Actor != null && e.Actor.Name == "main");
        TraceEventLabel second = trace.Events.First(e =>
            e.Actor != null && e.Actor.Name == "Philosopher 0" &&
            !ReferenceEquals(e.Actor, first.Actor));
        var s1 = EventSelection(first);
        var s2 = EventSelection(second);

        using var panel = new SelectionDetailsPanel();
        panel.UpdateSelections(new[] { s2, s1 }, trace);
        var tree = (TreeView)panel.GetType().GetField("_tree",
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance).GetValue(panel);
        Check("multi roots",
            tree.Nodes.Count == 2 &&
            tree.Nodes[0].Text == second.Text &&
            tree.Nodes[1].Text == first.Text &&
            ReferenceEquals(tree.Nodes[0].Tag, second) &&
            ReferenceEquals(tree.Nodes[1].Tag, first),
            "roots=" + string.Join(" | ", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text).ToArray()));
        Check("head expanded, others collapsed",
            tree.Nodes[0].IsExpanded && !tree.Nodes[1].IsExpanded &&
            tree.Nodes[0].Nodes.Count == 3,
            "expanded=" + string.Join("/", tree.Nodes
                .Cast<TreeNode>().Select(n => n.IsExpanded).ToArray()) +
            " children=" + tree.Nodes[0].Nodes.Count);
        Check("multi title",
            panel.Text == "Selection Details - 2 objects",
            panel.Text);

        TraceFragment fragment = second.Actor.Fragments.First();
        var fragmentSelection = new TraceSelectionEventArgs
        {
            Actor = second.Actor,
            Time = fragment.Start,
            Fragment = fragment,
            Source = TraceSelectionSource.Fragment,
        };
        panel.UpdateSelections(new[] { fragmentSelection, s1 }, trace);
        Check("fragment root metrics",
            tree.Nodes.Count == 2 &&
            tree.Nodes[0].Text.Contains("inst ") &&
            tree.Nodes[0].Nodes.Cast<TreeNode>()
                .Any(n => n.Text.StartsWith("Execution: ")) &&
            tree.Nodes[0].Nodes.Cast<TreeNode>()
                .Any(n => n.Text.StartsWith("Fragmentation: ")),
            "root=" + tree.Nodes[0].Text + " children=" +
            tree.Nodes[0].Nodes.Count);

        var bookmark = new TraceBookmark
        {
            Time = trace.Start + 1.5,
            Name = "Multi mark",
            Comment = "multi note",
        };
        var bookmarkSelection = new TraceSelectionEventArgs
        {
            Time = bookmark.Time,
            Bookmark = bookmark,
            Source = TraceSelectionSource.Bookmark,
        };
        panel.UpdateSelections(new[] { bookmarkSelection, s1 }, trace);
        Check("bookmark in multi selection",
            tree.Nodes.Count == 2 &&
            tree.Nodes[0].Text == "Bookmark: Multi mark" &&
            tree.Nodes[0].Nodes[1].Text == "Comment: multi note",
            "root=" + tree.Nodes[0].Text);

        panel.UpdateTimeSelection(
            (trace.Start + 1.0, trace.Start + 2.0), trace);
        Check("interval coexists with multi roots",
            tree.Nodes.Count == 3 &&
            tree.Nodes[0].Text == "Selected Interval" &&
            tree.Nodes[1].Text == "Bookmark: Multi mark" &&
            tree.Nodes[2].Tag is TraceEventLabel,
            "roots=" + string.Join(" | ", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text).ToArray()));

        panel.UpdateSelection(s1, trace);
        Check("single selection restores rich tree",
            tree.Nodes.Count == 2 &&
            tree.Nodes[0].Text == "Selected Interval" &&
            tree.Nodes[1].Text == first.Text &&
            panel.Text == "Selection Details - main",
            "roots=" + string.Join(" | ", tree.Nodes
                .Cast<TreeNode>().Select(n => n.Text).ToArray()) +
            " title=" + panel.Text);

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
