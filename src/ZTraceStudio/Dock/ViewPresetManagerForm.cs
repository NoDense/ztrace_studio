using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZTraceStudio.Dock;

/// <summary>
/// "Manage View Presets" modeless window: lists saved windows and removes
/// them. Saving a preset with an existing name replaces it.
/// </summary>
public sealed class ViewPresetManagerForm : Form
{
    private readonly ListBox _list = new();
    private readonly Button _remove = new();
    private readonly List<ViewPreset> _presets;

    public ViewPresetManagerForm(List<ViewPreset> presets)
    {
        _presets = presets ?? new List<ViewPreset>();
        Text = "Manage View Presets";
        ClientSize = new Size(380, 300);
        MinimumSize = new Size(300, 220);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);

        _list.Dock = DockStyle.Fill;
        _list.IntegralHeight = false;
        _list.Font = new Font("Segoe UI", 9f);
        _list.DoubleClick += (_, _) => RemoveSelected();

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 6, 6, 0),
        };
        var close = new Button
        {
            Text = "Close",
            Size = new Size(78, 26),
            DialogResult = DialogResult.Cancel,
        };
        _remove.Text = "Remove";
        _remove.Size = new Size(78, 26);
        _remove.Click += (_, _) => RemoveSelected();
        buttons.Controls.Add(close);
        buttons.Controls.Add(_remove);

        Controls.Add(_list);
        Controls.Add(buttons);
        CancelButton = close;
        RefreshList();
    }

    public void RefreshList()
    {
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (ViewPreset preset in _presets.OrderBy(
                         p => p.Name, StringComparer.OrdinalIgnoreCase))
            {
                _list.Items.Add(preset);
            }
        }
        finally
        {
            _list.EndUpdate();
        }
        _remove.Enabled = _list.Items.Count > 0;
    }

    private void RemoveSelected()
    {
        if (_list.SelectedItem is not ViewPreset preset) return;
        _presets.Remove(preset);
        ViewPresetStore.Save(_presets);
        RefreshList();
    }
}
