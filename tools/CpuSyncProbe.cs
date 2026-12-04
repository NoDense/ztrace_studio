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

internal static class CpuSyncProbe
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
        string settingsPath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "settings.json");
        string autosavePath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Layouts", "autosave.layout.xml");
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
            using var form = new MainForm();
            form.Show();
            Application.DoEvents();
            form.OpenPath(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            Application.DoEvents();

            var cpuDoc = (CpuLoadDocument)Field(form, "_cpuDoc");
            if (!cpuDoc.Visible) cpuDoc.Show(
                (WeifenLuo.WinFormsUI.Docking.DockPanel)Field(form,
                    "_dock"),
                WeifenLuo.WinFormsUI.Docking.DockState.DockRight);
            Application.DoEvents();

            var syncButton = (ToolStripSplitButton)Field(cpuDoc,
                "_syncButton");
            var syncItem = (ToolStripMenuItem)Field(cpuDoc,
                "_syncWithTraceItem");
            var viewer = ((TraceViewDocument)Field(form, "_traceDoc"))
                .Viewer;
            var trace = (DemoTrace)Field(form, "_trace");
            var status = (ToolStripStatusLabel)Field(form, "_status");

            Check("split button initial state",
                cpuDoc.Panel.SyncToView && syncItem.Checked &&
                syncButton.BackColor == SystemColors.Highlight,
                "sync=" + cpuDoc.Panel.SyncToView +
                " item=" + syncItem.Checked +
                " back=" + syncButton.BackColor);

            var onButtonClick = typeof(ToolStripSplitButton).GetMethod(
                "OnButtonClick", Flags);
            onButtonClick.Invoke(syncButton,
                new object[] { EventArgs.Empty });
            Check("main button disables sync",
                !cpuDoc.Panel.SyncToView && !syncItem.Checked &&
                syncButton.BackColor == Color.Transparent,
                "sync=" + cpuDoc.Panel.SyncToView +
                " item=" + syncItem.Checked +
                " back=" + syncButton.BackColor);

            syncItem.PerformClick();
            Check("menu re-enables sync",
                cpuDoc.Panel.SyncToView && syncItem.Checked,
                "sync=" + cpuDoc.Panel.SyncToView);

            ToolStripItem reset = syncButton.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(i =>
                    i.Text == "Reset all views to default View Port");
            Check("reset menu item", reset != null, "items=" +
                string.Join("/", syncButton.DropDownItems
                    .Cast<ToolStripItem>().Select(i => i.Text).ToArray()));

            // Put every view into a non-default range, then reset.
            viewer.SetView(trace.Start + 2.0, trace.Start + 3.0);
            cpuDoc.Panel.SyncToView = false;
            typeof(CpuLoadPanel).GetField("_ownStart", Flags)
                .SetValue(cpuDoc.Panel, trace.Start + 5.0);
            typeof(CpuLoadPanel).GetField("_ownEnd", Flags)
                .SetValue(cpuDoc.Panel, trace.Start + 6.0);
            var graphs = ((ActorInstanceGraphDocument)Field(form,
                "_graphsDoc")).Panel;
            graphs.FitToFull();
            graphs.ZoomIn();
            Application.DoEvents();
            Check("pre-reset ranges changed",
                Math.Abs(viewer.ViewRange.Start - (trace.Start + 2.0)) <
                    1e-6 &&
                Math.Abs((double)Field(cpuDoc.Panel, "_ownStart") -
                    (trace.Start + 5.0)) < 1e-6,
                "viewer=" + viewer.ViewRange.Start.ToString("0.000") +
                " cpu=" + ((double)Field(cpuDoc.Panel, "_ownStart"))
                    .ToString("0.000"));

            reset.PerformClick();
            Application.DoEvents();
            Check("viewer reset to full trace",
                Math.Abs(viewer.ViewRange.Start - trace.Start) < 1e-6 &&
                Math.Abs(viewer.ViewRange.End - trace.End) < 1e-6,
                "start=" + viewer.ViewRange.Start.ToString("0.000000") +
                " end=" + viewer.ViewRange.End.ToString("0.000000"));
            Check("CPU own range reset",
                Math.Abs((double)Field(cpuDoc.Panel, "_ownStart") -
                    trace.Start) < 1e-6 &&
                Math.Abs((double)Field(cpuDoc.Panel, "_ownEnd") -
                    trace.End) < 1e-6,
                "own=" +
                ((double)Field(cpuDoc.Panel, "_ownStart"))
                    .ToString("0.000000") + ".." +
                ((double)Field(cpuDoc.Panel, "_ownEnd"))
                    .ToString("0.000000"));
            Check("graphs reset to full trace",
                Math.Abs(graphs.RangeStart - trace.Start) < 1e-6 &&
                Math.Abs(graphs.RangeEnd - trace.End) < 1e-6,
                "range=" + graphs.RangeStart.ToString("0.000000") +
                ".." + graphs.RangeEnd.ToString("0.000000"));
            Check("status reports reset",
                status.Text.Contains(
                    "All views reset to default View Port"),
                "status=" + status.Text);

            var toolbar = cpuDoc.Controls.OfType<ToolStrip>()
                .FirstOrDefault();
            Check("toolbar composition",
                toolbar != null && toolbar.Items.Count == 3 &&
                ReferenceEquals(toolbar.Items[0], syncButton) &&
                toolbar.Items[1] is ToolStripControlHost &&
                toolbar.Items[2] is ToolStripControlHost,
                "items=" + (toolbar == null ? 0 :
                    toolbar.Items.Count));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/cpu-sync.png";
            using (var bitmap = new Bitmap(cpuDoc.Width, cpuDoc.Height))
            {
                cpuDoc.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, cpuDoc.Width, cpuDoc.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("screenshot written", File.Exists(png) &&
                new FileInfo(png).Length > 0, png);
        }
        catch (Exception ex)
        {
            Check("probe exception", false, ex.ToString());
        }
        finally
        {
            try
            {
                if (settingsBackup != null)
                {
                    File.Copy(settingsBackup, settingsPath, true);
                    File.Delete(settingsBackup);
                }
                else if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosavePath, true);
                    File.Delete(autosaveBackup);
                }
                else if (File.Exists(autosavePath))
                {
                    File.Delete(autosavePath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("settings restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
