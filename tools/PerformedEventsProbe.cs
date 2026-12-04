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

internal static class PerformedEventsProbe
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
                trace.TickSeconds, trace.RecordStamps);
            TraceActor actor = trace.Actors.First(a =>
                a.Name == "Philosopher 0");

            using (var doc = new PerformedEventsDocument())
            {
                doc.ClientSize = new Size(600, 500);
                doc.SetTrace(trace);
                doc.SetActor(actor);
                doc.Show();
                Application.DoEvents();
                Check("loads actor events",
                    doc.TotalEventCount > 0 &&
                    doc.TotalEventCount == doc.EventCount &&
                    doc.Actor == actor,
                    "total=" + doc.TotalEventCount + " visible=" +
                    doc.EventCount);
                var list = (ListView)Field(doc, "_list");
                Check("list columns and rows",
                    list.Columns.Count == 2 &&
                    list.Columns[0].Text == "Timestamp" &&
                    list.Columns[1].Text == "Event" &&
                    list.Items.Count == doc.EventCount &&
                    list.Items[0].SubItems[0].Text.Contains(":"),
                    "columns=" + list.Columns.Count + " rows=" +
                    list.Items.Count);
                var countLabel = (Label)Field(doc, "_countLabel");
                Check("count label",
                    countLabel.Text == "Showing " +
                        doc.EventCount + " event(s)",
                    countLabel.Text);

                TraceLogEntry activated = null;
                doc.EventActivated += (_, entry) => activated = entry;
                doc.MoveSelection(1);
                Check("Next selects and activates",
                    doc.SelectedEntry != null &&
                    ReferenceEquals(activated, doc.SelectedEntry) &&
                    list.SelectedIndices.Count == 1 &&
                    list.SelectedIndices[0] == 1,
                    "index=" + (list.SelectedIndices.Count > 0
                        ? list.SelectedIndices[0] : -1));
                int nextPage = doc.EventCount;
                doc.MoveSelection(-1);
                Check("Previous returns",
                    list.SelectedIndices.Count == 1 &&
                    list.SelectedIndices[0] == 0,
                    "index=" + (list.SelectedIndices.Count > 0
                        ? list.SelectedIndices[0] : -1) +
                    " firstCount=" + nextPage);

                var filter = (TextBox)Field(doc, "_filter");
                filter.Text = "mutex";
                int filtered = doc.EventCount;
                Check("text filter", filtered > 0 &&
                    filtered < doc.TotalEventCount,
                    "filtered=" + filtered + " total=" +
                    doc.TotalEventCount);
                filter.Text = "";

                TraceFormat.Mode = TimeFormatMode.Ticks;
                doc.RefreshTimeFormat();
                string ticks = list.Items[0].SubItems[0].Text;
                TraceFormat.Mode = TimeFormatMode.HumanReadable;
                doc.RefreshTimeFormat();
                Check("time format refresh",
                    ticks.All(char.IsDigit) &&
                    list.Items[0].SubItems[0].Text.Contains(":"),
                    "ticks=" + ticks + " human=" +
                    list.Items[0].SubItems[0].Text);

                doc.Show();
                Application.DoEvents();
                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/performed-events.png";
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
                var performed = (PerformedEventsDocument)Field(form,
                    "_performedEvents");
                Call(form, "ShowPanel", performed);
                Application.DoEvents();
                var views = form.MainMenuStrip.Items
                    .OfType<ToolStripMenuItem>()
                    .FirstOrDefault(i => i.Text == "Vie&ws");
                bool menuItem = views != null &&
                    views.DropDownItems.OfType<ToolStripMenuItem>()
                        .Any(i => i.Text == "Performed Events");
                var viewer = ((TraceViewDocument)Field(form,
                    "_traceDoc")).Viewer;
                DemoTrace live = (DemoTrace)Field(form, "_trace");
                TraceActor liveActor = live.Actors.First(a =>
                    a.Name == "Philosopher 0");
                viewer.SelectActorAt(liveActor, live.Start + 2.0);
                Application.DoEvents();
                Check("Views menu and dock",
                    menuItem && performed.Visible &&
                    performed.DockPanel != null,
                    "menu=" + menuItem + " visible=" +
                    performed.Visible + " dock=" +
                    performed.DockState);
                Check("follows Trace View selection",
                    performed.Actor != null &&
                    performed.Actor.Name == "Philosopher 0" &&
                    performed.EventCount > 0,
                    "actor=" + (performed.Actor?.Name ?? "null") +
                    " events=" + performed.EventCount);
                performed.Close();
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
