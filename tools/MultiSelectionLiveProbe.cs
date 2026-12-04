using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class MultiSelectionLiveProbe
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
            DemoTrace trace1 = PsfTraceLoader.Load(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
                .Trace;
            DemoTrace trace2 = PsfTraceLoader.Load(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
                .Trace;
            TraceFormat.Configure(trace1.Start, trace1.End,
                trace1.TickSeconds, trace1.RecordStamps);
            TraceEventLabel ev1 = trace1.Events.First(e =>
                e.SourceId != 0);
            TraceEventLabel ev2 = trace1.Events.First(e =>
                e.SourceId != ev1.SourceId &&
                e.Actor != ev1.Actor);
            long id1 = ev1.SourceId;
            long id2 = ev2.SourceId;

            using (var host = new Form
                   {
                       ClientSize = new System.Drawing.Size(900, 600),
                       Text = "Multi Selection Live Probe",
                   })
            {
                var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
                host.Controls.Add(viewer);
                host.Show();
                Application.DoEvents();
                viewer.UpdateTrace(trace1, preserveView: false);
                viewer.SelectEvent(ev1, ensureVisible: false);
                viewer.SelectEventAdditive(ev2);
                Check("initial multi-selection",
                    viewer.Selections.Count == 2 &&
                    ReferenceEquals(viewer.Selection?.Label, ev2) &&
                    viewer.Selections.Any(s =>
                        s.Label != null && s.Label.SourceId == id1),
                    "count=" + viewer.Selections.Count +
                    " head=" + (viewer.Selection?.Label?.SourceId));

                List<TraceSelectionEventArgs> old =
                    viewer.Selections.ToList();
                viewer.UpdateTrace(trace2, preserveView: true);
                Check("update clears selection",
                    viewer.Selections.Count == 0,
                    "count=" + viewer.Selections.Count);
                viewer.RestoreSelections(old);
                Check("restores all selections in order",
                    viewer.Selections.Count == 2 &&
                    viewer.Selection?.Label != null &&
                    viewer.Selection.Label.SourceId == id2 &&
                    viewer.Selections.Any(s =>
                        s.Label != null && s.Label.SourceId == id1) &&
                    viewer.Selections.All(s =>
                        s.Actor != null &&
                        trace2.Actors.Contains(s.Actor)),
                    "count=" + viewer.Selections.Count +
                    " head=" + (viewer.Selection?.Label?.SourceId));

                TraceActor actor2 = trace2.Actors.First(a =>
                    a.Name == ev1.Actor.Name);
                TraceFragment fragment = actor2.Fragments.First();
                viewer.SelectFragment(fragment, fragment.Start);
                List<TraceSelectionEventArgs> oldFragment =
                    viewer.Selections.ToList();
                viewer.UpdateTrace(trace1, preserveView: true);
                viewer.RestoreSelections(oldFragment);
                Check("restores fragment selection",
                    viewer.Selections.Count == 1 &&
                    viewer.Selection?.Source ==
                        TraceSelectionSource.Fragment &&
                    viewer.Selection.Actor?.Name == ev1.Actor.Name &&
                    viewer.Selection.Fragment != null,
                    "source=" + viewer.Selection?.Source +
                    " actor=" + viewer.Selection?.Actor?.Name);
            }

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();
                DemoTrace live1 = (DemoTrace)Field(form, "_trace");
                TraceEventLabel first = live1.Events.First(e =>
                    e.SourceId != 0 && e.Actor != null);
                TraceEventLabel second = live1.Events.First(e =>
                    e.SourceId != 0 && e.SourceId != first.SourceId &&
                    e.Actor != null && e.Actor != first.Actor);
                var viewer = ((TraceViewDocument)Field(form,
                    "_traceDoc")).Viewer;
                viewer.SelectEvent(first, ensureVisible: false);
                viewer.SelectEventAdditive(second);
                long firstId = first.SourceId;
                long secondId = second.SourceId;

                DemoTrace live2 = PsfTraceLoader.Load(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
                    .Trace;
                Call(form, "ApplyTrace", live2, 0, true);
                Application.DoEvents();
                Check("MainForm live refresh keeps multi-selection",
                    viewer.Selections.Count == 2 &&
                    viewer.Selection?.Label != null &&
                    viewer.Selection.Label.SourceId == secondId &&
                    viewer.Selections.Any(s =>
                        s.Label != null && s.Label.SourceId == firstId) &&
                    viewer.Selections.All(s =>
                        s.Actor != null && live2.Actors.Contains(s.Actor)),
                    "count=" + viewer.Selections.Count +
                    " head=" + (viewer.Selection?.Label?.SourceId));
                var selectionPanel = (SelectionDetailsPanel)Field(form,
                    "_selection");
                var tree = (TreeView)Field(selectionPanel, "_tree");
                Check("details show multi roots",
                    selectionPanel.Text ==
                        "Selection Details - 2 objects" &&
                    tree.Nodes.Count == 2 &&
                    tree.Nodes[0].Tag is TraceEventLabel headLabel &&
                    headLabel.SourceId == secondId,
                    "title=" + selectionPanel.Text + " roots=" +
                    tree.Nodes.Count + " head=" +
                    ((tree.Nodes.Count > 0
                        ? tree.Nodes[0].Tag as TraceEventLabel : null)
                        ?.SourceId.ToString() ?? "-"));
            }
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
