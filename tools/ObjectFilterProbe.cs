using System;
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

internal static class ObjectFilterProbe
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
        DemoTrace trace = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        TraceObject fork0 = trace.Objects.First(o =>
            o.Type == "Mutex" && o.Name == "Fork 0");
        var filter = new TraceFilter();
        filter.SetObjectVisible(fork0.Key, false);

        var objectList = new ObjectListDocument { Filter = filter };
        objectList.SetTrace(trace);
        Check("object list filter", objectList.RowCount == 15 &&
            objectList.SelectedObject?.Name != "Fork 0",
            "rows=" + objectList.RowCount);

        var history = new ObjectHistoryDocument { Filter = filter };
        history.SetTrace(trace);
        var historyCombo = (ComboBox)Field(history, "_objects");
        Check("object history filter", historyCombo.Items.Count == 15 &&
            history.SelectedObject?.Name != "Fork 0",
            "items=" + historyCombo.Items.Count + " selected=" +
            history.SelectedObject?.Name);

        var utilization = new ObjectUtilizationDocument { Filter = filter };
        utilization.UpdateTrace(trace, false);
        var utilizationCombo =
            (ToolStripComboBox)Field(utilization, "_object");
        Check("object utilization filter",
            utilizationCombo.Items.Count == 15 &&
            utilization.SelectedObject?.Name != "Fork 0",
            "items=" + utilizationCombo.Items.Count + " selected=" +
            utilization.SelectedObject?.Name);

        var flow = new CommunicationFlowPanel { Filter = filter };
        flow.UpdateTrace(trace);
        bool forkHidden = flow.Nodes.All(node =>
            !string.Equals(node.Key, "Object/" + fork0.Key,
                StringComparison.Ordinal));
        Check("communication flow filter", flow.NodeCount == 11 &&
            forkHidden, "nodes=" + flow.NodeCount);

        filter.SetObjectVisible(fork0.Key, true);
        objectList.RefreshFilter();
        history.RefreshFilter();
        utilization.RefreshFilter();
        flow.RefreshFilter();
        Check("unhide restores object views",
            objectList.RowCount == 16 && historyCombo.Items.Count == 16 &&
            utilizationCombo.Items.Count == 16 &&
            flow.NodeCount == 12,
            "list=" + objectList.RowCount + " history=" +
            historyCombo.Items.Count + " util=" +
            utilizationCombo.Items.Count + " flow=" + flow.NodeCount);
        objectList.Dispose();
        history.Dispose();
        utilization.Dispose();
        flow.Dispose();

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

            var filterPanel = (FilterPanel)Field(form, "_filter");
            var state = new TraceFilterState();
            state.HiddenObjects.Add(fork0.Key);
            filterPanel.ApplyState(state);
            Application.DoEvents();

            var mainList = (ObjectListDocument)Field(form,
                "_objectListDoc");
            var mainHistory = (ObjectHistoryDocument)Field(form,
                "_objectHistoryDoc");
            var mainUtilization = (ObjectUtilizationDocument)Field(form,
                "_objectUtilizationDoc");
            var mainFlow = (CommunicationFlowDocument)Field(form,
                "_communicationDoc");
            var mainHistoryCombo = (ComboBox)Field(mainHistory, "_objects");
            var mainUtilizationCombo = (ToolStripComboBox)Field(
                mainUtilization, "_object");
            Check("mainform filter refresh",
                mainList.RowCount == 15 &&
                mainHistoryCombo.Items.Count == 15 &&
                mainUtilizationCombo.Items.Count == 15 &&
                mainFlow.Panel.NodeCount == 11,
                "list=" + mainList.RowCount + " history=" +
                mainHistoryCombo.Items.Count + " util=" +
                mainUtilizationCombo.Items.Count + " flow=" +
                mainFlow.Panel.NodeCount);

            string output = "D:/CrawlerLab/output/object-filter.png";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            Call(form, "ShowPanel", mainList);
            Application.DoEvents();
            using (var bitmap = new Bitmap(mainList.Width,
                       mainList.Height))
            {
                mainList.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, mainList.Size));
                bitmap.Save(output, ImageFormat.Png);
            }
            Check("object list filter screenshot",
                File.Exists(output), output);

            filterPanel.SetAll(true);
            Application.DoEvents();
            Check("mainform filter restore",
                mainList.RowCount == 16 &&
                mainHistoryCombo.Items.Count == 16 &&
                mainUtilizationCombo.Items.Count == 16 &&
                mainFlow.Panel.NodeCount == 12,
                "list=" + mainList.RowCount + " history=" +
                mainHistoryCombo.Items.Count + " util=" +
                mainUtilizationCombo.Items.Count + " flow=" +
                mainFlow.Panel.NodeCount);

            form.Close();
            form.Dispose();
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
        }

        Console.WriteLine(_failures == 0
            ? "RESULT failures=0"
            : "RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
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
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }
}
