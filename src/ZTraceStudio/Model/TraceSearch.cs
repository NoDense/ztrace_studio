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
}

public enum TraceSearchKind
{
    Event,
    Instance,
    Timestamp,
    Interval,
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
/// keyword prefixes (event / actor / instance / time) and a result cap,
/// while the docked/floating window and Quick Help live in the UI.
///
/// Official TQL "where" clauses are not implemented; queries containing a
/// where clause return an explanatory note instead of wrong hits.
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

        if (raw.IndexOf(" where ",
                StringComparison.OrdinalIgnoreCase) >= 0)
        {
            response.Note =
                "TQL where clauses are not supported in this build.";
            return response;
        }

        TraceSearchScope scope = TraceSearchScope.All;
        string term = raw;
        if (TryKeyword(raw, "event", out term))
        {
            scope = TraceSearchScope.Events;
        }
        else if (TryKeyword(raw, "actor", out term))
        {
            scope = TraceSearchScope.Instances;
        }
        else if (TryKeyword(raw, "instance", out term))
        {
            scope = TraceSearchScope.Instances;
        }
        else if (TryKeyword(raw, "time", out term))
        {
            scope = TraceSearchScope.Time;
        }

        switch (scope)
        {
            case TraceSearchScope.Events:
                SearchEvents(trace, term, maxResults, response);
                break;
            case TraceSearchScope.Instances:
                SearchInstances(trace, term, maxResults, response);
                break;
            case TraceSearchScope.Time:
                SearchTime(trace, term, response);
                break;
            default:
                // Instances are few; put them in first so a flood of event
                // hits cannot push actor hits out of the visible cap.
                SearchInstances(trace, term, maxResults, response);
                SearchEvents(trace, term, maxResults, response);
                break;
        }

        response.Results.Sort((a, b) =>
        {
            int byTime = a.Time.CompareTo(b.Time);
            return byTime != 0 ? byTime : a.Kind.CompareTo(b.Kind);
        });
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

    private static void SearchEvents(DemoTrace trace, string term, int max,
        TraceSearchResponse response)
    {
        if (term.Length < 3)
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
                if (!Matches(entry.Text, entry.ActorName, term)) continue;
                response.Total++;
                if (response.Results.Count >= max) continue;
                response.Results.Add(new TraceSearchResult
                {
                    Kind = TraceSearchKind.Event,
                    Time = entry.Time,
                    Actor = entry.Actor,
                    ActorName = entry.ActorName ?? "",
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
            if (!Matches(text, cs.To + " " + cs.From, term)) continue;
            response.Total++;
            if (response.Results.Count >= max) continue;
            response.Results.Add(new TraceSearchResult
            {
                Kind = TraceSearchKind.Event,
                Time = cs.Time,
                Actor = cs.ToActor,
                ActorName = cs.To ?? "",
                ContextSwitch = cs,
                IsContextSwitch = true,
            });
        }
    }

    private static void SearchInstances(DemoTrace trace, string term,
        int max, TraceSearchResponse response)
    {
        string actorTerm = term;
        int wantedIndex = -1;
        int space = term.LastIndexOf(' ');
        if (space > 0 &&
            int.TryParse(term.Substring(space + 1),
                NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int parsed))
        {
            actorTerm = term.Substring(0, space).Trim();
            wantedIndex = parsed;
        }
        else if (term.Length > 0 &&
                 int.TryParse(term, NumberStyles.Integer,
                     CultureInfo.InvariantCulture, out parsed))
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

    private static bool TryParseTimeValue(string text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim();

        double scale = 1;
        if (text.EndsWith("us", StringComparison.OrdinalIgnoreCase) ||
            text.EndsWith("µs", StringComparison.OrdinalIgnoreCase))
        {
            scale = 1e-6;
            text = text.Substring(0, text.Length - 2).Trim();
        }
        else if (text.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
        {
            scale = 1e-3;
            text = text.Substring(0, text.Length - 2).Trim();
        }
        else if (text.EndsWith("s", StringComparison.OrdinalIgnoreCase))
        {
            scale = 1;
            text = text.Substring(0, text.Length - 1).Trim();
        }

        if (!TraceFormat.TryParseClock(text, out double value)) return false;
        seconds = value * scale;
        return true;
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
