using System;
using System.Collections.Generic;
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

internal static class SelectActorsProbe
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
            var actors = new List<TraceActor>
            {
                new TraceActor { Name = "idle", Priority = 0 },
                new TraceActor { Name = "worker", Priority = 3 },
                new TraceActor { Name = "ISR", Priority = 5,
                    IsIsr = true },
            };
            actors[1].Visible = false;
            using (var dialog = new SelectActorsForm(actors))
            {
                var list = (CheckedListBox)Field(dialog, "_actors");
                Check("dialog title and order",
                    dialog.Text == "Select Actors" && list.Items.Count == 3 &&
                    Convert.ToString(list.Items[0]) == "ISR" &&
                    Convert.ToString(list.Items[2]) == "idle",
                    "title=" + dialog.Text + " items=" +
                    string.Join("/", list.Items.Cast<object>()
                        .Select(Convert.ToString).ToArray()));
                Check("initial checks follow visibility",
                    list.GetItemChecked(0) && !list.GetItemChecked(1) &&
                    list.GetItemChecked(2),
                    "checked=" + string.Join("/",
                        Enumerable.Range(0, list.Items.Count)
                            .Select(i => list.GetItemChecked(i)
                                ? "1" : "0").ToArray()));
                Check("selected actors",
                    dialog.SelectedActors.Select(a => a.Name)
                        .SequenceEqual(new[] { "ISR", "idle" }),
                    string.Join("/", dialog.SelectedActors
                        .Select(a => a.Name).ToArray()));

                dialog.SetAll(false);
                Check("select none", dialog.SelectedActors.Count == 0,
                    "count=" + dialog.SelectedActors.Count);
                list.SetItemChecked(1, true);
                Check("check worker",
                    dialog.SelectedActors.Count == 1 &&
                    dialog.SelectedActors[0].Name == "worker",
                    "count=" + dialog.SelectedActors.Count);
                dialog.SetAll(true);
                Check("select all", dialog.SelectedActors.Count == 3,
                    "count=" + dialog.SelectedActors.Count);

                dialog.Show();
                Application.DoEvents();
                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/select-actors.png";
                using (var bitmap = new Bitmap(dialog.Width,
                           dialog.Height))
                {
                    dialog.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, dialog.Width,
                            dialog.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("screenshot written", File.Exists(png) &&
                    new FileInfo(png).Length > 0, png);
                dialog.Close();
            }

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                form.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();
                var button = (ToolStripDropDownButton)Field(form,
                    "_actorsButton");
                Call(form, "RebuildActorMenu");
                bool menuItem = button.DropDownItems
                    .OfType<ToolStripMenuItem>()
                    .Any(i => i.Text == "Select Actors");
                Check("Actors menu item", menuItem,
                    "items=" + string.Join("/", button.DropDownItems
                        .Cast<ToolStripItem>().Select(i => i.Text)
                        .ToArray()));

                DemoTrace trace = (DemoTrace)Field(form, "_trace");
                TraceActor first = trace.Actors[0];
                TraceActor second = trace.Actors[1];
                Call(form, "ApplyActorSelection",
                    new List<TraceActor> { first, second });
                Application.DoEvents();
                var status = (ToolStripStatusLabel)Field(form, "_status");
                Check("applies selection",
                    trace.Actors.Count(a => a.Visible) == 2 &&
                    first.Visible && second.Visible &&
                    trace.Actors.All(a => first == a || second == a ||
                        !a.Visible),
                    "visible=" + string.Join("/", trace.Actors
                        .Where(a => a.Visible)
                        .Select(a => a.Name).ToArray()));
                Check("menu count and status",
                    button.Text == "Actors (8 hidden)" &&
                    status.Text == "2 actor(s) selected",
                    "text=" + button.Text + " status=" + status.Text);
                var legend = (DockedLegendPanel)Field(form,
                    "_dockedLegend");
                Check("docked legend follows selection",
                    CountChecked(legend) == 2,
                    "checked=" + CountChecked(legend));

                Call(form, "ApplyActorSelection", trace.Actors);
                Check("select all restored",
                    trace.Actors.All(a => a.Visible) &&
                    button.Text == "Actors",
                    "text=" + button.Text);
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

    private static int CountChecked(DockedLegendPanel legend)
    {
        var grid = (DataGridView)Field(legend, "_grid");
        int count = 0;
        if (grid == null) return -1;
        foreach (DataGridViewRow row in grid.Rows)
        {
            if (row.Cells[0].Value is bool value && value) count++;
        }
        return count;
    }
}
