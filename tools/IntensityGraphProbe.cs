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

internal static class IntensityGraphProbe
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
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;

        var events = new IntensityGraphPanel
        {
            Mode = IntensityGraphMode.Events,
        };
        var host = new Form { ClientSize = new Size(940, 460) };
        events.Dock = DockStyle.Fill;
        host.Controls.Add(events);
        host.Show();
        Application.DoEvents();
        events.UpdateTrace(trace, false);
        using (var bitmap = new Bitmap(events.Width, events.Height))
        {
            events.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, events.Size));
        }
        IntensitySeries user = events.Series.First(s =>
            s.Name == "User Events");
        IntensitySeries scheduling = events.Series.First(s =>
            s.Name == "Scheduling Events");
        IntensitySeries notice = events.Series.First(s => s.Name ==
            "Notice Events");
        IntensitySeries service = events.Series.First(s => s.Name ==
            "Service Events");
        IntensitySeries external = events.Series.First(s => s.Name ==
            "External Events");
        IntensitySeries section = events.Series.First(s => s.Name ==
            "Section Events");
        Check("event intensity series", events.Series.Count == 6 &&
            external.Total == 0 && section.Total == 0 &&
            user.Total == 0,
            "series=" + events.Series.Count + " user=" + user.Total +
            " external=" + external.Total);
        Check("event intensity counts", scheduling.Total == 1648 &&
            notice.Total == 1160 && service.Total == 194396 &&
            events.TotalCount == 197204,
            "scheduling=" + scheduling.Total + " notice=" +
            notice.Total + " service=" + service.Total +
            " total=" + events.TotalCount);
        Check("event intensity slices", events.Series.All(s =>
            s.Counts.Length == 50),
            "length=" + events.Series[0].Counts.Length);

        string output =
            "D:/CrawlerLab/output/event-intensity.png";
        SavePanel(events, output);
        Check("event screenshot", File.Exists(output), output);

        events.Slices = 20;
        Check("event resolution", events.Series[0].Counts.Length == 20 &&
            events.TotalCount == 197204,
            "length=" + events.Series[0].Counts.Length +
            " total=" + events.TotalCount);

        var context = new IntensityGraphPanel
        {
            Mode = IntensityGraphMode.ContextSwitches,
        };
        host.Controls.Add(context);
        context.Dock = DockStyle.Fill;
        context.BringToFront();
        Application.DoEvents();
        context.UpdateTrace(trace, false);
        using (var bitmap = new Bitmap(context.Width, context.Height))
        {
            context.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, context.Size));
        }
        Check("context switch intensity", context.TotalCount == 1648 &&
            context.Series.Count >= 5 &&
            context.Series.All(s => s.Total > 0),
            "total=" + context.TotalCount + " series=" +
            context.Series.Count);
        Int32 sum = 0;
        foreach (IntensitySeries series in context.Series)
            sum += (int)series.Total;
        Check("context switch sum", sum == 1648, "sum=" + sum);

        output = "D:/CrawlerLab/output/context-switch-intensity.png";
        SavePanel(context, output);
        Check("context screenshot", File.Exists(output), output);

        host.Close();
        host.Dispose();
        events.Dispose();
        context.Dispose();

        RunMainForm(trace);
        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static void SavePanel(Control panel, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(path, ImageFormat.Png);
        }
    }

    private static void RunMainForm(DemoTrace trace)
    {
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

            MenuStrip menu = form.MainMenuStrip;
            ToolStripMenuItem views = menu.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Vie&ws");
            ToolStripMenuItem eventsItem = views == null ? null :
                views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(item =>
                        item.Text == "Event Intensity");
            ToolStripMenuItem contextItem = views == null ? null :
                views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(item =>
                        item.Text == "Context Switch Intensity");
            Check("mainform menus", eventsItem != null &&
                contextItem != null,
                "events=" + (eventsItem == null ? "missing" : "ok") +
                " context=" + (contextItem == null ? "missing" : "ok"));

            if (eventsItem != null) eventsItem.PerformClick();
            Application.DoEvents();
            IntensityGraphDocument eventsDoc =
                (IntensityGraphDocument)Field(form, "_eventIntensityDoc");
            eventsDoc.Panel.FitToFull();
            Application.DoEvents();
            Check("mainform event doc", eventsDoc.Visible &&
                eventsDoc.Text == "Event Intensity" &&
                eventsDoc.Panel.TotalCount == 197204,
                "visible=" + eventsDoc.Visible + " total=" +
                eventsDoc.Panel.TotalCount);

            var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
            traceDoc.Viewer.SetView(trace.Start + 1.0,
                trace.Start + 3.0);
            Application.DoEvents();
            double zoomedTotal = eventsDoc.Panel.TotalCount;
            ToolStripButton sync =
                (ToolStripButton)Field(eventsDoc, "_sync");
            sync.Checked = false;
            Application.DoEvents();
            Check("intensity sync recomputes", zoomedTotal < 197204 &&
                eventsDoc.Panel.TotalCount == 197204,
                "zoomed=" + zoomedTotal + " full=" +
                eventsDoc.Panel.TotalCount);
            sync.Checked = true;
            Application.DoEvents();

            if (contextItem != null) contextItem.PerformClick();
            Application.DoEvents();
            IntensityGraphDocument contextDoc =
                (IntensityGraphDocument)Field(form,
                    "_contextSwitchDoc");
            contextDoc.Panel.FitToFull();
            Application.DoEvents();
            Check("mainform context doc", contextDoc.Visible &&
                contextDoc.Text == "Context Switch Intensity" &&
                contextDoc.Panel.TotalCount == 1648,
                "visible=" + contextDoc.Visible + " total=" +
                contextDoc.Panel.TotalCount);

            string output =
                "D:/CrawlerLab/output/intensity-main.png";
            try
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(output));
                contextDoc.ClientSize = new Size(1000, 520);
                Application.DoEvents();
                using (var bitmap = new Bitmap(contextDoc.Width,
                    contextDoc.Height))
                {
                    contextDoc.DrawToBitmap(bitmap,
                        new Rectangle(Point.Empty, contextDoc.Size));
                    bitmap.Save(output, ImageFormat.Png);
                }
                Check("mainform screenshot", File.Exists(output),
                    output);
            }
            catch (Exception exception)
            {
                Check("mainform screenshot", false, exception.Message);
            }

            form.Close();
            form.Dispose();
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
        }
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
        }
        catch (Exception)
        {
        }
    }
}
