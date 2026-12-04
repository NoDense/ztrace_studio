using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class DockedLegendProbe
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
            int visibilityEvents = 0;
            viewer.VisibilityChanged += (_, _) => visibilityEvents++;

            var panel = new DockedLegendPanel
            {
                ClientSize = new Size(380, 420),
            };
            panel.SetViewer(viewer);
            panel.SetTrace(trace);
            panel.Show();
            Application.DoEvents();

            var grid = (DataGridView)Field(panel, "_grid");
            Check("one row per actor", grid.Rows.Count == trace.Actors.Count,
                "rows=" + grid.Rows.Count + " actors=" +
                trace.Actors.Count);
            Check("first actor tagged",
                grid.Rows.Count > 0 &&
                ReferenceEquals(grid.Rows[0].Tag, trace.Actors[0]),
                "tag=" + (grid.Rows.Count > 0
                    ? (grid.Rows[0].Tag as TraceActor)?.Name
                    : "-"));

            TraceActor first = trace.Actors[0];
            Check("name and priority columns",
                grid.Rows[0].Cells[2].Value as string == first.Name &&
                Convert.ToInt32(grid.Rows[0].Cells[3].Value) ==
                first.Priority,
                "name=" + grid.Rows[0].Cells[2].Value +
                " priority=" + grid.Rows[0].Cells[3].Value);
            Check("checkbox reflects visibility",
                (bool)grid.Rows[0].Cells[0].Value == first.Visible,
                "checked=" + grid.Rows[0].Cells[0].Value);

            grid.Rows[0].Cells[0].Value = false;
            Application.DoEvents();
            Check("checkbox hides actor",
                !first.Visible && visibilityEvents == 1,
                "visible=" + first.Visible + " events=" +
                visibilityEvents);

            DataGridViewRow row = grid.Rows[0];
            panel.RefreshActors();
            Check("in-place refresh keeps row",
                ReferenceEquals(grid.Rows[0], row) &&
                grid.Rows.Count == trace.Actors.Count,
                "rows=" + grid.Rows.Count);

            viewer.SetActorVisible(first, true);
            panel.RefreshActors();
            Application.DoEvents();
            Check("viewer restores checkbox",
                first.Visible &&
                (bool)grid.Rows[0].Cells[0].Value,
                "visible=" + first.Visible + " checked=" +
                grid.Rows[0].Cells[0].Value);

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string path = "D:/CrawlerLab/output/docked-legend.png";
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, panel.Width, panel.Height));
                bitmap.Save(path, ImageFormat.Png);
            }
            Check("screenshot written",
                File.Exists(path) && new FileInfo(path).Length > 0,
                path + " bytes=" +
                (File.Exists(path) ? new FileInfo(path).Length : 0));

            panel.SetTrace(null);
            Check("clear removes rows", grid.Rows.Count == 0,
                "rows=" + grid.Rows.Count);
            panel.Close();
            panel.Dispose();
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
