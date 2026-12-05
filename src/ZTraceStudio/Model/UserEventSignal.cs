using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZTraceStudio.Model;

public enum UserEventSignalMatchType
{
    DecimalInteger = 0,
    HexInteger = 1,
    Double = 2,
}

/// <summary>
/// Official 4.12 advanced User Event Signal: a regular expression applied
/// to every user event string. The selected capture group is parsed as a
/// decimal/hex integer or a double and plotted as one curve.
/// </summary>
public sealed class UserEventSignal
{
    public string Name = "";
    public string Pattern = "";
    public string ExampleData = "";
    public int ResultIndex = 1;
    public UserEventSignalMatchType ParseAs =
        UserEventSignalMatchType.DecimalInteger;
    public Color Color = Color.FromArgb(0x2E, 0x7D, 0x32);

    public string ParseAsName => ParseAs.ToString();

    public UserEventSignal Clone() => new()
    {
        Name = Name,
        Pattern = Pattern,
        ExampleData = ExampleData,
        ResultIndex = ResultIndex,
        ParseAs = ParseAs,
        Color = Color,
    };

    public static UserEventSignalMatchType ParseMatchType(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return UserEventSignalMatchType.DecimalInteger;
        string value = text.Trim();
        if (int.TryParse(value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int number))
        {
            switch (number)
            {
                case 0: return UserEventSignalMatchType.DecimalInteger;
                case 1: return UserEventSignalMatchType.HexInteger;
                case 2: return UserEventSignalMatchType.Double;
            }
        }
        if (value.Equals("DecimalInteger",
                StringComparison.OrdinalIgnoreCase))
            return UserEventSignalMatchType.DecimalInteger;
        if (value.Equals("HexInteger",
                StringComparison.OrdinalIgnoreCase))
            return UserEventSignalMatchType.HexInteger;
        if (value.Equals("Double", StringComparison.OrdinalIgnoreCase))
            return UserEventSignalMatchType.Double;
        throw new ArgumentException("Bad Match Type String: " + text);
    }
}

/// <summary>One point on a configured signal curve.</summary>
public sealed class UserEventSignalSample
{
    public double Time;
    public double Value;
    public TraceLogEntry Entry;
    public UserEventSignal Signal;
}

/// <summary>
/// Result of applying all configured signals to the retained user events.
/// Each event may feed several signals (advanced mode splits one message
/// into multiple channels); events that match no signal are kept for the
/// official "No Value" row.
/// </summary>
public sealed class UserEventSignalAnalysis
{
    public readonly List<UserEventSignalSample> Samples = new();
    public readonly List<TraceLogEntry> NoValue = new();
    public int UserEventCount;
    public int MatchedEventCount;
}

/// <summary>
/// Official signal matching (Application.decompiled.cs t7): regex match,
/// result-index group selection, then DecimalInteger / HexInteger / Double
/// parsing. Invalid expressions and failed conversions return no value.
/// </summary>
public static class UserEventSignalParser
{
    public const int RegexTimeoutMilliseconds = 250;

    public static double? TryExtract(UserEventSignal signal, string text,
        out string error, out string[] groups)
    {
        error = "";
        groups = Array.Empty<string>();
        if (signal == null || string.IsNullOrEmpty(signal.Pattern))
        {
            error = "(Empty regular expression.)";
            return null;
        }

        Regex regex;
        try
        {
            regex = new Regex(signal.Pattern, RegexOptions.None,
                TimeSpan.FromMilliseconds(RegexTimeoutMilliseconds));
        }
        catch (ArgumentException exception)
        {
            error = "(Invalid regular expression: " + exception.Message +
                    ")";
            return null;
        }

        Match match;
        try
        {
            match = regex.Match(text ?? "");
        }
        catch (RegexMatchTimeoutException)
        {
            error = "(Regular expression timed out.)";
            return null;
        }
        catch (ArgumentException exception)
        {
            error = "(Invalid regular expression: " + exception.Message +
                    ")";
            return null;
        }

        if (!match.Success)
        {
            error = "(No match.)";
            return null;
        }

        var values = new string[match.Groups.Count];
        for (int i = 0; i < match.Groups.Count; i++)
        {
            values[i] = match.Groups[i].Value;
        }
        groups = values;

        if (signal.ResultIndex < 0 ||
            signal.ResultIndex >= match.Groups.Count)
        {
            error = "(Too large group ID, only " + match.Groups.Count +
                    " groups in result.)";
            return null;
        }

        string value = match.Groups[signal.ResultIndex].Value;
        if (TryParseValue(signal.ParseAs, value, out double number))
            return number;

        error = "(Match \"" + value + "\" cannot be parsed as " +
                signal.ParseAs + ")";
        return null;
    }

    /// <summary>
    /// Applies the configured signals to the trace's retained user events.
    /// Signals with an invalid expression are skipped, but the remaining
    /// signals still produce curves.
    /// </summary>
    public static UserEventSignalAnalysis Analyze(DemoTrace trace,
        IEnumerable<UserEventSignal> signals) =>
        Analyze(trace, signals, null);

    public static UserEventSignalAnalysis Analyze(DemoTrace trace,
        IEnumerable<UserEventSignal> signals,
        Func<TraceLogEntry, bool> include)
    {
        var analysis = new UserEventSignalAnalysis();
        if (trace == null) return analysis;

        var compiled = new List<CompiledSignal>();
        if (signals != null)
        {
            foreach (UserEventSignal signal in signals)
            {
                if (signal == null) continue;
                Regex regex = null;
                if (!string.IsNullOrEmpty(signal.Pattern))
                {
                    try
                    {
                        regex = new Regex(signal.Pattern, RegexOptions.None,
                            TimeSpan.FromMilliseconds(
                                RegexTimeoutMilliseconds));
                    }
                    catch (ArgumentException)
                    {
                        regex = null;
                    }
                }
                compiled.Add(new CompiledSignal
                {
                    Signal = signal,
                    Regex = regex,
                });
            }
        }

        var timedOut = new HashSet<CompiledSignal>();
        foreach (TraceLogEntry entry in trace.Log)
        {
            if (entry == null || entry.Kind != EventKind.UserEvent)
                continue;
            if (include != null && !include(entry)) continue;
            analysis.UserEventCount++;
            bool matched = false;
            foreach (CompiledSignal item in compiled)
            {
                if (item.Regex == null || timedOut.Contains(item)) continue;
                Match match;
                try
                {
                    match = item.Regex.Match(entry.Text ?? "");
                }
                catch (RegexMatchTimeoutException)
                {
                    // A pathological pattern would otherwise burn 250 ms
                    // per remaining event on the UI thread; skip it for
                    // the rest of this analysis run.
                    timedOut.Add(item);
                    continue;
                }
                catch (ArgumentException)
                {
                    continue;
                }
                if (!match.Success ||
                    item.Signal.ResultIndex < 0 ||
                    item.Signal.ResultIndex >= match.Groups.Count)
                {
                    continue;
                }
                string value = match.Groups[item.Signal.ResultIndex].Value;
                if (!TryParseValue(item.Signal.ParseAs, value,
                        out double number))
                {
                    continue;
                }
                analysis.Samples.Add(new UserEventSignalSample
                {
                    Time = entry.Time,
                    Value = number,
                    Entry = entry,
                    Signal = item.Signal,
                });
                matched = true;
            }
            if (matched) analysis.MatchedEventCount++;
            else analysis.NoValue.Add(entry);
        }

        analysis.Samples.Sort((a, b) => a.Time.CompareTo(b.Time));
        return analysis;
    }

    /// <summary>
    /// Official basic signal plot: one curve per user-event channel, using
    /// the first numeric argument of each event. The caller owns the
    /// channel-to-signal map so legend visibility survives live updates.
    /// </summary>
    public static UserEventSignalAnalysis AnalyzeChannels(DemoTrace trace,
        IDictionary<string, UserEventSignal> channels) =>
        AnalyzeChannels(trace, channels, null);

    public static UserEventSignalAnalysis AnalyzeChannels(DemoTrace trace,
        IDictionary<string, UserEventSignal> channels,
        Func<TraceLogEntry, bool> include)
    {
        var analysis = new UserEventSignalAnalysis();
        if (trace == null) return analysis;
        if (channels == null)
            throw new ArgumentNullException(nameof(channels));
        Color[] palette =
        {
            Color.FromArgb(0x1E, 0x88, 0xE5),
            Color.FromArgb(0xD8, 0x1B, 0x60),
            Color.FromArgb(0x43, 0xA0, 0x47),
            Color.FromArgb(0xFB, 0x8C, 0x00),
            Color.FromArgb(0x8E, 0x24, 0xAA),
            Color.FromArgb(0x00, 0x89, 0x7B),
        };
        foreach (TraceLogEntry entry in trace.Log)
        {
            if (entry == null || entry.Kind != EventKind.UserEvent)
                continue;
            if (include != null && !include(entry)) continue;
            analysis.UserEventCount++;
            if (string.IsNullOrEmpty(entry.Channel) ||
                !entry.ChannelValue.HasValue)
            {
                analysis.NoValue.Add(entry);
                continue;
            }
            if (!channels.TryGetValue(entry.Channel,
                    out UserEventSignal signal))
            {
                signal = new UserEventSignal
                {
                    Name = entry.Channel,
                    Color = palette[channels.Count % palette.Length],
                    ExampleData = entry.Text,
                };
                channels[entry.Channel] = signal;
            }
            analysis.Samples.Add(new UserEventSignalSample
            {
                Time = entry.Time,
                Value = entry.ChannelValue.Value,
                Entry = entry,
                Signal = signal,
            });
            analysis.MatchedEventCount++;
        }
        return analysis;
    }

    internal static bool TryParseValue(UserEventSignalMatchType type,
        string value, out double number)
    {
        switch (type)
        {
            case UserEventSignalMatchType.Double:
                if (!double.TryParse(value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out number))
                {
                    return false;
                }
                // NaN/Infinity cannot be plotted: GDI+ rejects non-finite
                // coordinates and would terminate the process.
                if (double.IsNaN(number) || double.IsInfinity(number))
                {
                    number = 0;
                    return false;
                }
                return true;
            case UserEventSignalMatchType.HexInteger:
            {
                string digits = value;
                if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    digits = digits.Substring(2);
                }
                if (long.TryParse(digits, NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out long hex))
                {
                    number = hex;
                    return true;
                }
                break;
            }
            default:
                if (long.TryParse(value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out long integer))
                {
                    number = integer;
                    return true;
                }
                break;
        }
        number = 0;
        return false;
    }

    private sealed class CompiledSignal
    {
        public UserEventSignal Signal;
        public Regex Regex;
    }
}
