using System;
using System.Collections.Generic;

namespace ZTraceStudio.Model;

/// <summary>
/// One built-in help topic indexed by the Finder. The official Tracealyzer
/// ships generated help pages; this internal viewer has its own compact
/// catalog with the same search prefixes (help / helpall / view), so the
/// Finder's view/help search works without copying Percepio content.
/// </summary>
public sealed class TraceHelpTopic
{
    public readonly string Title;
    public readonly string Body;
    public readonly bool IsView;

    public TraceHelpTopic(string title, string body, bool isView)
    {
        Title = title;
        Body = body;
        IsView = isView;
    }
}

/// <summary>
/// Built-in help catalog for Finder's help/view searches. Text describes
/// this implementation's behavior, not the official manual.
/// </summary>
public static class TraceHelpCatalog
{
    /// <summary>
    /// Query syntax shared by the Finder Quick Help and the Quick Finder
    /// cheat sheet.
    /// </summary>
    public const string FinderSyntax =
        "Events:\r\n" +
        "  event <text>  Find events containing <text> (at least 3 chars).\r\n" +
        "  The whole displayed event text and actor name are searched.\r\n\r\n" +
        "Actor instances:\r\n" +
        "  actor <name>  Find instances of actors whose name matches.\r\n" +
        "  instance <name>  Same as actor.\r\n" +
        "  actor <name> <n>  Restrict to instance number n (1-based).\r\n\r\n" +
        "Time:\r\n" +
        "  time <timestamp>  Center the trace at a timestamp.\r\n" +
        "  time <start> <end>  Select an interval.\r\n" +
        "  time between <start> and <end>\r\n" +
        "  Timestamps accept m:ss.fff.uuu, ss.fff.uuu or seconds;\r\n" +
        "  us / ms / s suffixes are also accepted (\"time 1 ms\").\r\n\r\n" +
        "Where clauses:\r\n" +
        "  event <text> where time >= 1 s and time < 2 s\r\n" +
        "  instance <name> where execution > 1 ms and fragments > 1\r\n" +
        "  Fields: time/start/end, execution, response, fragments,\r\n" +
        "  separation, period, index, priority, cpu, actor, text, kind.\r\n" +
        "  Operators: = != < <= > >=, contains, starts with, ends with,\r\n" +
        "  between ... and ...; combine with and / or / parentheses.\r\n" +
        "  Durations accept ns / us / ms / s / ticks.\r\n\r\n" +
        "Help:\r\n" +
        "  help <keywords>  Search these built-in help topics.\r\n" +
        "  helpall  List all help topics.\r\n" +
        "  view <keywords>  Search view help topics.\r\n\r\n" +
        "Keys:\r\n" +
        "  F3 / Shift+F3  Next / previous result\r\n" +
        "  Enter  Go to result\r\n" +
        "  Ctrl+G  Go to timestamp\r\n" +
        "  Esc  Close Finder";

    public static readonly IReadOnlyList<TraceHelpTopic> Topics =
        new List<TraceHelpTopic>
        {
            new TraceHelpTopic("Finder", FinderSyntax, false),
            new TraceHelpTopic("Quick Finder",
                "Ctrl+F, the toolbar Find button or Find > Find... opens the\r\n" +
                "Quick Finder over the Trace View.\r\n\r\n" +
                "Type to search; results appear in the Time / Text /\r\n" +
                "Description drop-down. Enter or Tab goes to the selected\r\n" +
                "hit, F3 / Shift+F3 cycle results, Esc or X closes.\r\n\r\n" +
                "The pin keeps the bar open when focus moves elsewhere.\r\n" +
                "D detaches the current query into the full Finder window.\r\n" +
                "? and F1 open the Quick Finder cheat sheet.",
                false),
            new TraceHelpTopic("Bookmarks",
                "Ctrl+B or Trace View > Time > Add Bookmark adds a named\r\n" +
                "bookmark with a comment. Bookmarks draw a green dashed\r\n" +
                "line and flag on the canvas; clicking a flag selects it.\r\n\r\n" +
                "Bookmarks > Bookmark Organizer... lists, edits and removes\r\n" +
                "bookmarks. Export/Import supports the internal JSON format\r\n" +
                "and official fmt-abs .bmkxml files.",
                false),
            new TraceHelpTopic("Time Format and Offset",
                "View > Time Format selects Trace Time, Native Ticks or\r\n" +
                "Event Index. View > Time Offset selects relative earliest\r\n" +
                "event, relative last event or absolute.\r\n\r\n" +
                "Trace View > Time > Set as Relative Time Zero sets a custom\r\n" +
                "zero. Event Index uses the PSF record index and ignores the\r\n" +
                "time offset. Wall Clock needs a wall-clock anchor that flat\r\n" +
                "PSF traces do not contain.",
                false),
            new TraceHelpTopic("Measure",
                "Drag with the left button over an empty part of the Trace\r\n" +
                "View to select a time interval. View > Measure or the\r\n" +
                "toolbar Measure button opens Set Selected Interval, where\r\n" +
                "Start/End can be edited with a 250 ms debounce.\r\n\r\n" +
                "Shift+click selects an interval from the current anchor;\r\n" +
                "right-click an interval for Measure... and Clear Selected\r\n" +
                "Interval.",
                false),
            new TraceHelpTopic("Layouts",
                "Layout > Save Remembered Now stores the current docking\r\n" +
                "layout; Remember Layout restores it on startup. Layout >\r\n" +
                "Reset to Default Layout returns to the default workspace.\r\n\r\n" +
                "Layout > Save New Layout... and Manage Layout... create,\r\n" +
                "rename, remove and set default named layouts. Lock Layout\r\n" +
                "prevents accidental docking changes.",
                false),
            new TraceHelpTopic("Trace View",
                "Vertical and horizontal trace canvas with actor lanes,\r\n" +
                "event labels, context-switch connectors, bookmarks and\r\n" +
                "instance lines.\r\n\r\n" +
                "Ctrl+wheel zooms at the pointer, wheel pans, the middle\r\n" +
                "button drags, middle double-click centers. Arrow keys select\r\n" +
                "events and zoom; Space/Enter, PageUp/PageDown, Home/End and\r\n" +
                "Esc are supported. View > Display Size, Display Mode, Show\r\n" +
                "Events, Show Bookmarks and Navigation Bar adjust the view.",
                true),
            new TraceHelpTopic("Event Log",
                "Full event stream with Start/End boundary rows, CPU and\r\n" +
                "actor columns, event-type/actor color markers and context\r\n" +
                "switches.\r\n\r\n" +
                "The header quick filters combine with the shared Filter panel.\r\n" +
                "Advanced opens Event Log Filter (include/exclude regex, time\r\n" +
                "range, sources). View > Event Log toggles columns and Sync on\r\n" +
                "Click. Events > Export Event Log... writes the visible rows.",
                true),
            new TraceHelpTopic("CPU Load Graphs",
                "Sliced CPU utilization for CPU 0 with Histogram, Polygon and\r\n" +
                "Polygon (Per Channel) display modes.\r\n\r\n" +
                "Sync follows the Trace View; Reset all views restores the full\r\n" +
                "trace. Resolution selects the slice width. Configure Y-Axis\r\n" +
                "supports automatic or fixed percentages. Drag an empty area\r\n" +
                "to select an interval; double-click zooms to a slice; click a\r\n" +
                "slice to inspect its usage in Selection Details.",
                true),
            new TraceHelpTopic("Stack Usage",
                "Plots the 0x0EA unused-stack samples per actor as a step\r\n" +
                "line, with a right-hand Actor / Stack / Free / Used table.\r\n\r\n" +
                "Sync follows the Trace View's visible time range; otherwise\r\n" +
                "the whole trace is shown. Hover a sample for actor, time and\r\n" +
                "unused bytes; click a sample to select the actor in the Trace\r\n" +
                "View and Selection Details.",
                true),
            new TraceHelpTopic("Actor Instance Graphs",
                "Scatter plot of Execution Time, Response Time, Interference,\r\n" +
                "Fragmentation, Separation or Period per actor instance.\r\n\r\n" +
                "The legend shows all actors and only the primary actor is\r\n" +
                "checked by default. Sync follows the Trace View; View offers\r\n" +
                "Fit Full Trace and Sync with Trace View. Click a point to\r\n" +
                "select the instance; incomplete instances are annotated.",
                true),
            new TraceHelpTopic("Selection Details",
                "Shows the selected event, actor instance, fragment, bookmark\r\n" +
                "or time interval.\r\n\r\n" +
                "Instance details include Starts/Finish, Execution, Response,\r\n" +
                "Fragmentation, CPU Usage, Priority and Previous/Next start\r\n" +
                "with Separation/Period. Ctrl+click builds a multi-selection\r\n" +
                "tree; a selected interval appears as Selected Interval or\r\n" +
                "Selected Time. Tagged time nodes navigate on double-click.",
                true),
            new TraceHelpTopic("Actor Overview",
                "Actor selector with color swatch, instance table (Start, End,\r\n" +
                "Execution, Response, Fragmentation), embedded Instance\r\n" +
                "Details and Performed Events.\r\n\r\n" +
                "Performed Events lists the selected actor's events with the\r\n" +
                "Filter events by text cue banner, Previous / Clone / Next and\r\n" +
                "a Showing count. Double-click or Enter navigates to the event.",
                true),
            new TraceHelpTopic("Performed Events",
                "Independent view listing the events performed by the current\r\n" +
                "Trace View actor.\r\n\r\n" +
                "Previous / Clone / Next navigate and activate events; the\r\n" +
                "Filter events by text box filters case-insensitively. Double-\r\n" +
                "click or Enter activates the selected event in the Trace View.",
                true),
            new TraceHelpTopic("Object List",
                "Lists PSF kernel objects with Type, Name, Handle, Priority\r\n" +
                "and Stack. Types are inferred from the Zephyr event table\r\n" +
                "(Thread, ISR, Mutex, Semaphore, MessageQueue and others).\r\n" +
                "The list is rebuilt for every live refresh.",
                true),
            new TraceHelpTopic("Trace Overview",
                "Floating overview with File, Session Description, Platform,\r\n" +
                "Trace Length, Timestamp Frequency, Events, Capabilities,\r\n" +
                "Extended Details, Warnings, Missing Data Sources, Bookmarks,\r\n" +
                "Imported Logs and Timeline nodes.\r\n\r\n" +
                "The right list shows details for the selected node; double-\r\n" +
                "click a time row to navigate. Selection offers Copy Selected\r\n" +
                "and Copy All Nodes.",
                true),
            new TraceHelpTopic("User Events",
                "User Events (custom) lists user-event text records with an\r\n" +
                "optional timestamp, actor name and tab-separated format.\r\n\r\n" +
                "The right filter supports text, regex and case-insensitive\r\n" +
                "matching. Export writes the filtered rows; Export All writes\r\n" +
                "every row. Clicking a row selects the matching Trace View\r\n" +
                "event.",
                true),
            new TraceHelpTopic("Trace Warnings",
                "Lists recorder warnings, currently including event-counter\r\n" +
                "gaps with Timestamp, CPU, Message and Offset.\r\n\r\n" +
                "Double-click a row or press Enter to navigate to the warning\r\n" +
                "time. The status bar and view share the same warning count.",
                true),
            new TraceHelpTopic("Filter",
                "Shared event filter with Search, Tasks/ISRs actor groups,\r\n" +
                "event categories and All/None.\r\n\r\n" +
                "Unchecking an actor removes its Trace View lane and Event Log\r\n" +
                "rows; event categories affect labels and the Event Log. Save\r\n" +
                "and Load store the hidden actors/categories as JSON.",
                true),
            new TraceHelpTopic("Docked Legend",
                "Dockable actor legend with color, name, priority and a\r\n" +
                "visibility check box.\r\n\r\n" +
                "Visibility changes synchronize with the canvas legend, Actors\r\n" +
                "menu and Filter panel. Right-click for Move Up, Move Down and\r\n" +
                "Change Color; custom colors persist in settings.json.",
                true),
        };
}
