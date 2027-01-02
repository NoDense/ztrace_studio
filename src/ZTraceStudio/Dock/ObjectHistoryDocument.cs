using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Object History: chronological kernel-object events (mutex/semaphore/queue
/// service calls, thread priority changes) parsed by the projector. The
/// official view also models object state/utilization; this is the event
/// history subset for the internal viewer.
/// </summary>
public sealed class ObjectHistoryDocument : DockContent
{
    private readonly ComboBox _objects = new();
    private readonly ListView _list = new();
    private readonly Label _count = new();
    private DemoTrace _trace;
    private bool _updating;

    /// <summary>Shared Filter view state (object groups).</summary>
    public TraceFilter Filter { get; set; }

    public ObjectHistoryDocument()
    {
        Text = "Object History";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(4);

        var top = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            Padding = new Padding(2, 4, 2, 2),
        };
        var label = new Label
        {
            AutoSize = true,
            Text = "Object",
            Location = new Point(2, 8),
        };
        _objects.Location = new Point(52, 5);
        _objects.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                          AnchorStyles.Right;
        _objects.DropDownStyle = ComboBoxStyle.DropDownList;
        _objects.Width = 420;
        _objects.SelectedIndexChanged += (_, _) => RefreshList();
        top.Controls.Add(label);
        top.Controls.Add(_objects);
        top.Resize += (_, _) =>
            _objects.Width = Math.Max(120, top.ClientSize.Width - 58);

        _list.Dock = DockStyle.Fill;
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.BorderStyle = BorderStyle.FixedSingle;
        _list.Font = new Font("Segoe UI", 8.5f);
        _list.Columns.Add("Timestamp", 140);
        _list.Columns.Add("Event", 520);
        _list.Resize += (_, _) =>
        {
            if (_list.Columns.Count < 2) return;
            _list.Columns[1].Width = Math.Max(120,
                _list.ClientSize.Width - _list.Columns[0].Width - 4);
        };
        _list.DoubleClick += (_, _) => ActivateSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            ActivateSelected();
        };

        _count.Dock = DockStyle.Bottom;
        _count.Height = 20;
        _count.TextAlign = ContentAlignment.MiddleLeft;
        _count.Padding = new Padding(4, 0, 0, 0);
        _count.ForeColor = Color.FromArgb(0x66, 0x6E, 0x78);
        _count.Font = new Font("Segoe UI", 8f);

        Controls.Add(_list);
        Controls.Add(_count);
        Controls.Add(top);
    }

    protected override string GetPersistString() => "ObjectHistory";

    public event EventHandler<double> TimeActivated;

    public TraceObject SelectedObject =>
        _objects.SelectedItem is ObjectChoice choice
            ? choice.Object : null;

    public void SelectObject(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        for (int i = 0; i < _objects.Items.Count; i++)
        {
            if (string.Equals(
                ((ObjectChoice)_objects.Items[i]).Object.Name, name,
                StringComparison.Ordinal))
            {
                _objects.SelectedIndex = i;
                return;
            }
        }
    }

    /// <summary>
    /// Selects by object identity/handle; required for unnamed kernel
    /// objects (for example the two semaphores in the snapshot fixture).
    /// </summary>
    public void SelectObject(TraceObject obj)
    {
        if (obj == null) return;
        for (int i = 0; i < _objects.Items.Count; i++)
        {
            TraceObject candidate =
                ((ObjectChoice)_objects.Items[i]).Object;
            if (ReferenceEquals(candidate, obj) ||
                (candidate.Handle == obj.Handle &&
                 string.Equals(candidate.Type, obj.Type,
                     StringComparison.Ordinal)))
            {
                _objects.SelectedIndex = i;
                return;
            }
        }
    }

    public void SetTrace(DemoTrace trace)
    {
        string previous = SelectedObject?.Name;
        _trace = trace;
        _updating = true;
        try
        {
            _objects.Items.Clear();
            if (trace != null)
            {
                foreach (TraceObject obj in trace.Objects
                             .OrderBy(o => o.Type)
                             .ThenBy(o => o.Name,
                                 StringComparer.Ordinal))
                {
                    if (Filter != null &&
                        !Filter.IsObjectVisible(obj.Key))
                    {
                        continue;
                    }
                    _objects.Items.Add(new ObjectChoice(obj));
                }
            }
            int index = previous == null ? -1 : FindObject(previous);
            if (index < 0) index = FirstObjectWithHistory();
            if (index < 0 && _objects.Items.Count > 0) index = 0;
            if (_objects.Items.Count > 0)
            {
                _objects.SelectedIndex = index;
            }
        }
        finally
        {
            _updating = false;
        }
        RefreshList();
    }

    public void RefreshTimeFormat()
    {
        if (_trace == null) return;
        RefreshList();
    }

    /// <summary>Re-applies the Filter object groups to the object list.</summary>
    public void RefreshFilter() => SetTrace(_trace);

    private int FindObject(string name)
    {
        for (int i = 0; i < _objects.Items.Count; i++)
        {
            if (string.Equals(
                ((ObjectChoice)_objects.Items[i]).Object.Name, name,
                StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    private int FirstObjectWithHistory()
    {
        for (int i = 0; i < _objects.Items.Count; i++)
        {
            if (((ObjectChoice)_objects.Items[i]).Object.History.Count >
                0)
            {
                return i;
            }
        }
        return -1;
    }

    private void RefreshList()
    {
        if (_updating) return;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            TraceObject obj = SelectedObject;
            if (obj == null)
            {
                _count.Text = "Showing 0 event(s)";
                return;
            }
            foreach (TraceObjectEvent entry in obj.History)
            {
                var item = new ListViewItem(
                    TraceFormat.Clock(entry.Time))
                {
                    Tag = entry,
                };
                item.SubItems.Add(entry.Text);
                _list.Items.Add(item);
            }
            _count.Text = "Showing " + _list.Items.Count + " event(s)";
        }
        finally
        {
            _list.EndUpdate();
        }
    }

    private void ActivateSelected()
    {
        if (_list.SelectedItems.Count == 0) return;
        if (_list.SelectedItems[0].Tag is TraceObjectEvent entry)
        {
            TimeActivated?.Invoke(this, entry.Time);
        }
    }

    private sealed class ObjectChoice
    {
        public readonly TraceObject Object;
        public ObjectChoice(TraceObject obj) { Object = obj; }
        public override string ToString() =>
            Object.Type + ": " + Object.Name +
            " (" + Object.History.Count + ")";
    }
}
