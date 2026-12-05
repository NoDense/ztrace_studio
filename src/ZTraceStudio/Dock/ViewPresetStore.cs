using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>One saved Trace View time window and view state.</summary>
public sealed class ViewPreset
{
    public string Name { get; set; } = "";
    public double Start { get; set; }
    public double End { get; set; }
    public bool? Vertical { get; set; }
    public TraceViewMode? Mode { get; set; }
    public TimeFormatMode? TimeFormat { get; set; }
    public TimestampOffsetMode? TimeOffset { get; set; }

    public override string ToString() => Name;
}

/// <summary>
/// View preset persistence under %APPDATA%\ZTraceStudio. Official
/// Tracealyzer keeps view presets in its session/layout data; this plain JSON
/// list is a documented simplification. Presets use absolute trace seconds
/// and are clamped when applied to a different trace.
/// </summary>
public static class ViewPresetStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio", "view-presets.json");

    public static string StorePath => FilePath;

    public static List<ViewPreset> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new List<ViewPreset>();
            var presets = JsonConvert.DeserializeObject<List<ViewPreset>>(
                File.ReadAllText(FilePath));
            return presets ?? new List<ViewPreset>();
        }
        catch
        {
            return new List<ViewPreset>();
        }
    }

    public static void Save(IEnumerable<ViewPreset> presets)
    {
        if (presets == null) return;
        try
        {
            string directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(
                new List<ViewPreset>(presets), Formatting.Indented));
            File.Copy(temp, FilePath, true);
            File.Delete(temp);
        }
        catch
        {
            // Presets are best-effort, like the layout settings.
        }
    }
}
