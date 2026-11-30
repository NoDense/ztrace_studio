using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Tracealyzer keeps bookmarks in an internal directory per trace.
/// We use one JSON file keyed by the trace path (documented simplification).
/// </summary>
public static class BookmarkStore
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio");
    private static readonly string PathFile =
        Path.Combine(Root, "bookmarks.json");

    public static List<TraceBookmark> Load(string traceKey)
    {
        if (string.IsNullOrEmpty(traceKey)) return new List<TraceBookmark>();
        try
        {
            if (!File.Exists(PathFile)) return new List<TraceBookmark>();
            var all = JsonConvert.DeserializeObject<
                Dictionary<string, List<TraceBookmark>>>(
                File.ReadAllText(PathFile));
            if (all == null || !all.TryGetValue(traceKey, out var list) ||
                list == null)
            {
                return new List<TraceBookmark>();
            }
            return list.Where(b => b != null)
                .OrderBy(b => b.Time)
                .ToList();
        }
        catch
        {
            return new List<TraceBookmark>();
        }
    }

    public static void Save(string traceKey,
        IEnumerable<TraceBookmark> bookmarks)
    {
        if (string.IsNullOrEmpty(traceKey)) return;
        try
        {
            Directory.CreateDirectory(Root);
            Dictionary<string, List<TraceBookmark>> all = null;
            if (File.Exists(PathFile))
            {
                try
                {
                    all = JsonConvert.DeserializeObject<
                        Dictionary<string, List<TraceBookmark>>>(
                        File.ReadAllText(PathFile));
                }
                catch
                {
                    all = null;
                }
            }
            all ??= new Dictionary<string, List<TraceBookmark>>();
            all[traceKey] = (bookmarks ?? Enumerable.Empty<TraceBookmark>())
                .Where(b => b != null)
                .OrderBy(b => b.Time)
                .ToList();
            string temp = PathFile + ".tmp";
            File.WriteAllText(temp,
                JsonConvert.SerializeObject(all, Formatting.Indented));
            File.Copy(temp, PathFile, true);
            File.Delete(temp);
        }
        catch
        {
            // Bookmarks are best-effort; never fail the UI on IO.
        }
    }
}
