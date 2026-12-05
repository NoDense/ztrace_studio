using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ActorOverviewEventsProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private static int _failures;
    private static int _activations;
    private static TraceLogEntry _lastEntry;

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

    private static int SelectedIndex(ListView list)
    {
        return list.SelectedIndices.Count > 0
            ? list.SelectedIndices[0]
            : -1;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var panel = new ActorInformationPanel())
        {
            panel.SetTrace(trace);
            panel.EventActivated += (_, entry) =>
            {
                _activations++;
                _lastEntry = entry;
            };
            panel.Show();
            // The standalone dock pane defaults to 300x300, too short to
            // show the stacked grid/details/events; use a dock-like size.
            panel.Size = new Size(460, 720);
            Application.DoEvents();

            var combo = (ComboBox)Field(panel, "_actorCombo");
            int philosopher = -1;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                if (Convert.ToString(combo.Items[i]) == "Philosopher 0")
                {
                    philosopher = i;
                    break;
                }
            }
            combo.SelectedIndex = philosopher;
            Application.DoEvents();

            var rows = (IList)Field(panel, "_eventRows");
            var list = (ListView)Field(panel, "_eventList");
            var filter = (TextBox)Field(panel, "_eventFilter");
            var count = (Label)Field(panel, "_eventCount");
            var tools = (ToolStrip)Field(panel, "_eventTools");
            var previous = (ToolStripButton)Field(panel,
                "_eventPrevious");
            var next = (ToolStripButton)Field(panel, "_eventNext");
            var clone = (ToolStripButton)Field(panel, "_eventClone");
            Check("Philosopher 0 event list",
                philosopher >= 0 && rows.Count == 25193 &&
                list.VirtualListSize == 25193 &&
                count.Text == "Showing 25193 event(s)",
                "combo=" + philosopher + " rows=" + rows.Count +
                " size=" + list.VirtualListSize + " count='" +
                count.Text + "'");

            var details = (TreeView)Field(panel, "_details");
            TreeNode priorityNode = null;
            foreach (TreeNode rootNode in details.Nodes)
            {
                foreach (TreeNode node in rootNode.Nodes)
                {
                    if (node.Text.StartsWith("Priority Changes"))
                    {
                        priorityNode = node;
                        break;
                    }
                }
                if (priorityNode != null) break;
            }
            Check("priority change history node",
                priorityNode != null &&
                priorityNode.Text == "Priority Changes: 16" &&
                priorityNode.Nodes.Count == 16,
                "node='" + (priorityNode != null
                    ? priorityNode.Text : "-") + "' children=" +
                (priorityNode != null
                    ? priorityNode.Nodes.Count : -1));

            var texts = new List<string>();
            foreach (ToolStripItem item in tools.Items)
            {
                texts.Add(item is ToolStripSeparator ? "|" : item.Text);
            }
            Check("Performed Events toolbar",
                tools.Items.Count == 3 &&
                texts[0] == "Previous" && texts[1] == "Clone" &&
                texts[2] == "Next" &&
                !clone.Enabled && previous.Enabled && next.Enabled &&
                filter.Visible && filter.Width > 100,
                string.Join("/", texts.ToArray()) + " clone=" +
                clone.Enabled + " prev=" + previous.Enabled +
                " next=" + next.Enabled + " filterVisible=" +
                filter.Visible + " filterW=" + filter.Width);

            next.PerformClick();
            Application.DoEvents();
            Check("Next selects and activates first event",
                _activations == 1 &&
                SelectedIndex(list) == 0 &&
                ReferenceEquals(_lastEntry, rows[0]),
                "activations=" + _activations + " selected=" +
                SelectedIndex(list));
            next.PerformClick();
            Application.DoEvents();
            Check("Next advances",
                _activations == 2 && SelectedIndex(list) == 1,
                "activations=" + _activations + " selected=" +
                SelectedIndex(list));
            previous.PerformClick();
            Application.DoEvents();
            Check("Previous goes back",
                _activations == 3 && SelectedIndex(list) == 0 &&
                ReferenceEquals(_lastEntry, rows[0]),
                "activations=" + _activations + " selected=" +
                SelectedIndex(list));
            previous.PerformClick();
            Application.DoEvents();
            Check("Previous clamps at first row",
                _activations == 4 && SelectedIndex(list) == 0,
                "activations=" + _activations + " selected=" +
                SelectedIndex(list));

            filter.Text = "mutex";
            Application.DoEvents();
            rows = (IList)Field(panel, "_eventRows");
            Check("embedded text filter",
                rows.Count == 46 && list.VirtualListSize == 46 &&
                count.Text == "Showing 46 (of 25193) event(s)" &&
                next.Enabled,
                "rows=" + rows.Count + " size=" +
                list.VirtualListSize + " count='" + count.Text + "'");
            next.PerformClick();
            Application.DoEvents();
            Check("Next activates a filtered event",
                _activations == 5 && SelectedIndex(list) == 0 &&
                ReferenceEquals(_lastEntry, rows[0]),
                "activations=" + _activations + " selected=" +
                SelectedIndex(list));

            filter.Text = "";
            Application.DoEvents();
            rows = (IList)Field(panel, "_eventRows");
            Check("clear filter restores all events",
                rows.Count == 25193 && count.Text ==
                    "Showing 25193 event(s)",
                "rows=" + rows.Count + " count='" + count.Text + "'");

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png =
                "D:/CrawlerLab/output/actor-overview-events.png";
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, panel.Width, panel.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("screenshot written", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
