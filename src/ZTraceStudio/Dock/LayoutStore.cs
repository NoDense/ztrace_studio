using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Newtonsoft.Json;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// User-level settings stored in %APPDATA%\ZTraceStudio. Besides the window
/// and dock layout, this keeps the per-user Trace View display options and
/// the file workflow lists so a restart reproduces the same workspace.
/// </summary>
public sealed class ZTraceLayoutSettings
{
    public bool RememberLayout { get; set; } = true;
    public bool LockLayout { get; set; }
    public int X { get; set; } = int.MinValue;
    public int Y { get; set; } = int.MinValue;
    public int Width { get; set; }
    public int Height { get; set; }

    // Official field display settings are per trace view; this viewer has a
    // single field, so the same values are restored for every trace.
    public TraceDisplaySize DisplaySize { get; set; } = TraceDisplaySize.Medium;
    public TraceFieldDisplayMode DisplayMode { get; set; } =
        TraceFieldDisplayMode.Gantt;
    public bool ShowEventHotspots { get; set; } = true;
    public bool ShowInstanceLines { get; set; }
    public bool ShowSmallFragmentMarkers { get; set; }
    public bool ShowDynamicLegend { get; set; } = true;
    public bool ShowBookmarks { get; set; } = true;
    public bool ShowEvents { get; set; } = true;
    public bool ShowActorNames { get; set; } = true;
    public bool ShowNavigationBar { get; set; } = true;
    public HideInactiveMode HideInactiveActors { get; set; } =
        HideInactiveMode.Never;
    public bool VerticalView { get; set; } = true;
    public TraceViewMode ViewMode { get; set; } = TraceViewMode.Gantt;

    // Event Log column and navigation choices.
    public bool EventLogShowTimestamps { get; set; } = true;
    public bool EventLogShowActor { get; set; } = true;
    public bool EventLogShowCpu { get; set; } = true;
    public bool EventLogShowStartEnd { get; set; } = true;
    public bool EventLogShowEventTypeMarker { get; set; } = true;
    public bool EventLogShowActorMarker { get; set; } = true;
    public bool EventLogSyncOnClick { get; set; } = true;
    public bool UserEventLogTimestamp { get; set; } = true;
    public bool UserEventLogActor { get; set; }
    public bool UserEventLogTab { get; set; }

    /// <summary>Official Quick Finder "Check to keep open" pin state.</summary>
    public bool FinderPinnedByDefault { get; set; }

    public bool Maximized { get; set; }

    /// <summary>Named layout applied by Reset/startup when available.</summary>
    public string DefaultLayoutName { get; set; }

    /// <summary>Most recently opened traces, newest first.</summary>
    public List<string> RecentTraces { get; set; } = new();

    /// <summary>User-entered Zoom Preset texts (defaults are fixed).</summary>
    public List<string> ZoomPresets { get; set; } = new();

    /// <summary>Custom actor colors by actor name (ARGB).</summary>
    public Dictionary<string, int> ActorColors { get; set; } = new();

    /// <summary>Official actor color style (Spectrum/Classic/Custom).</summary>
    public TraceColorStyle ColorStyle { get; set; } =
        TraceColorStyle.Spectrum;

    /// <summary>Trace View field groups (actor names), empty = one field.</summary>
    public List<TraceFieldConfig> Fields { get; set; } = new();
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
            var settings = JsonConvert.DeserializeObject<ZTraceLayoutSettings>(
                File.ReadAllText(SettingsPath)) ?? new ZTraceLayoutSettings();
            settings.RecentTraces ??= new List<string>();
            settings.ZoomPresets ??= new List<string>();
            settings.ActorColors ??= new Dictionary<string, int>();
            settings.Fields ??= new List<TraceFieldConfig>();
            if (!Enum.IsDefined(typeof(TraceColorStyle),
                    settings.ColorStyle))
            {
                settings.ColorStyle = TraceColorStyle.Spectrum;
            }
            return settings;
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

    /// <summary>"autosave" is the automatic layout's file, not a user layout.</summary>
    public static bool IsReservedName(string name) =>
        string.Equals(Sanitize(name), "autosave",
            StringComparison.OrdinalIgnoreCase);

    private static string PathFor(string name) =>
        Path.Combine(LayoutDir, Sanitize(name) + ".layout.xml");

    public static bool SaveLayout(string name, DockPanel dock)
    {
        if (IsReservedName(name)) return false;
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
        if (IsReservedName(name)) return false;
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

    /// <summary>Official layout ZIP entry name (Tracealyzer uses .layout).</summary>
    public const string LayoutArchiveEntry = "WindowLayout.layout";

    /// <summary>
    /// Saves the current DockPanel as an official-shaped .layout ZIP. The
    /// container matches Tracealyzer's entry name; the XML is our
    /// DockPanelSuite layout, so only archives produced by this viewer are
    /// guaranteed to round-trip.
    /// </summary>
    public static bool SaveLayoutArchive(DockPanel dock, string path)
    {
        if (dock == null || string.IsNullOrWhiteSpace(path)) return false;
        string temp = null;
        string zipTemp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            temp = Path.GetTempFileName();
            dock.SaveAsXml(temp);
            using (ZipArchive archive = ZipFile.Open(zipTemp,
                       ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(temp, LayoutArchiveEntry,
                    CompressionLevel.Optimal);
                ZipArchiveEntry info = archive.CreateEntry(
                    "ZTraceStudio.layout.json");
                using var writer = new StreamWriter(info.Open(),
                    new UTF8Encoding(false));
                writer.Write(JsonConvert.SerializeObject(new
                {
                    format = "ztrace-layout",
                    version = 1,
                    savedUtc = DateTime.UtcNow.ToString("o"),
                }, Formatting.Indented));
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(zipTemp, path);
            return true;
        }
        catch
        {
            try
            {
                if (File.Exists(zipTemp)) File.Delete(zipTemp);
            }
            catch
            {
            }
            return false;
        }
        finally
        {
            try
            {
                if (temp != null && File.Exists(temp)) File.Delete(temp);
            }
            catch
            {
            }
        }
    }

    /// <summary>
    /// Loads a .layout ZIP. Official archives expose their DockPanelSuite
    /// XML as WindowLayout.layout; unknown entries are ignored. Entries
    /// larger than 16 MB are rejected to avoid a decompression bomb.
    /// </summary>
    public static bool LoadLayoutArchive(string path, DockPanel dock,
        DeserializeDockContent resolver)
    {
        if (dock == null || string.IsNullOrWhiteSpace(path) ||
            !File.Exists(path))
        {
            return false;
        }
        string temp = null;
        try
        {
            using ZipArchive archive = ZipFile.OpenRead(path);
            ZipArchiveEntry entry = archive.GetEntry(LayoutArchiveEntry);
            if (entry == null || entry.Length > 16 * 1024 * 1024)
                return false;
            temp = Path.GetTempFileName();
            entry.ExtractToFile(temp, true);
            dock.LoadFromXml(temp, resolver);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            try
            {
                if (temp != null && File.Exists(temp)) File.Delete(temp);
            }
            catch
            {
            }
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
        if (IsReservedName(name)) return false;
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
        if (IsReservedName(oldName) || IsReservedName(newName))
            return false;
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
