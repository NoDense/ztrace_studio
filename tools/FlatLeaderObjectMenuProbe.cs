using System;
using System.Collections;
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

/// <summary>
/// Regression probe for two Trace View gaps:
/// 1) Flat mode stacks every actor in the centre lane, so a label connector
///    must anchor on that lane instead of the actor's former column centre.
/// 2) The canvas actor context menu's Actor Overview / Instance Details
///    entries open the Actor Overview panel and focus the actor/instance.
/// </summary>
internal static class FlatLeaderObjectMenuProbe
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
        MethodInfo info = target.GetType().GetMethod(name, Flags);
        if (info == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return info.Invoke(target, args);
    }

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static ToolStripMenuItem FindActorSubmenu(ContextMenuStrip menu)
    {
        foreach (ToolStripItem item in menu.Items)
        {
            var mi = item as ToolStripMenuItem;
            if (mi == null) continue;
            if (mi.DropDownItems.Cast<ToolStripItem>()
                .Any(x => x.Text == "Actor Overview"))
                return mi;
        }
        return null;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string appData = Environment.GetFolderPath(
            Environment.SpecialFolder.ApplicationData);
        string settingsPath = Path.Combine(appData, "ZTraceStudio",
            "settings.json");
        string autosavePath = Path.Combine(appData, "ZTraceStudio",
            "Layouts", "autosave.layout.xml");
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
            for (int i = 0; i < 10; i++)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(25);
            }

            var trace = (DemoTrace)Field(form, "_trace");
            var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
            TraceViewerBox viewer = traceDoc.Viewer;

            // --- Flat leader anchor -------------------------------------
            viewer.Vertical = true;
            viewer.Mode = TraceViewMode.Flat;
            viewer.Fit();
            Application.DoEvents();
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                string shot = Path.Combine(Path.GetTempPath(),
                    "ztrace_flat_leader_probe.png");
                bitmap.Save(shot, ImageFormat.Png);
            }
            Application.DoEvents();

            double left = (double)Field(viewer, "_scheduleLeft");
            double right = (double)Field(viewer, "_scheduleRight");
            double expectedCenter = (left + right) / 2.0;
            MethodInfo anchor = typeof(TraceViewerBox).GetMethod(
                "EventLeaderAnchorX", Flags);
            Check("flat leader anchor helper exists", anchor != null, "");
            if (anchor != null)
            {
                double flatAnchor = (double)anchor.Invoke(viewer,
                    new object[] { 123.5 });
                Check("flat mode anchors on the centre lane",
                    Math.Abs(flatAnchor - expectedCenter) < 0.01,
                    "anchor=" + flatAnchor + " center=" + expectedCenter +
                    " schedule=" + left + ".." + right);
                viewer.Mode = TraceViewMode.Gantt;
                double ganttAnchor = (double)anchor.Invoke(viewer,
                    new object[] { 123.5 });
                Check("gantt mode keeps the actor column anchor",
                    Math.Abs(ganttAnchor - 123.5) < 0.01,
                    "anchor=" + ganttAnchor);
                viewer.Mode = TraceViewMode.Flat;
                Application.DoEvents();
            }
            var labelHits = (IList)Field(viewer, "_labelHits");
            Check("flat mode still places event labels", labelHits.Count > 0,
                "labels=" + labelHits.Count);

            // --- canvas object menu --------------------------------------
            viewer.Mode = TraceViewMode.Gantt;
            viewer.Vertical = true;
            TraceEventLabel seed = trace.Events.FirstOrDefault(
                e => e.Actor != null);
            Check("seed event available", seed != null, "");
            if (seed != null)
            {
                viewer.SelectEvent(seed);
                Application.DoEvents();
                var menu = (ContextMenuStrip)Call(viewer,
                    "BuildViewContextMenu", new object[] { new Point(20, 20) });
                ToolStripMenuItem actorMenu = FindActorSubmenu(menu);
                Check("canvas actor submenu exists", actorMenu != null, "");
                if (actorMenu != null)
                {
                    ToolStripMenuItem overview = actorMenu.DropDownItems
                        .OfType<ToolStripMenuItem>()
                        .FirstOrDefault(x => x.Text == "Actor Overview");
                    ToolStripMenuItem details = actorMenu.DropDownItems
                        .OfType<ToolStripMenuItem>()
                        .FirstOrDefault(x => x.Text == "Instance Details");
                    Check("Actor Overview entry enabled",
                        overview != null && overview.Enabled, "");
                    Check("Instance Details entry enabled",
                        details != null && details.Enabled, "");

                    var actorInfo = (ActorInformationPanel)Field(form,
                        "_actorInfo");
                    if (actorInfo.DockPanel != null) actorInfo.Hide();
                    Application.DoEvents();
                    bool overviewRaised = false;
                    viewer.ActorOverviewRequested += (_, a) =>
                        overviewRaised = ReferenceEquals(a, seed.Actor);
                    if (overview != null) overview.PerformClick();
                    Application.DoEvents();
                    Check("Actor Overview click focuses the actor",
                        overviewRaised && actorInfo.Visible &&
                        ReferenceEquals(Field(actorInfo, "_actor"), seed.Actor),
                        "raised=" + overviewRaised + " visible=" +
                        actorInfo.Visible + " actor=" +
                        (Field(actorInfo, "_actor") as TraceActor)?.Name);

                    if (actorInfo.DockPanel != null) actorInfo.Hide();
                    Application.DoEvents();
                    bool detailsRaised = false;
                    viewer.InstanceDetailsRequested += (_, s) =>
                        detailsRaised = s != null &&
                                        s.Actor == seed.Actor;
                    if (details != null) details.PerformClick();
                    Application.DoEvents();
                    var instance = Field(actorInfo, "_instance") as
                        TraceInstance;
                    Check("Instance Details click focuses an instance",
                        detailsRaised && actorInfo.Visible &&
                        instance != null &&
                        ReferenceEquals(instance.Actor, seed.Actor),
                        "raised=" + detailsRaised + " visible=" +
                        actorInfo.Visible + " instance=" +
                        (instance == null ? "null" :
                            instance.Start.ToString("0.000")));
                }
                menu.Dispose();
            }

            form.Close();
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
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosavePath, true);
                    File.Delete(autosaveBackup);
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
