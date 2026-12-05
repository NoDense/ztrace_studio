using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio;
using ZTraceStudio.Dock;

internal static class LayoutArchiveProbe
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
        string zip = Path.Combine(Path.GetTempPath(),
            "ztrace_layout_probe.layout");
        try
        {
            var form = new MainForm();
            form.Show();
            Application.DoEvents();
            var dock = (DockPanel)Field(form, "_dock");
            var stack = (DockContent)Field(form, "_stackDoc");
            stack.Show(dock, DockState.Float);
            Application.DoEvents();

            ToolStripMenuItem layoutMenu = form.MainMenuStrip.Items
                .OfType<ToolStripMenuItem>()
                .First(item => item.Text == "&Layout");
            bool exportItem = layoutMenu.DropDownItems
                .OfType<ToolStripMenuItem>().Any(item =>
                    item.Text == "Export Layout...");
            bool importItem = layoutMenu.DropDownItems
                .OfType<ToolStripMenuItem>().Any(item =>
                    item.Text == "Import Layout...");
            Check("layout menu entries", exportItem && importItem,
                "export=" + exportItem + " import=" + importItem);

            bool saved = LayoutStore.SaveLayoutArchive(dock, zip);
            Check("save layout archive", saved && File.Exists(zip),
                "saved=" + saved + " bytes=" +
                (File.Exists(zip) ? new FileInfo(zip).Length : 0));
            using (ZipArchive archive = ZipFile.OpenRead(zip))
            {
                ZipArchiveEntry entry = archive.GetEntry(
                    LayoutStore.LayoutArchiveEntry);
                ZipArchiveEntry info = archive.GetEntry(
                    "ZTraceStudio.layout.json");
                Check("official archive entries", entry != null &&
                    entry.Length > 0 && info != null,
                    "layout=" + entry?.Length + " info=" +
                    info?.Length);
            }

            Call(form, "ApplyDefaultLayout");
            Application.DoEvents();
            bool hiddenBefore = !stack.Visible;
            MethodInfo resolveMethod = typeof(MainForm).GetMethod(
                "ResolveContent", Flags);
            var resolver = (DeserializeDockContent)Delegate.CreateDelegate(
                typeof(DeserializeDockContent), form, resolveMethod);
            var loader = new Func<DockPanel, bool>(d =>
                LayoutStore.LoadLayoutArchive(zip, d, resolver));
            bool loaded = (bool)Call(form, "LoadDockLayout", loader);
            Application.DoEvents();
            Check("load layout archive", hiddenBefore && loaded &&
                stack.Visible,
                "hiddenBefore=" + hiddenBefore + " loaded=" + loaded +
                " visible=" + stack.Visible);

            string bad = zip + ".bad";
            File.WriteAllText(bad, "not a zip");
            Check("invalid archive rejected",
                !LayoutStore.LoadLayoutArchive(bad, dock, resolver),
                "bad=" + bad);
            File.Delete(bad);
            form.Close();
            form.Dispose();
        }
        finally
        {
            try { if (File.Exists(zip)) File.Delete(zip); } catch { }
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
