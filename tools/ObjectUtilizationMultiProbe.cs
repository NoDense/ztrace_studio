using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ObjectUtilizationMultiProbe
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
        DemoTrace trace = PsfTraceLoader.Load(
            "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs")
            .Trace;
        var stateObjects = trace.Objects
            .Where(obj => obj.States.Count > 0).ToList();
        Check("two state objects", stateObjects.Count == 2 &&
            stateObjects.All(obj => obj.States.Count == 30),
            "objects=" + stateObjects.Count + " states=" +
            string.Join(",", stateObjects.Select(obj =>
                obj.States.Count).ToArray()));

        var panel = new ObjectUtilizationPanel();
        var host = new Form { ClientSize = new Size(900, 420) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.SetTrace(trace);
        panel.SetObject(stateObjects[0]);
        panel.AllStateObjects = true;
        Application.DoEvents();
        Check("multi state objects visible",
            panel.VisibleStateObjectCount == 2,
            "visible=" + panel.VisibleStateObjectCount);

        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            Directory.CreateDirectory("D:/CrawlerLab/output");
            bitmap.Save("D:/CrawlerLab/output/object-states-all.png",
                ImageFormat.Png);
        }
        Check("multi state hits", panel.VisibleStateCount == 60,
            "hits=" + panel.VisibleStateCount);
        var legendHits = ((System.Collections.IEnumerable)Field(panel,
            "_legendHits")).Cast<object>().ToList();
        Check("state legend entries", legendHits.Count == 2,
            "legend=" + legendHits.Count);

        TraceObject hidden = stateObjects[0];
        panel.ToggleStateObject(hidden);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("toggle state object",
            !panel.IsStateObjectVisible(hidden) &&
            panel.VisibleStateObjectCount == 1 &&
            panel.VisibleStateCount == 30,
            "visible=" + panel.VisibleStateObjectCount + " hits=" +
            panel.VisibleStateCount);
        panel.ToggleStateObject(hidden);

        panel.AllStateObjects = false;
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("single state object mode", panel.VisibleStateObjectCount == 1,
            "visible=" + panel.VisibleStateObjectCount);

        var document = new ObjectUtilizationDocument();
        document.UpdateTrace(trace, false);
        document.AllStateObjects = true;
        ToolStrip tools = document.Controls.OfType<ToolStrip>()
            .FirstOrDefault();
        ToolStripDropDownButton view = tools?.Items
            .OfType<ToolStripDropDownButton>()
            .FirstOrDefault(button => button.Text == "View");
        ToolStripMenuItem allItem = view?.DropDownItems
            .OfType<ToolStripMenuItem>()
            .FirstOrDefault(item => item.Text == "All State Objects");
        Check("document all state objects", document.AllStateObjects &&
            allItem != null && allItem.Checked,
            "item=" + (allItem != null) + " checked=" +
            allItem?.Checked);
        document.Dispose();

        host.Close();
        host.Dispose();
        panel.Dispose();
        Console.WriteLine(_failures == 0
            ? "RESULT failures=0"
            : "RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
