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

internal static class UserEventChannelFilterProbe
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
        DemoTrace trace = PsfTraceLoader.Load(Snapshot).Trace;
        var filter = new TraceFilter();
        var panel = new FilterPanel();
        panel.SetTrace(trace);
        var tree = (TreeView)Field(panel, "_actorsTree");
        TreeNode channels = tree.Nodes.Cast<TreeNode>()
            .FirstOrDefault(node => node.Text == "User Event Channels");
        Check("channel filter group", channels != null &&
            channels.Nodes.Count == 2 &&
            panel.DisplayedChannelCount == 2,
            "group=" + (channels != null) + " count=" +
            panel.DisplayedChannelCount);
        if (channels == null)
        {
            Console.WriteLine("RESULT failures=" + (++_failures));
            return 1;
        }

        string hiddenChannel = channels.Nodes[0].Text;
        int logBefore = trace.Log.Count(entry =>
            panel.Filter.IsLogEntryVisible(entry));
        int labelsBefore = trace.Events.Count(label =>
            panel.Filter.IsEventVisible(label));
        channels.Nodes[0].Checked = false;
        int logAfter = trace.Log.Count(entry =>
            panel.Filter.IsLogEntryVisible(entry));
        int labelsAfter = trace.Events.Count(label =>
            panel.Filter.IsEventVisible(label));
        Check("channel hides log and labels",
            !panel.Filter.IsChannelVisible(hiddenChannel) &&
            logBefore - logAfter == 10 &&
            labelsBefore - labelsAfter == 10,
            "channel=" + hiddenChannel + " log=" + logBefore + "->" +
            logAfter + " labels=" + labelsBefore + "->" + labelsAfter);

        var state = panel.CaptureState();
        Check("channel state captured",
            state.HiddenChannels.Contains(hiddenChannel),
            "channels=" + string.Join(",", state.HiddenChannels));

        var logPanel = new EventLogPanel { Filter = panel.Filter };
        logPanel.SetTrace(trace);
        int filteredRows = logPanel.VisibleRowCount;
        logPanel.Filter = null;
        logPanel.RefreshView();
        int unfilteredRows = logPanel.VisibleRowCount;
        Check("event log channel filter",
            unfilteredRows - filteredRows == 10,
            "unfiltered=" + unfilteredRows + " filtered=" +
            filteredRows);
        logPanel.Dispose();

        var advancedPanel = new EventLogPanel();
        advancedPanel.SetTrace(trace);
        var advanced = new EventLogFilterForm(advancedPanel);
        var sources = (TreeView)Field(advanced, "_sources");
        TreeNode channelRoot = sources.Nodes.Cast<TreeNode>()
            .FirstOrDefault(node => node.Text == "User event channels");
        Check("event log sources channels", channelRoot != null &&
            channelRoot.Nodes.Count == 2,
            "channels=" + channelRoot?.Nodes.Count);
        int advancedBefore = advancedPanel.VisibleRowCount;
        if (channelRoot != null)
        {
            channelRoot.Nodes[0].Checked = false;
        }
        bool applied = (bool)Call(advanced, "ApplyState");
        Check("event log advanced channel filter", applied &&
            advancedPanel.VisibleRowCount == advancedBefore - 10 &&
            advanced.CurrentState.HiddenChannels.Contains(
                channelRoot?.Nodes[0].Text),
            "filtered=" + advancedPanel.VisibleRowCount + " of " +
            advancedBefore);
        advanced.Dispose();
        advancedPanel.Dispose();

        var signalPanel = new UserEventSignalPanel { Filter = panel.Filter };
        var host = new Form { ClientSize = new Size(900, 420) };
        signalPanel.Dock = DockStyle.Fill;
        host.Controls.Add(signalPanel);
        host.Show();
        Application.DoEvents();
        signalPanel.UpdateTrace(trace, false);
        signalPanel.BasicMode = true;
        int filteredSamples = signalPanel.SampleCount;
        panel.SetAll(true);
        signalPanel.RefreshFilter();
        int fullSamples = signalPanel.SampleCount;
        Check("basic signal channel filter",
            fullSamples == 20 && filteredSamples == 10,
            "filtered=" + filteredSamples + " full=" + fullSamples);
        string output = "D:/CrawlerLab/output/user-event-channels.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        panel.Size = new Size(360, 560);
        panel.Show();
        Application.DoEvents();
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("channel filter screenshot", File.Exists(output), output);
        host.Close();
        host.Dispose();
        signalPanel.Dispose();
        panel.Dispose();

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
            var eventLog = (EventLogPanel)Field(form, "_eventLog");
            var signalDoc = (UserEventSignalDocument)Field(form,
                "_signalDoc");
            signalDoc.SetBasicMode(true);
            Application.DoEvents();
            int mainLogBefore = eventLog.VisibleRowCount;
            int mainSamplesBefore = signalDoc.Panel.SampleCount;
            var mainTree = (TreeView)Field(filterPanel, "_actorsTree");
            TreeNode mainChannels = mainTree.Nodes.Cast<TreeNode>()
                .First(node => node.Text == "User Event Channels");
            mainChannels.Nodes[0].Checked = false;
            Application.DoEvents();
            Check("mainform channel refresh",
                mainLogBefore - eventLog.VisibleRowCount == 10 &&
                mainSamplesBefore == 20 &&
                signalDoc.Panel.SampleCount == 10,
                "log=" + mainLogBefore + "->" +
                eventLog.VisibleRowCount + " samples=" +
                mainSamplesBefore + "->" + signalDoc.Panel.SampleCount);
            filterPanel.SetAll(true);
            Application.DoEvents();
            Check("mainform channel restore",
                eventLog.VisibleRowCount == mainLogBefore &&
                signalDoc.Panel.SampleCount == 20,
                "log=" + eventLog.VisibleRowCount + " samples=" +
                signalDoc.Panel.SampleCount);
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
