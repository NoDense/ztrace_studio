using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;

internal static class WorkspaceProbe
{
    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    private static object Call(object target, string name,
        params object[] args)
    {
        MethodInfo info = target.GetType().GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Instance);
        if (info == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return info.Invoke(target, args);
    }

    private static T Find<T>(Control root) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            T match = child as T;
            if (match != null) return match;
            T nested = Find<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var form = new MainForm();
        form.Show();
        Application.DoEvents();

        var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
        var eventLog = (EventLogPanel)Field(form, "_eventLog");
        var settings = (ZTraceLayoutSettings)Field(form,
            "_layoutSettings");
        var viewer = traceDoc.Viewer;

        Console.WriteLine("settings.DisplaySize=" + settings.DisplaySize);
        Console.WriteLine("viewer.DisplaySize=" + viewer.DisplaySize);
        Console.WriteLine("settings.DisplayMode=" + settings.DisplayMode);
        Console.WriteLine("viewer.FieldDisplayMode=" + viewer.FieldDisplayMode);
        Console.WriteLine("viewer.Vertical=" + viewer.Vertical);
        Console.WriteLine("viewer.Mode=" + viewer.Mode);
        Console.WriteLine("viewer.ShowDynamicLegend=" + viewer.ShowDynamicLegend);
        Console.WriteLine("viewer.ShowEventHotspots=" + viewer.ShowEventHotspots);
        Console.WriteLine("viewer.ShowSmallFragmentMarkers=" +
                          viewer.ShowSmallFragmentMarkers);
        Console.WriteLine("viewer.HideInactiveActors=" +
                          viewer.HideInactiveActors);
        Console.WriteLine("eventLog.ShowActor=" + eventLog.ShowActor);
        Console.WriteLine("eventLog.ShowCpu=" + eventLog.ShowCpu);
        Console.WriteLine("eventLog.SyncOnClick=" + eventLog.SyncOnClick);
        var logGrid = Find<DataGridView>(eventLog);
        Console.WriteLine("viewer.AllowDrop=" + viewer.AllowDrop +
                          " eventLogGrid.AllowDrop=" +
                          (logGrid != null && logGrid.AllowDrop));

        var recentMenu = (ToolStripMenuItem)Field(form, "_recentMenu");
        Call(form, "RebuildRecentMenu");
        foreach (ToolStripItem item in recentMenu.DropDownItems)
        {
            Console.WriteLine("recent: '" + item.Text + "' enabled=" +
                              item.Enabled);
        }

        string png = Path.Combine(Path.GetTempPath(),
            "ztrace_workspace_probe.png");
        Call(form, "ExportTraceViewImageTo", png);
        using (var image = new Bitmap(png))
        {
            Console.WriteLine("image=" + image.Width + "x" + image.Height +
                              " bytes=" + new FileInfo(png).Length);
        }

        var status = (ToolStripStatusLabel)Field(form, "_status");
        Console.WriteLine("status after startup: " + status.Text);
        Console.WriteLine("default name=" + settings.DefaultLayoutName);

        var dock = (DockPanel)Field(form, "_dock");
        Console.WriteLine("contents after startup=" + dock.Contents.Count);
        Call(form, "AddRecentTrace",
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        Console.WriteLine("recent after direct add:");
        foreach (string recent in LayoutStore.LoadSettings().RecentTraces)
        {
            Console.WriteLine("persisted recent: " + recent);
        }
        Call(form, "OpenTraceFile",
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        Application.DoEvents();
        Console.WriteLine("status after direct OpenTraceFile: " + status.Text);
        form.OpenPath("D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        Application.DoEvents();
        Console.WriteLine("status after OpenPath: " + status.Text);
        Console.WriteLine("recent after OpenPath:");
        foreach (string recent in LayoutStore.LoadSettings().RecentTraces)
        {
            Console.WriteLine("persisted recent2: " + recent);
        }
        var stackDoc = (DockContent)Field(form, "_stackDoc");
        stackDoc.Show(dock, DockState.DockRight);
        Application.DoEvents();
        Console.WriteLine("contents with stack=" + dock.Contents.Count);
        Call(form, "ResetToDefaultLayout");
        Application.DoEvents();
        Console.WriteLine("status after reset: " + status.Text);
        dock = (DockPanel)Field(form, "_dock");
        Console.WriteLine("contents after reset=" + dock.Contents.Count);
        Call(form, "ShowPanel", stackDoc);
        Application.DoEvents();
        Console.WriteLine("stack docked=" + (stackDoc.DockPanel != null) +
                          " contents=" + dock.Contents.Count);

        const string probeLayout = "WorkspaceProbeLayout";
        LayoutStore.SaveLayout(probeLayout, dock);
        Call(form, "LoadNamedLayout", probeLayout);
        Application.DoEvents();
        Console.WriteLine("status after named load: " + status.Text);
        dock = (DockPanel)Field(form, "_dock");
        Console.WriteLine("contents after named load=" + dock.Contents.Count);
        Console.WriteLine("stack docked after load=" +
                          (stackDoc.DockPanel != null));
        Call(form, "ShowPanel", stackDoc);
        Application.DoEvents();
        Console.WriteLine("stack docked after reopen=" +
                          (stackDoc.DockPanel != null) + " contents=" +
                          dock.Contents.Count);
        LayoutStore.DeleteLayout(probeLayout);

        using (var manage = new ManageLayoutsForm(
            () => (DockPanel)Field(form, "_dock"), settings))
        {
            manage.Show();
            Application.DoEvents();
            manage.RefreshList();
            var list = Find<ListView>(manage);
            foreach (ListViewItem item in list.Items)
            {
                string isDefault = item.SubItems.Count > 1
                    ? item.SubItems[1].Text
                    : "";
                Console.WriteLine("manage: '" + item.Text + "' default='" +
                                  isDefault + "'");
            }
            using (var shot = new Bitmap(manage.Width, manage.Height))
            {
                manage.DrawToBitmap(shot,
                    new Rectangle(Point.Empty, manage.Size));
                string path = Path.Combine(Path.GetTempPath(),
                    "ztrace_manage_layouts.png");
                shot.Save(path,
                    System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine("manage screenshot=" + path);
            }
            manage.Close();
        }

        form.Close();
        Application.DoEvents();
        return 0;
    }
}
