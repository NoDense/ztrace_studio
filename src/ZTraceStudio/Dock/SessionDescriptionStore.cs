using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Session descriptions keyed by the trace's full path (or name for live
/// sessions). Official Tracealyzer stores this in its session data; the
/// standalone JSON map is a documented simplification.
/// </summary>
public static class SessionDescriptionStore
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio");
    private static readonly string FilePath =
        Path.Combine(Root, "session-descriptions.json");

    public static string KeyFor(DemoTrace trace)
    {
        if (trace == null) return "";
        return string.IsNullOrEmpty(trace.SourcePath)
            ? trace.Name ?? ""
            : trace.SourcePath;
    }

    public static string Load(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        try
        {
            if (!File.Exists(FilePath)) return "";
            var all = JsonConvert.DeserializeObject<
                Dictionary<string, string>>(
                File.ReadAllText(FilePath));
            return all != null && all.TryGetValue(key, out string text)
                ? text ?? ""
                : "";
        }
        catch
        {
            return "";
        }
    }

    public static void Save(string key, string text)
    {
        if (string.IsNullOrEmpty(key)) return;
        try
        {
            Directory.CreateDirectory(Root);
            Dictionary<string, string> all = null;
            if (File.Exists(FilePath))
            {
                try
                {
                    all = JsonConvert.DeserializeObject<
                        Dictionary<string, string>>(
                        File.ReadAllText(FilePath));
                }
                catch
                {
                    all = null;
                }
            }
            all ??= new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(text)) all.Remove(key);
            else all[key] = text;

            string temp = FilePath + ".tmp";
            File.WriteAllText(temp,
                JsonConvert.SerializeObject(all, Formatting.Indented));
            File.Copy(temp, FilePath, true);
            File.Delete(temp);
        }
        catch
        {
            // Descriptions are best-effort, like bookmarks.
        }
    }
}
