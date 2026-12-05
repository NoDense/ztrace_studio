using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Performed Events view: the events performed by the currently
/// selected actor, with Previous/Clone/Next and a "Filter events by text"
/// cue banner. Clone (a second copy of the view) is disabled in this
/// single-instance implementation.
/// </summary>
public sealed class PerformedEventsDocument : DockContent
{
    private const int EmSetCueBanner = 0x1501;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
        IntPtr wParam, string lParam);

    private readonly ListView _list = new();
    private readonly TextBox _filter = new();
    private readonly ToolStripButton _previous;
    private readonly ToolStripButton _next;
    private readonly ToolStripButton _clone;
    private readonly List<TraceLogEntry> _all = new();
    private readonly List<TraceLogEntry> _view = new();
    private readonly ColumnHeader _timeColumn;
    private readonly ColumnHeader _textColumn;
    private readonly Label _countLabel = new();

    private DemoTrace _trace;
    private TraceActor _actor;
    private bool _updating;

    public PerformedEventsDocument()
    {
        Text = "Performed Events";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(2);

        var tools = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
            Padding = new Padding(4, 2, 4, 2),
            RenderMode = ToolStripRenderMode.System,
        };
        _previous = new ToolStripButton("Previous")
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
        };
        _previous.Click += (_, _) => MoveSelection(-1);
        _clone = new ToolStripButton("Clone")
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            Enabled = false,
            ToolTipText = "Create new copy of this view",
        };
        _next = new ToolStripButton("Next")
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
        };
        _next.Click += (_, _) => MoveSelection(1);
        var filterHost = new ToolStripControlHost(_filter)
        {
            AutoSize = false,
            Width = 220,
        };
        _filter.Width = 220;
        _filter.TextChanged += (_, _) => ApplyFilter();
        _filter.HandleCreated += (_, _) => SendMessage(_filter.Handle,
            EmSetCueBanner, (IntPtr)1, "Filter events by text");
        tools.Items.Add(_previous);
        tools.Items.Add(_clone);
        tools.Items.Add(_next);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(filterHost);

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.GridLines = false;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.Font = new Font("Segoe UI", 8.5f);
        _timeColumn = new ColumnHeader
        {
            Text = "Timestamp",
            Width = 130,
        };
        _textColumn = new ColumnHeader
        {
            Text = "Event",
            Width = 320,
        };
        _list.Columns.AddRange(new[] { _timeColumn, _textColumn });
        _list.Resize += (_, _) =>
            _textColumn.Width = Math.Max(80,
                _list.ClientSize.Width - _timeColumn.Width - 4);
        _list.DoubleClick += (_, _) => ActivateSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                ActivateSelected();
                e.SuppressKeyPress = true;
            }
        };

        _countLabel.Dock = DockStyle.Bottom;
        _countLabel.Height = 20;
        _countLabel.TextAlign = ContentAlignment.MiddleLeft;
        _countLabel.Padding = new Padding(4, 0, 0, 0);
        _countLabel.ForeColor = Color.FromArgb(0x66, 0x6E, 0x78);
        _countLabel.Font = new Font("Segoe UI", 8f);

        Controls.Add(_list);
        Controls.Add(_countLabel);
        Controls.Add(tools);
    }

    protected override string GetPersistString() => "PerformedEvents";

    public event EventHandler<TraceLogEntry> EventActivated;

    public int EventCount => _view.Count;

    public int TotalEventCount => _all.Count;

    public TraceActor Actor => _actor;

    public TraceLogEntry SelectedEntry =>
        _list.SelectedItems.Count > 0
            ? _list.SelectedItems[0].Tag as TraceLogEntry
            : null;

    public void SetTrace(DemoTrace trace)
    {
        if (ReferenceEquals(_trace, trace)) return;
        _trace = trace;
        ResetState();
    }

    public void UpdateSelection(TraceSelectionEventArgs selection,
        DemoTrace trace)
    {
        if (!ReferenceEquals(_trace, trace))
        {
            // A new projection invalidates every TraceActor/TraceLogEntry
            // reference; do not leave the previous trace's rows on screen.
            _trace = trace;
            ResetState();
        }
        if (selection?.Actor == null) return;
        if (ReferenceEquals(_actor, selection.Actor) &&
            _all.Count > 0)
        {
            return;
        }
        _actor = selection.Actor;
        Rebuild();
    }

    private void ResetState()
    {
        _all.Clear();
        _view.Clear();
        _list.Items.Clear();
        _actor = null;
        UpdateButtons();
    }

    /// <summary>Explicitly selects an actor (used by tests and hosts).</summary>
    public void SetActor(TraceActor actor)
    {
        if (ReferenceEquals(_actor, actor) && _all.Count > 0) return;
        _actor = actor;
        Rebuild();
    }

    public void RefreshTimeFormat()
    {
        if (_view.Count == 0) return;
        for (int i = 0; i < _list.Items.Count && i < _view.Count; i++)
        {
            _list.Items[i].SubItems[0].Text =
                TraceFormat.Clock(_view[i].Time);
        }
    }

    /// <summary>Moves the event selection by delta (-1/1) and navigates.</summary>
    public bool MoveSelection(int delta)
    {
        if (_view.Count == 0) return false;
        int index;
        if (_list.SelectedIndices.Count > 0)
        {
            index = _list.SelectedIndices[0] + delta;
        }
        else
        {
            index = delta < 0 ? _view.Count - 1 : 0;
        }
        index = Math.Max(0, Math.Min(_view.Count - 1, index));
        SelectIndex(index);
        ActivateSelected();
        return true;
    }

    private void Rebuild()
    {
        _all.Clear();
        if (_trace != null && _actor != null)
        {
            _all.AddRange(_trace.Log.Where(e =>
                e != null && ReferenceEquals(e.Actor, _actor)));
            _all.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        ApplyFilter();
        if (_filter.Text.Length == 0 && _list.Items.Count > 0)
        {
            SelectIndex(0);
        }
    }

    private void ApplyFilter()
    {
        string term = _filter.Text.Trim();
        _view.Clear();
        foreach (TraceLogEntry entry in _all)
        {
            if (term.Length == 0 ||
                entry.Text.IndexOf(term,
                    StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _view.Add(entry);
            }
        }
        _updating = true;
        try
        {
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (TraceLogEntry entry in _view)
            {
                var item = new ListViewItem(
                    TraceFormat.Clock(entry.Time));
                item.SubItems.Add(entry.Text);
                item.Tag = entry;
                _list.Items.Add(item);
            }
        }
        finally
        {
            _list.EndUpdate();
            _updating = false;
        }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        bool any = _view.Count > 0;
        _previous.Enabled = any;
        _next.Enabled = any;
        _clone.Enabled = false;
        _countLabel.Text = "Showing " + _view.Count + " event(s)";
    }

    private void SelectIndex(int index)
    {
        if (index < 0 || index >= _list.Items.Count) return;
        _updating = true;
        try
        {
            _list.Items[index].Selected = true;
            _list.Items[index].Focused = true;
            _list.Items[index].EnsureVisible();
        }
        finally
        {
            _updating = false;
        }
    }

    private void ActivateSelected()
    {
        if (_updating) return;
        TraceLogEntry entry = SelectedEntry;
        if (entry != null) EventActivated?.Invoke(this, entry);
    }
}
