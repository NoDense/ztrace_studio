using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Full Finder window (official Finder tool). The official view floats by
/// default and has a Quick Help side panel; this implementation keeps that
/// shape. It searches the full event log and actor instances; views/manual
/// pages remain outside the model. TQL where clauses support the fields
/// documented in Quick Help. The result list is virtual and keeps every
/// hit, matching the official Finder.
/// F3 / Shift+F3 cycle results; Ctrl+G asks MainForm for Goto Timestamp.
/// </summary>
public sealed class FinderForm : Form
{
    private const int EmSetCueBanner = 0x1501;
    // The full Finder lists every match in a virtual ListView (the official
    // behavior); Quick Finder keeps its own 5000-result drop-down budget.
    private const int MaxResults = int.MaxValue;

    [System.Runtime.InteropServices.DllImport("user32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
        IntPtr wParam, string lParam);

    private readonly TextBox _query = new();
    private readonly ComboBox _start = new();
    private readonly ListView _results = new();
    private readonly ColumnHeader _textColumn = new();
    private readonly ColumnHeader _typeColumn = new();
    private readonly ColumnHeader _descColumn = new();
    private readonly SplitContainer _split = new();
    private readonly TextBox _help = new();
    private readonly ToolStripStatusLabel _statusLabel = new();
    private readonly System.Windows.Forms.Timer _debounce = new()
    {
        Interval = 250,
    };

    private DemoTrace _trace;
    private TraceSearchResponse _response = new();
    private int _current = -1;
    private double _viewStart;
    private bool _suppressSelection;
    private bool _dirty = true;

    /// <summary>Raised when the user chooses a result (click, Enter, F3).</summary>
    public event EventHandler<TraceSearchResult> ResultActivated;

    /// <summary>Ctrl+G: MainForm owns the Goto Timestamp dialog.</summary>
    public event EventHandler GoToTimestampRequested;

    public FinderForm()
    {
        Text = "Finder";
        ClientSize = new Size(920, 600);
        MinimumSize = new Size(640, 400);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        KeyPreview = true;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;

        var top = new Panel
        {
            Dock = DockStyle.Top,
            Height = 62,
            Padding = new Padding(8, 6, 8, 4),
        };
        var queryLabel = new Label
        {
            AutoSize = true,
            Location = new Point(8, 10),
            Text = "query",
        };
        _query.Location = new Point(54, 7);
        _query.Width = 850;
        _query.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                        AnchorStyles.Right;
        _query.TextChanged += (_, _) =>
        {
            _debounce.Stop();
            _debounce.Start();
        };
        _query.KeyDown += Query_KeyDown;

        _start.DropDownStyle = ComboBoxStyle.DropDownList;
        _start.Location = new Point(54, 34);
        _start.Width = 280;
        _start.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        _start.Items.AddRange(new object[]
        {
            "Start Search from Trace Start",
            "Start Search from active View",
        });
        _start.SelectedIndex = 0;
        _start.SelectedIndexChanged += (_, _) =>
            RunSearch(preserveSelection: true);

        top.Controls.Add(queryLabel);
        top.Controls.Add(_query);
        top.Controls.Add(_start);

        _split.Dock = DockStyle.Fill;
        _split.Orientation = Orientation.Vertical;

        _results.Dock = DockStyle.Fill;
        _results.View = View.Details;
        _results.FullRowSelect = true;
        _results.MultiSelect = false;
        _results.HideSelection = false;
        _results.GridLines = false;
        _results.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _results.BorderStyle = BorderStyle.FixedSingle;
        _results.Font = new Font("Segoe UI", 8.5f);
        _textColumn.Text = "Text";
        _textColumn.Width = 440;
        _typeColumn.Text = "Type";
        _typeColumn.Width = 84;
        _descColumn.Text = "Description";
        _descColumn.Width = 112;
        _results.Columns.AddRange(new ColumnHeader[]
        {
            _textColumn, _typeColumn, _descColumn,
        });
        // The official Finder shows every match in a virtual list; keep the
        // items on demand so a query that hits most of the trace does not
        // allocate one ListViewItem per record.
        _results.RetrieveVirtualItem += (_, e) =>
        {
            e.Item = e.ItemIndex >= 0 &&
                     e.ItemIndex < _response.Results.Count
                ? BuildResultItem(_response.Results[e.ItemIndex])
                : new ListViewItem("");
        };
        _results.VirtualMode = true;
        _results.Resize += (_, _) => ResizeTextColumn();
        _results.ItemSelectionChanged += (_, _) => OnResultSelectionChanged();
        _results.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ActivateCurrent();
        };

        _split.Panel1.Controls.Add(_results);

        var helpPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
        };
        _help.Dock = DockStyle.Fill;
        _help.Multiline = true;
        _help.ReadOnly = true;
        _help.ScrollBars = ScrollBars.Vertical;
        _help.BorderStyle = BorderStyle.None;
        _help.BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA);
        _help.Font = new Font("Segoe UI", 8.5f);
        _help.WordWrap = true;
        var helpHeader = new Label
        {
            Dock = DockStyle.Top,
            Height = 24,
            Text = "Quick Help",
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0),
            BackColor = Color.FromArgb(0xEE, 0xF2, 0xF6),
        };
        helpPanel.Controls.Add(_help);
        helpPanel.Controls.Add(helpHeader);
        _split.Panel2.Controls.Add(helpPanel);

        var status = new StatusStrip
        {
            SizingGrip = false,
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
        };
        _statusLabel.Spring = true;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        status.Items.Add(_statusLabel);

        Controls.Add(_split);
        Controls.Add(top);
        Controls.Add(status);

        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            RunSearch(preserveSelection: true);
        };
        VisibleChanged += (_, _) =>
        {
            if (!Visible) _debounce.Stop();
            else if (_dirty) RunSearch(preserveSelection: true);
        };

        UpdateHelp(null);
        UpdateStatus();
        ResizeTextColumn();
    }

    /// <summary>Left edge of the Trace View; used by "active View" mode.</summary>
    public double ViewStart
    {
        get => _viewStart;
        set => _viewStart = value;
    }

    public int ResultCount => _response.Results.Count;

    public int TotalMatches => _response.Total;

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        if (string.IsNullOrWhiteSpace(_query.Text))
        {
            ClearResults();
            UpdateStatus();
            return;
        }
        if (Visible)
        {
            RunSearch(preserveSelection: true);
        }
        else
        {
            _dirty = true;
        }
    }

    public void SetQuery(string query)
    {
        _query.Text = query ?? "";
        _debounce.Stop();
        RunSearch(preserveSelection: false);
    }

    /// <summary>Re-runs the active search after a Time Format/Offset change.</summary>
    public void RefreshTimeFormat()
    {
        if (_trace == null || string.IsNullOrWhiteSpace(_query.Text)) return;
        RunSearch(preserveSelection: true);
    }

    public void FocusSearch()
    {
        if (_dirty) RunSearch(preserveSelection: true);
        _query.Focus();
        _query.SelectAll();
    }

    public bool FindNext() => MoveResult(+1);

    public bool FindPrevious() => MoveResult(-1);

    /// <summary>
    /// Mirrors an event/context-switch selection made in the canvas or Event
    /// Log into the Finder list without navigating or re-searching.
    /// </summary>
    public void SyncSelection(TraceSelectionEventArgs selection)
    {
        if (selection == null) return;
        TraceSearchResult match = null;
        if (selection.Source == TraceSelectionSource.Event &&
            selection.Label != null)
        {
            foreach (TraceSearchResult result in _response.Results)
            {
                if (result.Kind != TraceSearchKind.Event) continue;
                if (!SameEvent(result, selection.Label)) continue;
                match = result;
                break;
            }
        }
        else if (selection.Source == TraceSelectionSource.ContextSwitch)
        {
            foreach (TraceSearchResult result in _response.Results)
            {
                if (!result.IsContextSwitch) continue;
                if (Math.Abs(result.Time - selection.Time) > 1e-12) continue;
                match = result;
                break;
            }
        }
        if (match == null) return;

        int index = _response.Results.IndexOf(match);
        if (index < 0 || index == _current) return;
        SelectResult(index, activate: false);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_query.IsHandleCreated)
        {
            SendMessage(_query.Handle, EmSetCueBanner, (IntPtr)1,
                "Enter text to start searching...");
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // SplitContainer validates its minimums against the current width;
        // apply them after the form has its real client size.
        _split.Panel1MinSize = 300;
        _split.Panel2MinSize = 220;
        int max = _split.Width - _split.Panel2MinSize;
        if (max >= _split.Panel1MinSize)
        {
            _split.SplitterDistance = Math.Min(640, max);
        }
        ResizeTextColumn();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // A search can run before the window (and its list handle) exists,
        // e.g. the Quick Finder "D" detach passes the query first. Apply the
        // anchored selection once the virtual list can show it.
        if (_current >= 0) SelectResult(_current, activate: false);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing &&
            Owner != null && !Owner.IsDisposed)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _debounce.Dispose();
        base.Dispose(disposing);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key == Keys.F3)
        {
            if ((keyData & Keys.Shift) != 0) FindPrevious();
            else FindNext();
            return true;
        }
        if (key == Keys.G && (keyData & Keys.Control) != 0)
        {
            GoToTimestampRequested?.Invoke(this, EventArgs.Empty);
            return true;
        }
        if (key == Keys.F && (keyData & Keys.Control) != 0)
        {
            FocusSearch();
            return true;
        }
        if (key == Keys.Escape)
        {
            Hide();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter) return;
        e.SuppressKeyPress = true;
        _debounce.Stop();
        if (_response.Results.Count == 0)
        {
            RunSearch(preserveSelection: false);
        }
        if (_current >= 0) ActivateCurrent();
        else FindNext();
    }

    private static ListViewItem BuildResultItem(TraceSearchResult result)
    {
        var item = new ListViewItem(FormatText(result)) { Tag = result };
        item.SubItems.Add(TypeText(result));
        item.SubItems.Add(DescriptionText(result));
        return item;
    }

    private void RunSearch(bool preserveSelection)
    {
        if (_trace == null)
        {
            ClearResults();
            _statusLabel.Text = "No trace loaded.";
            return;
        }

        TraceSearchResult previous = preserveSelection
            ? CurrentResult()
            : null;
        _response = TraceSearchEngine.Search(_trace, _query.Text, MaxResults);
        _dirty = false;

        _suppressSelection = true;
        _results.BeginUpdate();
        try
        {
            _current = -1;
            if (_results.IsHandleCreated) _results.SelectedIndices.Clear();
            _results.VirtualListSize = _response.Results.Count;
        }
        finally
        {
            _results.EndUpdate();
            _suppressSelection = false;
        }

        int index = previous != null ? FindResultIndex(previous) : -1;
        if (index < 0) index = AnchorIndex();
        if (index >= 0)
        {
            SelectResult(index, activate: false);
        }
        else
        {
            UpdateHelp(null);
        }
        UpdateStatus();
    }

    private bool MoveResult(int delta)
    {
        bool rehydrated = _dirty;
        if (rehydrated || _response.Results.Count == 0)
        {
            RunSearch(preserveSelection: true);
        }
        int count = _response.Results.Count;
        if (count == 0)
        {
            FocusSearch();
            return false;
        }

        int index;
        if (_current < 0)
        {
            index = delta > 0 ? AnchorIndex() : count - 1;
        }
        else if (rehydrated)
        {
            // The search just repopulated the list and selected the anchor;
            // F3 should use that first hit rather than skip it.
            index = delta > 0 ? _current : count - 1;
        }
        else
        {
            index = (_current + delta + count) % count;
        }
        SelectResult(index, activate: true);
        return true;
    }

    private void SelectResult(int index, bool activate)
    {
        if (index < 0 || index >= _response.Results.Count) return;
        _suppressSelection = true;
        try
        {
            if (_results.IsHandleCreated)
            {
                _results.SelectedIndices.Clear();
                _results.SelectedIndices.Add(index);
                _results.EnsureVisible(index);
            }
        }
        finally
        {
            _suppressSelection = false;
        }
        _current = index;
        UpdateHelp(CurrentResult());
        if (activate) ActivateCurrent();
    }

    private void OnResultSelectionChanged()
    {
        if (_suppressSelection) return;
        if (_results.SelectedIndices.Count == 0) return;
        _current = _results.SelectedIndices[0];
        UpdateHelp(CurrentResult());
        ActivateCurrent();
    }

    private void ActivateCurrent()
    {
        TraceSearchResult result = CurrentResult();
        if (result != null) ResultActivated?.Invoke(this, result);
    }

    private TraceSearchResult CurrentResult()
    {
        if (_current < 0 || _current >= _response.Results.Count) return null;
        return _response.Results[_current];
    }

    private int AnchorIndex()
    {
        if (_start.SelectedIndex == 1 && _trace != null &&
            _viewStart > 0)
        {
            int index = _response.Results.FindIndex(
                r => r.Time >= _viewStart);
            if (index >= 0) return index;
        }
        return _response.Results.Count > 0 ? 0 : -1;
    }

    private int FindResultIndex(TraceSearchResult result)
    {
        if (result == null) return -1;
        for (int i = 0; i < _response.Results.Count; i++)
        {
            if (SameResult(_response.Results[i], result)) return i;
        }
        return -1;
    }

    internal static bool SameResult(TraceSearchResult a,
        TraceSearchResult b)
    {
        if (a == null || b == null || a.Kind != b.Kind) return false;
        if (a.SourceId != 0 && b.SourceId != 0)
        {
            return a.SourceId == b.SourceId;
        }
        if (a.Kind == TraceSearchKind.Instance)
        {
            return ReferenceEquals(a.Actor, b.Actor) &&
                   ReferenceEquals(a.Instance, b.Instance);
        }
        if (a.IsContextSwitch && b.IsContextSwitch)
        {
            return Math.Abs(a.Time - b.Time) < 1e-12 &&
                   string.Equals(a.ActorName, b.ActorName,
                       StringComparison.Ordinal);
        }
        return Math.Abs(a.Time - b.Time) < 1e-12 &&
               Math.Abs(a.EndTime - b.EndTime) < 1e-12;
    }

    private static bool SameEvent(TraceSearchResult result,
        TraceEventLabel label)
    {
        if (result.Kind != TraceSearchKind.Event || label == null)
        {
            return false;
        }
        if (result.SourceId != 0 && label.SourceId != 0)
        {
            return result.SourceId == label.SourceId;
        }
        string actor = result.ActorName ?? result.Actor?.Name ?? "";
        return Math.Abs(result.Time - label.Time) < 1e-12 &&
               string.Equals(actor, label.Actor?.Name ?? "",
                   StringComparison.Ordinal);
    }

    private void ClearResults()
    {
        _response = new TraceSearchResponse();
        _suppressSelection = true;
        try
        {
            _results.VirtualListSize = 0;
            if (_results.IsHandleCreated) _results.SelectedIndices.Clear();
        }
        finally
        {
            _suppressSelection = false;
        }
        _current = -1;
        _dirty = true;
        UpdateHelp(null);
    }

    private void UpdateStatus()
    {
        if (string.IsNullOrWhiteSpace(_query.Text))
        {
            _statusLabel.Text = "Enter text to start searching...";
            return;
        }
        if (_response.Total == 0 && _response.Note.Length > 0)
        {
            _statusLabel.Text = _response.Note;
            return;
        }
        string text = $"Found {_response.Total} matches";
        if (_response.Truncated)
        {
            text += $" (showing first {_response.Results.Count})";
        }
        if (_response.Note.Length > 0)
        {
            text += "  ·  " + _response.Note;
        }
        _statusLabel.Text = text;
    }

    private void UpdateHelp(TraceSearchResult result)
    {
        string details = result == null ? "" : "\r\n\r\nSelected:\r\n" +
            Describe(result);
        _help.Text = HelpText + details;
        _help.SelectionLength = 0;
    }

    internal static string Describe(TraceSearchResult result)
    {
        switch (result.Kind)
        {
            case TraceSearchKind.Event:
            {
                string kind = result.IsContextSwitch
                    ? "Context switch"
                    : result.LogEntry != null
                        ? result.LogEntry.Kind.ToString()
                        : result.Event != null
                            ? result.Event.Kind.ToString()
                            : "Event";
                string actor = result.ActorName;
                if (string.IsNullOrEmpty(actor))
                {
                    actor = result.Actor?.Name ?? "";
                }
                string text = result.IsContextSwitch
                    ? $"Context switch on CPU {result.ContextSwitch.Cpu} " +
                      $"to {result.ContextSwitch.To}"
                    : result.LogEntry?.Text ?? result.Event?.Text ?? "";
                return $"Timestamp: {TraceFormat.Clock(result.Time)}\r\n" +
                       $"Actor: {actor}\r\n" +
                       $"Event type: {kind}\r\n\r\n{text}";
            }
            case TraceSearchKind.Instance:
            {
                TraceActor actor = result.Actor;
                TraceInstance instance = result.Instance;
                if (actor == null || instance == null) return "";
                List<TraceInstance> all =
                    TraceInstanceQueries.ForActor(actor);
                TraceInstanceQueries.ExecutionStats(all,
                    out double execMin, out double execAvg,
                    out double execMax);
                TraceInstanceQueries.ResponseStats(all,
                    out double respMin, out double respAvg,
                    out double respMax);
                TraceInstanceQueries.FragmentationStats(all,
                    out int fragMin, out double fragAvg, out int fragMax);
                return $"Actor: {actor.Name}\r\n" +
                       $"Instance: {instance.Index + 1} of {all.Count}\r\n" +
                       $"Start: {TraceFormat.Clock(instance.Start)}\r\n" +
                       $"End: {TraceFormat.Clock(instance.End)}\r\n" +
                       $"Execution: {TraceFormat.Duration(instance.Execution)}\r\n" +
                       $"Response: {TraceFormat.Duration(instance.Response)}\r\n" +
                       $"Fragmentation: {instance.Fragmentation}\r\n\r\n" +
                       $"Actor execution min/avg/max: " +
                       $"{TraceFormat.Duration(execMin)} / " +
                       $"{TraceFormat.Duration(execAvg)} / " +
                       $"{TraceFormat.Duration(execMax)}\r\n" +
                       $"Actor response min/avg/max: " +
                       $"{TraceFormat.Duration(respMin)} / " +
                       $"{TraceFormat.Duration(respAvg)} / " +
                       $"{TraceFormat.Duration(respMax)}\r\n" +
                       $"Actor fragments min/avg/max: " +
                       $"{fragMin} / {fragAvg:0.##} / {fragMax}";
            }
            case TraceSearchKind.Timestamp:
                return $"Timestamp: {TraceFormat.Clock(result.Time)}";
            case TraceSearchKind.Interval:
                return $"Interval: {TraceFormat.Clock(result.Time)} - " +
                       $"{TraceFormat.Clock(result.EndTime)}\r\n" +
                       $"Length: {TraceFormat.Duration(
                           result.EndTime - result.Time)}";
            default:
                return "";
        }
    }

    internal static string FormatText(TraceSearchResult result)
    {
        string clock = TraceFormat.Clock(result.Time);
        switch (result.Kind)
        {
            case TraceSearchKind.Event:
            {
                string text = result.IsContextSwitch
                    ? $"Context switch on CPU {result.ContextSwitch.Cpu} " +
                      $"to {result.ContextSwitch.To}"
                    : result.LogEntry?.Text ?? result.Event?.Text ?? "";
                if (string.IsNullOrWhiteSpace(text))
                {
                    text = result.Event?.Kind.ToString() ?? "Event";
                }
                return $"[{clock}] {text}";
            }
            case TraceSearchKind.Instance:
            {
                string actor = result.Actor?.Name ?? result.ActorName;
                int number = result.Instance != null
                    ? result.Instance.Index + 1
                    : 0;
                return $"[{clock}] {actor} instance {number}";
            }
            case TraceSearchKind.Timestamp:
                return $"[{clock}] Timestamp";
            case TraceSearchKind.Interval:
                return $"[{clock}] - " +
                       $"[{TraceFormat.Clock(result.EndTime)}] Interval";
            default:
                return "";
        }
    }

    internal static string TypeText(TraceSearchResult result) =>
        result.Kind switch
        {
            TraceSearchKind.Event => "Event",
            TraceSearchKind.Instance => "Instance",
            TraceSearchKind.Timestamp => "Timestamp",
            TraceSearchKind.Interval => "Interval",
            _ => "",
        };

    internal static string DescriptionText(TraceSearchResult result) =>
        result.Kind switch
        {
            TraceSearchKind.Event => result.IsContextSwitch
                ? "(context switch)" : "(event)",
            TraceSearchKind.Instance => "(actor instance)",
            TraceSearchKind.Timestamp => "(time)",
            TraceSearchKind.Interval => "(interval)",
            _ => "",
        };

    private void ResizeTextColumn()
    {
        // ListView's ClientSize still includes the vertical scrollbar; leave
        // room for it so the three columns never force a horizontal bar.
        int width = _results.ClientSize.Width - _typeColumn.Width -
                    _descColumn.Width -
                    SystemInformation.VerticalScrollBarWidth - 6;
        _textColumn.Width = Math.Max(200, width);
    }

    internal const string HelpText =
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
        "Keys:\r\n" +
        "  F3 / Shift+F3  Next / previous result\r\n" +
        "  Enter  Go to result\r\n" +
        "  Ctrl+G  Go to timestamp\r\n" +
        "  Esc  Close Finder";
}
