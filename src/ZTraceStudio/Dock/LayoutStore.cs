using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Newtonsoft.Json;
using WeifenLuo.WinFormsUI.Docking;

namespace ZTraceStudio.Dock;

/// <summary>User-level settings stored in %APPDATA%\ZTraceStudio.</summary>
public sealed class ZTraceLayoutSettings
{
    public bool RememberLayout { get; set; } = true;
    public bool LockLayout { get; set; }
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>
/// DockPanelSuite layout persistence. Official Tracealyzer stores a .layout
/// ZIP per named layout; we store plain SaveAsXml files under
/// %APPDATA%\ZTraceStudio\Layouts (documented simplification).
/// </summary>
public static class LayoutStore
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio");
    private static readonly string LayoutDir =
        Path.Combine(Root, "Layouts");
    private static readonly string SettingsPath =
        Path.Combine(Root, "settings.json");

    public static string AutosavePath =>
        Path.Combine(LayoutDir, "autosave.layout.xml");

    public static ZTraceLayoutSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new ZTraceLayoutSettings();
            return JsonConvert.DeserializeObject<ZTraceLayoutSettings>(
                File.ReadAllText(SettingsPath)) ?? new ZTraceLayoutSettings();
        }
        catch
        {
            return new ZTraceLayoutSettings();
        }
    }

    public static void SaveSettings(ZTraceLayoutSettings settings)
    {
        if (settings == null) return;
        try
        {
            Directory.CreateDirectory(Root);
            string temp = SettingsPath + ".tmp";
            File.WriteAllText(temp,
                JsonConvert.SerializeObject(settings,
                    Formatting.Indented));
            File.Copy(temp, SettingsPath, true);
            File.Delete(temp);
        }
        catch
        {
            // Settings are best-effort; never fail shutdown on IO.
        }
    }

    public static List<string> ListLayouts()
    {
        try
        {
            if (!Directory.Exists(LayoutDir)) return new List<string>();
            return Directory.GetFiles(LayoutDir, "*.layout.xml")
                .Select(Path.GetFileNameWithoutExtension)
                .Select(name => name.EndsWith(".layout",
                        StringComparison.OrdinalIgnoreCase)
                    ? name.Substring(0, name.Length - 7)
                    : name)
                .Where(name => !string.Equals(name, "autosave",
                    StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    public static string Sanitize(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "layout";
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }
        name = name.Trim();
        return name.Length == 0 ? "layout" : name;
    }

    private static string PathFor(string name) =>
        Path.Combine(LayoutDir, Sanitize(name) + ".layout.xml");

    public static bool SaveLayout(string name, DockPanel dock)
    {
        try
        {
            Directory.CreateDirectory(LayoutDir);
            dock.SaveAsXml(PathFor(name));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool LoadLayout(string name, DockPanel dock,
        DeserializeDockContent resolver)
    {
        try
        {
            string path = PathFor(name);
            if (!File.Exists(path)) return false;
            dock.LoadFromXml(path, resolver);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool SaveAutosave(DockPanel dock)
    {
        try
        {
            Directory.CreateDirectory(LayoutDir);
            dock.SaveAsXml(AutosavePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool LoadAutosave(DockPanel dock,
        DeserializeDockContent resolver)
    {
        try
        {
            if (!File.Exists(AutosavePath)) return false;
            dock.LoadFromXml(AutosavePath, resolver);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool DeleteLayout(string name)
    {
        try
        {
            File.Delete(PathFor(name));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool RenameLayout(string oldName, string newName)
    {
        try
        {
            File.Move(PathFor(oldName), PathFor(newName));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
