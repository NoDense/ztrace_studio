using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ObjectListProbe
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
            PsfLoadResult loaded = PsfTraceLoader.Load(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            DemoTrace trace = loaded.Trace;
            TraceFormat.Configure(trace.Start, trace.End,
                trace.TickSeconds);
            foreach (TraceObject obj in trace.Objects)
            {
                Console.WriteLine("obj " + obj.Type + " | " + obj.Name +
                    " | 0x" + obj.Handle.ToString("X") + " | prio=" +
                    (obj.Priority?.ToString() ?? "-") + " | stack=" +
                    (obj.StackSize?.ToString() ?? "-"));
            }
            Check("object count",
                trace.Objects.Count == trace.ObjectCount &&
                trace.Objects.Count == 16,
                "objects=" + trace.Objects.Count + " header=" +
                trace.ObjectCount);
            int threads = trace.Objects.Count(o => o.Type == "Thread");
            int isrs = trace.Objects.Count(o => o.Type == "ISR");
            Check("actor object types", threads + isrs == 10,
                "threads=" + threads + " isrs=" + isrs);
            int mutexes = trace.Objects.Count(o => o.Type == "Mutex");
            Check("mutex inference", mutexes >= 4,
                "mutexes=" + mutexes);
            Check("object names resolved",
                trace.Objects.Count(o => !string.IsNullOrEmpty(o.Name)) >=
                    10,
                "named=" + trace.Objects.Count(o =>
                    !string.IsNullOrEmpty(o.Name)));

            using (var doc = new ObjectListDocument())
            {
                doc.SetTrace(trace);
                Check("grid rows", doc.RowCount == 16,
                    "rows=" + doc.RowCount);
                var grid = (DataGridView)Field(doc, "_grid");
                Check("grid columns",
                    grid.Columns.Count == 5 &&
                    Convert.ToString(grid.Columns[0].HeaderText) == "Type" &&
                    Convert.ToString(grid.Columns[1].HeaderText) == "Name",
                    "columns=" + string.Join("/", grid.Columns
                        .Cast<DataGridViewColumn>()
                        .Select(c => c.HeaderText).ToArray()));
                DataGridViewRow mainRow = grid.Rows.Cast<DataGridViewRow>()
                    .FirstOrDefault(r => Convert.ToString(
                        r.Cells[1].Value) == "main");
                Check("main row values",
                    mainRow != null &&
                    Convert.ToString(mainRow.Cells[0].Value) == "Thread" &&
                    Convert.ToString(mainRow.Cells[4].Value) == "1024",
                    "row=" + (mainRow == null ? "missing" :
                        string.Join("|", mainRow.Cells.Cast<
                            DataGridViewCell>().Select(c =>
                            Convert.ToString(c.Value)).ToArray())));
                doc.Show();
                Application.DoEvents();
                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/object-list.png";
                using (var bitmap = new Bitmap(doc.Width, doc.Height))
                {
                    doc.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, doc.Width, doc.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("standalone screenshot", File.Exists(png) &&
                    new FileInfo(png).Length > 0, png);
                doc.Close();
            }

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();
                var objectDoc = (ObjectListDocument)Field(form,
                    "_objectListDoc");
                Call(form, "ShowPanel", objectDoc);
                Application.DoEvents();
                var views = form.MainMenuStrip.Items
                    .OfType<ToolStripMenuItem>()
                    .FirstOrDefault(i => i.Text == "Vie&ws");
                bool menuItem = views != null &&
                    views.DropDownItems.OfType<ToolStripMenuItem>()
                        .Any(i => i.Text == "Object List");
                Check("Views menu and float view",
                    menuItem && objectDoc.Visible &&
                    objectDoc.DockPanel != null &&
                    objectDoc.DockState ==
                        WeifenLuo.WinFormsUI.Docking.DockState.Float,
                    "menu=" + menuItem + " dock=" +
                    objectDoc.DockState);
                Check("MainForm rows", objectDoc.RowCount == 16,
                    "rows=" + objectDoc.RowCount);
                objectDoc.Close();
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
