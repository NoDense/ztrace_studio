using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;

internal static class WindowMenuProbe
{
    private static int _failures;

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
        string settings = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "settings.json");
        string autosave = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Layouts", "autosave.layout.xml");
        string settingsBackup = File.Exists(settings)
            ? Path.GetTempFileName()
            : null;
        string autosaveBackup = File.Exists(autosave)
            ? Path.GetTempFileName()
            : null;
        if (settingsBackup != null)
            File.Copy(settings, settingsBackup, true);
        if (autosaveBackup != null)
            File.Copy(autosave, autosaveBackup, true);

        MainForm first = null;
        MainForm second = null;
        try
        {
            first = new MainForm();
            first.Show();
            Application.DoEvents();
            second = first.CreateNewWindow();
            second.Show();
            Application.DoEvents();

            var windowMenu = first.MainMenuStrip.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Wi&ndow");
            Check("Window menu exists", windowMenu != null,
                "text=" + (windowMenu?.Text ?? "-"));

            MethodInfo rebuild = typeof(MainForm).GetMethod(
                "RebuildWindowList",
                BindingFlags.NonPublic | BindingFlags.Instance);
            rebuild.Invoke(first, new object[] { windowMenu });

            Check("dynamic window list count",
                windowMenu.DropDownItems.Count == 5,
                "items=" + windowMenu.DropDownItems.Count);
            var dynamicItems = windowMenu.DropDownItems
                .Cast<ToolStripItem>().Skip(3)
                .OfType<ToolStripMenuItem>().ToList();
            Check("both windows listed",
                dynamicItems.Count == 2 &&
                dynamicItems.Any(i => i.Text == first.WindowTitle) &&
                dynamicItems.Any(i => i.Text == second.WindowTitle),
                "titles=" + string.Join(" | ",
                    dynamicItems.Select(i => i.Text)));
            Check("window title contains trace",
                first.WindowTitle.Contains("demo_zephyr.psf"),
                first.WindowTitle);
        }
        finally
        {
            try { second?.Close(); } catch { }
            try { first?.Close(); } catch { }
            try
            {
                if (settingsBackup != null)
                {
                    File.Copy(settingsBackup, settings, true);
                    File.Delete(settingsBackup);
                }
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosave, true);
                    File.Delete(autosaveBackup);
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
