using System;
using System.Collections.Generic;
using System.Globalization;

namespace ZTraceStudio.Model;

public enum TraceSearchScope
{
    All,
    Events,
    Instances,
    Time,
    Help,
}

public enum TraceSearchKind
{
    Event,
    Instance,
    Timestamp,
    Interval,
    Help,
}

/// <summary>
/// One Finder hit. Events keep both the full-stream log entry (for the
/// displayed text) and an optional canvas label; context switches are a
/// separate synthesized row, as in the Event Log.
/// </summary>
public sealed class TraceSearchResult
{
    public TraceSearchKind Kind;
    public double Time;
    public double EndTime;
    public TraceActor Actor;
    public TraceInstance Instance;
    public TraceEventLabel Event;
    public TraceLogEntry LogEntry;
    public ContextSwitchRow ContextSwitch;
    public long SourceId;
    public string ActorName = "";
    public bool IsContextSwitch;

    // Built-in help results (Kind = Help).
    public string HelpTitle = "";
    public string HelpBody = "";
    public bool HelpIsView;
}

public sealed class TraceSearchResponse
{
    public readonly List<TraceSearchResult> Results = new();
    public int Total;
    public string Note = "";
    public bool Truncated => Total > Results.Count;
}

/// <summary>
/// Trace Finder search. This is the model half of the official Finder:
/// keyword prefixes (event / actor / instance / time) and TQL where
/// clauses (TraceSearchWhere), while the docked/floating window and Quick
/// Help live in the UI. Callers may cap the materialized result list; the
/// full Finder passes int.MaxValue and renders a virtual list, while Quick
/// Finder keeps DefaultMaxResults.
/// </summary>
public static class TraceSearchEngine
{
    public const int DefaultMaxResults = 5000;

    public static TraceSearchResponse Search(DemoTrace trace, string query,
        int maxResults = DefaultMaxResults)
    {
        var response = new TraceSearchResponse();
        if (trace == null)
        {
            response.Note = "No trace loaded.";
            return response;
        }
        if (maxResults <= 0) maxResults = DefaultMaxResults;

        string raw = (query ?? "").Trim();
        if (raw.Length == 0) return response;

        string baseQuery = raw;
        TraceSearchWhereClause where = null;
        if (TrySplitWhere(raw, out string beforeWhere, out string whereText))
        {
            baseQuery = beforeWhere;
            if (whereText.Length == 0)
            {
                response.Note = "Invalid where clause: expected a condition.";
                return response;
            }
            if (!TraceSearchWhereClause.TryParse(whereText, out where,
                    out string parseError))
            {
                response.Note = "Invalid where clause: " + parseError;
                return response;
            }
        }

        TraceSearchScope scope = TraceSearchScope.All;
        bool allHelp = false;
        bool viewHelp = false;
        string term = baseQuery;
        // Official help providers: "help" searches the built-in help pages,
        // "helpall" lists them all and "view" searches view help. Check
        // helpall before help because prefixes require a following space.
        if (TryKeyword(baseQuery, "helpall", out term))
        {
            scope = TraceSearchScope.Help;
            allHelp = true;
        }
        else if (TryKeyword(baseQuery, "help", out term))
        {
            scope = TraceSearchScope.Help;
        }
        else if (TryKeyword(baseQuery, "view", out term))
        {
            scope = TraceSearchScope.Help;
            viewHelp = true;
        }
        else if (TryKeyword(baseQuery, "event", out term))
        {
            scope = TraceSearchScope.Events;
        }
        else if (TryKeyword(baseQuery, "actor", out term))
        {
            scope = TraceSearchScope.Instances;
        }
        else if (TryKeyword(baseQuery, "instance", out term))
        {
            scope = TraceSearchScope.Instances;
        }
        else if (TryKeyword(baseQuery, "time", out term))
        {
            scope = TraceSearchScope.Time;
        }

        if (where != null &&
            !where.ValidateScope(scope, out string scopeError))
        {
            response.Note = "Invalid where clause: " + scopeError;
            return response;
        }

        switch (scope)
        {
            case TraceSearchScope.Events:
                SearchEvents(trace, term, maxResults, response, where);
                break;
            case TraceSearchScope.Instances:
                SearchInstances(trace, term, maxResults, response, where);
                break;
            case TraceSearchScope.Time:
                SearchTime(trace, term, response);
                break;
            case TraceSearchScope.Help:
                SearchHelp(term, allHelp, viewHelp, maxResults, response);
                break;
            default:
                // Instances are few; put them in first so a flood of event
                // hits cannot push actor hits out of the visible cap.
                SearchInstances(trace, term, maxResults, response, where);
                SearchEvents(trace, term, maxResults, response, where);
                break;
        }

        // Help results have no timestamp and keep catalog order.
        if (scope != TraceSearchScope.Help)
        {
            response.Results.Sort((a, b) =>
            {
                int byTime = a.Time.CompareTo(b.Time);
                return byTime != 0 ? byTime : a.Kind.CompareTo(b.Kind);
            });
        }
        return response;
    }

    private static bool TryKeyword(string query, string keyword,
        out string rest)
    {
        if (query.Equals(keyword, StringComparison.OrdinalIgnoreCase))
        {
            rest = "";
            return true;
        }
        if (query.StartsWith(keyword + " ",
                StringComparison.OrdinalIgnoreCase))
        {
            rest = query.Substring(keyword.Length + 1).Trim();
            return true;
        }
        rest = query;
        return false;
    }

    /// <summary>
    /// Splits "base query where condition" at the first top-level "where"
    /// word (quoted text is ignored). The condition itself may contain
    /// "where" inside quoted strings.
    /// </summary>
    private static bool TrySplitWhere(string raw, out string baseQuery,
        out string whereText)
    {
        baseQuery = raw;
        whereText = null;
        char quote = '\0';
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            if (quote != '\0')
            {
                if (c == '\\')
                {
                    i++;
                    continue;
                }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '\'' || c == '"')
            {
                quote = c;
                continue;
            }
            if (i + 5 <= raw.Length &&
                raw.Substring(i, 5).Equals("where",
                    StringComparison.OrdinalIgnoreCase))
            {
                bool leftBoundary = i == 0 || char.IsWhiteSpace(raw[i - 1]);
                bool rightBoundary = i + 5 == raw.Length ||
                    char.IsWhiteSpace(raw[i + 5]);
                if (leftBoundary && rightBoundary)
                {
                    baseQuery = raw.Substring(0, i).Trim();
                    whereText = raw.Substring(i + 5).Trim();
                    return true;
                }
            }
        }
        return false;
    }

    private static void SearchEvents(DemoTrace trace, string term, int max,
        TraceSearchResponse response, TraceSearchWhereClause where)
    {
        if (term.Length < 3 && where == null)
        {
            if (response.Total == 0)
            {
                response.Note =
                    "Enter at least 3 characters to search events.";
            }
            return;
        }

        if (trace.Log.Count > 0)
        {
            foreach (TraceLogEntry entry in trace.Log)
            {
                string actorName = entry.ActorName ?? entry.Actor?.Name ?? "";
                if (!Matches(entry.Text, actorName, term)) continue;
                if (where != null && !where.Matches(new TraceSearchWhereRow(
                        null, entry.Actor, actorName, entry.Time,
                        entry.Time, entry.Text, entry.Kind.ToString(),
                        entry.Cpu)))
                {
                    continue;
                }
                response.Total++;
                if (response.Results.Count >= max) continue;
                response.Results.Add(new TraceSearchResult
                {
                    Kind = TraceSearchKind.Event,
                    Time = entry.Time,
                    Actor = entry.Actor,
                    ActorName = actorName,
                    LogEntry = entry,
                    SourceId = entry.SourceId,
                });
            }
        }
        else
        {
            foreach (TraceEventLabel ev in trace.Events)
            {
                string actorName = ev.Actor?.Name ?? "";
                if (!Matches(ev.Text, actorName, term)) continue;
                if (where != null && !where.Matches(new TraceSearchWhereRow(
                        null, ev.Actor, actorName, ev.Time, ev.Time,
                        ev.Text, ev.Kind.ToString(), 0)))
                {
                    continue;
                }
                response.Total++;
                if (response.Results.Count >= max) continue;
                response.Results.Add(new TraceSearchResult
                {
                    Kind = TraceSearchKind.Event,
                    Time = ev.Time,
                    Actor = ev.Actor,
                    ActorName = actorName,
                    Event = ev,
                    SourceId = ev.SourceId,
                });
            }
        }

        // Context switches are synthesized log rows, so they are searched
        // separately from the full event stream (no duplicate records).
        foreach (ContextSwitchRow cs in trace.ContextSwitches)
        {
            string text = ContextText(cs);
            string actorName = cs.To ?? cs.ToActor?.Name ?? "";
            if (!Matches(text, cs.To + " " + cs.From, term)) continue;
            if (where != null && !where.Matches(new TraceSearchWhereRow(
                    null, cs.ToActor, actorName, cs.Time, cs.Time, text,
                    "Context switch", cs.Cpu)))
            {
                continue;
            }
            response.Total++;
            if (response.Results.Count >= max) continue;
            response.Results.Add(new TraceSearchResult
            {
                Kind = TraceSearchKind.Event,
                Time = cs.Time,
                Actor = cs.ToActor,
                ActorName = actorName,
                ContextSwitch = cs,
                IsContextSwitch = true,
            });
        }
    }

    private static void SearchInstances(DemoTrace trace, string term,
        int max, TraceSearchResponse response, TraceSearchWhereClause where)
    {
        string actorTerm = term;
        int wantedIndex = -1;
        int space = term.LastIndexOf(' ');
        if (space > 0 &&
            int.TryParse(term.Substring(space + 1),
                NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int parsed) && parsed > 0)
        {
            actorTerm = term.Substring(0, space).Trim();
            wantedIndex = parsed;
        }
        else if (term.Length > 0 &&
                 int.TryParse(term, NumberStyles.Integer,
                     CultureInfo.InvariantCulture, out parsed) && parsed > 0)
        {
            actorTerm = "";
            wantedIndex = parsed;
        }

        foreach (TraceActor actor in trace.Actors)
        {
            bool actorMatch = actorTerm.Length == 0 ||
                actor.Name.IndexOf(actorTerm,
                    StringComparison.OrdinalIgnoreCase) >= 0;
            if (!actorMatch && wantedIndex < 0) continue;

            List<TraceInstance> instances =
                TraceInstanceQueries.ForActor(actor);
            foreach (TraceInstance instance in instances)
            {
                if (!actorMatch) continue;
                // Official instance numbers start at 1.
                if (wantedIndex >= 0 &&
                    instance.Index + 1 != wantedIndex)
                {
                    continue;
                }
                if (where != null && !where.Matches(new TraceSearchWhereRow(
                        instance, actor, actor.Name, instance.Start,
                        instance.End, null, null,
                        instance.Fragments.Count > 0
                            ? instance.Fragments[0].Core
                            : 0)))
                {
                    continue;
                }
                response.Total++;
                if (response.Results.Count >= max) continue;
                response.Results.Add(new TraceSearchResult
                {
                    Kind = TraceSearchKind.Instance,
                    Time = instance.Start,
                    EndTime = instance.End,
                    Actor = actor,
                    ActorName = actor.Name,
                    Instance = instance,
                });
            }
        }
    }

    /// <summary>
    /// Built-in help provider. "helpall" returns every topic, "help" matches
    /// any whitespace-separated keyword (title or body) and "view" restricts
    /// the same match to view topics.
    /// </summary>
    private static void SearchHelp(string term, bool all, bool viewsOnly,
        int max, TraceSearchResponse response)
    {
        string[] words = (term ?? "").Split(
            new[] { ' ', '\t' },
            StringSplitOptions.RemoveEmptyEntries);
        foreach (TraceHelpTopic topic in TraceHelpCatalog.Topics)
        {
            if (viewsOnly && !topic.IsView) continue;
            bool matches = all || words.Length == 0;
            if (!matches)
            {
                foreach (string word in words)
                {
                    if (topic.Title.IndexOf(word,
                            StringComparison.OrdinalIgnoreCase) >= 0 ||
                        topic.Body.IndexOf(word,
                            StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matches = true;
                        break;
                    }
                }
            }
            if (!matches) continue;
            response.Total++;
            if (response.Results.Count >= max) continue;
            response.Results.Add(new TraceSearchResult
            {
                Kind = TraceSearchKind.Help,
                HelpTitle = topic.Title,
                HelpBody = topic.Body,
                HelpIsView = topic.IsView,
            });
        }
    }

    private static void SearchTime(DemoTrace trace, string term,
        TraceSearchResponse response)
    {
        if (term.Length == 0)
        {
            response.Note = "Enter a timestamp.";
            return;
        }

        string[] parts = term.Split(new[] { ' ', '\t' },
            StringSplitOptions.RemoveEmptyEntries);
        double start, end;
        bool interval;
        if (parts.Length == 1)
        {
            if (!TryParseTimeValue(parts[0], out start))
            {
                response.Note = InvalidTimeNote;
                return;
            }
            end = start;
            interval = false;
        }
        else if (parts.Length == 2 && IsDurationUnit(parts[1]))
        {
            // "time 1 ms" is a single timestamp; without this the unit token
            // was parsed as a second (invalid) endpoint.
            if (!TryParseTimeValue(parts[0] + parts[1], out start))
            {
                response.Note = InvalidTimeNote;
                return;
            }
            end = start;
            interval = false;
        }
        else if (parts.Length == 2)
        {
            if (!TryParseTimeValue(parts[0], out start) ||
                !TryParseTimeValue(parts[1], out end))
            {
                response.Note = InvalidTimeNote;
                return;
            }
            interval = true;
        }
        else if (parts.Length == 3 &&
                 parts[1].Equals("to", StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseTimeValue(parts[0], out start) ||
                !TryParseTimeValue(parts[2], out end))
            {
                response.Note = InvalidTimeNote;
                return;
            }
            interval = true;
        }
        else if (parts.Length == 4 &&
                 parts[0].Equals("between",
                     StringComparison.OrdinalIgnoreCase) &&
                 parts[2].Equals("and",
                     StringComparison.OrdinalIgnoreCase))
        {
            if (!TryParseTimeValue(parts[1], out start) ||
                !TryParseTimeValue(parts[3], out end))
            {
                response.Note = InvalidTimeNote;
                return;
            }
            interval = true;
        }
        else
        {
            response.Note = InvalidTimeNote;
            return;
        }

        start = Clamp(trace, start);
        end = Clamp(trace, end);
        if (end < start) (start, end) = (end, start);

        response.Total = 1;
        response.Results.Add(new TraceSearchResult
        {
            Kind = interval
                ? TraceSearchKind.Interval
                : TraceSearchKind.Timestamp,
            Time = start,
            EndTime = end,
        });
    }

    private const string InvalidTimeNote =
        "Invalid timestamp. Use m:ss.fff.uuu, ss.fff.uuu or seconds.";

    private static double Clamp(DemoTrace trace, double time) =>
        Math.Max(trace.Start, Math.Min(trace.End, time));

    internal static bool TryParseTimeValue(string text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim().Replace(",", "");

        // A unit suffix is relative to the current time offset; parsing it
        // through TryParseClock (which adds the offset) and scaling after
        // that would scale the offset too (e.g. "1 ms" became 0.001501 s).
        if (TryTimeUnitScale(text, out double scale, out string numberText))
        {
            if (!double.TryParse(numberText, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double amount) ||
                double.IsNaN(amount) || double.IsInfinity(amount))
            {
                return false;
            }
            seconds = TraceFormat.OffsetSeconds + amount * scale;
            return !double.IsNaN(seconds) && !double.IsInfinity(seconds);
        }

        if (!TraceFormat.TryParseClock(text, out double value)) return false;
        seconds = value;
        return true;
    }

    private static bool IsDurationUnit(string text)
    {
        switch ((text ?? "").ToLowerInvariant())
        {
            case "ns":
            case "us":
            case "µs":
            case "μs":
            case "ms":
            case "s":
            case "sec":
            case "tick":
            case "ticks":
                return true;
            default:
                return false;
        }
    }

    private static bool TryTimeUnitScale(string text, out double scale,
        out string numberText)
    {
        scale = 1;
        numberText = text;
        string[] suffixes =
        {
            "ticks", "tick", "ns", "us", "µs", "μs", "ms", "sec", "s",
        };
        foreach (string suffix in suffixes)
        {
            if (!text.EndsWith(suffix,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string candidate = text.Substring(0,
                text.Length - suffix.Length).Trim();
            if (candidate.Length == 0) continue;
            switch (suffix.ToLowerInvariant())
            {
                case "ticks":
                case "tick":
                    scale = TraceFormat.TickSeconds;
                    break;
                case "ns":
                    scale = 1e-9;
                    break;
                case "us":
                case "µs":
                case "μs":
                    scale = 1e-6;
                    break;
                case "ms":
                    scale = 1e-3;
                    break;
                default:
                    scale = 1;
                    break;
            }
            numberText = candidate;
            return true;
        }
        return false;
    }

    private static bool Matches(string text, string actorName, string term)
    {
        if (!string.IsNullOrEmpty(text) &&
            text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }
        return !string.IsNullOrEmpty(actorName) &&
               actorName.IndexOf(term,
                   StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static string ContextText(ContextSwitchRow cs) =>
        $"Context switch on CPU {cs.Cpu} to {cs.To}";
}
