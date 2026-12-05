using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class SessionDescriptionProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance;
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
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        string storePath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "session-descriptions.json");
        string backup = File.Exists(storePath)
            ? Path.GetTempFileName()
            : null;
        if (backup != null) File.Copy(storePath, backup, true);

        try
        {
            SessionDescriptionStore.Save("probe-key", "line1\nline2");
            Check("store roundtrip",
                SessionDescriptionStore.Load("probe-key") ==
                "line1\nline2", "value=" +
                SessionDescriptionStore.Load("probe-key")
                    .Replace("\n", "\\n"));
            SessionDescriptionStore.Save("probe-key", "");
            Check("empty clears", SessionDescriptionStore.Load(
                "probe-key") == "", "value='" +
                SessionDescriptionStore.Load("probe-key") + "'");

            string key = SessionDescriptionStore.KeyFor(trace);
            SessionDescriptionStore.Save(key, "Session <note>");
            string html = StatisticsReport.BuildHtml(trace,
                new List<TraceBookmark>());
            Check("report includes description",
                html.Contains("Session &lt;note&gt;"),
                "length=" + html.Length);

            var overview = new TraceOverviewForm();
            overview.Show();
            Application.DoEvents();
            overview.SetTrace(trace, new List<TraceBookmark>());
            Application.DoEvents();
            var tree = (TreeView)Field(overview, "_tree");
            var listTitle = (Label)Field(overview, "_listTitle");
            var list = (ListView)Field(overview, "_list");
            TreeNode descriptionNode = tree.Nodes.Cast<TreeNode>()
                .FirstOrDefault(n => n.Text.StartsWith(
                    "Session Description:"));
            Check("overview description node",
                descriptionNode != null &&
                descriptionNode.Text.Contains("Session <note>"),
                descriptionNode?.Text ?? "missing");
            if (descriptionNode != null)
            {
                tree.SelectedNode = descriptionNode;
                Application.DoEvents();
                Check("overview description details",
                    listTitle.Text == "Session Description" &&
                    list.Items.Count >= 1 &&
                    list.Items[0].SubItems[1].Text == "Session <note>",
                    "title=" + listTitle.Text + " rows=" +
                    list.Items.Count);
            }
            overview.Dispose();

            using (var dialog = new SessionDescriptionForm("abc"))
            {
                Check("form description", dialog.Description == "abc",
                    dialog.Description);
            }
        }
        finally
        {
            try
            {
                if (backup != null)
                {
                    File.Copy(backup, storePath, true);
                    File.Delete(backup);
                }
                else if (File.Exists(storePath))
                {
                    File.Delete(storePath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
