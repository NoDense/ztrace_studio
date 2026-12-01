using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Trace Warnings diagnostic view. The PSF reader currently emits
/// event-counter gaps (lost recorder events); the panel is structured so
/// application/recorder warnings can be added without changing the UI.
/// </summary>
public sealed class TraceWarningsDocument : DockContent
{
    private readonly DataGridView _grid = new();
    private readonly Label _count = new();
    private readonly List<TraceWarning> _warnings = new();

    public event EventHandler<TraceWarning> WarningActivated;

    public int WarningCount => _warnings.Count;

    public TraceWarningsDocument()
    {
        Text = "Trace Warnings";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = Color.White,
        };
        var title = new Label
        {
            Text = "TRACE WARNINGS",
            AutoSize = true,
            Location = new Point(8, 8),
            ForeColor = Color.FromArgb(0x6B, 0x72, 0x80),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
        };
        _count.AutoSize = true;
        _count.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _count.Location = new Point(Width - 120, 8);
        _count.ForeColor = Color.FromArgb(0x6B, 0x72, 0x80);
        _count.Font = new Font("Segoe UI", 8.5f);
        header.Controls.Add(title);
        header.Controls.Add(_count);
        header.Resize += (_, _) =>
            _count.Left = Math.Max(120, header.Width - _count.Width - 10);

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
            HeaderText = "Timestamp",
            MinimumWidth = 100,
            FillWeight = 14,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "CPU",
            MinimumWidth = 44,
            FillWeight = 6,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Message",
            MinimumWidth = 260,
            FillWeight = 68,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Offset",
            MinimumWidth = 80,
            FillWeight = 12,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.CellDoubleClick += (_, e) => ActivateRow(e.RowIndex);
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || _grid.CurrentRow == null) return;
            ActivateRow(_grid.CurrentRow.Index);
            e.SuppressKeyPress = true;
        };

        Controls.Add(_grid);
        Controls.Add(header);
        UpdateCount();
    }

    protected override string GetPersistString() => "TraceWarnings";

    public void SetTrace(DemoTrace trace)
    {
        _warnings.Clear();
        if (trace != null) _warnings.AddRange(trace.Warnings);
        _grid.Rows.Clear();
        foreach (TraceWarning warning in _warnings)
        {
            int index = _grid.Rows.Add(
                TraceFormat.Clock(warning.Time),
                warning.Core.ToString(),
                warning.Text,
                $"0x{warning.Offset:X}");
            _grid.Rows[index].Tag = warning;
        }
        UpdateCount();
    }

    /// <summary>Reformats timestamps after a Time Format/Offset change.</summary>
    public void RefreshTimeFormat()
    {
        for (int i = 0; i < _grid.Rows.Count && i < _warnings.Count; i++)
        {
            _grid.Rows[i].Cells[0].Value =
                TraceFormat.Clock(_warnings[i].Time);
        }
    }

    private void UpdateCount()
    {
        _count.Text = _warnings.Count == 1
            ? "1 warning"
            : _warnings.Count + " warnings";
        _count.Left = Math.Max(120, Width - _count.Width - 10);
    }

    private void ActivateRow(int index)
    {
        if (index < 0 || index >= _warnings.Count) return;
        WarningActivated?.Invoke(this, _warnings[index]);
    }
}
