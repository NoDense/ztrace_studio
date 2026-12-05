using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class SelectionPriorityProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static TreeView Tree(SelectionDetailsPanel panel)
    {
        return (TreeView)typeof(SelectionDetailsPanel)
            .GetField("_tree", Flags).GetValue(panel);
    }

    private static TreeNode PriorityNode(TreeNode root)
    {
        return root.Nodes.Cast<TreeNode>().FirstOrDefault(n =>
            n.Text.StartsWith("Priority Changes: "));
    }

    private static TraceSelectionEventArgs FragmentSelection(
        TraceActor actor)
    {
        TraceFragment fragment = actor.Fragments.First();
        return new TraceSelectionEventArgs
        {
            Actor = actor,
            Time = fragment.Start,
            Fragment = fragment,
            Source = TraceSelectionSource.Fragment,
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

        TraceActor philosopher = trace.Actors.First(a =>
            a.Name == "Philosopher 0");
        Console.WriteLine("history=" + philosopher.PriorityHistory.Count);
        Check("actor priority history available",
            philosopher.PriorityHistory.Count > 0,
            "count=" + philosopher.PriorityHistory.Count);

        using (var panel = new SelectionDetailsPanel())
        {
            TraceSelectionEventArgs selection =
                FragmentSelection(philosopher);
            panel.UpdateSelections(new[] { selection }, trace);
            TreeView tree = Tree(panel);
            TreeNode root = tree.Nodes[0];
            TreeNode priority = PriorityNode(root);
            int expected = Math.Min(50,
                philosopher.PriorityHistory.Count);
            Check("instance tree has priority changes",
                priority != null &&
                priority.Text == "Priority Changes: " +
                    philosopher.PriorityHistory.Count &&
                priority.Nodes.Count == expected &&
                !priority.IsExpanded &&
                priority.Nodes[0].Tag is double,
                "node=" + (priority != null ? priority.Text : "-") +
                " children=" + (priority != null
                    ? priority.Nodes.Count : -1) +
                " expanded=" + (priority != null && priority.IsExpanded) +
                " tag=" + (priority != null && priority.Nodes.Count > 0
                    ? priority.Nodes[0].Tag.GetType().Name : "-"));

            TraceActor other = trace.Actors.First(a =>
                a.Name == "Philosopher 1");
            var s1 = FragmentSelection(philosopher);
            var s2 = FragmentSelection(other);
            panel.UpdateSelections(new[] { s1, s2 }, trace);
            TreeNode head = tree.Nodes[0];
            TreeNode second = tree.Nodes[1];
            TreeNode headPriority = PriorityNode(head);
            TreeNode secondPriority = PriorityNode(second);
            Check("multi-selection roots carry priority changes",
                tree.Nodes.Count == 2 &&
                head.IsExpanded && !second.IsExpanded &&
                headPriority != null && secondPriority != null &&
                !headPriority.IsExpanded &&
                !secondPriority.IsExpanded,
                "roots=" + tree.Nodes.Count + " headExpanded=" +
                head.IsExpanded + " secondExpanded=" +
                second.IsExpanded + " headPrio=" +
                (headPriority != null ? headPriority.Text : "-") +
                " secondPrio=" +
                (secondPriority != null ? secondPriority.Text : "-"));
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
