using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Newtonsoft.Json;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

public sealed class TraceViewDocument : DockContent
{
    public TraceViewerBox Viewer { get; }
    public NavigationBar NavigationBar { get; }

    public TraceViewDocument()
    {
        Text = "Trace View - Vertical";
        TabText = "Trace View - Vertical";
        HideOnClose = true;
        // The VS2013 document strip always paints an X on the active tab;
        // the main view now honours it (HideOnClose) and reopens from Views.
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(4);
        Viewer = new TraceViewerBox { Dock = DockStyle.Fill };
        Controls.Add(Viewer);
        NavigationBar = new NavigationBar(Viewer)
        {
            Dock = DockStyle.Bottom,
            Height = 52,
        };
        Controls.Add(NavigationBar);
    }

    protected override string GetPersistString() => "TraceView";
}

public sealed class CpuLoadDocument : DockContent
{
    private readonly ToolStripSplitButton _syncButton;
    private readonly ToolStripMenuItem _syncWithTraceItem;

    public CpuLoadPanel Panel { get; }

    /// <summary>Official Sync > Reset all views to default View Port.</summary>
    public event EventHandler ResetAllViewsRequested;

    public CpuLoadDocument()
    {
        Text = "CPU Load Graphs";
        TabText = "CPU Load Graphs";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(2);

        // Compact official toolbar: Sync split button (toggle + menu),
        // Resolution presets and the data-source combo ("CPU 0"; per-CPU
        // "All CPUs" awaits multicore).
        var toolbar = new ToolStrip
        {
            Dock = DockStyle.Top,
            GripStyle = ToolStripGripStyle.Hidden,
            Font = new Font("Segoe UI", 8.5f),
            Padding = new Padding(4, 1, 2, 1),
            RenderMode = ToolStripRenderMode.System,
        };
        _syncButton = new ToolStripSplitButton("Sync")
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            ToolTipText = "Sync the time range with the Trace View",
        };
        _syncButton.ButtonClick += (_, _) => SetSync(!Panel.SyncToView);
        _syncWithTraceItem = new ToolStripMenuItem("Sync with Trace View")
        {
            CheckOnClick = false,
            Checked = true,
        };
        _syncWithTraceItem.Click += (_, _) =>
            SetSync(!_syncWithTraceItem.Checked);
        var reset = new ToolStripMenuItem(
            "Reset all views to default View Port", null,
            (_, _) => ResetAllViewsRequested?.Invoke(this,
                EventArgs.Empty));
        _syncButton.DropDownItems.AddRange(new ToolStripItem[]
        {
            _syncWithTraceItem, new ToolStripSeparator(), reset,
        });
        _syncButton.DropDownOpening += (_, _) =>
            _syncWithTraceItem.Checked = Panel.SyncToView;

        var resolution = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 104,
            Font = new Font("Segoe UI", 8.5f),
        };
        foreach (string name in CpuLoadPanel.ResolutionNames)
        {
            resolution.Items.Add(name);
        }
        resolution.SelectedIndex = 2;
        resolution.SelectedIndexChanged += (_, _) =>
        {
            if (resolution.SelectedIndex >= 0)
            {
                Panel.Resolution = CpuLoadPanel.ResolutionValues[
                    resolution.SelectedIndex];
            }
        };

        var source = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 82,
            Font = new Font("Segoe UI", 8.5f),
        };
        source.Items.Add("CPU 0");
        source.SelectedIndex = 0;
        source.Enabled = false;

        toolbar.Items.Add(_syncButton);
        toolbar.Items.Add(new ToolStripControlHost(resolution)
        {
            ToolTipText = "Resolution",
            Margin = new Padding(6, 1, 4, 1),
        });
        toolbar.Items.Add(new ToolStripControlHost(source)
        {
            ToolTipText = "CPU Load Graph",
            Margin = new Padding(0, 1, 0, 1),
        });

        Panel = new CpuLoadPanel { Dock = DockStyle.Fill };
        Controls.Add(Panel);
        Controls.Add(toolbar);
        SetSync(true);
    }

    private void SetSync(bool enabled)
    {
        Panel.SyncToView = enabled;
        _syncWithTraceItem.Checked = enabled;
        // ToolStripSplitButton has no Checked state; use the official-style
        // pressed highlight while synced.
        _syncButton.BackColor = enabled
            ? SystemColors.Highlight
            : Color.Transparent;
        _syncButton.ForeColor = enabled
            ? SystemColors.HighlightText
            : SystemColors.ControlText;
    }

    protected override string GetPersistString() => "CPU";
}

public sealed class StackUsageDocument : DockContent
{
    public StackUsagePanel Panel { get; }

    private readonly ToolStripTextBox _range = new();
    private readonly ToolStripButton _sync = new();

    public StackUsageDocument()
    {
        Text = "Stack Usage - Unused Stack";
        TabText = "Stack Usage - Unused Stack";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(2);

        var tools = new ToolStrip
        {
            Dock = DockStyle.Top,
            GripStyle = ToolStripGripStyle.Hidden,
            BackColor = Color.White,
            Padding = new Padding(2, 2, 2, 2),
            ImageScalingSize = new Size(16, 16),
            RenderMode = ToolStripRenderMode.System,
        };
        var zoomOut = new ToolStripButton(null,
            IconFactory.Create(IconFactory.Kind.ZoomOut))
        {
            ToolTipText = "Zoom Out",
        };
        zoomOut.Click += (_, _) => Panel.ZoomOut();
        var zoomIn = new ToolStripButton(null,
            IconFactory.Create(IconFactory.Kind.ZoomIn))
        {
            ToolTipText = "Zoom In",
        };
        zoomIn.Click += (_, _) => Panel.ZoomIn();
        _range.ReadOnly = true;
        _range.AutoSize = false;
        _range.Width = 230;
        _range.ToolTipText = "Visible time range";
        _sync.Text = "Sync";
        _sync.CheckOnClick = true;
        _sync.Checked = true;
        _sync.ToolTipText = "Sync the time range with the Trace View";
        _sync.CheckedChanged += (_, _) =>
        {
            Panel.SyncToView = _sync.Checked;
            UpdateRange();
        };
        var view = new ToolStripDropDownButton("View");
        var fit = new ToolStripMenuItem("Fit Full Trace");
        fit.Click += (_, _) => Panel.FitToFull();
        var syncItem = new ToolStripMenuItem("Sync with Trace View")
        {
            CheckOnClick = true,
            Checked = true,
        };
        syncItem.Click += (_, _) => _sync.Checked = syncItem.Checked;
        view.DropDownItems.Add(fit);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(syncItem);
        view.DropDownOpening += (_, _) =>
            syncItem.Checked = _sync.Checked;
        tools.Items.Add(zoomOut);
        tools.Items.Add(zoomIn);
        tools.Items.Add(_range);
        tools.Items.Add(_sync);
        tools.Items.Add(view);

        Panel = new StackUsagePanel { Dock = DockStyle.Fill };
        Panel.RangeChanged += (_, _) => UpdateRange();
        Controls.Add(Panel);
        Controls.Add(tools);
        UpdateRange();
    }

    protected override string GetPersistString() => "StackUsage";

    public void RefreshTimeFormat()
    {
        UpdateRange();
        Panel.Invalidate();
    }

    private void UpdateRange()
    {
        if (Panel.RangeEnd > Panel.RangeStart)
        {
            _range.Text = TraceFormat.Clock(Panel.RangeStart) +
                          " - " + TraceFormat.Clock(Panel.RangeEnd);
        }
        else
        {
            _range.Text = "";
        }
    }
}

public sealed class EventLogPanel : DockContent
{
    private readonly DataGridView _grid = new();
    private readonly TextBox _filter = new();
    private readonly ComboBox _kind = new();
    private readonly DataGridViewTextBoxColumn _timestampColumn = new();
    private readonly DataGridViewTextBoxColumn _actorColumn = new();
    private readonly DataGridViewTextBoxColumn _cpuColumn = new();
    private readonly DataGridViewTextBoxColumn _textColumn = new();
    private readonly List<LogRow> _all = new();
    private readonly List<LogRow> _visible = new();
    private readonly EventLogFilterState _advancedState = new();
    private List<Regex> _includeRegexes = new();
    private List<Regex> _excludeRegexes = new();
    private double? _excludeBefore;
    private double? _excludeAfter;
    private EventLogFilterForm _advancedForm;
    private DemoTrace _trace;
    private bool _populating;
    private bool _showStartEnd = true;
    private bool _showEventTypeMarker = true;
    private bool _showActorMarker = true;
    private readonly CheckBox _userEventsButton = new();
    private readonly CheckBox _serviceButton = new();
    private readonly CheckBox _infoButton = new();
    private readonly Button _applyFilterButton = new();
    private readonly ToolTip _categoryTip = new();
    private bool _syncingCategoryButtons;
    private string _appliedQuickText = "";

    public event EventHandler<TraceEventLabel> EventActivated;

    /// <summary>Raised for a synthesized context-switch row.</summary>
    public event EventHandler<ContextSwitchRow> ContextSwitchActivated;

    /// <summary>Raised when a Trace Start/End boundary row is activated.</summary>
    public event EventHandler<double> TimeActivated;

    /// <summary>
    /// Official "Sync on Click" (default ON): clicking a row selects the
    /// event in the Trace View and navigates to it.
    /// </summary>
    public bool SyncOnClick { get; set; } = true;

    /// <summary>
    /// Shared Filter panel state. Set once by MainForm before the first trace
    /// is loaded; <see cref="RefreshView"/> re-applies it after a change.
    /// </summary>
    public TraceFilter Filter { get; set; }

    public EventLogPanel()
    {
        Text = "Event Log";
        TabText = "Event Log";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;

        var header = new Panel { Dock = DockStyle.Top, Height = 30 };
        var title = new Label
        {
            Text = "EVENT LOG",
            AutoSize = true,
            Location = new Point(8, 8),
            ForeColor = Color.FromArgb(0x6B, 0x72, 0x80),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
        };
        _kind.DropDownStyle = ComboBoxStyle.DropDownList;
        _kind.Items.AddRange(new object[]
        {
            "All events", "Context", "Kernel / service", "User events", "ISR",
        });
        _kind.SelectedIndex = 0;
        _kind.Width = 130;
        _kind.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _kind.Location = new Point(Width - 140, 4);
        _kind.SelectedIndexChanged += (_, _) => ApplyFilter();

        _filter.Width = 220;
        _filter.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _filter.Location = new Point(Width - 370, 5);
        _filter.TextChanged += (_, _) =>
        {
            // Official quick filter is applied explicitly (Apply button or
            // Enter), not on every keystroke.
            _applyFilterButton.Enabled = !string.Equals(
                _filter.Text.Trim(), _appliedQuickText,
                StringComparison.Ordinal);
        };
        _filter.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ApplyQuickFilter();
        };

        _applyFilterButton.Text = "Apply";
        _applyFilterButton.Width = 56;
        _applyFilterButton.Height = 24;
        _applyFilterButton.Anchor = AnchorStyles.Top |
                                    AnchorStyles.Right;
        _applyFilterButton.Location = new Point(Width - 140, 3);
        _applyFilterButton.Enabled = false;
        _applyFilterButton.Click += (_, _) => ApplyQuickFilter();

        var advanced = new Button
        {
            Text = "Advanced",
            Width = 84,
            Height = 24,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(Width - 92, 3),
        };
        advanced.Click += (_, _) => ShowAdvancedFilter();

        ConfigureCategoryButton(_userEventsButton, "User Events", 90,
            "Show or hide user events");
        ConfigureCategoryButton(_serviceButton, "Service", 182,
            "Show or hide service calls");
        ConfigureCategoryButton(_infoButton, "Info Events", 274,
            "Show or hide info/notice events");
        _userEventsButton.CheckedChanged += (_, _) =>
            ToggleCategory("User events", _userEventsButton.Checked);
        _serviceButton.CheckedChanged += (_, _) =>
            ToggleCategory("Service", _serviceButton.Checked);
        _infoButton.CheckedChanged += (_, _) =>
            ToggleCategory("Info / notice", _infoButton.Checked);

        header.Controls.Add(title);
        header.Controls.Add(_userEventsButton);
        header.Controls.Add(_serviceButton);
        header.Controls.Add(_infoButton);
        header.Controls.Add(_filter);
        header.Controls.Add(_applyFilterButton);
        header.Controls.Add(_kind);
        header.Controls.Add(advanced);
        header.Resize += (_, _) =>
        {
            advanced.Left = Math.Max(120,
                header.Width - 8 - advanced.Width);
            _kind.Left = Math.Max(120,
                advanced.Left - 10 - _kind.Width);
            _applyFilterButton.Left = Math.Max(120,
                _kind.Left - 6 - _applyFilterButton.Width);
            _filter.Left = Math.Max(120,
                _applyFilterButton.Left - 4 - _filter.Width);
            // The official quick category buttons sit between the title and
            // the right-hand search controls; hide them when the dock is too
            // narrow to avoid overlapping the filter box.
            bool showCategories = _filter.Left >= 370;
            _userEventsButton.Visible = showCategories;
            _serviceButton.Visible = showCategories;
            _infoButton.Visible = showCategories;
        };

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.AllowUserToOrderColumns = false;
        _grid.ReadOnly = true;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B);
        _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        _grid.DefaultCellStyle.Font = new Font("Segoe UI", 8.5f);
        _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(0xCC, 0xE4, 0xFF);
        _grid.DefaultCellStyle.SelectionForeColor = Color.Black;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _timestampColumn.HeaderText = "Timestamp";
        _timestampColumn.Width = 90;
        _timestampColumn.MinimumWidth = 80;
        _timestampColumn.FillWeight = 11;
        _timestampColumn.SortMode = DataGridViewColumnSortMode.NotSortable;
        _actorColumn.HeaderText = "Actor";
        _actorColumn.Width = 180;
        _actorColumn.MinimumWidth = 120;
        _actorColumn.FillWeight = 20;
        _actorColumn.SortMode = DataGridViewColumnSortMode.NotSortable;
        _cpuColumn.HeaderText = "CPU";
        _cpuColumn.Width = 50;
        _cpuColumn.MinimumWidth = 40;
        _cpuColumn.FillWeight = 6;
        _cpuColumn.SortMode = DataGridViewColumnSortMode.NotSortable;
        _textColumn.HeaderText = "Event Text";
        _textColumn.MinimumWidth = 240;
        _textColumn.FillWeight = 63;
        _textColumn.SortMode = DataGridViewColumnSortMode.NotSortable;
        _grid.Columns.Add(_timestampColumn);
        _grid.Columns.Add(_actorColumn);
        _grid.Columns.Add(_cpuColumn);
        _grid.Columns.Add(_textColumn);

        // Live streaming can produce tens of thousands of rows per second;
        // materializing them as DataGridView rows froze the UI. Render the
        // filtered list on demand instead, like Tracealyzer's event log.
        _grid.VirtualMode = true;
        _grid.CellValueNeeded += Grid_CellValueNeeded;
        _grid.CellFormatting += Grid_CellFormatting;
        _grid.CellPainting += Grid_CellPainting;
        _grid.SelectionChanged += (_, _) => RaiseSelection();
        // Official double-click only activates when Sync on Click is off
        // (Application.decompiled.cs:285598); otherwise the single click
        // already selected and navigated.
        _grid.CellDoubleClick += (_, e) =>
        {
            if (SyncOnClick || e.RowIndex < 0) return;
            ActivateRow(e.RowIndex);
        };

        Controls.Add(_grid);
        Controls.Add(header);
    }

    protected override string GetPersistString() => "EventLog";

    public int VisibleRowCount => _visible.Count;

    public int TotalRowCount => _all.Count;

    /// <summary>
    /// Exports the currently filtered rows using the Event Log's visible
    /// columns. CSV gets RFC-style quoting; text uses tab separators.
    /// </summary>
    public int Export(string path)
    {
        bool csv = path.EndsWith(".csv",
            StringComparison.OrdinalIgnoreCase);
        using var writer = new StreamWriter(path, false,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var header = new List<string>();
        if (ShowTimestamps) header.Add("Timestamp");
        if (ShowActor) header.Add("Actor");
        if (ShowCpu) header.Add("CPU");
        header.Add("Event Text");
        WriteExportLine(writer, header, csv);

        foreach (LogRow row in _visible)
        {
            var fields = new List<string>();
            if (ShowTimestamps) fields.Add(TraceFormat.Clock(row.Time));
            if (ShowActor) fields.Add(row.Actor);
            if (ShowCpu)
            {
                fields.Add(row.IsTraceBoundary ? "" : row.Cpu.ToString());
            }
            fields.Add(row.Text);
            WriteExportLine(writer, fields, csv);
        }
        return _visible.Count;
    }

    private static void WriteExportLine(TextWriter writer,
        IList<string> fields, bool csv)
    {
        if (csv)
        {
            var quoted = new string[fields.Count];
            for (int i = 0; i < fields.Count; i++)
            {
                string value = fields[i] ?? "";
                quoted[i] = "\"" + value.Replace("\"", "\"\"") + "\"";
            }
            writer.WriteLine(string.Join(",", quoted));
        }
        else
        {
            writer.WriteLine(string.Join("\t", fields.ToArray()));
        }
    }

    public bool ShowTimestamps
    {
        get => _timestampColumn.Visible;
        set => _timestampColumn.Visible = value;
    }

    public bool ShowActor
    {
        get => _actorColumn.Visible;
        set => _actorColumn.Visible = value;
    }

    public bool ShowCpu
    {
        get => _cpuColumn.Visible;
        set => _cpuColumn.Visible = value;
    }

    /// <summary>Official "Show Start and End of Trace" entries.</summary>
    public bool ShowStartEnd
    {
        get => _showStartEnd;
        set
        {
            if (_showStartEnd == value) return;
            _showStartEnd = value;
            ApplyFilter();
        }
    }

    /// <summary>Official event-type color marker in the Event Text cell.</summary>
    public bool ShowEventTypeMarker
    {
        get => _showEventTypeMarker;
        set
        {
            if (_showEventTypeMarker == value) return;
            _showEventTypeMarker = value;
            _grid.Invalidate();
        }
    }

    /// <summary>
    /// Official actor color marker. It is drawn in the Event Text cell only
    /// when the Actor column is hidden (otherwise the Actor column carries it).
    /// </summary>
    public bool ShowActorMarker
    {
        get => _showActorMarker;
        set
        {
            if (_showActorMarker == value) return;
            _showActorMarker = value;
            _grid.Invalidate();
        }
    }

    public List<TraceActor> ActorList =>
        _trace?.Actors ?? new List<TraceActor>();

    /// <summary>User-event channels in the retained log for Sources tree.</summary>
    public IEnumerable<string> UserEventChannels =>
        _trace == null
            ? Enumerable.Empty<string>()
            : _trace.Log
                .Where(entry => entry.Kind == EventKind.UserEvent &&
                    !string.IsNullOrEmpty(entry.Channel))
                .Select(entry => entry.Channel)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Snapshot of the applied advanced filter for the dialog.</summary>
    public EventLogFilterState AdvancedFilterState =>
        _advancedState.Clone();

    /// <summary>
    /// Validates and applies the advanced filter. Invalid regexes or
    /// timestamps leave the previous filter in place and return the error
    /// text for the dialog's status line.
    /// </summary>
    public bool ApplyAdvancedFilter(EventLogFilterState state,
        out string error)
    {
        error = null;
        if (state == null) return false;

        List<Regex> include = CompilePatterns(
            state.IncludePatterns, "include", out error);
        if (error != null) return false;
        List<Regex> exclude = CompilePatterns(
            state.ExcludePatterns, "exclude", out error);
        if (error != null) return false;

        if (!TryParseOptionalTime(state.ExcludeBefore,
                out double? before, out error))
        {
            return false;
        }
        if (!TryParseOptionalTime(state.ExcludeAfter,
                out double? after, out error))
        {
            return false;
        }
        if (before.HasValue && after.HasValue &&
            before.Value > after.Value)
        {
            error = "Exclude before must not be after exclude after.";
            return false;
        }

        _advancedState.CopyFrom(state);
        _includeRegexes = include;
        _excludeRegexes = exclude;
        _excludeBefore = before;
        _excludeAfter = after;
        ApplyFilter();
        SyncCategoryButtons();
        return true;
    }

    /// <summary>
    /// Toggles one of the official header categories (User events / Service /
    /// Info / notice) while keeping the rest of the advanced filter intact.
    /// </summary>
    public bool SetCategoryVisible(string category, bool visible)
    {
        EventLogFilterState state = _advancedState.Clone();
        bool changed = visible
            ? state.HiddenCategories.Remove(category)
            : state.HiddenCategories.Add(category);
        if (!changed)
        {
            SyncCategoryButtons();
            return true;
        }
        return ApplyAdvancedFilter(state, out _);
    }

    private void ToggleCategory(string category, bool visible)
    {
        if (_syncingCategoryButtons) return;
        SetCategoryVisible(category, visible);
    }

    private void SyncCategoryButtons()
    {
        _syncingCategoryButtons = true;
        try
        {
            _userEventsButton.Checked =
                !_advancedState.HiddenCategories.Contains("User events");
            _serviceButton.Checked =
                !_advancedState.HiddenCategories.Contains("Service");
            _infoButton.Checked =
                !_advancedState.HiddenCategories.Contains("Info / notice");
        }
        finally
        {
            _syncingCategoryButtons = false;
        }
    }

    private void ConfigureCategoryButton(CheckBox button, string text,
        int x, string tooltip)
    {
        button.Text = text;
        button.Appearance = Appearance.Button;
        button.AutoSize = false;
        button.Size = new Size(88, 24);
        button.Location = new Point(x, 3);
        button.TextAlign = ContentAlignment.MiddleCenter;
        button.Checked = true;
        button.FlatStyle = FlatStyle.System;
        button.Visible = false;
        _categoryTip.SetToolTip(button, tooltip);
    }

    /// <summary>Opens the modeless Event Log Filter window (Events menu).</summary>
    public void OpenAdvancedFilter() => ShowAdvancedFilter();

    private void ShowAdvancedFilter()
    {
        if (_advancedForm == null || _advancedForm.IsDisposed)
        {
            _advancedForm = new EventLogFilterForm(this);
            _advancedForm.FormClosed += (_, _) => _advancedForm = null;
            Form owner = FindForm();
            if (owner != null) _advancedForm.Show(owner);
            else _advancedForm.Show();
        }
        else
        {
            _advancedForm.Activate();
        }
    }

    private static List<Regex> CompilePatterns(string text,
        string label, out string error)
    {
        error = null;
        var regexes = new List<Regex>();
        if (string.IsNullOrWhiteSpace(text)) return regexes;

        string[] lines = text.Replace("\r\n", "\n")
            .Replace('\r', '\n').Split('\n');
        foreach (string line in lines)
        {
            string pattern = line.Trim();
            if (pattern.Length == 0) continue;
            try
            {
                regexes.Add(new Regex(pattern,
                    RegexOptions.Compiled |
                    RegexOptions.IgnoreCase |
                    RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(250)));
            }
            catch (ArgumentException ex)
            {
                error = $"Invalid {label} regex '{pattern}': {ex.Message}";
                return regexes;
            }
        }
        return regexes;
    }

    private static bool TryParseOptionalTime(string text,
        out double? value, out string error)
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TraceFormat.TryParseClock(text, out double seconds))
        {
            error = "Invalid timestamp '" + text +
                    "'. Use m:ss.fff.uuu or seconds.";
            return false;
        }
        value = seconds;
        return true;
    }

    public void SetTrace(DemoTrace trace, bool followTail = false)
    {
        bool wasAtBottom = IsScrolledToBottom();
        // A live refresh rebuilds every row object; carry the selected row
        // over by source id / timestamp (official refresh keeps the row).
        LogRow previous = followTail ? SelectedRow() : null;
        _trace = trace;
        if (_advancedForm != null && !_advancedForm.IsDisposed)
        {
            _advancedForm.RefreshActors(_trace?.Actors);
        }
        _all.Clear();
        if (trace == null)
        {
            ApplyFilter();
            return;
        }

        // Official synthetic boundary entries (e3.b / e3.a); they sort with
        // the event stream and are controlled by Show Start and End.
        _all.Add(new LogRow
        {
            Time = trace.Start,
            Text = "=== Trace Start ===",
            Category = "Trace",
            IsTraceBoundary = true,
            IsTraceStart = true,
        });
        _all.Add(new LogRow
        {
            Time = trace.End,
            Text = "=== Trace End ===",
            Category = "Trace",
            IsTraceBoundary = true,
            IsTraceEnd = true,
        });

        foreach (var cs in trace.ContextSwitches)
        {
            _all.Add(new LogRow
            {
                Time = cs.Time,
                Actor = cs.ToActor?.Name ?? cs.To,
                Text = $"Context switch on CPU {cs.Cpu} to {cs.To}",
                Category = "Context",
                Cpu = cs.Cpu,
                IsContext = true,
                Context = cs,
            });
        }
        if (trace.Log.Count > 0)
        {
            // Full event stream: every record, independent of the Trace View
            // label budget.
            foreach (var entry in trace.Log)
            {
                _all.Add(new LogRow
                {
                    Time = entry.Time,
                    Actor = entry.ActorName,
                    Text = entry.Text,
                    Category = entry.Category,
                    Cpu = entry.Cpu,
                    Entry = entry,
                    Kind = entry.Kind,
                });
            }
        }
        else
        {
            foreach (var ev in trace.Events)
            {
                _all.Add(new LogRow
                {
                    Time = ev.Time,
                    Actor = ev.Actor.Name,
                    Text = ev.Text,
                    Category = ev.Kind == EventKind.UserEvent
                        ? "User events" : "Kernel / service",
                    Event = ev,
                    Kind = ev.Kind,
                });
            }
        }
        _all.Sort(CompareLogRows);
        ApplyFilter();
        if (previous != null)
        {
            int index = _visible.FindIndex(r => SameRow(r, previous));
            if (index >= 0) SelectRow(index, ensureVisible: false);
        }
        if (followTail || wasAtBottom) ScrollToBottom();
        if (previous == null && _grid.IsHandleCreated)
        {
            BeginInvoke(new Action(() =>
            {
                if (_grid.IsDisposed) return;
                _grid.ClearSelection();
                _grid.CurrentCell = null;
            }));
        }
    }

    private static int CompareLogRows(LogRow a, LogRow b)
    {
        int time = a.Time.CompareTo(b.Time);
        if (time != 0) return time;
        return BoundaryRank(a).CompareTo(BoundaryRank(b));
    }

    /// <summary>Start precedes same-time events; End follows them.</summary>
    private static int BoundaryRank(LogRow row) =>
        row.IsTraceStart ? -1 : row.IsTraceEnd ? 1 : 0;

    private bool IsScrolledToBottom()
    {
        // An empty grid must not count as "at the bottom": a freshly loaded
        // file should start at its first event, not its last.
        if (_grid.RowCount == 0 || _grid.FirstDisplayedScrollingRowIndex < 0)
        {
            return false;
        }
        return _grid.FirstDisplayedScrollingRowIndex +
               _grid.DisplayedRowCount(false) >= _grid.RowCount - 1;
    }

    private void ScrollToBottom()
    {
        if (_grid.RowCount == 0) return;
        // During a live update the grid can briefly be unlaid/layout-hidden
        // (for example while another modal dialog is open). Setting the row
        // index then throws "No room is available to display rows."
        if (!_grid.IsHandleCreated) return;
        int displayed = _grid.DisplayedRowCount(false);
        if (displayed <= 0) return;
        int index = Math.Max(0, _grid.RowCount - displayed);
        if (_grid.FirstDisplayedScrollingRowIndex != index)
        {
            try
            {
                _grid.FirstDisplayedScrollingRowIndex = index;
            }
            catch (InvalidOperationException)
            {
                // Layout can change between the check and the setter.
            }
        }
    }

    /// <summary>
    /// Re-applies the current Event Log filter and the shared Filter panel
    /// state without rebuilding the row source.
    /// </summary>
    public void RefreshView() => ApplyFilter();

    /// <summary>Applies the pending quick text filter (official Apply).</summary>
    public void ApplyQuickFilter()
    {
        _appliedQuickText = _filter.Text.Trim();
        _applyFilterButton.Enabled = false;
        ApplyFilter();
    }

    /// <summary>
    /// Selects and reveals the row backing a Trace View event. Rows that are
    /// filtered out or no longer retained leave the current selection alone
    /// (official EventLogContent.a(acx), Application.decompiled.cs:282114).
    /// </summary>
    public bool SelectEventRow(TraceEventLabel label)
    {
        if (label == null || _visible.Count == 0) return false;
        int lo = 0, hi = _visible.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_visible[mid].Time < label.Time) lo = mid + 1;
            else hi = mid - 1;
        }
        for (int i = lo; i < _visible.Count; i++)
        {
            LogRow row = _visible[i];
            if (row.Time > label.Time + 5e-9) break;
            bool match = ReferenceEquals(row.Event, label) ||
                (label.SourceId != 0 &&
                 (row.Event?.SourceId == label.SourceId ||
                  row.Entry?.SourceId == label.SourceId));
            if (!match) continue;
            if (_grid.SelectedRows.Count == 1 &&
                _grid.SelectedRows[0].Index == i)
            {
                return true;
            }
            SelectRow(i, ensureVisible: true);
            return true;
        }
        return false;
    }

    /// <summary>Timestamp of the top displayed row (official e5).</summary>
    public double? TopRowTime
    {
        get
        {
            int index = _grid.FirstDisplayedScrollingRowIndex;
            return index >= 0 && index < _visible.Count
                ? _visible[index].Time
                : (double?)null;
        }
    }

    /// <summary>Selects the first row at/after a time and activates it (official e4).</summary>
    public bool SelectRowAtTime(double time, bool ensureVisible)
    {
        if (_visible.Count == 0) return false;
        int lo = 0, hi = _visible.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_visible[mid].Time < time) lo = mid + 1;
            else hi = mid - 1;
        }
        if (lo >= _visible.Count) return false;
        SelectRow(lo, ensureVisible);
        ActivateRow(lo);
        return true;
    }

    private void ApplyFilter()
    {
        string text = _appliedQuickText;
        string kind = _kind.SelectedItem as string ?? "All events";
        int top = _grid.RowCount > 0
            ? _grid.FirstDisplayedScrollingRowIndex
            : -1;
        LogRow previous = SelectedRow();
        _populating = true;
        try
        {
            _visible.Clear();
            foreach (var row in _all)
            {
                // Trace Start/End are structural markers, not actor events;
                // they bypass the quick/advanced filters while enabled.
                if (row.IsTraceBoundary)
                {
                    if (ShowStartEnd) _visible.Add(row);
                    continue;
                }
                if (kind == "Context" && row.Category != "Context") continue;
                if (kind == "Kernel / service" && row.Category != "Kernel / service") continue;
                if (kind == "User events" && row.Category != "User events") continue;
                if (kind == "ISR" &&
                    row.Event?.Actor?.IsIsr != true &&
                    row.Entry?.Actor?.IsIsr != true)
                {
                    continue;
                }
                if (Filter != null)
                {
                    if (row.IsContext)
                    {
                        if (!Filter.IsContextSwitchVisible(row.Context)) continue;
                    }
                    else
                    {
                        if (!Filter.IsActorVisible(row.ActorRef)) continue;
                        if (!Filter.IsCategoryVisible(
                            TraceFilter.CategoryOf(row.Kind)))
                        {
                            continue;
                        }
                        string objectKey = row.Entry?.ObjectKey ??
                            row.Event?.ObjectKey ?? "";
                        if (!Filter.IsObjectVisible(objectKey)) continue;
                        string channel = row.Entry?.Channel ??
                            row.Event?.Channel ?? "";
                        if (!Filter.IsChannelVisible(channel)) continue;
                    }
                }
                if (text.Length > 0 &&
                    row.Actor.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 &&
                    row.Text.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                if (IsAdvancedFilteredOut(row)) continue;

                _visible.Add(row);
            }

            // In virtual mode the grid only asks for the cells it paints;
            // do not create a row object per log entry.
            _grid.RowCount = 0;
            _grid.RowCount = _visible.Count;
            if (top >= 0 && _grid.RowCount > 0)
            {
                _grid.FirstDisplayedScrollingRowIndex =
                    Math.Min(top, _grid.RowCount - 1);
            }
            // Keep the selected row across filter changes while it is still
            // in the filtered model (official refresh does the same).
            int restore = previous != null ? _visible.IndexOf(previous) : -1;
            if (restore >= 0)
            {
                SelectRow(restore, ensureVisible: false);
            }
            else
            {
                _grid.ClearSelection();
            }
            _grid.Invalidate();
        }
        finally
        {
            _populating = false;
        }
    }

    private bool IsAdvancedFilteredOut(LogRow row)
    {
        if (_excludeBefore.HasValue &&
            row.Time < _excludeBefore.Value)
        {
            return true;
        }
        if (_excludeAfter.HasValue &&
            row.Time > _excludeAfter.Value)
        {
            return true;
        }
        if (_advancedState.HiddenCategories.Contains(
                AdvancedCategory(row)))
        {
            return true;
        }
        string actor = AdvancedActor(row);
        if (!string.IsNullOrEmpty(actor) &&
            _advancedState.HiddenActors.Contains(actor))
        {
            return true;
        }
        string channel = row.Entry?.Channel ??
            row.Event?.Channel ?? "";
        if (!string.IsNullOrEmpty(channel) &&
            _advancedState.HiddenChannels.Contains(channel))
        {
            return true;
        }
        if (_includeRegexes.Count > 0 &&
            !MatchesAny(_includeRegexes, row))
        {
            return true;
        }
        return MatchesAny(_excludeRegexes, row);
    }

    private static bool MatchesAny(List<Regex> regexes, LogRow row)
    {
        if (regexes.Count == 0) return false;
        string text = row.SearchText;
        foreach (Regex regex in regexes)
        {
            try
            {
                if (regex.IsMatch(text)) return true;
            }
            catch (RegexMatchTimeoutException)
            {
                // Drop only the pathological pattern; leaving it in would
                // pay the same timeout for every following log row.
                regexes.Remove(regex);
                return false;
            }
        }
        return false;
    }

    private static string AdvancedCategory(LogRow row)
    {
        if (row.IsContext) return "Context switches";
        if (row.Kind == EventKind.UserEvent) return "User events";
        if (row.Kind == EventKind.Notice) return "Info / notice";
        return "Service";
    }

    private static string AdvancedActor(LogRow row)
    {
        if (row.IsContext)
        {
            return row.Context?.To ?? row.Actor;
        }
        return row.ActorRef?.Name ?? row.Actor;
    }

    private LogRow SelectedRow()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        int index = _grid.SelectedRows[0].Index;
        return index >= 0 && index < _visible.Count ? _visible[index] : null;
    }

    private void SelectRow(int index, bool ensureVisible)
    {
        if (index < 0 || index >= _grid.RowCount) return;
        bool previous = _populating;
        _populating = true;
        try
        {
            _grid.ClearSelection();
            DataGridViewCell cell = null;
            foreach (DataGridViewColumn column in _grid.Columns)
            {
                if (!column.Visible) continue;
                cell = _grid.Rows[index].Cells[column.Index];
                break;
            }
            _grid.CurrentCell = cell ?? _grid.Rows[index].Cells[0];
            _grid.Rows[index].Selected = true;
            if (ensureVisible) EnsureRowVisible(index);
        }
        finally
        {
            _populating = previous;
        }
    }

    private void EnsureRowVisible(int index)
    {
        if (index < 0 || index >= _grid.RowCount) return;
        int first = _grid.FirstDisplayedScrollingRowIndex;
        if (first < 0) return;
        int displayed = Math.Max(1, _grid.DisplayedRowCount(false));
        if (index < first)
        {
            _grid.FirstDisplayedScrollingRowIndex = index;
        }
        else if (index >= first + displayed)
        {
            _grid.FirstDisplayedScrollingRowIndex = index - displayed + 1;
        }
    }

    private static bool SameRow(LogRow a, LogRow b)
    {
        if (a == null || b == null) return false;
        if (a.IsTraceBoundary || b.IsTraceBoundary)
        {
            return a.IsTraceBoundary == b.IsTraceBoundary &&
                   string.Equals(a.Text, b.Text, StringComparison.Ordinal);
        }
        if (a.IsContext != b.IsContext) return false;
        if (a.IsContext)
        {
            return Math.Abs(a.Time - b.Time) < 1e-12 &&
                   string.Equals(a.Context?.To, b.Context?.To,
                       StringComparison.Ordinal);
        }
        long id = a.Entry?.SourceId ?? a.Event?.SourceId ?? 0;
        long other = b.Entry?.SourceId ?? b.Event?.SourceId ?? 0;
        if (id != 0 && other != 0) return id == other;
        return Math.Abs(a.Time - b.Time) < 1e-12 &&
               string.Equals(a.Actor, b.Actor, StringComparison.Ordinal) &&
               string.Equals(a.Text, b.Text, StringComparison.Ordinal);
    }

    private void Grid_CellValueNeeded(object sender,
        DataGridViewCellValueEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _visible.Count) return;
        LogRow row = _visible[e.RowIndex];
        switch (e.ColumnIndex)
        {
            case 0:
                e.Value = TraceFormat.Clock(row.Time);
                break;
            case 1:
                e.Value = row.Actor;
                break;
            case 2:
                e.Value = row.IsTraceBoundary ? "" : row.Cpu.ToString();
                break;
            case 3:
                e.Value = row.Text;
                break;
        }
    }

    private void Grid_CellFormatting(object sender,
        DataGridViewCellFormattingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _visible.Count) return;
        LogRow row = _visible[e.RowIndex];
        if (row.IsTraceBoundary)
        {
            e.CellStyle.BackColor = Color.FromArgb(0xEC, 0xEF, 0xF1);
            e.CellStyle.ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B);
            return;
        }
        Color? back = row.Kind switch
        {
            EventKind.Block => Color.FromArgb(0xFD, 0xE7, 0xE7),
            EventKind.Return => Color.FromArgb(0xE8, 0xF5, 0xE9),
            EventKind.Timeout => Color.FromArgb(0xFF, 0xF1, 0xDC),
            EventKind.UserEvent => Color.FromArgb(0xFF, 0xFA, 0xD6),
            EventKind.Notice => Color.FromArgb(0xE7, 0xF3, 0xFF),
            EventKind.Error => Color.FromArgb(0xFB, 0xE9, 0xE9),
            _ => (Color?)null,
        };
        if (back.HasValue) e.CellStyle.BackColor = back.Value;
        if (e.ColumnIndex == _textColumn.Index &&
            MarkerColor(row).HasValue)
        {
            // Reserve the left gutter for the marker; CellPainting draws it.
            e.CellStyle.Padding = new Padding(10, 0, 4, 0);
        }
    }

    /// <summary>
    /// Official Event Type / Actor markers sit left of the Event Text. The
    /// text is painted into a shifted rectangle so the marker never covers it.
    /// </summary>
    private void Grid_CellPainting(object sender,
        DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _visible.Count ||
            e.ColumnIndex != _textColumn.Index)
        {
            return;
        }
        Color? marker = MarkerColor(_visible[e.RowIndex]);
        if (!marker.HasValue) return;

        e.PaintBackground(e.CellBounds, true);
        e.PaintContent(e.CellBounds);
        var mark = new Rectangle(e.CellBounds.X + 3,
            e.CellBounds.Y + Math.Max(0, (e.CellBounds.Height - 10) / 2),
            6, 10);
        using var brush = new SolidBrush(marker.Value);
        e.Graphics.FillRectangle(brush, mark);
        e.Handled = true;
    }

    private Color? MarkerColor(LogRow row)
    {
        if (row.IsTraceBoundary) return null;
        if (ShowEventTypeMarker)
        {
            return row.Kind switch
            {
                EventKind.Block => Color.FromArgb(0xFA, 0x80, 0x72),
                EventKind.Return => Color.FromArgb(0x22, 0x8B, 0x22),
                EventKind.Timeout => Color.FromArgb(0xFF, 0xA5, 0x00),
                EventKind.UserEvent => Color.FromArgb(0xFF, 0xD5, 0x00),
                EventKind.Notice => Color.FromArgb(0x64, 0xB5, 0xF6),
                EventKind.Delay => Color.FromArgb(0xBA, 0x68, 0xC8),
                EventKind.Error => Color.FromArgb(0xCD, 0x5C, 0x5C),
                _ => Color.FromArgb(0x90, 0xA4, 0xAE),
            };
        }
        if (ShowActorMarker && !ShowActor)
        {
            return row.ActorRef?.Color;
        }
        return null;
    }

    private void RaiseSelection()
    {
        if (_populating || !SyncOnClick || !_grid.ContainsFocus) return;
        if (_grid.SelectedRows.Count == 0) return;
        ActivateRow(_grid.SelectedRows[0].Index);
    }

    private void ActivateRow(int index)
    {
        if (index < 0 || index >= _visible.Count) return;
        LogRow row = _visible[index];
        if (row.IsTraceBoundary)
        {
            TimeActivated?.Invoke(this, row.Time);
            return;
        }
        if (row.IsContext)
        {
            // Official context switches are ac6 task-switch events and map
            // to a fragment selection of the switched-in actor.
            ContextSwitchActivated?.Invoke(this, row.Context);
            return;
        }
        if (row.Event != null)
        {
            EventActivated?.Invoke(this, row.Event);
            return;
        }
        if (row.Entry?.Actor != null)
        {
            // Full-log rows may not have a Trace View label (the canvas has
            // a smaller label budget). Build a transient label for selection;
            // SourceId lets the viewer resolve the real canvas label.
            EventActivated?.Invoke(this, new TraceEventLabel
            {
                Time = row.Entry.Time,
                Actor = row.Entry.Actor,
                Text = row.Entry.Text,
                Kind = row.Entry.Kind,
                SourceId = row.Entry.SourceId,
            });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _categoryTip.Dispose();
        base.Dispose(disposing);
    }

    private sealed class LogRow
    {
        public double Time;
        public string Actor = "";
        public string Text = "";
        public string Category = "";
        public int Cpu;
        public EventKind Kind;
        public TraceEventLabel Event;
        public TraceLogEntry Entry;
        public bool IsContext;
        public ContextSwitchRow Context;
        public bool IsTraceBoundary;
        public bool IsTraceStart;
        public bool IsTraceEnd;
        private string _searchText;

        public TraceActor ActorRef =>
            Event != null ? Event.Actor : Entry?.Actor;

        /// <summary>Lazy combined actor + text cache for advanced regexes.</summary>
        public string SearchText =>
            _searchText ?? (_searchText = Actor + " " + Text);
    }
}

public sealed class SelectionDetailsPanel : DockContent
{
    private readonly TreeView _tree = new();
    private readonly Button _previous = new();
    private readonly Button _next = new();
    private readonly Font _italic = new("Segoe UI", 8.5f, FontStyle.Italic);
    private DemoTrace _trace;
    private TraceActor _actor;
    private List<TraceInstance> _instances;
    private TraceInstance _instance;
    private (double Start, double End)? _timeSelection;
    private TraceSelectionEventArgs _lastSelection;
    private List<TraceSelectionEventArgs> _multiSelections = new();

    /// <summary>Previous/Next instance navigation request.</summary>
    public event EventHandler<TraceInstance> InstanceRequested;

    /// <summary>Double-click on a tagged node (timestamp / instance / event).</summary>
    public event EventHandler<object> NodeActivated;

    public SelectionDetailsPanel()
    {
        Text = "Selection Details";
        TabText = "Selection Details";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;

        // Official designer: 5 columns (80 / 50% / 60 / 50% / 80) with
        // Previous and Next in the outer columns of the first row.
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 2,
            BackColor = Color.White,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 60f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var tip = new ToolTip();
        _previous.Text = "Previous";
        _previous.Size = new Size(74, 28);
        _previous.Anchor = AnchorStyles.Left;
        _previous.Enabled = false;
        tip.SetToolTip(_previous, "Select Previous");
        _previous.Click += (_, _) => RequestInstance(
            _instance == null || _instances == null ? null :
                TraceInstanceQueries.Previous(_instances, _instance));

        _next.Text = "Next";
        _next.Size = new Size(74, 28);
        _next.Anchor = AnchorStyles.Right;
        _next.Enabled = false;
        tip.SetToolTip(_next, "Select Next");
        _next.Click += (_, _) => RequestInstance(
            _instance == null || _instances == null ? null :
                TraceInstanceQueries.Next(_instances, _instance));

        layout.Controls.Add(_previous, 0, 0);
        layout.Controls.Add(_next, 4, 0);

        _tree.Dock = DockStyle.Fill;
        _tree.BorderStyle = BorderStyle.None;
        _tree.ShowLines = false;
        _tree.ShowNodeToolTips = true;
        _tree.FullRowSelect = true;
        _tree.HideSelection = false;
        _tree.ItemHeight = 22;
        _tree.Font = new Font("Segoe UI", 8.5f);
        _tree.BackColor = Color.White;
        _tree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node?.Tag != null) NodeActivated?.Invoke(this, e.Node.Tag);
        };
        layout.Controls.Add(_tree, 0, 1);
        layout.SetColumnSpan(_tree, 5);
        Controls.Add(layout);

        UpdateSelection(null, null);
    }

    protected override string GetPersistString() => "SelectionDetails";

    public void UpdateSelection(TraceSelectionEventArgs selection, DemoTrace trace)
    {
        UpdateSelections(selection == null
            ? Array.Empty<TraceSelectionEventArgs>()
            : new[] { selection }, trace);
    }

    /// <summary>
    /// Shows every selected object in multi-select order (official allows
    /// multiple roots in Selection Details); the head is expanded, the rest
    /// stay collapsed.
    /// </summary>
    public void UpdateSelections(
        IReadOnlyList<TraceSelectionEventArgs> selections, DemoTrace trace)
    {
        bool traceChanged = !ReferenceEquals(_trace, trace);
        _trace = trace;
        if (traceChanged)
        {
            _timeSelection = null;
        }
        _multiSelections = selections == null
            ? new List<TraceSelectionEventArgs>()
            : selections.Where(s => s != null).ToList();
        _lastSelection = _multiSelections.FirstOrDefault();
        Rebuild();
    }

    /// <summary>
    /// Shows the Trace View time selection. Official Selection Details has
    /// top-level "Selected Interval" / "Selected Time" nodes; a zero-length
    /// selection uses the timestamp variant.
    /// </summary>
    public void UpdateTimeSelection((double Start, double End)? interval,
        DemoTrace trace)
    {
        bool traceChanged = !ReferenceEquals(_trace, trace);
        _trace = trace;
        if (traceChanged)
        {
            _lastSelection = null;
            _multiSelections.Clear();
        }
        _timeSelection = interval;
        Rebuild();
    }

    private void Rebuild()
    {
        _tree.BeginUpdate();
        try
        {
            _tree.Nodes.Clear();
            _actor = null;
            _instances = null;
            _instance = null;
            _previous.Enabled = false;
            _next.Enabled = false;

            bool hasInterval = _timeSelection.HasValue;
            bool isTimestamp = hasInterval && IsTimestamp(
                _timeSelection.Value.Start, _timeSelection.Value.End);
            if (hasInterval)
            {
                AddTimeSelectionNodes(_timeSelection.Value.Start,
                    _timeSelection.Value.End);
            }

            if (_multiSelections.Count > 1)
            {
                int shown = BuildMultiSelectionTree();
                Text = shown > 0
                    ? $"Selection Details - {shown} objects"
                    : (hasInterval ? "Selection Details - Selected Interval"
                                   : "Selection Details");
                TabText = Text;
                return;
            }

            if (_lastSelection?.Bookmark != null)
            {
                BuildBookmarkTree(_lastSelection.Bookmark);
                Text = "Selection Details - Bookmark";
                TabText = Text;
                return;
            }

            if (_lastSelection?.Actor == null)
            {
                if (!hasInterval) _tree.Nodes.Add("(Nothing Selected)");
                Text = hasInterval
                    ? (isTimestamp
                        ? "Selection Details - Selected Time"
                        : "Selection Details - Selected Interval")
                    : "Selection Details";
                TabText = Text;
                return;
            }

            _actor = _lastSelection.Actor;
            Text = "Selection Details - " + _actor.Name;
            TabText = Text;

            // Official m7: data-event selections show event details; the
            // instance metrics tree is for fragment/instance selections.
            if (_lastSelection.Source == TraceSelectionSource.Event &&
                _lastSelection.Label != null)
            {
                BuildEventTree(_lastSelection);
            }
            else
            {
                BuildInstanceTree(_lastSelection);
            }
        }
        finally
        {
            _tree.EndUpdate();
        }
    }

    private bool IsTimestamp(double start, double end)
    {
        double tick = _trace?.TickSeconds ?? 1e-9;
        return end - start <= tick * 0.5;
    }

    private void AddTimeSelectionNodes(double start, double end)
    {
        if (IsTimestamp(start, end))
        {
            var timeRoot = _tree.Nodes.Add("Selected Time");
            var timeNode = timeRoot.Nodes.Add(
                "Time: " + TraceFormat.Clock(start));
            timeNode.Tag = start;
            timeRoot.ExpandAll();
            return;
        }

        var intervalRoot = _tree.Nodes.Add("Selected Interval");
        var startNode = intervalRoot.Nodes.Add(
            "Start: " + TraceFormat.Clock(start));
        startNode.Tag = start;
        var endNode = intervalRoot.Nodes.Add(
            "End: " + TraceFormat.Clock(end));
        endNode.Tag = end;
        intervalRoot.Nodes.Add("Duration: " +
            TraceFormat.MeasureDuration(end - start));
        intervalRoot.ExpandAll();
    }

    /// <summary>
    /// Official bookmark selection tree (Application.decompiled.cs:773130):
    /// "Bookmark: name", "Time: ..." and "Comment: ...".
    /// </summary>
    private void BuildBookmarkTree(TraceBookmark bookmark)
    {
        var root = _tree.Nodes.Add("Bookmark: " + bookmark.Name);
        root.Tag = bookmark;
        var timeNode = root.Nodes.Add(
            "Time: " + TraceFormat.Clock(bookmark.Time));
        timeNode.Tag = bookmark.Time;
        root.Nodes.Add("Comment: " + bookmark.Comment);
        root.ExpandAll();
    }

    /// <summary>
    /// Multi-selection roots. Each selected object gets a compact summary
    /// (event details or instance metrics); the head root is expanded.
    /// </summary>
    private int BuildMultiSelectionTree()
    {
        int shown = 0;
        foreach (TraceSelectionEventArgs selection in _multiSelections)
        {
            if (selection == null) continue;
            TreeNode root = null;
            if (selection.Bookmark != null)
            {
                TraceBookmark bookmark = selection.Bookmark;
                root = _tree.Nodes.Add("Bookmark: " + bookmark.Name);
                root.Tag = bookmark;
                var time = root.Nodes.Add(
                    "Time: " + TraceFormat.Clock(bookmark.Time));
                time.Tag = bookmark.Time;
                root.Nodes.Add("Comment: " + bookmark.Comment);
            }
            else if (selection.Actor != null)
            {
                TraceActor actor = selection.Actor;
                if (selection.Label != null)
                {
                    root = _tree.Nodes.Add(selection.Label.Text);
                    root.Tag = selection.Label;
                    root.Nodes.Add("Actor: " + actor.Name);
                    var time = root.Nodes.Add(
                        "Time: " + TraceFormat.Clock(selection.Time));
                    time.Tag = selection.Time;
                    root.Nodes.Add("Event type: " + selection.Label.Kind);
                }
                else
                {
                    List<TraceInstance> instances =
                        TraceInstanceQueries.ForActor(actor);
                    TraceInstance instance = selection.Fragment != null
                        ? TraceInstanceQueries.FindByFragment(instances,
                            selection.Fragment)
                        : TraceInstanceQueries.FindByTime(instances,
                            selection.Time);
                    root = _tree.Nodes.Add(actor.Name +
                        (instance == null
                            ? ""
                            : $" inst {instance.Index + 1}"));
                    root.Tag = instance ?? (object)actor;
                    root.Nodes.Add("Actor: " + actor.Name);
                    var time = root.Nodes.Add(
                        "Time: " + TraceFormat.Clock(selection.Time));
                    time.Tag = selection.Time;
                    if (instance != null)
                    {
                        root.Nodes.Add(
                            $"Instance: {instance.Index + 1}/{instances.Count}");
                        var starts = root.Nodes.Add(
                            "Starts at: " + TraceFormat.Clock(instance.Start));
                        starts.Tag = instance.Start;
                        var finishes = root.Nodes.Add(
                            "Finishes at: " + TraceFormat.Clock(instance.End) +
                            (instance.Incomplete ? " (incomplete)" : ""));
                        finishes.Tag = instance.End;
                        root.Nodes.Add("Execution: " +
                            TraceFormat.Duration(instance.Execution));
                        root.Nodes.Add("Response: " +
                            TraceFormat.Duration(instance.Response));
                        root.Nodes.Add("Fragmentation: " +
                            instance.Fragmentation);
                    }
                }
            }
            if (root == null) continue;
            if (shown == 0) root.ExpandAll();
            else root.Collapse();
            if (selection.Actor != null &&
                selection.Source != TraceSelectionSource.Event)
            {
                AddPriorityHistory(root, selection.Actor);
            }
            shown++;
        }
        if (shown == 0) _tree.Nodes.Add("(Nothing Selected)");
        return shown;
    }

    private void BuildEventTree(TraceSelectionEventArgs selection)
    {
        var root = _tree.Nodes.Add(selection.Label.Text);
        root.Tag = selection.Label;
        root.Nodes.Add("Actor: " + _actor.Name);
        root.Nodes.Add("Time: " + TraceFormat.Clock(selection.Time));
        root.Nodes.Add("Event type: " + selection.Label.Kind);
        root.ExpandAll();
    }

    private void BuildInstanceTree(TraceSelectionEventArgs selection)
    {
        _instances = TraceInstanceQueries.ForActor(_actor);
        _instance = selection.Fragment != null
            ? TraceInstanceQueries.FindByFragment(_instances, selection.Fragment)
            : TraceInstanceQueries.FindByTime(_instances, selection.Time);
        if (_instance == null && _instances.Count > 0)
        {
            _instance = _instances
                .OrderBy(i => Math.Abs(i.Start - selection.Time))
                .FirstOrDefault();
        }
        if (_instance == null)
        {
            var fallback = _tree.Nodes.Add(_actor.Name);
            fallback.Nodes.Add("Priority: " + _actor.Priority);
            fallback.ExpandAll();
            AddPriorityHistory(fallback, _actor);
            return;
        }

        var root = _tree.Nodes.Add(
            $"{_actor.Name} inst {_instance.Index + 1}");
        root.Tag = _instance;

        if (selection.SliceStart.HasValue && selection.SliceEnd.HasValue)
        {
            double sliceStart = selection.SliceStart.Value;
            double sliceEnd = selection.SliceEnd.Value;
            double length = Math.Max(1e-12, sliceEnd - sliceStart);
            root.Nodes.Add("Interval: " + TraceFormat.Clock(sliceStart) +
                " - " + TraceFormat.Clock(sliceEnd));
            root.Nodes.Add("Usage in slice: " +
                TraceFormat.Duration(selection.SliceUsageSeconds) +
                " (" + (100.0 * selection.SliceUsageSeconds / length)
                    .ToString("0.00") + " %)");
        }

        var instanceNode = root.Nodes.Add(
            $"Instance: {_instance.Index + 1}/{_instances.Count}");
        instanceNode.Tag = _instance;

        var cores = _instance.Fragments.Select(f => f.Core)
            .Distinct().OrderBy(c => c).ToList();
        instanceNode.Nodes.Add("Executing on: " +
            (cores.Count == 0
                ? "CPU 0"
                : string.Join(", ", cores.Select(c => "CPU " + c))));

        var starts = instanceNode.Nodes.Add(
            "Starts at: " + TraceFormat.Clock(_instance.Start));
        starts.Tag = _instance.Start;
        var finish = instanceNode.Nodes.Add(
            "Finish at: " + TraceFormat.Clock(_instance.End));
        finish.Tag = _instance.End;

        var previous = TraceInstanceQueries.Previous(_instances, _instance);
        var next = TraceInstanceQueries.Next(_instances, _instance);
        AddNeighbor(instanceNode, "Previous Start: ", previous, _instance,
            previousSide: true);
        AddNeighbor(instanceNode, "Next Start: ", next, _instance,
            previousSide: false);

        TraceInstanceQueries.ExecutionStats(_instances,
            out double execMin, out double execAvg, out double execMax);
        var execution = root.Nodes.Add(
            "Execution Time: " + TraceFormat.Duration(_instance.Execution));
        execution.Nodes.Add("Lowest: " + TraceFormat.Duration(execMin));
        execution.Nodes.Add("Average: " + TraceFormat.Duration(execAvg));
        execution.Nodes.Add("Highest: " + TraceFormat.Duration(execMax));

        TraceInstanceQueries.ResponseStats(_instances,
            out double respMin, out double respAvg, out double respMax);
        var response = root.Nodes.Add(
            "Response Time: " + TraceFormat.Duration(_instance.Response));
        response.Nodes.Add("Lowest: " + TraceFormat.Duration(respMin));
        response.Nodes.Add("Average: " + TraceFormat.Duration(respAvg));
        response.Nodes.Add("Highest: " + TraceFormat.Duration(respMax));

        TraceInstanceQueries.FragmentationStats(_instances,
            out int fragMin, out double fragAvg, out int fragMax);
        var fragmentation = root.Nodes.Add(
            "Fragmentation: " + _instance.Fragmentation);
        fragmentation.Nodes.Add("Lowest: " + fragMin);
        fragmentation.Nodes.Add("Average: " + fragAvg.ToString("0.##"));
        fragmentation.Nodes.Add("Highest: " + fragMax);

        double span = _trace == null
            ? 0
            : Math.Max(1e-12, _trace.End - _trace.Start);
        double executionTotal = _instances.Sum(i => i.Execution);
        double cpu = span > 0 ? 100.0 * executionTotal / span : 0;
        root.Nodes.Add("CPU Usage: " + cpu.ToString("0.0") + " %");
        root.Nodes.Add("Priority: " + _actor.Priority);

        if (_instance.Incomplete)
        {
            foreach (var node in new[] { instanceNode, execution, response, fragmentation })
            {
                node.NodeFont = _italic;
                node.ToolTipText =
                    "Instance is potentially incomplete, values could be wrong";
            }
        }

        root.ExpandAll();
        AddPriorityHistory(root, _actor);
        _previous.Enabled = previous != null;
        _next.Enabled = next != null;
    }

    /// <summary>
    /// Priority-change history from the projector (TraceActor.PriorityHistory).
    /// The node itself starts collapsed so a long history does not swamp the
    /// instance tree; each entry navigates to its timestamp on activation.
    /// </summary>
    private static TreeNode AddPriorityHistory(TreeNode root,
        TraceActor actor)
    {
        if (actor == null || actor.PriorityHistory.Count == 0) return null;
        var node = root.Nodes.Add("Priority Changes: " +
            actor.PriorityHistory.Count);
        int start = Math.Max(0, actor.PriorityHistory.Count - 50);
        for (int i = start; i < actor.PriorityHistory.Count; i++)
        {
            TraceActorPriorityChange change = actor.PriorityHistory[i];
            var child = node.Nodes.Add(TraceFormat.Clock(change.Time) +
                ": " + change.Priority);
            child.Tag = change.Time;
        }
        node.Collapse();
        return node;
    }

    private void AddNeighbor(TreeNode parent, string prefix,
        TraceInstance neighbor, TraceInstance current, bool previousSide)
    {
        if (neighbor == null)
        {
            parent.Nodes.Add(prefix + "-");
            return;
        }
        var node = parent.Nodes.Add(prefix + TraceFormat.Clock(neighbor.Start));
        node.Tag = neighbor.Start;
        if (previousSide)
        {
            node.Nodes.Add("Separation: " +
                (current.Start >= neighbor.End
                    ? TraceFormat.Duration(current.Start - neighbor.End)
                    : "-"));
            node.Nodes.Add("Period: " +
                TraceFormat.Duration(current.Start - neighbor.Start));
        }
        else
        {
            node.Nodes.Add("Separation: " +
                (neighbor.Start >= current.End
                    ? TraceFormat.Duration(neighbor.Start - current.End)
                    : "-"));
            node.Nodes.Add("Period: " +
                TraceFormat.Duration(neighbor.Start - current.Start));
        }
    }

    private void RequestInstance(TraceInstance instance)
    {
        if (instance == null) return;
        InstanceRequested?.Invoke(this, instance);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _italic.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>
/// Official Tracealyzer 4.12 "Actor Overview": actor selector, instance
/// table (Start/End/Execution/Response/Fragmentation), embedded Instance
/// Details tree and a Performed Events list. The official window floats and
/// lays these out left/right; our docked pane stacks them vertically.
/// Stack usage is intentionally NOT shown here - official has a separate
/// Stack Usage view (unused-stack plot).
/// </summary>
public sealed class ActorInformationPanel : DockContent
{
    private const int EmSetCueBanner = 0x1501;

    [System.Runtime.InteropServices.DllImport("user32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
        IntPtr wParam, string lParam);

    private readonly ComboBox _actorCombo = new();
    private readonly DataGridView _instanceGrid = new();
    private readonly TreeView _details = new();
    private readonly TextBox _eventFilter = new();
    private readonly ListView _eventList = new();
    private readonly Label _eventCount = new();
    private readonly ToolStrip _eventTools = new();
    private readonly ToolStripButton _eventPrevious = new();
    private readonly ToolStripButton _eventNext = new();
    private readonly ToolStripButton _eventClone = new();
    private readonly Font _italic = new("Segoe UI", 8.5f, FontStyle.Italic);
    private DemoTrace _trace;
    private Dictionary<TraceActor, List<TraceLogEntry>> _eventsByActor = new();
    private TraceActor _actor;
    private List<TraceInstance> _instances = new();
    private TraceInstance _instance;
    private List<TraceLogEntry> _eventRows = new();
    private bool _updating;

    /// <summary>Instance row / tagged tree node navigation request.</summary>
    public event EventHandler<TraceSelectionEventArgs> NavigateRequested;

    /// <summary>Double-click on a Performed Events row.</summary>
    public event EventHandler<TraceLogEntry> EventActivated;

    public ActorInformationPanel()
    {
        Text = "Actor Overview";
        TabText = "Actor Overview";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;

        var top = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            Padding = new Padding(4, 4, 4, 2),
            BackColor = Color.White,
        };
        _actorCombo.Dock = DockStyle.Fill;
        _actorCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _actorCombo.DrawMode = DrawMode.OwnerDrawFixed;
        _actorCombo.ItemHeight = 20;
        _actorCombo.Font = new Font("Segoe UI", 8.5f);
        _actorCombo.DrawItem += ActorCombo_DrawItem;
        _actorCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_updating) return;
            if (_actorCombo.SelectedItem is ActorChoice choice)
            {
                SetActor(choice.Actor, null);
            }
        };
        top.Controls.Add(_actorCombo);

        _instanceGrid.Dock = DockStyle.Fill;
        _instanceGrid.AllowUserToAddRows = false;
        _instanceGrid.AllowUserToDeleteRows = false;
        _instanceGrid.AllowUserToResizeRows = false;
        _instanceGrid.ReadOnly = true;
        _instanceGrid.RowHeadersVisible = false;
        _instanceGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _instanceGrid.MultiSelect = false;
        _instanceGrid.BackgroundColor = Color.White;
        _instanceGrid.BorderStyle = BorderStyle.None;
        _instanceGrid.EnableHeadersVisualStyles = false;
        _instanceGrid.ColumnHeadersDefaultCellStyle.BackColor =
            Color.FromArgb(0xF7, 0xF8, 0xFA);
        _instanceGrid.ColumnHeadersDefaultCellStyle.ForeColor =
            Color.FromArgb(0x55, 0x5F, 0x6B);
        _instanceGrid.ColumnHeadersDefaultCellStyle.Font =
            new Font("Segoe UI", 8f, FontStyle.Bold);
        _instanceGrid.DefaultCellStyle.Font = new Font("Segoe UI", 8f);
        _instanceGrid.DefaultCellStyle.SelectionBackColor =
            Color.FromArgb(0xCC, 0xE4, 0xFF);
        _instanceGrid.DefaultCellStyle.SelectionForeColor = Color.Black;
        // Official columns are fixed width; the narrow dock pane scrolls
        // horizontally instead of squeezing/clipping the headers.
        _instanceGrid.AutoSizeColumnsMode =
            DataGridViewAutoSizeColumnsMode.None;
        _instanceGrid.RowTemplate.Height = 25;
        _instanceGrid.ColumnHeadersHeight = 25;
        string[] instanceHeaders =
        {
            "Start Time", "End Time", "Execution Time",
            "Response Time", "Fragmentation",
        };
        int[] instanceWidths = { 92, 92, 96, 96, 90 };
        for (int i = 0; i < instanceHeaders.Length; i++)
        {
            _instanceGrid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = instanceHeaders[i],
                Width = instanceWidths[i],
                MinimumWidth = 64,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            });
        }
        _instanceGrid.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            if (_instanceGrid.SelectedRows.Count == 0) return;
            if (_instanceGrid.SelectedRows[0].Tag is TraceInstance instance)
            {
                SelectInstance(instance, navigate: true);
            }
        };

        _details.Dock = DockStyle.Fill;
        _details.BorderStyle = BorderStyle.None;
        _details.ShowLines = false;
        _details.ShowNodeToolTips = true;
        _details.FullRowSelect = true;
        _details.HideSelection = false;
        _details.ItemHeight = 22;
        _details.Font = new Font("Segoe UI", 8.5f);
        _details.BackColor = Color.White;
        _details.NodeMouseClick += Details_NodeMouseClick;

        var detailsBox = new GroupBox
        {
            Text = "Instance Details",
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 18, 6, 6),
        };
        detailsBox.Controls.Add(_details);

        _eventFilter.Dock = DockStyle.Fill;
        _eventFilter.Font = new Font("Segoe UI", 8.5f);
        _eventFilter.TextChanged += (_, _) => UpdateEventList();
        _eventFilter.HandleCreated += (_, _) => SendMessage(_eventFilter.Handle,
            EmSetCueBanner, (IntPtr)1, "Filter events by text");

        _eventCount.Dock = DockStyle.Bottom;
        _eventCount.Height = 18;
        _eventCount.TextAlign = ContentAlignment.MiddleLeft;
        _eventCount.Font = new Font("Segoe UI", 8f);
        _eventCount.ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B);
        _eventCount.Text = "Showing 0 event(s)";

        _eventList.Dock = DockStyle.Fill;
        _eventList.View = View.Details;
        _eventList.FullRowSelect = true;
        _eventList.MultiSelect = false;
        _eventList.HideSelection = false;
        _eventList.VirtualMode = true;
        _eventList.Font = new Font("Segoe UI", 8.5f);
        _eventList.Columns.Add("Timestamp", 100);
        _eventList.Columns.Add("Event", 260);
        _eventList.RetrieveVirtualItem += EventList_RetrieveVirtualItem;
        _eventList.DoubleClick += (_, _) => ActivateSelectedEvent();
        _eventList.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ActivateSelectedEvent();
        };
        _eventList.Resize += (_, _) =>
        {
            if (_eventList.Columns.Count < 2) return;
            _eventList.Columns[1].Width = Math.Max(120,
                _eventList.ClientSize.Width - _eventList.Columns[0].Width - 24);
        };

        // Official Performed Events toolbar: Previous / Clone / Next and the
        // "Filter events by text" box. The dock pane is narrow, so the filter
        // keeps its own row below the toolbar (the official wide floating
        // window puts both on one row; recorded simplification).
        _eventPrevious.Text = "Previous";
        _eventPrevious.DisplayStyle = ToolStripItemDisplayStyle.Text;
        _eventPrevious.Click += (_, _) => MoveEventSelection(-1);
        _eventClone.Text = "Clone";
        _eventClone.DisplayStyle = ToolStripItemDisplayStyle.Text;
        _eventClone.Enabled = false;
        _eventClone.ToolTipText = "Create new copy of this view";
        _eventNext.Text = "Next";
        _eventNext.DisplayStyle = ToolStripItemDisplayStyle.Text;
        _eventNext.Click += (_, _) => MoveEventSelection(1);
        _eventTools.Dock = DockStyle.Fill;
        _eventTools.GripStyle = ToolStripGripStyle.Hidden;
        _eventTools.BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA);
        _eventTools.Padding = new Padding(4, 2, 4, 2);
        _eventTools.RenderMode = ToolStripRenderMode.System;
        _eventTools.Items.Add(_eventPrevious);
        _eventTools.Items.Add(_eventClone);
        _eventTools.Items.Add(_eventNext);

        var eventHeader = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 1,
            RowCount = 2,
            Height = 50,
        };
        eventHeader.RowStyles.Add(new RowStyle(SizeType.Absolute, 25f));
        eventHeader.RowStyles.Add(new RowStyle(SizeType.Absolute, 25f));
        eventHeader.Controls.Add(_eventTools, 0, 0);
        eventHeader.Controls.Add(_eventFilter, 0, 1);

        var eventsBox = new GroupBox
        {
            Text = "Performed Events",
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 18, 6, 6),
        };
        eventsBox.Controls.Add(_eventList);
        eventsBox.Controls.Add(_eventCount);
        eventsBox.Controls.Add(eventHeader);

        var lower = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        lower.RowStyles.Add(new RowStyle(SizeType.Percent, 45f));
        lower.RowStyles.Add(new RowStyle(SizeType.Percent, 55f));
        lower.Controls.Add(detailsBox, 0, 0);
        lower.Controls.Add(eventsBox, 0, 1);

        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 35f));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 65f));
        body.Controls.Add(_instanceGrid, 0, 0);
        body.Controls.Add(lower, 0, 1);

        Controls.Add(body);
        Controls.Add(top);

        UpdateSelection(null, null);
    }

    protected override string GetPersistString() => "ActorInformation";

    /// <summary>Rebuilds the actor list and per-actor event index.</summary>
    public void SetTrace(DemoTrace trace)
    {
        string previousName = _actor?.Name;
        double? previousInstanceStart = _instance?.Start;
        _trace = trace;
        _eventsByActor = new Dictionary<TraceActor, List<TraceLogEntry>>();
        if (trace != null)
        {
            foreach (var entry in trace.Log)
            {
                if (entry.Actor == null) continue;
                if (!_eventsByActor.TryGetValue(entry.Actor, out var list))
                {
                    list = new List<TraceLogEntry>();
                    _eventsByActor[entry.Actor] = list;
                }
                list.Add(entry);
            }
        }

        _updating = true;
        try
        {
            _actorCombo.Items.Clear();
            if (trace != null)
            {
                foreach (var actor in trace.Actors)
                {
                    _actorCombo.Items.Add(new ActorChoice(actor));
                }
            }
            int index = 0;
            if (previousName != null)
            {
                for (int i = 0; i < _actorCombo.Items.Count; i++)
                {
                    if (string.Equals(
                        ((ActorChoice)_actorCombo.Items[i]).Actor.Name,
                        previousName, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }
            }
            if (_actorCombo.Items.Count > 0)
            {
                _actorCombo.SelectedIndex = index;
            }
        }
        finally
        {
            _updating = false;
        }

        if (_actorCombo.SelectedItem is ActorChoice choice)
        {
            SetActor(choice.Actor, previousInstanceStart);
        }
        else
        {
            SetActor(null, null);
        }
    }

    public void UpdateSelection(TraceSelectionEventArgs selection, DemoTrace trace)
    {
        if (trace != null && !ReferenceEquals(trace, _trace))
        {
            SetTrace(trace);
        }
        if (selection?.Actor == null)
        {
            // Live refresh clears the viewer selection; keep the last actor.
            if (_actor != null && _instance == null) BuildActorSummary();
            return;
        }

        double time = selection.Fragment?.Start ?? selection.Time;
        if (!ReferenceEquals(selection.Actor, _actor))
        {
            SelectComboActor(selection.Actor);
            SetActor(selection.Actor, time);
            return;
        }
        var instance = selection.Fragment != null
            ? TraceInstanceQueries.FindByFragment(_instances, selection.Fragment)
            : TraceInstanceQueries.FindByTime(_instances, selection.Time);
        if (instance != null)
        {
            SelectInstance(instance, navigate: false);
        }
        else
        {
            BuildActorSummary();
        }
    }

    /// <summary>
    /// Focuses an actor from the canvas object menu. With a time from the
    /// menu context the containing instance is selected in the Instance
    /// Details tree; otherwise the actor summary is shown.
    /// </summary>
    public void ShowActor(TraceActor actor, double? selectTime = null)
    {
        if (actor == null || _trace == null) return;
        TraceActor target = _trace.Actors.Contains(actor)
            ? actor
            : _trace.Actors.FirstOrDefault(a => string.Equals(
                a.Name, actor.Name, StringComparison.Ordinal));
        if (target == null) return;
        SelectComboActor(target);
        SetActor(target, selectTime);
    }

    private void SelectComboActor(TraceActor actor)
    {
        _updating = true;
        try
        {
            for (int i = 0; i < _actorCombo.Items.Count; i++)
            {
                if (ReferenceEquals(
                    ((ActorChoice)_actorCombo.Items[i]).Actor, actor))
                {
                    _actorCombo.SelectedIndex = i;
                    break;
                }
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void SetActor(TraceActor actor, double? selectTime)
    {
        _actor = actor;
        _instances = actor == null
            ? new List<TraceInstance>()
            : TraceInstanceQueries.ForActor(actor);
        _instance = null;
        Text = actor == null
            ? "Actor Overview"
            : "Actor Overview - " + actor.Name;
        TabText = Text;

        _updating = true;
        try
        {
            _instanceGrid.Rows.Clear();
            foreach (var instance in _instances)
            {
                int index = _instanceGrid.Rows.Add(
                    TraceFormat.Clock(instance.Start),
                    TraceFormat.Clock(instance.End),
                    TraceFormat.Duration(instance.Execution),
                    TraceFormat.Duration(instance.Response),
                    instance.Fragmentation.ToString());
                _instanceGrid.Rows[index].Tag = instance;
            }
            _instanceGrid.ClearSelection();
        }
        finally
        {
            _updating = false;
        }

        if (selectTime.HasValue && _instances.Count > 0)
        {
            var instance = TraceInstanceQueries.FindByTime(_instances,
                    selectTime.Value) ??
                _instances.OrderBy(i => Math.Abs(i.Start - selectTime.Value))
                    .FirstOrDefault();
            SelectInstance(instance, navigate: false);
        }
        else
        {
            BuildActorSummary();
            UpdateEventList();
        }
    }

    private void SelectInstance(TraceInstance instance, bool navigate)
    {
        _instance = instance;
        if (instance == null)
        {
            BuildActorSummary();
            UpdateEventList();
            return;
        }

        int index = _instances.IndexOf(instance);
        _updating = true;
        try
        {
            _instanceGrid.ClearSelection();
            if (index >= 0 && index < _instanceGrid.Rows.Count)
            {
                _instanceGrid.CurrentCell =
                    _instanceGrid.Rows[index].Cells[0];
                _instanceGrid.Rows[index].Selected = true;
            }
        }
        finally
        {
            _updating = false;
        }

        BuildInstanceDetails(instance);
        UpdateEventList();
        if (navigate)
        {
            NavigateRequested?.Invoke(this, SelectionFor(instance));
        }
    }

    private TraceSelectionEventArgs SelectionFor(TraceInstance instance) =>
        new()
        {
            Actor = instance.Actor,
            Time = instance.Start,
            Fragment = instance.Fragments.Count > 0
                ? instance.Fragments[0]
                : null,
            Label = null,
            Source = TraceSelectionSource.Fragment,
        };

    private void BuildActorSummary()
    {
        _details.BeginUpdate();
        try
        {
            _details.Nodes.Clear();
            if (_actor == null)
            {
                _details.Nodes.Add("(no actor selected)");
                return;
            }
            var root = _details.Nodes.Add(_actor.Name);
            root.Nodes.Add("Instances: " + _instances.Count);
            double span = _trace == null
                ? 0
                : Math.Max(1e-12, _trace.End - _trace.Start);
            double execution = _instances.Sum(i => i.Execution);
            double wait = _instances.Sum(i =>
                Math.Max(0, i.Response - i.Execution));
            double percent = span > 0 ? 100.0 * execution / span : 0;
            root.Nodes.Add("Total CPU time: " +
                TraceFormat.Duration(execution) +
                " (" + percent.ToString("0.0") + " %)");
            root.Nodes.Add("Total Wait time: " +
                TraceFormat.Duration(wait));
            AddPriorityHistory(root);
            root.ExpandAll();
        }
        finally
        {
            _details.EndUpdate();
        }
    }

    /// <summary>
    /// PriorityChange/priority_set history from the projector; each entry
    /// navigates to its timestamp on click.
    /// </summary>
    private void AddPriorityHistory(TreeNode root)
    {
        TraceActor actor = _actor ?? root?.Tag as TraceActor;
        if (actor == null) return;
        if (actor.PriorityHistory.Count == 0) return;
        var node = root.Nodes.Add("Priority Changes: " +
            actor.PriorityHistory.Count);
        int start = Math.Max(0, actor.PriorityHistory.Count - 50);
        for (int i = start; i < actor.PriorityHistory.Count; i++)
        {
            TraceActorPriorityChange change = actor.PriorityHistory[i];
            var child = node.Nodes.Add(TraceFormat.Clock(change.Time) +
                ": " + change.Priority);
            child.Tag = change.Time;
        }
    }

    private void BuildInstanceDetails(TraceInstance instance)
    {
        _details.BeginUpdate();
        try
        {
            _details.Nodes.Clear();
            var root = _details.Nodes.Add(instance.Actor.Name);
            root.Tag = instance;

            var instanceNode = root.Nodes.Add(
                $"Instance: {instance.Index + 1}/{_instances.Count}");
            instanceNode.Tag = instance;
            var cores = instance.Fragments.Select(f => f.Core)
                .Distinct().OrderBy(c => c).ToList();
            instanceNode.Nodes.Add("Executing on: " +
                (cores.Count == 0
                    ? "CPU 0"
                    : string.Join(", ", cores.Select(c => "CPU " + c))));

            var starts = instanceNode.Nodes.Add(
                "Starts at: " + TraceFormat.Clock(instance.Start));
            starts.Tag = instance.Start;
            var finish = instanceNode.Nodes.Add(
                "Finish at: " + TraceFormat.Clock(instance.End));
            finish.Tag = instance.End;

            var previous = TraceInstanceQueries.Previous(_instances, instance);
            var next = TraceInstanceQueries.Next(_instances, instance);
            AddNeighbor(instanceNode, "Previous Start: ", previous, instance,
                previousSide: true);
            AddNeighbor(instanceNode, "Next Start: ", next, instance,
                previousSide: false);

            TraceInstanceQueries.ExecutionStats(_instances,
                out double execMin, out double execAvg, out double execMax);
            var execution = root.Nodes.Add(
                "Execution Time: " + TraceFormat.Duration(instance.Execution));
            execution.Nodes.Add(LowestNode("Lowest: ",
                TraceFormat.Duration(execMin), _instances, i => i.Execution,
                lowest: true));
            execution.Nodes.Add("Average: " + TraceFormat.Duration(execAvg));
            execution.Nodes.Add(LowestNode("Highest: ",
                TraceFormat.Duration(execMax), _instances, i => i.Execution,
                lowest: false));

            TraceInstanceQueries.ResponseStats(_instances,
                out double respMin, out double respAvg, out double respMax);
            var response = root.Nodes.Add(
                "Response Time: " + TraceFormat.Duration(instance.Response));
            response.Nodes.Add(LowestNode("Lowest: ",
                TraceFormat.Duration(respMin), _instances, i => i.Response,
                lowest: true));
            response.Nodes.Add("Average: " + TraceFormat.Duration(respAvg));
            response.Nodes.Add(LowestNode("Highest: ",
                TraceFormat.Duration(respMax), _instances, i => i.Response,
                lowest: false));

            TraceInstanceQueries.FragmentationStats(_instances,
                out int fragMin, out double fragAvg, out int fragMax);
            var fragmentation = root.Nodes.Add(
                "Fragmentation: " + instance.Fragmentation);
            fragmentation.Nodes.Add(LowestNode("Lowest: ", fragMin.ToString(),
                _instances, i => i.Fragmentation, lowest: true));
            fragmentation.Nodes.Add("Average: " + fragAvg.ToString("0.##"));
            fragmentation.Nodes.Add(LowestNode("Highest: ", fragMax.ToString(),
                _instances, i => i.Fragmentation, lowest: false));

            double span = _trace == null
                ? 0
                : Math.Max(1e-12, _trace.End - _trace.Start);
            double executionTotal = _instances.Sum(i => i.Execution);
            double cpu = span > 0 ? 100.0 * executionTotal / span : 0;
            root.Nodes.Add("CPU Usage: " + cpu.ToString("0.0") + " %");
            root.Nodes.Add("Priority: " + instance.Actor.Priority);
            AddPriorityHistory(root);

            if (instance.Incomplete)
            {
                foreach (var node in new[]
                {
                    instanceNode, execution, response, fragmentation,
                })
                {
                    node.NodeFont = _italic;
                    node.ToolTipText =
                        "Instance is potentially incomplete, values could be wrong";
                }
            }

            root.ExpandAll();
        }
        finally
        {
            _details.EndUpdate();
        }
    }

    private static TreeNode LowestNode(string prefix, string text,
        List<TraceInstance> instances, Func<TraceInstance, double> selector,
        bool lowest)
    {
        var node = new TreeNode(prefix + text);
        TraceInstance match = null;
        double best = lowest ? double.MaxValue : double.MinValue;
        foreach (var instance in instances)
        {
            double value = selector(instance);
            if (lowest ? value < best : value > best)
            {
                best = value;
                match = instance;
            }
        }
        if (match != null) node.Tag = match;
        return node;
    }

    private void AddNeighbor(TreeNode parent, string prefix,
        TraceInstance neighbor, TraceInstance current, bool previousSide)
    {
        if (neighbor == null)
        {
            parent.Nodes.Add(prefix + "-");
            return;
        }
        var node = parent.Nodes.Add(prefix + TraceFormat.Clock(neighbor.Start));
        node.Tag = neighbor.Start;
        if (previousSide)
        {
            node.Nodes.Add("Separation: " +
                (current.Start >= neighbor.End
                    ? TraceFormat.Duration(current.Start - neighbor.End)
                    : "-"));
            node.Nodes.Add("Period: " +
                TraceFormat.Duration(current.Start - neighbor.Start));
        }
        else
        {
            node.Nodes.Add("Separation: " +
                (neighbor.Start >= current.End
                    ? TraceFormat.Duration(neighbor.Start - current.End)
                    : "-"));
            node.Nodes.Add("Period: " +
                TraceFormat.Duration(neighbor.Start - current.Start));
        }
    }

    private void Details_NodeMouseClick(object sender,
        TreeNodeMouseClickEventArgs e)
    {
        if (e.Node?.Tag is double time)
        {
            NavigateRequested?.Invoke(this, new TraceSelectionEventArgs
            {
                Actor = _actor,
                Time = time,
                Source = TraceSelectionSource.Actor,
            });
        }
        else if (e.Node?.Tag is TraceInstance instance)
        {
            SelectInstance(instance, navigate: true);
        }
    }

    private void UpdateEventList()
    {
        _eventRows = new List<TraceLogEntry>();
        int total = 0;
        if (_actor != null &&
            _eventsByActor.TryGetValue(_actor, out var all))
        {
            total = all.Count;
            string filter = _eventFilter.Text.Trim();
            foreach (var entry in all)
            {
                if (_instance != null &&
                    (entry.Time < _instance.Start ||
                     entry.Time > _instance.End))
                {
                    continue;
                }
                if (filter.Length > 0 &&
                    entry.Text.IndexOf(filter,
                        StringComparison.OrdinalIgnoreCase) < 0 &&
                    entry.ActorName.IndexOf(filter,
                        StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }
                _eventRows.Add(entry);
            }
        }
        // A new actor/instance/filter changes what each index points at;
        // drop the old row selection so Previous/Next starts from the top.
        if (_eventList.IsHandleCreated) _eventList.SelectedIndices.Clear();
        _eventList.VirtualListSize = _eventRows.Count;
        _eventList.Invalidate();
        _eventCount.Text = _eventFilter.Text.Trim().Length == 0
            ? $"Showing {_eventRows.Count} event(s)"
            : $"Showing {_eventRows.Count} (of {total}) event(s)";
        bool any = _eventRows.Count > 0;
        _eventPrevious.Enabled = any;
        _eventNext.Enabled = any;
        _eventClone.Enabled = false;
    }

    /// <summary>
    /// Official Performed Events Previous/Next: moves the row selection by
    /// delta, clamps at both ends and activates the event.
    /// </summary>
    private bool MoveEventSelection(int delta)
    {
        if (_eventRows.Count == 0) return false;
        int index;
        if (_eventList.SelectedIndices.Count > 0)
        {
            index = _eventList.SelectedIndices[0] + delta;
        }
        else
        {
            index = delta < 0 ? _eventRows.Count - 1 : 0;
        }
        index = Math.Max(0, Math.Min(_eventRows.Count - 1, index));
        _eventList.SelectedIndices.Clear();
        _eventList.SelectedIndices.Add(index);
        _eventList.EnsureVisible(index);
        _eventList.Focus();
        EventActivated?.Invoke(this, _eventRows[index]);
        return true;
    }

    private void ActivateSelectedEvent()
    {
        if (_eventList.SelectedIndices.Count == 0) return;
        int index = _eventList.SelectedIndices[0];
        if (index >= 0 && index < _eventRows.Count)
        {
            EventActivated?.Invoke(this, _eventRows[index]);
        }
    }

    private void EventList_RetrieveVirtualItem(object sender,
        RetrieveVirtualItemEventArgs e)
    {
        // Virtual ListView notifications can arrive for a stale index while
        // VirtualListSize is being changed (actor/filter switch). Always
        // supply an item: returning without e.Item leaves a null entry that
        // WinForms' native item collection dereferences in WmReflectNotify.
        if (e.ItemIndex < 0 || e.ItemIndex >= _eventRows.Count)
        {
            e.Item = new ListViewItem("");
            return;
        }
        var entry = _eventRows[e.ItemIndex];
        var item = new ListViewItem(TraceFormat.Clock(entry.Time));
        item.SubItems.Add(entry.Text);
        e.Item = item;
    }

    private void ActorCombo_DrawItem(object sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || e.Index >= _actorCombo.Items.Count) return;
        if (_actorCombo.Items[e.Index] is not ActorChoice choice) return;
        var bounds = e.Bounds;
        using (var brush = new SolidBrush(choice.Actor.Color))
        {
            e.Graphics.FillRectangle(brush, bounds.Left + 4,
                bounds.Top + Math.Max(0, (bounds.Height - 12) / 2),
                12, 12);
        }
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var textBrush = new SolidBrush(selected
            ? SystemColors.HighlightText
            : SystemColors.ControlText);
        e.Graphics.DrawString(choice.Actor.Name, e.Font, textBrush,
            bounds.Left + 22, bounds.Top + 2);
    }

    private sealed class ActorChoice
    {
        public readonly TraceActor Actor;
        public ActorChoice(TraceActor actor) { Actor = actor; }
        public override string ToString() => Actor.Name;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _italic.Dispose();
        base.Dispose(disposing);
    }
}

public sealed class FilterPanel : DockContent
{
    private readonly TreeView _actorsTree = new();
    private readonly CheckedListBox _events = new();
    private readonly TextBox _search = new();
    private readonly ToolTip _toolTip = new();
    private readonly TraceFilter _filter = new();
    private readonly HashSet<TreeNode> _partialNodes = new();
    private DemoTrace _trace;
    private bool _syncing;

    public event EventHandler FilterChanged;

    public TraceFilter Filter => _filter;

    public FilterPanel()
    {
        Text = "Filter";
        TabText = "Filter";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(8);

        var actorTitle = new Label
        {
            Text = "Filter Objects",
            Dock = DockStyle.Top,
            Height = 22,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B),
        };
        _actorsTree.Dock = DockStyle.Top;
        _actorsTree.Height = 190;
        _actorsTree.BorderStyle = BorderStyle.None;
        _actorsTree.CheckBoxes = true;
        _actorsTree.ShowLines = false;
        _actorsTree.ShowRootLines = false;
        _actorsTree.HideSelection = false;
        _actorsTree.ItemHeight = 20;
        _actorsTree.Font = new Font("Segoe UI", 8.5f);
        // OwnerDrawText keeps the native checkbox/expand glyphs and lets us
        // paint the dash of a partially checked group over the checkbox.
        _actorsTree.DrawMode = TreeViewDrawMode.OwnerDrawText;
        _actorsTree.DrawNode += DrawFilterNode;
        _actorsTree.AfterCheck += (_, e) => ActorNodeChecked(e.Node);
        _actorsTree.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space || _actorsTree.SelectedNode == null)
                return;
            TreeNode node = _actorsTree.SelectedNode;
            node.Checked = !node.Checked;
            e.Handled = true;
        };

        var eventTitle = new Label
        {
            Text = "Event Types",
            Dock = DockStyle.Top,
            Height = 26,
            Padding = new Padding(0, 8, 0, 0),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B),
        };
        _events.Dock = DockStyle.Fill;
        _events.BorderStyle = BorderStyle.None;
        _events.CheckOnClick = true;
        _events.Font = new Font("Segoe UI", 8.5f);
        // Official Tracealyzer 4.12 event types (z9.h): User, Scheduling,
        // Notice, Service, Raw. Raw Events only appear for traces with raw
        // events, which this reader does not model yet.
        foreach (var category in new[]
        {
            TraceEventCategory.User, TraceEventCategory.Scheduling,
            TraceEventCategory.Notice, TraceEventCategory.Service,
        })
        {
            _events.Items.Add(new EventTypeItem(category), true);
        }
        _events.ItemCheck += (_, e) =>
        {
            if (_syncing) return;
            if (e.Index < 0 || e.Index >= _events.Items.Count) return;
            if (_events.Items[e.Index] is EventTypeItem item)
            {
                _filter.SetCategoryVisible(item.Category,
                    e.NewValue == CheckState.Checked);
                BeginInvoke(new Action(() =>
                    FilterChanged?.Invoke(this, EventArgs.Empty)));
            }
        };

        var searchPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 26,
            Padding = new Padding(0, 2, 0, 2),
        };
        var searchLabel = new Label
        {
            AutoSize = true,
            Location = new Point(0, 5),
            Text = "Search",
        };
        _search.Location = new Point(48, 3);
        _search.Width = 180;
        _search.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                         AnchorStyles.Right;
        _search.TextChanged += (_, _) => ApplyActorSearch();
        searchPanel.Resize += (_, _) =>
        {
            _search.Width = Math.Max(60,
                searchPanel.Width - _search.Left - 2);
        };
        searchPanel.Controls.Add(searchLabel);
        searchPanel.Controls.Add(_search);

        var tools = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 30,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
        };
        var all = new Button
        {
            Text = "Enable All",
            Size = new Size(78, 24),
            Margin = new Padding(0, 3, 4, 0),
        };
        all.Click += (_, _) => SetAll(true);
        var none = new Button
        {
            Text = "Disable All",
            Size = new Size(78, 24),
            Margin = new Padding(0, 3, 4, 0),
        };
        none.Click += (_, _) => SetAll(false);
        var save = new Button
        {
            Text = "Save",
            Size = new Size(56, 24),
            Margin = new Padding(0, 3, 4, 0),
        };
        save.Click += (_, _) => SaveWithDialog();
        var load = new Button
        {
            Text = "Load",
            Size = new Size(56, 24),
            Margin = new Padding(0, 3, 0, 0),
        };
        load.Click += (_, _) => LoadWithDialog();
        _toolTip.SetToolTip(all, "Enable all filter objects and event types");
        _toolTip.SetToolTip(none, "Disable all filter objects and event types");
        _toolTip.SetToolTip(save, "Save this filter to a JSON file");
        _toolTip.SetToolTip(load, "Load a filter from a JSON file");
        tools.Controls.Add(all);
        tools.Controls.Add(none);
        tools.Controls.Add(save);
        tools.Controls.Add(load);

        Controls.Add(_events);
        Controls.Add(eventTitle);
        Controls.Add(_actorsTree);
        Controls.Add(actorTitle);
        Controls.Add(tools);
        Controls.Add(searchPanel);
        ClientSizeChanged += (_, _) => UpdateFilterTreeHeight();
        UpdateFilterTreeHeight();
    }

    /// <summary>
    /// Keep both the object tree and the Event Types list usable when the
    /// panel is docked at its default height.
    /// </summary>
    private void UpdateFilterTreeHeight()
    {
        int height = Math.Max(100, ClientSize.Height - 220);
        if (_actorsTree.Height != height) _actorsTree.Height = height;
    }

    protected override string GetPersistString() => "FilterTool";

    /// <summary>
    /// Populates the actor list for a trace. The retained hidden-actor
    /// selection is applied to the new actor objects first, so a live
    /// refresh (which rebuilds the whole model once per second) does not
    /// resurrect actors the user hid.
    /// </summary>
    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        if (trace != null) _filter.ApplyActorVisibility(trace);
        ApplyActorSearch();
    }

    public int DisplayedActorCount
    {
        get
        {
            int count = 0;
            foreach (TreeNode group in _actorsTree.Nodes)
            {
                foreach (TreeNode node in group.Nodes)
                {
                    if (node.Tag is TraceActor) count++;
                }
            }
            return count;
        }
    }

    /// <summary>Object leaves currently listed in the filter tree.</summary>
    public int DisplayedObjectCount
    {
        get
        {
            int count = 0;
            foreach (TreeNode node in _actorsTree.Nodes)
                count += CountObjectNodes(node);
            return count;
        }
    }

    private static int CountObjectNodes(TreeNode node)
    {
        int count = node.Tag is ObjectTag ? 1 : 0;
        foreach (TreeNode child in node.Nodes)
            count += CountObjectNodes(child);
        return count;
    }

    /// <summary>User-event channel leaves currently listed.</summary>
    public int DisplayedChannelCount
    {
        get
        {
            int count = 0;
            foreach (TreeNode node in _actorsTree.Nodes)
                count += CountChannelNodes(node);
            return count;
        }
    }

    private static int CountChannelNodes(TreeNode node)
    {
        int count = node.Tag is ChannelTag ? 1 : 0;
        foreach (TreeNode child in node.Nodes)
            count += CountChannelNodes(child);
        return count;
    }

    public void SetActorSearch(string text) => _search.Text = text ?? "";

    /// <summary>
    /// Official filter hierarchy: actors under Tasks and ISRs, kernel
    /// objects under Services with one group per object type. Groups use a
    /// real tri-state checkbox (checked / partially checked / unchecked);
    /// clicking a group applies the new state to all of its children.
    /// </summary>
    private void ApplyActorSearch()
    {
        _partialNodes.Clear();
        _syncing = true;
        _actorsTree.BeginUpdate();
        try
        {
            _actorsTree.Nodes.Clear();
            if (_trace == null) return;
            string term = _search.Text.Trim();
            AddActorGroup("Tasks", _trace.Actors.Where(a => !a.IsIsr)
                .OrderBy(a => a.Priority), term);
            AddActorGroup("ISRs", _trace.Actors.Where(a => a.IsIsr)
                .OrderBy(a => a.Priority), term);
            AddChannelGroup(term);
            AddObjectGroups(term);
            RefreshGroupStates();
            _actorsTree.ExpandAll();
        }
        finally
        {
            _actorsTree.EndUpdate();
            _syncing = false;
        }
        if (_actorsTree.Nodes.Count > 0)
            _actorsTree.TopNode = _actorsTree.Nodes[0];
    }

    private void AddActorGroup(string title,
        IEnumerable<TraceActor> actors, string term)
    {
        var matching = actors.Where(a => term.Length == 0 ||
            a.Name.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
            .ToList();
        if (matching.Count == 0) return;
        var group = new TreeNode(title) { Tag = new GroupTag() };
        foreach (TraceActor actor in matching)
        {
            group.Nodes.Add(new TreeNode(actor.Name)
            {
                Tag = actor,
                Checked = actor.Visible,
            });
        }
        _actorsTree.Nodes.Add(group);
    }

    private void AddChannelGroup(string term)
    {
        var channels = ChannelNames().ToList();
        if (channels.Count == 0) return;
        bool groupMatches = "User Event Channels".IndexOf(term,
            StringComparison.OrdinalIgnoreCase) >= 0;
        var matching = channels.Where(channel => term.Length == 0 ||
                groupMatches ||
                channel.IndexOf(term,
                    StringComparison.OrdinalIgnoreCase) >= 0)
            .ToList();
        if (matching.Count == 0) return;
        var group = new TreeNode("User Event Channels")
        {
            Tag = new GroupTag(),
        };
        foreach (string channel in matching)
        {
            group.Nodes.Add(new TreeNode(channel)
            {
                Tag = new ChannelTag(channel),
                Checked = _filter.IsChannelVisible(channel),
            });
        }
        _actorsTree.Nodes.Add(group);
    }

    private IEnumerable<string> ChannelNames()
    {
        if (_trace == null) yield break;
        foreach (string channel in _trace.Log
                     .Where(entry => entry.Kind == EventKind.UserEvent &&
                         !string.IsNullOrEmpty(entry.Channel))
                     .Select(entry => entry.Channel)
                     .Distinct()
                     .OrderBy(name => name, StringComparer.Ordinal))
        {
            yield return channel;
        }
    }

    private void AddObjectGroups(string term)
    {
        if (_trace == null) return;
        var objects = _trace.Objects
            .Where(o => !IsActorObjectType(o.Type))
            .GroupBy(o => o.Key, StringComparer.Ordinal)
            .Select(g => g.First())
            .ToList();
        if (objects.Count == 0) return;
        var services = new TreeNode("Services") { Tag = new GroupTag() };
        foreach (var group in objects
                     .GroupBy(o => ObjectGroupTitle(o.Type))
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            bool groupMatches = group.Key.IndexOf(term,
                StringComparison.OrdinalIgnoreCase) >= 0;
            var matching = group.Where(o => term.Length == 0 || groupMatches ||
                    ObjectMatches(o, term))
                .OrderBy(ObjectDisplayName, StringComparer.Ordinal)
                .ToList();
            if (matching.Count == 0) continue;
            var groupNode = new TreeNode(group.Key) { Tag = new GroupTag() };
            foreach (TraceObject obj in matching)
            {
                groupNode.Nodes.Add(new TreeNode(ObjectDisplayName(obj))
                {
                    Tag = new ObjectTag(obj.Key),
                    Checked = _filter.IsObjectVisible(obj.Key),
                });
            }
            services.Nodes.Add(groupNode);
        }
        if (services.Nodes.Count > 0) _actorsTree.Nodes.Add(services);
    }

    private static bool IsActorObjectType(string type) =>
        string.Equals(type, "Thread", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "ISR", StringComparison.OrdinalIgnoreCase);

    private static string ObjectGroupTitle(string type) => type switch
    {
        null or "" => "Other",
        "MessageQueue" => "Queue",
        "Unknown" => "Other",
        _ => type,
    };

    private static string ObjectDisplayName(TraceObject obj) =>
        string.IsNullOrEmpty(obj.Name)
            ? "0x" + obj.Handle.ToString("X")
            : obj.Name;

    private static bool ObjectMatches(TraceObject obj, string term) =>
        ObjectDisplayName(obj).IndexOf(term,
            StringComparison.OrdinalIgnoreCase) >= 0 ||
        (obj.Key ?? "").IndexOf(term,
            StringComparison.OrdinalIgnoreCase) >= 0;

    private void ActorNodeChecked(TreeNode node)
    {
        if (_syncing || node == null) return;
        bool wasPartial = _partialNodes.Contains(node);
        if (node.Tag is TraceActor actor)
        {
            actor.Visible = node.Checked;
            _filter.SetActorVisible(actor.Name, node.Checked);
        }
        else if (node.Tag is ObjectTag obj)
        {
            _filter.SetObjectVisible(obj.Key, node.Checked);
        }
        else if (node.Tag is ChannelTag channelTag)
        {
            _filter.SetChannelVisible(channelTag.Name, node.Checked);
        }
        else if (node.Tag is GroupTag)
        {
            // A partially checked group toggles to fully checked on the
            // first click (the native box briefly reports unchecked).
            bool visible = wasPartial || node.Checked;
            _syncing = true;
            try
            {
                SetSubtreeVisible(node, visible);
                node.Checked = visible;
                _partialNodes.Remove(node);
            }
            finally
            {
                _syncing = false;
            }
        }
        else
        {
            return;
        }
        RefreshGroupStates();
        _filter.CaptureActorVisibility(_trace);
        _actorsTree.Invalidate();
        NotifyFilterChanged();
    }

    private void SetSubtreeVisible(TreeNode node, bool visible)
    {
        foreach (TreeNode child in node.Nodes)
        {
            child.Checked = visible;
            _partialNodes.Remove(child);
            if (child.Tag is TraceActor childActor)
            {
                childActor.Visible = visible;
                _filter.SetActorVisible(childActor.Name, visible);
            }
            else if (child.Tag is ObjectTag childObject)
            {
                _filter.SetObjectVisible(childObject.Key, visible);
            }
            else if (child.Tag is ChannelTag childChannel)
            {
                _filter.SetChannelVisible(childChannel.Name, visible);
            }
            else if (child.Tag is GroupTag)
            {
                SetSubtreeVisible(child, visible);
            }
        }
    }

    /// <summary>
    /// Recomputes every group checkbox from its children. A native checked
    /// box plus an entry in <see cref="_partialNodes"/> is painted as a dash.
    /// </summary>
    private void RefreshGroupStates()
    {
        bool previous = _syncing;
        _syncing = true;
        try
        {
            foreach (TreeNode node in _actorsTree.Nodes)
                UpdateGroupState(node);
        }
        finally
        {
            _syncing = previous;
        }
    }

    private void UpdateGroupState(TreeNode group)
    {
        if (group.Nodes.Count == 0)
        {
            _partialNodes.Remove(group);
            group.Checked = false;
            return;
        }
        foreach (TreeNode child in group.Nodes)
        {
            if (child.Tag is GroupTag) UpdateGroupState(child);
        }
        int checkedCount = 0;
        int partialCount = 0;
        foreach (TreeNode child in group.Nodes)
        {
            if (_partialNodes.Contains(child)) partialCount++;
            else if (child.Checked) checkedCount++;
        }
        if (partialCount > 0 ||
            (checkedCount > 0 && checkedCount < group.Nodes.Count))
        {
            group.Checked = true;
            _partialNodes.Add(group);
        }
        else
        {
            group.Checked = checkedCount == group.Nodes.Count;
            _partialNodes.Remove(group);
        }
    }

    private void DrawFilterNode(object sender, DrawTreeNodeEventArgs e)
    {
        if (e.Node == null) return;
        if (_partialNodes.Contains(e.Node))
        {
            // Overpaint the native checked box with a tri-state dash.
            Rectangle box = new(
                Math.Max(0, e.Bounds.Left - 18),
                e.Bounds.Top + 3, 13, 13);
            using (var brush = new SolidBrush(_actorsTree.BackColor))
            {
                e.Graphics.FillRectangle(brush, box);
            }
            ControlPaint.DrawBorder(e.Graphics, box,
                SystemColors.ControlDark, ButtonBorderStyle.Solid);
            int y = box.Top + box.Height / 2;
            using var pen = new Pen(SystemColors.ControlText, 2f);
            e.Graphics.DrawLine(pen, box.Left + 3, y,
                box.Right - 4, y);
        }
        if (e.Bounds.IsEmpty) return;
        Color color = (e.State & TreeNodeStates.Selected) != 0 &&
                      _actorsTree.Focused
            ? SystemColors.HighlightText
            : _actorsTree.ForeColor;
        TextRenderer.DrawText(e.Graphics, e.Node.Text,
            e.Node.NodeFont ?? _actorsTree.Font, e.Bounds, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }

    private void NotifyFilterChanged()
    {
        if (IsHandleCreated)
        {
            BeginInvoke(new Action(() =>
                FilterChanged?.Invoke(this, EventArgs.Empty)));
        }
        else
        {
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Enables or disables every filter object and event category.</summary>
    public void SetAll(bool visible)
    {
        if (_trace != null)
        {
            foreach (TraceActor actor in _trace.Actors)
            {
                actor.Visible = visible;
                _filter.SetActorVisible(actor.Name, visible);
            }
            foreach (TraceObject obj in _trace.Objects)
            {
                if (!IsActorObjectType(obj.Type))
                    _filter.SetObjectVisible(obj.Key, visible);
            }
            foreach (string channel in ChannelNames())
                _filter.SetChannelVisible(channel, visible);
            if (visible) _filter.ClearHiddenObjects();
            if (visible) _filter.ClearHiddenChannels();
        }
        foreach (var value in Enum.GetValues(
                     typeof(TraceEventCategory)))
        {
            _filter.SetCategoryVisible((TraceEventCategory)value, visible);
        }
        _syncing = true;
        try
        {
            foreach (TreeNode group in _actorsTree.Nodes)
            {
                SetSubtreeVisible(group, visible);
                group.Checked = visible;
                _partialNodes.Remove(group);
            }
            RefreshGroupStates();
            for (int i = 0; i < _events.Items.Count; i++)
                _events.SetItemChecked(i, visible);
        }
        finally
        {
            _syncing = false;
        }
        _actorsTree.Invalidate();
        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    public TraceFilterState CaptureState()
    {
        var state = new TraceFilterState();
        if (_trace != null)
        {
            foreach (TraceActor actor in _trace.Actors)
            {
                if (!actor.Visible) state.HiddenActors.Add(actor.Name);
            }
        }
        foreach (var value in Enum.GetValues(
                     typeof(TraceEventCategory)))
        {
            var category = (TraceEventCategory)value;
            if (!_filter.IsCategoryVisible(category))
            {
                state.HiddenCategories.Add(category.ToString());
            }
        }
        state.HiddenObjects.AddRange(_filter.HiddenObjects);
        state.HiddenChannels.AddRange(_filter.HiddenChannels);
        return state;
    }

    public void ApplyState(TraceFilterState state)
    {
        if (state == null) return;
        state.HiddenActors ??= new List<string>();
        state.HiddenCategories ??= new List<string>();
        state.HiddenObjects ??= new List<string>();
        state.HiddenChannels ??= new List<string>();
        if (_trace != null)
        {
            foreach (TraceActor actor in _trace.Actors)
            {
                bool visible = !state.HiddenActors.Any(name =>
                    string.Equals(name, actor.Name,
                        StringComparison.Ordinal));
                actor.Visible = visible;
                _filter.SetActorVisible(actor.Name, visible);
            }
        }
        _filter.SetHiddenObjects(state.HiddenObjects);
        _filter.SetHiddenChannels(state.HiddenChannels);
        foreach (var value in Enum.GetValues(
                     typeof(TraceEventCategory)))
        {
            var category = (TraceEventCategory)value;
            bool visible = !state.HiddenCategories.Any(name =>
                string.Equals(name, category.ToString(),
                    StringComparison.OrdinalIgnoreCase));
            _filter.SetCategoryVisible(category, visible);
        }
        ApplyActorSearch();
        _syncing = true;
        try
        {
            for (int i = 0; i < _events.Items.Count; i++)
            {
                if (_events.Items[i] is EventTypeItem item)
                {
                    _events.SetItemChecked(i,
                        _filter.IsCategoryVisible(item.Category));
                }
            }
        }
        finally
        {
            _syncing = false;
        }
        _actorsTree.Invalidate();
        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SaveFilterTo(string path)
    {
        File.WriteAllText(path, JsonConvert.SerializeObject(
            CaptureState(), Formatting.Indented),
            new UTF8Encoding(false));
    }

    public bool LoadFilterFrom(string path, out string error)
    {
        error = null;
        try
        {
            var state = JsonConvert.DeserializeObject<TraceFilterState>(
                File.ReadAllText(path));
            if (state == null)
            {
                error = "Filter file is empty or invalid.";
                return false;
            }
            ApplyState(state);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void SaveWithDialog()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save Trace Filter",
            Filter = "Trace filter (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json",
            AddExtension = true,
            FileName = "trace-filter.json",
            InitialDirectory = FilterDirectory(),
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            SaveFilterTo(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(FindForm(), "Save failed: " + ex.Message,
                "Filter", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadWithDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Load Trace Filter",
            Filter = "Trace filter (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json",
            CheckFileExists = true,
            InitialDirectory = FilterDirectory(),
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (!LoadFilterFrom(dialog.FileName, out string error))
        {
            MessageBox.Show(FindForm(), "Load failed: " + error,
                "Filter", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string FilterDirectory()
    {
        string directory = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Filters");
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch
        {
            // Fall back to the dialog's default directory.
        }
        return directory;
    }

    /// <summary>
    /// Mirrors actor visibility that was toggled elsewhere (canvas lane
    /// header, Actors menu) back into the checkbox list and the retained
    /// hidden-name set.
    /// </summary>
    public void SyncActorChecks()
    {
        if (_trace == null) return;
        _syncing = true;
        try
        {
            foreach (TreeNode group in _actorsTree.Nodes)
                SyncActorNode(group);
            RefreshGroupStates();
            _filter.CaptureActorVisibility(_trace);
        }
        finally
        {
            _syncing = false;
        }
        _actorsTree.Invalidate();
    }

    private static void SyncActorNode(TreeNode node)
    {
        foreach (TreeNode child in node.Nodes)
        {
            if (child.Tag is TraceActor actor)
            {
                if (child.Checked != actor.Visible)
                    child.Checked = actor.Visible;
            }
            else if (child.Nodes.Count > 0)
            {
                SyncActorNode(child);
            }
        }
    }


    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }

    /// <summary>Group node (Tasks, ISRs, Services, or an object type).</summary>
    private sealed class GroupTag
    {
    }

    /// <summary>Leaf node for one kernel object in the Filter view.</summary>
    private sealed class ObjectTag
    {
        public string Key { get; }

        public ObjectTag(string key) { Key = key; }
    }

    /// <summary>Leaf node for one user-event channel.</summary>
    private sealed class ChannelTag
    {
        public string Name { get; }

        public ChannelTag(string name) { Name = name; }
    }

    private sealed class EventTypeItem
    {
        public TraceEventCategory Category;
        public EventTypeItem(TraceEventCategory category) { Category = category; }
        public override string ToString() => Category switch
        {
            TraceEventCategory.User => "User Events",
            TraceEventCategory.Scheduling => "Scheduling Events",
            TraceEventCategory.Notice => "Notice Events",
            TraceEventCategory.Service => "Service Events",
            _ => Category.ToString() + " Events",
        };
    }
}
