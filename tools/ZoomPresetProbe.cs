using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Dock;

internal static class ZoomPresetProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance;
    private static int _failures;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio", "settings.json");

    private static string AutosavePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio", "Layouts", "autosave.layout.xml");

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static bool HasItem(ToolStripComboBox combo, string text)
    {
        return combo.Items.Cast<object>().Any(item =>
            string.Equals(Convert.ToString(item), text,
                StringComparison.OrdinalIgnoreCase));
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string backupDir = Path.Combine(Path.GetTempPath(),
            "ztrace-zoom-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backupDir);
        string settingsBackup = null;
        string autosaveBackup = null;
        try
        {
            if (File.Exists(SettingsPath))
            {
                settingsBackup = Path.Combine(backupDir, "settings.json");
                File.Copy(SettingsPath, settingsBackup, true);
            }
            if (File.Exists(AutosavePath))
            {
                autosaveBackup = Path.Combine(backupDir,
                    "autosave.layout.xml");
                File.Copy(AutosavePath, autosaveBackup, true);
            }

            ZTraceLayoutSettings settings = LayoutStore.LoadSettings();
            settings.ZoomPresets = new List<string> { "250 us", "2.5 s" };
            LayoutStore.SaveSettings(settings);

            using (var form = new MainForm())
            {
                var combo = (ToolStripComboBox)typeof(MainForm)
                    .GetField("_windowCombo", Flags).GetValue(form);
                var layout = (ZTraceLayoutSettings)typeof(MainForm)
                    .GetField("_layoutSettings", Flags).GetValue(form);

                Check("startup preset 250 us", HasItem(combo, "250 us"),
                    string.Join(", ", combo.Items.Cast<object>()));
                Check("startup preset 2.5 s", HasItem(combo, "2.5 s"),
                    "items=" + combo.Items.Count);

                combo.Text = "750 us";
                MethodInfo apply = typeof(MainForm).GetMethod(
                    "ApplyWindowPreset", Flags);
                apply.Invoke(form, new object[] { true });
                Check("typed preset added to combo",
                    HasItem(combo, "750 us"),
                    "items=" + string.Join(", ",
                        combo.Items.Cast<object>()));
                Check("typed preset in settings object",
                    layout.ZoomPresets.Any(p => string.Equals(p, "750 us",
                        StringComparison.OrdinalIgnoreCase)),
                    "presets=" + string.Join(",", layout.ZoomPresets));
                Check("typed preset persisted",
                    LayoutStore.LoadSettings().ZoomPresets.Any(p =>
                        string.Equals(p, "750 us",
                            StringComparison.OrdinalIgnoreCase)),
                    "reloaded from settings.json");

                int before = layout.ZoomPresets.Count;
                combo.SelectedIndex = 1;
                Check("built-in preset not duplicated",
                    layout.ZoomPresets.Count == before,
                    "before=" + before + " after=" +
                    layout.ZoomPresets.Count + " text='" +
                    combo.Text + "'");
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
                    File.Copy(settingsBackup, SettingsPath, true);
                }
                else if (File.Exists(SettingsPath))
                {
                    File.Delete(SettingsPath);
                }
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, AutosavePath, true);
                }
                else if (File.Exists(AutosavePath))
                {
                    File.Delete(AutosavePath);
                }
                Directory.Delete(backupDir, true);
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
