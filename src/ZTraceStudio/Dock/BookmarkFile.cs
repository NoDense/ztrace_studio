using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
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
        if (text.TrimStart().StartsWith("<", StringComparison.Ordinal))
        {
            return LoadOfficialXml(text);
        }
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
        if (path.EndsWith(".bmkxml", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            SaveOfficialXml(path, bookmarks);
            return;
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
            Newtonsoft.Json.Formatting.Indented));
        File.Copy(temp, full, true);
        File.Delete(temp);
    }

    /// <summary>
    /// Official Tracealyzer bookmark XML (fmt-abs): absolute Human Readable
    /// timestamps with Name/Comment elements. Other modes need a trace time
    /// base and are rejected with a clear error.
    /// </summary>
    private static List<TraceBookmark> LoadOfficialXml(string text)
    {
        var document = new XmlDocument();
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            };
            using var reader = XmlReader.Create(
                new StringReader(text), settings);
            document.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException(
                "Not a valid bookmark XML file: " + ex.Message, ex);
        }
        XmlElement root = document.DocumentElement;
        if (root == null ||
            !string.Equals(root.Name, "Bookmarks",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Not a Tracealyzer bookmarks file.");
        }
        string mode = root.GetAttribute("mode");
        if (!string.IsNullOrEmpty(mode) &&
            !string.Equals(mode, "fmt-abs",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Unsupported bookmark time mode: " + mode +
                " (only fmt-abs is supported).");
        }

        var result = new List<TraceBookmark>();
        XmlNodeList nodes = root.SelectNodes("Bookmark");
        if (nodes == null) return result;
        foreach (XmlNode node in nodes)
        {
            var element = node as XmlElement;
            if (element == null) continue;
            string timestamp = element.SelectSingleNode("Timestamp")
                ?.InnerText ?? "";
            if (!TraceFormat.TryParseAbsoluteClock(timestamp,
                    out double time))
            {
                throw new InvalidDataException(
                    "Invalid bookmark timestamp: " + timestamp);
            }
            if (double.IsNaN(time) || double.IsInfinity(time))
            {
                throw new InvalidDataException(
                    "Bookmark timestamp is not a finite number.");
            }
            result.Add(new TraceBookmark
            {
                Time = time,
                Name = element.SelectSingleNode("Name")?.InnerText ?? "",
                Comment = element.SelectSingleNode("Comment")?.InnerText
                          ?? "",
            });
        }
        return result.OrderBy(b => b.Time).ToList();
    }

    private static void SaveOfficialXml(string path,
        IEnumerable<TraceBookmark> bookmarks)
    {
        var document = new XmlDocument();
        XmlElement root = document.CreateElement("Bookmarks");
        root.SetAttribute("mode", "fmt-abs");
        document.AppendChild(root);
        foreach (TraceBookmark bookmark in
                 (bookmarks ?? Enumerable.Empty<TraceBookmark>())
                 .Where(b => b != null).OrderBy(b => b.Time))
        {
            XmlElement item = document.CreateElement("Bookmark");
            XmlElement timestamp = document.CreateElement("Timestamp");
            timestamp.InnerText = TraceFormat.AbsoluteClock(bookmark.Time);
            XmlElement name = document.CreateElement("Name");
            name.InnerText = bookmark.Name ?? "";
            XmlElement comment = document.CreateElement("Comment");
            comment.InnerText = bookmark.Comment ?? "";
            item.AppendChild(timestamp);
            item.AppendChild(name);
            item.AppendChild(comment);
            root.AppendChild(item);
        }

        string full = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new UTF8Encoding(false),
        };
        using XmlWriter writer = XmlWriter.Create(full, settings);
        document.Save(writer);
    }
}
