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
using ZTraceStudio.Psf;

internal static class ViewPortOverviewProbe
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

        RunSyntheticPanel();
        RunMainForm();
        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static void RunSyntheticPanel()
    {
        var trace = new DemoTrace
        {
            Start = 0,
            End = 10,
            Name = "ports.psf",
            TickSeconds = 1e-6,
        };
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);
        var ports = new List<ViewPortInfo>
        {
            new ViewPortInfo
            {
                Name = "Trace View +2",
                Start = 1,
                End = 3,
                Color = Color.RoyalBlue,
            },
            new ViewPortInfo
            {
                Name = "Actor Instance Graphs",
                Start = 5,
                End = 9,
                Color = Color.DarkOrange,
            },
        };
        var panel = new ViewPortOverviewPanel();
        var host = new Form { ClientSize = new Size(640, 260) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.SetContent(trace, ports);
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        Check("synthetic ports", panel.Ports.Count == 2 &&
            panel.Ports[0].Name == "Trace View +2" &&
            panel.Ports[1].Start == 5,
            "count=" + panel.Ports.Count);
        string output =
            "D:/CrawlerLab/output/view-port-overview.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("synthetic screenshot", File.Exists(output), output);
        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunMainForm()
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
            PsfLoadResult loaded = PsfTraceLoader.Load(
                "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
            var form = new MainForm();
            form.Show();
            Application.DoEvents();
            Call(form, "ApplyTrace", loaded.Trace, 0, false);
            Application.DoEvents();

            MenuStrip menu = form.MainMenuStrip;
            ToolStripMenuItem views = menu.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Vie&ws");
            ToolStripMenuItem portsItem = views == null ? null :
                views.DropDownItems.OfType<ToolStripMenuItem>()
                    .FirstOrDefault(item =>
                        item.Text == "View Port Overview");
            Check("mainform menu", portsItem != null,
                "menu=" + (portsItem == null
                    ? "missing" : portsItem.Text));
            ViewPortOverviewDocument document =
                (ViewPortOverviewDocument)Field(form, "_viewPortDoc");
            Timer timer = (Timer)Field(document, "_timer");
            Check("timer idle before show", !timer.Enabled,
                "enabled=" + timer.Enabled);
            if (portsItem != null) portsItem.PerformClick();
            Application.DoEvents();
            Check("timer runs while visible", timer.Enabled,
                "enabled=" + timer.Enabled);
            document.RefreshPorts();
            Application.DoEvents();
            Check("mainform document", document.Visible &&
                document.Text == "View Port Overview" &&
                document.DockState == WeifenLuo.WinFormsUI.Docking
                    .DockState.Float,
                "visible=" + document.Visible + " dock=" +
                document.DockState);
            Check("mainform ports", document.Panel.Ports.Count >= 1,
                "ports=" + document.Panel.Ports.Count + " names=" +
                string.Join(",", document.Panel.Ports
                    .Select(p => p.Name).ToArray()));

            // Zoom the Trace View to create a distinct synchronized port.
            var traceDoc = (TraceViewDocument)Field(form, "_traceDoc");
            var viewer = traceDoc.Viewer;
            viewer.SetView(loaded.Trace.Start + 1.0,
                loaded.Trace.Start + 3.0);
            Application.DoEvents();
            document.RefreshPorts();
            Check("mainform distinct ports",
                document.Panel.Ports.Count >= 2 &&
                document.Panel.Ports.Any(p =>
                    p.Name.StartsWith("Trace View")),
                "ports=" + document.Panel.Ports.Count + " names=" +
                string.Join(",", document.Panel.Ports
                    .Select(p => p.Name).ToArray()));

            string output =
                "D:/CrawlerLab/output/view-port-overview-main.png";
            try
            {
                Directory.CreateDirectory(
                    Path.GetDirectoryName(output));
                document.ClientSize = new Size(640, 280);
                Application.DoEvents();
                using (var bitmap = new Bitmap(document.Width,
                    document.Height))
                {
                    document.DrawToBitmap(bitmap,
                        new Rectangle(Point.Empty, document.Size));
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
