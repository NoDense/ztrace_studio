using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official 4.12 User Events (custom) view: a text log of recorder user
/// events with File > Export/Export All and Format > Timestamp/Actor
/// Name/Tab Separated, plus a right-side Filter group (text, Regex,
/// Case Insensitive). Rendering follows the official custom surface: one
/// line per event, SystemFonts.DefaultFont at x=15, selected line red and
/// the hovered line blue. The official picture-box surface is replaced by a
/// double-buffered Control with the same external line scrollbar.
/// </summary>
public sealed class UserEventLogDocument : DockContent
{
    private readonly UserEventSurface _surface = new();
    private readonly VScrollBar _scroll = new();
    private readonly TextBox _filter = new();
    private readonly CheckBox _regex = new();
    private readonly CheckBox _caseInsensitive = new();
    private readonly ToolStripMenuItem _timestampItem;
    private readonly ToolStripMenuItem _actorItem;
    private readonly ToolStripMenuItem _tabItem;
    private readonly List<TraceLogEntry> _entries = new();
    private readonly List<TraceLogEntry> _view = new();

    private DemoTrace _trace;
    private TraceLogEntry _selected;
    private TraceLogEntry _hover;
    private string _timedOutRegex;
    private bool _showTimestamp = true;
    private bool _showActor;
    private bool _useTabs;
    private bool _updatingChecks;

    public UserEventLogDocument()
    {
        Text = "User Events (custom)";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Font = SystemFonts.DefaultFont;

        var menu = new MenuStrip
        {
            Dock = DockStyle.Top,
            Font = SystemFonts.DefaultFont,
        };
        var file = new ToolStripMenuItem("File");
        var export = new ToolStripMenuItem("Export...", null,
            (_, _) => ExportDialog(all: false));
        var exportAll = new ToolStripMenuItem("Export All...", null,
            (_, _) => ExportDialog(all: true));
        file.DropDownItems.AddRange(new ToolStripItem[]
        {
            export, exportAll,
        });
        var format = new ToolStripMenuItem("Format");
        _timestampItem = new ToolStripMenuItem("Timestamp")
        {
            CheckOnClick = true,
            Checked = true,
        };
        _actorItem = new ToolStripMenuItem("Actor Name")
        {
            CheckOnClick = true,
        };
        _tabItem = new ToolStripMenuItem("Tab Separated")
        {
            CheckOnClick = true,
        };
        _timestampItem.Click += (_, _) =>
        {
            if (!_updatingChecks) ShowTimestamp = _timestampItem.Checked;
        };
        _actorItem.Click += (_, _) =>
        {
            if (!_updatingChecks) ShowActor = _actorItem.Checked;
        };
        _tabItem.Click += (_, _) =>
        {
            if (!_updatingChecks) UseTabs = _tabItem.Checked;
        };
        format.DropDownItems.AddRange(new ToolStripItem[]
        {
            _timestampItem, _actorItem,
            new ToolStripSeparator(), _tabItem,
        });
        menu.Items.AddRange(new ToolStripItem[] { file, format });

        _filter.TextChanged += (_, _) => RebuildView();
        _filter.Font = SystemFonts.DefaultFont;
        _regex.Text = "Regex";
        _regex.AutoSize = true;
        _regex.CheckedChanged += (_, _) => RebuildView();
        _caseInsensitive.Text = "Case Insensitive";
        _caseInsensitive.AutoSize = true;
        _caseInsensitive.CheckedChanged += (_, _) => RebuildView();

        var filterLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0),
        };
        filterLayout.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        filterLayout.RowStyles.Add(
            new RowStyle(SizeType.Percent, 33.33f));
        filterLayout.RowStyles.Add(
            new RowStyle(SizeType.Percent, 33.33f));
        filterLayout.RowStyles.Add(
            new RowStyle(SizeType.Percent, 33.34f));
        _filter.Dock = DockStyle.Fill;
        _regex.Dock = DockStyle.Fill;
        _caseInsensitive.Dock = DockStyle.Fill;
        filterLayout.Controls.Add(_filter, 0, 0);
        filterLayout.Controls.Add(_regex, 0, 1);
        filterLayout.Controls.Add(_caseInsensitive, 0, 2);

        var filterGroup = new GroupBox
        {
            Text = "Filter",
            Dock = DockStyle.Top,
            Height = 110,
            MinimumSize = new Size(130, 100),
            Padding = new Padding(3),
        };
        filterGroup.Controls.Add(filterLayout);
        var filterHost = new Panel { Dock = DockStyle.Fill };
        filterHost.Controls.Add(filterGroup);

        _surface.Dock = DockStyle.Fill;
        _surface.Owner = this;
        _scroll.Dock = DockStyle.Fill;
        _scroll.Width = 20;
        _scroll.TabStop = false;
        _scroll.ValueChanged += (_, _) => _surface.Invalidate();
        _surface.Resize += (_, _) => UpdateScrollRange();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0),
        };
        layout.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130f));
        layout.Controls.Add(_surface, 0, 0);
        layout.Controls.Add(_scroll, 1, 0);
        layout.Controls.Add(filterHost, 2, 0);

        Controls.Add(layout);
        Controls.Add(menu);
    }

    protected override string GetPersistString() => "UserEventLog";

    /// <summary>Raised on a single left click on a user-event line.</summary>
    public event EventHandler<TraceLogEntry> EventActivated;

    public bool ShowTimestamp
    {
        get => _showTimestamp;
        set
        {
            if (_showTimestamp == value) return;
            _showTimestamp = value;
            SyncChecks();
            _surface.Invalidate();
        }
    }

    public bool ShowActor
    {
        get => _showActor;
        set
        {
            if (_showActor == value) return;
            _showActor = value;
            SyncChecks();
            _surface.Invalidate();
        }
    }

    public bool UseTabs
    {
        get => _useTabs;
        set
        {
            if (_useTabs == value) return;
            _useTabs = value;
            SyncChecks();
            _surface.Invalidate();
        }
    }

    public int TotalCount => _entries.Count;

    public int VisibleCount => _view.Count;

    public TraceLogEntry SelectedEntry => _selected;

    internal int RowHeight => SystemFonts.DefaultFont.Height + 1;

    public void SetTrace(DemoTrace trace)
    {
        long selectedId = _selected?.SourceId ?? 0;
        _trace = trace;
        _entries.Clear();
        if (trace != null)
        {
            foreach (TraceLogEntry entry in trace.Log)
            {
                if (entry == null || entry.Kind != EventKind.UserEvent)
                    continue;
                _entries.Add(entry);
            }
        }
        RebuildView(selectedId);
    }

    /// <summary>Re-renders timestamps after a Time Format/Offset change.</summary>
    public void RefreshTimeFormat()
    {
        _surface.Invalidate();
    }

    /// <summary>
    /// Selects the user-event row matching a Trace View selection. Non-user
    /// selections clear the log highlight (official keeps one selected row).
    /// </summary>
    public void SyncSelection(TraceSelectionEventArgs selection)
    {
        TraceLogEntry match = null;
        if (selection?.Source == TraceSelectionSource.Event &&
            selection.Label != null && selection.Label.SourceId != 0)
        {
            match = _view.FirstOrDefault(e =>
                e.SourceId == selection.Label.SourceId);
        }
        if (ReferenceEquals(match, _selected)) return;
        _selected = match;
        if (match != null) EnsureVisible(match);
        _surface.Invalidate();
    }

    /// <summary>Writes the filtered (or all) user events as formatted text.</summary>
    public int ExportTo(string path, bool all)
    {
        List<TraceLogEntry> entries = all ? _entries : _view;
        var lines = new List<string>(entries.Count);
        foreach (TraceLogEntry entry in entries)
        {
            lines.Add(FormatLine(entry));
        }
        File.WriteAllLines(path, lines);
        return entries.Count;
    }

    /// <summary>Exports to a caller-provided path and returns the line count.</summary>
    internal string FormatLine(TraceLogEntry entry)
    {
        string separator = _useTabs ? "\t" : "  ";
        var text = new StringBuilder();
        if (_showTimestamp)
        {
            text.Append(TraceFormat.Clock(entry.Time));
        }
        if (_showActor)
        {
            if (text.Length > 0) text.Append(separator);
            text.Append(string.IsNullOrEmpty(entry.ActorName)
                ? entry.Actor?.Name ?? ""
                : entry.ActorName);
        }
        if (text.Length > 0) text.Append(separator);
        text.Append(entry.Text);
        return text.ToString();
    }

    private void SyncChecks()
    {
        _updatingChecks = true;
        try
        {
            _timestampItem.Checked = _showTimestamp;
            _actorItem.Checked = _showActor;
            _tabItem.Checked = _useTabs;
        }
        finally
        {
            _updatingChecks = false;
        }
    }

    private void RebuildView(long selectedId = 0)
    {
        _view.Clear();
        foreach (TraceLogEntry entry in _entries)
        {
            if (Matches(entry)) _view.Add(entry);
        }
        if (selectedId != 0)
        {
            _selected = _view.FirstOrDefault(e =>
                e.SourceId == selectedId);
        }
        if (_selected != null && !_view.Contains(_selected))
        {
            _selected = null;
        }
        UpdateScrollRange();
        _surface.Invalidate();
    }

    private bool Matches(TraceLogEntry entry)
    {
        string query = _filter.Text;
        if (string.IsNullOrEmpty(query)) return true;
        if (_regex.Checked)
        {
            if (string.Equals(query, _timedOutRegex,
                    StringComparison.Ordinal))
            {
                return false;
            }
            try
            {
                return Regex.IsMatch(entry.Text, query,
                    _caseInsensitive.Checked
                        ? RegexOptions.IgnoreCase
                        : RegexOptions.None,
                    TimeSpan.FromMilliseconds(250));
            }
            catch (ArgumentException)
            {
                // Official bq: invalid regex behaves as "show everything".
                return true;
            }
            catch (RegexMatchTimeoutException)
            {
                // Remember the pathological pattern so filtering the rest
                // of the log does not pay the same timeout per row.
                _timedOutRegex = query;
                return false;
            }
        }
        return _caseInsensitive.Checked
            ? entry.Text.IndexOf(query,
                StringComparison.OrdinalIgnoreCase) >= 0
            : entry.Text.Contains(query);
    }

    internal int VisibleRows => Math.Max(1,
        (_surface.ClientSize.Height - 5) / Math.Max(1, RowHeight));

    private void UpdateScrollRange()
    {
        int rows = VisibleRows;
        int maximum = Math.Max(0, _view.Count - rows);
        _scroll.Minimum = 0;
        _scroll.Maximum = Math.Max(0, maximum);
        _scroll.LargeChange = rows;
        _scroll.SmallChange = 1;
        _scroll.Enabled = maximum > 0;
        if (_scroll.Value > maximum) _scroll.Value = maximum;
    }

    private void EnsureVisible(TraceLogEntry entry)
    {
        int index = _view.IndexOf(entry);
        if (index < 0) return;
        int rows = VisibleRows;
        if (index < _scroll.Value)
        {
            _scroll.Value = index;
        }
        else if (index >= _scroll.Value + rows)
        {
            _scroll.Value = Math.Min(
                Math.Max(0, _view.Count - rows), index - rows + 1);
        }
        UpdateScrollRange();
    }

    internal void PaintSurface(Graphics g, Size size)
    {
        int rowHeight = Math.Max(1, RowHeight);
        int start = Math.Min(_scroll.Value, Math.Max(0, _view.Count - 1));
        float y = 5f;
        for (int i = start; i < _view.Count; i++)
        {
            if (y >= size.Height) break;
            TraceLogEntry entry = _view[i];
            Brush brush = ReferenceEquals(entry, _selected)
                ? Brushes.Red
                : ReferenceEquals(entry, _hover)
                    ? Brushes.Blue
                    : Brushes.Black;
            g.DrawString(FormatLine(entry), SystemFonts.DefaultFont,
                brush, 15f, y);
            y += rowHeight;
        }
    }

    internal void SurfaceMouseMove(Point point)
    {
        TraceLogEntry hover = RowAt(point);
        if (ReferenceEquals(hover, _hover)) return;
        _hover = hover;
        _surface.Invalidate();
    }

    internal void SurfaceMouseLeave()
    {
        if (_hover == null && _selected == null) return;
        _hover = null;
        _surface.Invalidate();
    }

    internal void SurfaceClick(Point point)
    {
        TraceLogEntry entry = RowAt(point);
        if (entry == null) return;
        _selected = entry;
        EnsureVisible(entry);
        _surface.Invalidate();
        EventActivated?.Invoke(this, entry);
    }

    internal void SurfaceMouseWheel(MouseEventArgs e)
    {
        int lineDelta = e.Delta / 40;
        int value = Math.Max(_scroll.Minimum,
            Math.Min(_scroll.Maximum, _scroll.Value - lineDelta));
        if (value == _scroll.Value) return;
        _scroll.Value = value;
        _surface.Invalidate();
    }

    private TraceLogEntry RowAt(Point point)
    {
        if (_view.Count == 0) return null;
        int row = (point.Y - 5) / Math.Max(1, RowHeight);
        if (row < 0) return null;
        int index = _scroll.Value + row;
        return index >= 0 && index < _view.Count ? _view[index] : null;
    }

    private void ExportDialog(bool all)
    {
        if (_trace == null)
        {
            MessageBox.Show(this, "No trace loaded.", "User Events",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Title = all ? "Export All User Events" : "Export User Events",
            Filter = "Text files|*.txt|All Files|*.*",
            FileName = Path.GetFileNameWithoutExtension(_trace.Name) +
                       "_UserEvents.txt",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ExportTo(dialog.FileName, all);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Unable to export user events: " +
                ex.Message, "User Events", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    /// <summary>Double-buffered custom line surface with the official colors.</summary>
    private sealed class UserEventSurface : Control
    {
        public UserEventLogDocument Owner;

        public UserEventSurface()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.White;
            TabStop = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(Color.White);
            Owner?.PaintSurface(e.Graphics, ClientSize);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Owner?.SurfaceMouseMove(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Owner?.SurfaceMouseLeave();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left) Owner?.SurfaceClick(e.Location);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Owner != null)
            {
                Owner.SurfaceMouseWheel(e);
                return;
            }
            base.OnMouseWheel(e);
        }
    }
}
