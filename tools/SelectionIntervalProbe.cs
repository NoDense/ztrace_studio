using System;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class SelectionIntervalProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance;
    private static int _failures;

    private static TreeView Tree(SelectionDetailsPanel panel)
    {
        FieldInfo info = typeof(SelectionDetailsPanel).GetField("_tree",
            Flags);
        return (TreeView)info.GetValue(panel);
    }

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static string NodeText(TreeNode node)
    {
        return node == null ? "" : node.Text;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var panel = new SelectionDetailsPanel())
        {
            TreeView tree = Tree(panel);
            double start = trace.Start + 1.0;
            double end = trace.Start + 1.5;

            panel.UpdateTimeSelection((start, end), trace);
            Check("interval root",
                tree.Nodes.Count == 1 &&
                tree.Nodes[0].Text == "Selected Interval",
                "nodes=" + tree.Nodes.Count + " text='" +
                NodeText(tree.Nodes.Count > 0 ? tree.Nodes[0] : null) + "'");
            Check("panel title interval",
                panel.Text == "Selection Details - Selected Interval",
                panel.Text);
            if (tree.Nodes.Count == 1)
            {
                TreeNode root = tree.Nodes[0];
                Check("interval children",
                    root.Nodes.Count == 3 &&
                    root.Nodes[0].Text.StartsWith("Start: ") &&
                    root.Nodes[1].Text.StartsWith("End: ") &&
                    root.Nodes[2].Text.StartsWith("Duration: "),
                    string.Join(" | ", new[]
                    {
                        NodeText(root.Nodes.Count > 0 ? root.Nodes[0] : null),
                        NodeText(root.Nodes.Count > 1 ? root.Nodes[1] : null),
                        NodeText(root.Nodes.Count > 2 ? root.Nodes[2] : null),
                    }));
                Check("interval time tags",
                    root.Nodes[0].Tag is double &&
                    root.Nodes[1].Tag is double &&
                    Math.Abs((double)root.Nodes[0].Tag - start) < 1e-12 &&
                    Math.Abs((double)root.Nodes[1].Tag - end) < 1e-12,
                    "startTag=" + root.Nodes[0].Tag +
                    " endTag=" + root.Nodes[1].Tag);
            }

            TraceActor actor = null;
            foreach (TraceActor candidate in trace.Actors)
            {
                if (candidate.Name.IndexOf("Philosopher",
                        StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    actor = candidate;
                    break;
                }
            }
            TraceInstance instance = null;
            if (actor != null)
            {
                var instances = TraceInstanceQueries.ForActor(actor);
                if (instances.Count > 0) instance = instances[0];
            }
            var selection = new TraceSelectionEventArgs
            {
                Actor = actor,
                Time = instance != null ? instance.Start : start,
                Fragment = instance != null && instance.Fragments.Count > 0
                    ? instance.Fragments[0]
                    : null,
                Source = TraceSelectionSource.Fragment,
            };
            panel.UpdateSelection(selection, trace);
            Check("object + interval roots",
                tree.Nodes.Count == 2 &&
                tree.Nodes[0].Text == "Selected Interval" &&
                tree.Nodes[1].Text.IndexOf("Philosopher",
                    StringComparison.OrdinalIgnoreCase) >= 0,
                "count=" + tree.Nodes.Count + " first='" +
                NodeText(tree.Nodes.Count > 0 ? tree.Nodes[0] : null) +
                "' second='" +
                NodeText(tree.Nodes.Count > 1 ? tree.Nodes[1] : null) + "'");

            panel.UpdateTimeSelection(null, trace);
            Check("clear interval keeps object",
                tree.Nodes.Count == 1 &&
                tree.Nodes[0].Text.IndexOf("Philosopher",
                    StringComparison.OrdinalIgnoreCase) >= 0,
                "count=" + tree.Nodes.Count + " first='" +
                NodeText(tree.Nodes.Count > 0 ? tree.Nodes[0] : null) + "'");

            panel.UpdateSelection(null, trace);
            panel.UpdateTimeSelection((start, start), trace);
            Check("selected time root",
                tree.Nodes.Count == 1 &&
                tree.Nodes[0].Text == "Selected Time",
                "count=" + tree.Nodes.Count + " first='" +
                NodeText(tree.Nodes.Count > 0 ? tree.Nodes[0] : null) + "'");
            Check("panel title time",
                panel.Text == "Selection Details - Selected Time",
                panel.Text);

            panel.UpdateTimeSelection(null, trace);
            Check("nothing selected",
                tree.Nodes.Count == 1 &&
                tree.Nodes[0].Text == "(Nothing Selected)",
                "count=" + tree.Nodes.Count + " first='" +
                NodeText(tree.Nodes.Count > 0 ? tree.Nodes[0] : null) + "'");
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
