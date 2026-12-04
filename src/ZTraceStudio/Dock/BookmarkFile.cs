using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Standalone bookmark file used by Bookmarks > Export/Import.
/// Official Tracealyzer writes .bmkxml/.bmk XML with its own time-format
/// rules; this JSON wrapper (absolute trace seconds) is a documented
/// simplification, matching the project's other interchange stores.
/// </summary>
public static class BookmarkFile
{
    public const string FormatName = "ZTraceStudio bookmarks";

    private sealed class BookmarkFileData
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = 1;
        public string TimeBase { get; set; } = "trace-seconds";
        public List<TraceBookmark> Bookmarks { get; set; }
    }

    public static List<TraceBookmark> Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Bookmark file path is empty.");
        }
        string text = File.ReadAllText(path);
        BookmarkFileData data;
        try
        {
            data = JsonConvert.DeserializeObject<BookmarkFileData>(text);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(
                "Not a valid bookmark file: " + ex.Message, ex);
        }
        if (data == null || data.Bookmarks == null)
        {
            throw new InvalidDataException(
                "Not a ZTraceStudio bookmark file.");
        }
        if (!string.IsNullOrEmpty(data.Format) &&
            !string.Equals(data.Format, FormatName,
                StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "Unsupported bookmark file format: " + data.Format);
        }
        if (data.Version > 1)
        {
            throw new InvalidDataException(
                "Unsupported bookmark file version: " + data.Version);
        }

        var result = new List<TraceBookmark>();
        foreach (TraceBookmark bookmark in data.Bookmarks)
        {
            if (bookmark == null) continue;
            if (double.IsNaN(bookmark.Time) ||
                double.IsInfinity(bookmark.Time))
            {
                throw new InvalidDataException(
                    "Bookmark timestamp is not a finite number.");
            }
            result.Add(new TraceBookmark
            {
                Time = bookmark.Time,
                Name = bookmark.Name ?? "",
                Comment = bookmark.Comment ?? "",
            });
        }
        return result.OrderBy(b => b.Time).ToList();
    }

    public static void Save(string path,
        IEnumerable<TraceBookmark> bookmarks)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Bookmark file path is empty.");
        }
        var data = new BookmarkFileData
        {
            Bookmarks = (bookmarks ?? Enumerable.Empty<TraceBookmark>())
                .Where(b => b != null)
                .OrderBy(b => b.Time)
                .Select(b => new TraceBookmark
                {
                    Time = b.Time,
                    Name = b.Name ?? "",
                    Comment = b.Comment ?? "",
                })
                .ToList(),
        };
        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        string temp = full + ".tmp";
        File.WriteAllText(temp, JsonConvert.SerializeObject(data,
            Formatting.Indented));
        File.Copy(temp, full, true);
        File.Delete(temp);
    }
}
