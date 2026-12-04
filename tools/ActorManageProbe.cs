using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ActorManageProbe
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

        using (var viewer = new TraceViewerBox())
        {
            viewer.Size = new Size(900, 600);
            viewer.UpdateTrace(trace, preserveView: false);
            var panel = new DockedLegendPanel
            {
                ClientSize = new Size(380, 420),
            };
            panel.SetViewer(viewer);
            panel.SetTrace(trace);
            panel.Show();
            Application.DoEvents();

            int orderEvents = 0;
            int colorEvents = 0;
            panel.ActorOrderChanged += (_, _) => orderEvents++;
            panel.ActorColorChanged += (_, _) => colorEvents++;

            TraceActor first = trace.Actors[0];
            TraceActor second = trace.Actors[1];
            bool moved = panel.MoveActor(first, 1);
            Check("move down changes trace order",
                moved && ReferenceEquals(trace.Actors[1], first) &&
                orderEvents == 1,
                "order=" + string.Join(",", trace.Actors.Take(3)
                    .Select(a => a.Name)));

            var grid = (DataGridView)Field(panel, "_grid");
            Check("grid follows new order",
                grid.Rows.Count > 1 &&
                ReferenceEquals(grid.Rows[1].Tag, first),
                "row1=" + (grid.Rows.Count > 1
                    ? (grid.Rows[1].Tag as TraceActor)?.Name
                    : "-"));

            bool movedBack = panel.MoveActor(first, -1);
            Check("move up restores order",
                movedBack && ReferenceEquals(trace.Actors[0], first) &&
                orderEvents == 2,
                "order=" + string.Join(",", trace.Actors.Take(3)
                    .Select(a => a.Name)));

            Color custom = Color.FromArgb(0x12, 0x34, 0x56);
            panel.SetActorColor(first, custom);
            Check("set actor color",
                first.Color.ToArgb() == custom.ToArgb() &&
                colorEvents == 1,
                "color=0x" + first.Color.ToArgb().ToString("X8"));

            panel.Close();
            panel.Dispose();
        }

        string settingsPath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "settings.json");
        string backup = null;
        if (File.Exists(settingsPath))
        {
            backup = Path.GetTempFileName();
            File.Copy(settingsPath, backup, true);
        }

        try
        {
            using (var form = new MainForm())
            {
                var docked = (DockedLegendPanel)Field(form,
                    "_dockedLegend");
                var formTrace = (DemoTrace)Field(form, "_trace");
                var settings = (ZTraceLayoutSettings)Field(form,
                    "_layoutSettings");
                TraceActor actor = formTrace.Actors[0];
                docked.SetActorColor(actor, Color.Red);
                Check("MainForm stores custom color",
                    settings.ActorColors.TryGetValue(actor.Name,
                        out int stored) &&
                    stored == Color.Red.ToArgb(),
                    "name=" + actor.Name + " argb=0x" +
                    stored.ToString("X8"));
                ZTraceLayoutSettings reloaded = LayoutStore.LoadSettings();
                Check("custom color persisted",
                    reloaded.ActorColors.TryGetValue(actor.Name,
                        out int persisted) &&
                    persisted == Color.Red.ToArgb(),
                    "reloaded_name=" + actor.Name);
            }
        }
        catch (Exception ex)
        {
            Check("MainForm color persistence", false, ex.ToString());
        }
        finally
        {
            try
            {
                if (backup != null)
                {
                    File.Copy(backup, settingsPath, true);
                    File.Delete(backup);
                }
                else if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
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
