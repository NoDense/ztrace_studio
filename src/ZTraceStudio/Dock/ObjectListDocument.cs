using System;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Kernel Object List. The 4.12 view builds its ListView columns
/// from the properties each object type exposes; the model here only has
/// object type/name/handle/priority/stack, so a fixed property table is
/// shown (documented simplification).
/// </summary>
public sealed class ObjectListDocument : DockContent
{
    private readonly DataGridView _grid = new();
    private DemoTrace _trace;

    /// <summary>Shared Filter view state (object groups).</summary>
    public TraceFilter Filter { get; set; }

    public ObjectListDocument()
    {
        Text = "Object List";
        TabText = Text;
        ClientSize = new Size(640, 420);
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(2);

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.ReadOnly = true;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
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
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Type",
            MinimumWidth = 80,
            FillWeight = 16,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Name",
            MinimumWidth = 180,
            FillWeight = 44,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Handle",
            MinimumWidth = 90,
            FillWeight = 16,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Priority",
            MinimumWidth = 64,
            FillWeight = 10,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Stack",
            MinimumWidth = 64,
            FillWeight = 14,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        Controls.Add(_grid);
    }

    protected override string GetPersistString() => "ObjectList";

    public int RowCount => _grid.Rows.Count;

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        _grid.Rows.Clear();
        if (trace == null) return;
        foreach (TraceObject obj in trace.Objects)
        {
            if (obj == null) continue;
            if (Filter != null && !Filter.IsObjectVisible(obj.Key))
                continue;
            int index = _grid.Rows.Add(
                obj.Type,
                string.IsNullOrEmpty(obj.Name)
                    ? $"0x{obj.Handle:X8}"
                    : obj.Name,
                $"0x{obj.Handle:X}",
                obj.Priority.HasValue
                    ? obj.Priority.Value.ToString()
                    : "",
                obj.StackSize.HasValue
                    ? obj.StackSize.Value.ToString()
                    : "");
            _grid.Rows[index].Tag = obj;
        }
    }

    /// <summary>Re-applies the Filter object groups to the current trace.</summary>
    public void RefreshFilter() => SetTrace(_trace);

    public TraceObject SelectedObject =>
        _grid.CurrentRow?.Tag as TraceObject;
}
