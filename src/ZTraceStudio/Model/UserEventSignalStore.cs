using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Xml;

namespace ZTraceStudio.Model;

/// <summary>
/// Persists the advanced signal setup in the official-like
/// &lt;UserEventSignals&gt; XML shape (defaultSignals.xml). The internal
/// build stores it under %APPDATA%\ZTraceStudio\Signals.
/// </summary>
public sealed class UserEventSignalStore
{
    public const string FileName = "signals.xml";

    private readonly List<UserEventSignal> _signals = new();

    public event EventHandler Changed;

    public string FilePath { get; }

    public IReadOnlyList<UserEventSignal> Signals => _signals;

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ZTraceStudio", "Signals");

    public static string DefaultPath =>
        Path.Combine(DefaultDirectory, FileName);

    public UserEventSignalStore(string path = null)
    {
        FilePath = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        bool existed = File.Exists(FilePath);
        if (!LoadFrom(FilePath))
        {
            _signals.AddRange(CreateDefaultSignals());
            // Do not overwrite a readable-but-invalid user setup; only a
            // missing file is seeded with the internal defaults.
            if (!existed) Save();
        }
    }

    public void Add(UserEventSignal signal)
    {
        if (signal == null) return;
        _signals.Add(signal);
    }

    public void Remove(UserEventSignal signal)
    {
        _signals.Remove(signal);
    }

    public void ReplaceAll(IEnumerable<UserEventSignal> signals)
    {
        _signals.Clear();
        if (signals != null) _signals.AddRange(signals);
    }

    public void NotifyChanged()
    {
        Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Save()
    {
        try
        {
            SaveTo(FilePath, _signals);
        }
        catch (Exception)
        {
            // Settings persistence is best effort; the in-memory setup
            // remains usable when the profile directory is read-only.
        }
    }

    private bool LoadFrom(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;
            List<UserEventSignal> loaded = LoadFile(path);
            _signals.Clear();
            _signals.AddRange(loaded);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static List<UserEventSignal> LoadFile(string path)
    {
        var result = new List<UserEventSignal>();
        var document = new XmlDocument();
        document.Load(path);
        XmlNode root = document.SelectSingleNode("/UserEventSignals");
        if (root == null)
            throw new InvalidDataException(
                "Not a UserEventSignals file.");
        XmlNodeList nodes = root.SelectNodes("Signal");
        if (nodes == null) return result;
        foreach (XmlNode node in nodes)
        {
            if (node is not XmlElement element) continue;
            var signal = new UserEventSignal
            {
                Name = ChildText(element, "Name"),
                Pattern = ChildText(element, "Regex"),
                ExampleData = ChildText(element, "ExampleData"),
                ResultIndex = ParseInt(ChildText(element, "ResultIndex"), 1),
                ParseAs = ParseMatchTypeSafe(
                    ChildText(element, "ParseAs")),
            };
            string color = ChildText(element, "Color");
            if (int.TryParse(color, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int argb))
            {
                signal.Color = Color.FromArgb(argb);
            }
            result.Add(signal);
        }
        return result;
    }

    public static void SaveFile(string path, IEnumerable<UserEventSignal> signals)
    {
        string directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var settings = new XmlWriterSettings
        {
            Indent = true,
            Encoding = new System.Text.UTF8Encoding(false),
        };
        using XmlWriter writer = XmlWriter.Create(path, settings);
        writer.WriteStartDocument();
        writer.WriteStartElement("UserEventSignals");
        foreach (UserEventSignal signal in signals ?? Array.Empty<UserEventSignal>())
        {
            if (signal == null) continue;
            writer.WriteStartElement("Signal");
            writer.WriteElementString("Name", signal.Name ?? "");
            writer.WriteElementString("Color",
                signal.Color.ToArgb().ToString(CultureInfo.InvariantCulture));
            writer.WriteElementString("Regex", signal.Pattern ?? "");
            writer.WriteElementString("ResultIndex",
                signal.ResultIndex.ToString(CultureInfo.InvariantCulture));
            writer.WriteElementString("ParseAs",
                ((int)signal.ParseAs).ToString(CultureInfo.InvariantCulture));
            writer.WriteElementString("ExampleData",
                signal.ExampleData ?? "");
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
        writer.WriteEndDocument();
    }

    private void SaveTo(string path, IEnumerable<UserEventSignal> signals)
    {
        SaveFile(path, signals);
    }

    internal static List<UserEventSignal> CreateDefaultSignals() => new()
    {
        new UserEventSignal
        {
            Name = "Counter",
            Pattern = @"counter:\s*(-?[0-9]+)",
            ExampleData = "[thread_a_entry_point] counter: 157",
            ResultIndex = 1,
            ParseAs = UserEventSignalMatchType.DecimalInteger,
            Color = Color.FromArgb(0x2E, 0x7D, 0x32),
        },
        new UserEventSignal
        {
            Name = "Value",
            Pattern = @"\bValue:\s*(-?[0-9]+)",
            ExampleData = "[SinWave] Value: 9",
            ResultIndex = 1,
            ParseAs = UserEventSignalMatchType.DecimalInteger,
            Color = Color.FromArgb(0x15, 0x65, 0xC0),
        },
    };

    private static string ChildText(XmlElement element, string name)
    {
        XmlNode node = element.SelectSingleNode(name);
        return node?.InnerText ?? "";
    }

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;

    private static UserEventSignalMatchType ParseMatchTypeSafe(
        string text)
    {
        try
        {
            return UserEventSignal.ParseMatchType(text);
        }
        catch (ArgumentException)
        {
            // One unknown ParseAs value must not discard the whole setup.
            return UserEventSignalMatchType.DecimalInteger;
        }
    }
}

/// <summary>A reusable signal pattern shown in the Signal Templates grid.</summary>
public sealed class UserEventSignalTemplate
{
    public string Name = "";
    public string Description = "";
    public string Pattern = "";
    public string ExampleData = "";
    public int ResultIndex = 1;
    public UserEventSignalMatchType ParseAs =
        UserEventSignalMatchType.DecimalInteger;

    public UserEventSignalTemplate Clone() => new()
    {
        Name = Name,
        Description = Description,
        Pattern = Pattern,
        ExampleData = ExampleData,
        ResultIndex = ResultIndex,
        ParseAs = ParseAs,
    };
}

/// <summary>
/// Official-like signalTemplates.xml store. Defaults are generic capture
/// patterns (first/last/labeled number) used when the file is missing.
/// </summary>
public static class UserEventSignalTemplateStore
{
    public static string DefaultPath => Path.Combine(
        UserEventSignalStore.DefaultDirectory, "signal-templates.xml");

    public static List<UserEventSignalTemplate> Load(string path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (!File.Exists(path))
            {
                var defaults = CreateDefaults();
                Save(path, defaults);
                return defaults;
            }
            var result = new List<UserEventSignalTemplate>();
            var document = new XmlDocument();
            document.Load(path);
            XmlNode root = document.SelectSingleNode("/SignalTemplates");
            if (root == null) return CreateDefaults();
            XmlNodeList nodes = root.SelectNodes("Template");
            if (nodes == null) return result;
            foreach (XmlNode node in nodes)
            {
                if (node is not XmlElement element) continue;
                result.Add(new UserEventSignalTemplate
                {
                    Name = ChildText(element, "Name"),
                    Description = ChildText(element, "Description"),
                    Pattern = ChildText(element, "Regex"),
                    ResultIndex = ParseInt(ChildText(element, "ResultIndex"), 1),
                    ParseAs = UserEventSignal.ParseMatchType(
                        ChildText(element, "ParseAs")),
                    ExampleData = ChildText(element, "ExampleData"),
                });
            }
            return result;
        }
        catch (Exception)
        {
            return CreateDefaults();
        }
    }

    public static void Save(string path,
        IEnumerable<UserEventSignalTemplate> templates)
    {
        try
        {
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var settings = new XmlWriterSettings
            {
                Indent = true,
                Encoding = new System.Text.UTF8Encoding(false),
            };
            using XmlWriter writer = XmlWriter.Create(path, settings);
            writer.WriteStartDocument();
            writer.WriteStartElement("SignalTemplates");
            foreach (UserEventSignalTemplate template in
                templates ?? Array.Empty<UserEventSignalTemplate>())
            {
                if (template == null) continue;
                writer.WriteStartElement("Template");
                writer.WriteElementString("Name", template.Name ?? "");
                writer.WriteElementString("Description",
                    template.Description ?? "");
                writer.WriteElementString("Regex", template.Pattern ?? "");
                writer.WriteElementString("ResultIndex",
                    template.ResultIndex.ToString(
                        CultureInfo.InvariantCulture));
                writer.WriteElementString("ParseAs",
                    template.ParseAs.ToString());
                writer.WriteElementString("ExampleData",
                    template.ExampleData ?? "");
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
            writer.WriteEndDocument();
        }
        catch (Exception)
        {
            // Template persistence is best effort.
        }
    }

    public static List<UserEventSignalTemplate> CreateDefaults() => new()
    {
        new UserEventSignalTemplate
        {
            Name = "First value after channel ID",
            Description = "Matches the first number following the " +
                          "initial \"[channel]\" part.",
            Pattern = @"^\[.*?\].*?(-?[0-9]+)",
            ExampleData = "[V1] 234 volts",
            ResultIndex = 1,
            ParseAs = UserEventSignalMatchType.DecimalInteger,
        },
        new UserEventSignalTemplate
        {
            Name = "Last value",
            Description = "Matches a decimal integer in the end of the " +
                          "string.",
            Pattern = @"(-?[0-9]+)\s*$",
            ExampleData = "[0001] MyVal: -42",
            ResultIndex = 1,
            ParseAs = UserEventSignalMatchType.DecimalInteger,
        },
        new UserEventSignalTemplate
        {
            Name = "Labeled value",
            Description = "Matches the first decimal integer following " +
                          "the label \"MyVal:\".",
            Pattern = @"MyVal:\s*(-?[0-9]+)",
            ExampleData = "[0001] MyVal: 39 MyVal2: 82",
            ResultIndex = 1,
            ParseAs = UserEventSignalMatchType.DecimalInteger,
        },
    };

    private static string ChildText(XmlElement element, string name)
    {
        XmlNode node = element.SelectSingleNode(name);
        return node?.InnerText ?? "";
    }

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;
}
