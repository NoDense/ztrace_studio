using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Signal Templates grid: Name, Description, Regex Pattern,
/// Result Index, Parse Match As, Example Data and the evaluated Resulting
/// Value. Templates can be edited, added on the empty row, deleted and
/// applied to the selected signal.
/// </summary>
public sealed class SignalTemplateForm : Form
{
    private static readonly Color ErrorColor = Color.Salmon;

    private readonly DataGridView _grid = new();
    private readonly List<UserEventSignalTemplate> _templates;
    private Button _reset;

    public UserEventSignalTemplate SelectedTemplate { get; private set; }

    public SignalTemplateForm(List<UserEventSignalTemplate> templates)
    {
        _templates = templates ?? new List<UserEventSignalTemplate>();
        Text = "Signal Templates";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = true;
        ClientSize = new Size(990, 380);
        MinimumSize = new Size(760, 320);
        Font = new Font("Segoe UI", 9f);

        BuildGrid();
        LoadRows();
        FormClosing += (_, _) =>
        {
            ReadRows();
            UserEventSignalTemplateStore.Save(
                UserEventSignalTemplateStore.DefaultPath, _templates);
        };
    }

    private void BuildGrid()
    {
        _grid.Location = new Point(8, 8);
        _grid.Size = new Size(974, 330);
        _grid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                       AnchorStyles.Left | AnchorStyles.Right;
        _grid.AllowUserToAddRows = true;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _grid.BackgroundColor = SystemColors.Window;
        _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _grid.CellEndEdit += (_, e) =>
        {
            if (e.ColumnIndex != 6) EvaluateRow(e.RowIndex);
        };
        _grid.RowsAdded += (_, e) =>
        {
            for (int i = e.RowIndex; i < e.RowIndex + e.RowCount; i++)
                EvaluateRow(i);
        };

        AddTextColumn("Name", "Name", 118);
        AddTextColumn("Description", "Description", 150);
        AddTextColumn("RegexPattern", "Regex Pattern", 205);
        AddTextColumn("ResultIndex", "Result Index", 78);
        var matchType = new DataGridViewComboBoxColumn
        {
            Name = "MatchType",
            HeaderText = "Parse Match As",
            Width = 145,
            FlatStyle = FlatStyle.Flat,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox,
            ValueType = typeof(string),
        };
        matchType.Items.AddRange("DecimalInteger", "HexInteger", "Double");
        matchType.DefaultCellStyle.NullValue = "DecimalInteger";
        _grid.Columns.Add(matchType);
        AddTextColumn("ExampleData", "Example Data", 160);
        var result = new DataGridViewTextBoxColumn
        {
            Name = "ResultingValue",
            HeaderText = "Resulting Value",
            Width = 96,
            ReadOnly = true,
        };
        result.DefaultCellStyle.BackColor = SystemColors.Control;
        _grid.Columns.Add(result);

        var delete = new Button
        {
            Text = "Delete Selected",
            Location = new Point(140, 345),
            Size = new Size(110, 25),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
        };
        delete.Click += (_, _) => DeleteSelected();
        _reset = new Button
        {
            Text = "Reset Templates",
            Location = new Point(8, 345),
            Size = new Size(110, 25),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
        };
        _reset.Click += (_, _) => ResetTemplates();
        var apply = new Button
        {
            Text = "Apply Selected",
            Location = new Point(860, 345),
            Size = new Size(110, 25),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
        };
        apply.Click += (_, _) => ApplySelected();

        Controls.Add(_grid);
        Controls.Add(_reset);
        Controls.Add(delete);
        Controls.Add(apply);
    }

    private void AddTextColumn(string name, string header, int width)
    {
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = header,
            Width = width,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
    }

    private void LoadRows()
    {
        _grid.Rows.Clear();
        foreach (UserEventSignalTemplate template in _templates)
        {
            int index = _grid.Rows.Add(
                template.Name,
                template.Description,
                template.Pattern,
                template.ResultIndex.ToString(
                    CultureInfo.InvariantCulture),
                template.ParseAs.ToString(),
                template.ExampleData,
                "");
            EvaluateRow(index);
        }
    }

    private void EvaluateRow(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;
        DataGridViewRow row = _grid.Rows[rowIndex];
        if (row.IsNewRow) return;
        string example = CellText(row, 5);
        var signal = new UserEventSignal
        {
            Pattern = CellText(row, 2),
            ResultIndex = ParseResultIndex(CellText(row, 3)),
            ParseAs = ParseMatchType(CellText(row, 4)),
        };
        double? value = UserEventSignalParser.TryExtract(signal, example,
            out string error, out _);
        DataGridViewCell cell = row.Cells[6];
        if (value.HasValue)
        {
            cell.Value = signal.ParseAs == UserEventSignalMatchType.Double
                ? value.Value.ToString("0.###",
                    CultureInfo.InvariantCulture)
                : ((long)value.Value).ToString(
                    CultureInfo.InvariantCulture);
            cell.Style.BackColor = SystemColors.Control;
        }
        else
        {
            cell.Value = error ?? "";
            cell.Style.BackColor = ErrorColor;
        }
    }

    private static string CellText(DataGridViewRow row, int index) =>
        row.Cells[index].Value?.ToString() ?? "";

    private static int ParseResultIndex(string text) =>
        int.TryParse(text, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value)
            ? Math.Max(0, value)
            : 1;

    private static UserEventSignalMatchType ParseMatchType(string text)
    {
        try
        {
            return UserEventSignal.ParseMatchType(text);
        }
        catch (ArgumentException)
        {
            return UserEventSignalMatchType.DecimalInteger;
        }
    }

    private void ReadRows()
    {
        _templates.Clear();
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            string name = CellText(row, 0);
            string pattern = CellText(row, 2);
            if (string.IsNullOrWhiteSpace(name) &&
                string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }
            _templates.Add(new UserEventSignalTemplate
            {
                Name = name,
                Description = CellText(row, 1),
                Pattern = pattern,
                ResultIndex = ParseResultIndex(CellText(row, 3)),
                ParseAs = ParseMatchType(CellText(row, 4)),
                ExampleData = CellText(row, 5),
            });
        }
    }

    private void DeleteSelected()
    {
        if (_grid.CurrentRow == null || _grid.CurrentRow.IsNewRow) return;
        _grid.Rows.Remove(_grid.CurrentRow);
    }

    private void ResetTemplates()
    {
        _templates.Clear();
        _templates.AddRange(UserEventSignalTemplateStore.CreateDefaults());
        LoadRows();
        UserEventSignalTemplateStore.Save(
            UserEventSignalTemplateStore.DefaultPath, _templates);
    }

    private void ApplySelected()
    {
        if (_grid.CurrentRow == null || _grid.CurrentRow.IsNewRow) return;
        DataGridViewRow row = _grid.CurrentRow;
        SelectedTemplate = new UserEventSignalTemplate
        {
            Name = CellText(row, 0),
            Description = CellText(row, 1),
            Pattern = CellText(row, 2),
            ResultIndex = ParseResultIndex(CellText(row, 3)),
            ParseAs = ParseMatchType(CellText(row, 4)),
            ExampleData = CellText(row, 5),
        };
        DialogResult = DialogResult.OK;
        Close();
    }
}
