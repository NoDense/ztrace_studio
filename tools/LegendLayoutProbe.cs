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

internal static class LegendLayoutProbe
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

    private static ToolStripMenuItem FindItem(ToolStripItemCollection items,
        string text)
    {
        foreach (ToolStripItem item in items)
        {
            if (item is ToolStripMenuItem menu)
            {
                if (menu.Text == text) return menu;
                ToolStripMenuItem nested = FindItem(menu.DropDownItems, text);
                if (nested != null) return nested;
            }
        }
        return null;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        using (var form = new LegendLayoutForm(true))
        {
            var dynamic = (RadioButton)Field(form, "_dynamic");
            var background = (RadioButton)Field(form, "_background");
            Check("legend dialog initial",
                form.Text == "Select Legend Layout - Dynamic Legend" &&
                dynamic.Checked && !background.Checked &&
                form.DynamicLegend &&
                dynamic.Image != null && background.Image != null,
                "title=" + form.Text + " dynamic=" + dynamic.Checked);
            background.Checked = true;
            Check("legend dialog background",
                !dynamic.Checked && background.Checked &&
                !form.DynamicLegend &&
                form.Text ==
                    "Select Legend Layout - Background Legend",
                "dynamic=" + dynamic.Checked + " background=" +
                background.Checked + " property=" +
                form.DynamicLegend + " title=" + form.Text);
            dynamic.Checked = true;
            Check("legend dialog dynamic restore",
                dynamic.Checked && form.DynamicLegend,
                "title=" + form.Text);

            form.Show();
            Application.DoEvents();
            string output =
                "D:/CrawlerLab/output/legend-layout.png";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, form.Size));
                bitmap.Save(output, ImageFormat.Png);
            }
            Check("legend dialog screenshot", File.Exists(output),
                output);
            form.Close();
        }

        var appData = Path.Combine(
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
            var main = new MainForm();
            main.Show();
            Application.DoEvents();
            ToolStripMenuItem item = FindItem(
                main.MainMenuStrip.Items, "Select Legend Mode...");
            Check("mainform legend menu", item != null,
                "item=" + (item == null ? "missing" : item.Text));
            var traceDoc = (TraceViewDocument)Field(main, "_traceDoc");
            using (var viewerMenu = (ContextMenuStrip)Call(
                       traceDoc.Viewer, "BuildViewContextMenu",
                       new Point(20, 20)))
            {
                ToolStripMenuItem viewMenu = viewerMenu?.Items
                    .OfType<ToolStripMenuItem>().FirstOrDefault(entry =>
                        entry.Text == "View");
                ToolStripMenuItem viewerItem = viewMenu?.DropDownItems
                    .OfType<ToolStripMenuItem>().FirstOrDefault(entry =>
                        entry.Text == "Select Legend Mode...");
                Check("viewer legend menu", viewerItem != null,
                    "item=" + (viewerItem == null
                        ? "missing" : viewerItem.Text));
            }
            main.Close();
            main.Dispose();
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
        }

        Console.WriteLine(_failures == 0
            ? "RESULT failures=0"
            : "RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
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
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }
}
