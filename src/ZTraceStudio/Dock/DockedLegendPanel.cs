using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official "Docked Legend": a dockable actor list with the actor color,
/// name, priority and a visibility checkbox. It mirrors the dynamic legend
/// checkboxes and the Actors menu.
/// </summary>
public sealed class DockedLegendPanel : DockContent
{
    private readonly DataGridView _grid = new();
    private readonly DataGridViewCheckBoxColumn _visibleColumn = new();
    private readonly DataGridViewTextBoxColumn _colorColumn = new();
    private readonly DataGridViewTextBoxColumn _actorColumn = new();
    private readonly DataGridViewTextBoxColumn _priorityColumn = new();
    private DemoTrace _trace;
    private TraceViewerBox _viewer;
    private bool _syncing;

    public DockedLegendPanel()
    {
        Text = "Docked Legend";
        TabText = "Docked Legend";
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.AllowUserToOrderColumns = false;
        _grid.ReadOnly = false;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersDefaultCellStyle.BackColor =
            Color.FromArgb(0xF7, 0xF8, 0xFA);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor =
            Color.FromArgb(0x55, 0x5F, 0x6B);
        _grid.ColumnHeadersDefaultCellStyle.Font =
            new Font("Segoe UI", 8.5f, FontStyle.Bold);
        _grid.DefaultCellStyle.Font = new Font("Segoe UI", 8.5f);
        _grid.DefaultCellStyle.SelectionBackColor =
            Color.FromArgb(0xCC, 0xE4, 0xFF);
        _grid.DefaultCellStyle.SelectionForeColor = Color.Black;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;

        _visibleColumn.HeaderText = "";
        _visibleColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        _visibleColumn.Width = 30;
        _visibleColumn.MinimumWidth = 30;
        _visibleColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

        _colorColumn.HeaderText = "";
        _colorColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        _colorColumn.Width = 28;
        _colorColumn.MinimumWidth = 28;
        _colorColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

        _actorColumn.HeaderText = "Actor";
        _actorColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        _actorColumn.MinimumWidth = 120;
        _actorColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

        _priorityColumn.HeaderText = "Priority";
        _priorityColumn.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
        _priorityColumn.Width = 64;
        _priorityColumn.MinimumWidth = 56;
        _priorityColumn.SortMode = DataGridViewColumnSortMode.NotSortable;

        _grid.Columns.AddRange(new DataGridViewColumn[]
        {
            _visibleColumn, _colorColumn, _actorColumn, _priorityColumn,
        });
        _grid.CellValueChanged += Grid_CellValueChanged;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty &&
                _grid.CurrentCell?.ColumnIndex == 0)
            {
                _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            }
        };
        _grid.CellPainting += Grid_CellPainting;
        _grid.CellMouseDown += Grid_CellMouseDown;

        var menu = new ContextMenuStrip();
        var up = new ToolStripMenuItem("Move Up", null,
            (_, _) => MoveSelected(-1));
        var down = new ToolStripMenuItem("Move Down", null,
            (_, _) => MoveSelected(1));
        var color = new ToolStripMenuItem("Change Color...", null,
            (_, _) => ChangeSelectedColor());
        menu.Items.Add(up);
        menu.Items.Add(down);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(color);
        menu.Opening += (_, _) =>
        {
            TraceActor actor = SelectedActor();
            int index = actor == null || _trace == null
                ? -1
                : _trace.Actors.IndexOf(actor);
            up.Enabled = index > 0;
            down.Enabled = index >= 0 &&
                           index + 1 < _trace.Actors.Count;
            color.Enabled = actor != null;
        };
        _grid.ContextMenuStrip = menu;
        Controls.Add(_grid);
    }

    /// <summary>Moves an actor by -1 (up) or +1 (down) in trace order.</summary>
    public bool MoveActor(TraceActor actor, int delta)
    {
        if (_trace == null || actor == null || delta == 0) return false;
        int index = _trace.Actors.IndexOf(actor);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _trace.Actors.Count)
            return false;
        _trace.Actors.RemoveAt(index);
        _trace.Actors.Insert(target, actor);
        RefreshActors();
        _viewer?.Invalidate();
        ActorOrderChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Applies a custom actor color; MainForm persists it by name.</summary>
    public void SetActorColor(TraceActor actor, Color color)
    {
        if (actor == null) return;
        actor.Color = color;
        _grid.Invalidate();
        _viewer?.Invalidate();
        ActorColorChanged?.Invoke(this, actor);
    }

    private TraceActor SelectedActor()
    {
        if (_grid.SelectedRows.Count == 0) return null;
        return _grid.SelectedRows[0].Tag as TraceActor;
    }

    private void MoveSelected(int delta)
    {
        TraceActor actor = SelectedActor();
        if (actor == null) return;
        MoveActor(actor, delta);
    }

    private void ChangeSelectedColor()
    {
        TraceActor actor = SelectedActor();
        if (actor == null) return;
        using var dialog = new ColorDialog
        {
            Color = actor.Color,
            FullOpen = true,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            SetActorColor(actor, dialog.Color);
        }
    }

    private void Grid_CellMouseDown(object sender,
        DataGridViewCellMouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right || e.RowIndex < 0) return;
        _grid.ClearSelection();
        _grid.Rows[e.RowIndex].Selected = true;
        _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[2];
    }

    protected override string GetPersistString() => "DockedLegend";

    protected override void Dispose(bool disposing)
    {
        if (disposing) _grid.ContextMenuStrip?.Dispose();
        base.Dispose(disposing);
    }

    public event EventHandler ActorOrderChanged;
    public event EventHandler<TraceActor> ActorColorChanged;

    public void SetViewer(TraceViewerBox viewer)
    {
        _viewer = viewer;
    }

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        RefreshActors();
    }

    public void RefreshActors()
    {
        if (_trace == null)
        {
            _syncing = true;
            try { _grid.Rows.Clear(); }
            finally { _syncing = false; }
            return;
        }

        if (RowsMatchTrace())
        {
            // A simple visibility change: update the checkboxes in place so
            // the selected row and scroll position are preserved.
            _syncing = true;
            try
            {
                for (int i = 0; i < _trace.Actors.Count; i++)
                {
                    _grid.Rows[i].Cells[0].Value =
                        _trace.Actors[i].Visible;
                }
            }
            finally
            {
                _syncing = false;
            }
            return;
        }

        _syncing = true;
        _grid.SuspendLayout();
        try
        {
            _grid.Rows.Clear();
            foreach (TraceActor actor in _trace.Actors)
            {
                int index = _grid.Rows.Add(actor.Visible, "",
                    actor.Name, actor.Priority);
                _grid.Rows[index].Tag = actor;
            }
        }
        finally
        {
            _grid.ResumeLayout();
            _syncing = false;
        }
    }

    private bool RowsMatchTrace()
    {
        if (_trace == null || _grid.Rows.Count != _trace.Actors.Count)
            return false;
        for (int i = 0; i < _trace.Actors.Count; i++)
        {
            if (_grid.Rows[i].Tag is not TraceActor actor ||
                !ReferenceEquals(actor, _trace.Actors[i]))
            {
                return false;
            }
        }
        return true;
    }

    private void Grid_CellValueChanged(object sender,
        DataGridViewCellEventArgs e)
    {
        if (_syncing || e.RowIndex < 0 || e.ColumnIndex != 0) return;
        if (_grid.Rows[e.RowIndex].Tag is not TraceActor actor) return;
        bool visible = _grid.Rows[e.RowIndex].Cells[0].Value is bool value &&
                       value;
        if (_viewer != null)
        {
            _viewer.SetActorVisible(actor, visible);
        }
        else
        {
            actor.Visible = visible;
        }
    }

    private void Grid_CellPainting(object sender,
        DataGridViewCellPaintingEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
        if (_grid.Rows[e.RowIndex].Tag is not TraceActor actor) return;

        e.PaintBackground(e.CellBounds, true);
        int top = e.CellBounds.Y + (e.CellBounds.Height - 12) / 2;
        int left = e.CellBounds.X + 8;
        using (var brush = new SolidBrush(actor.Color))
        {
            e.Graphics.FillRectangle(brush, left, top, 12, 12);
        }
        using (var pen = new Pen(Color.FromArgb(0x55, 0x55, 0x55)))
        {
            e.Graphics.DrawRectangle(pen, left, top, 12, 12);
        }
        e.Handled = true;
    }
}
