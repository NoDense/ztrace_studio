using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official SelectCoresAndActorsDialog collapsed to its single-core form:
/// title "Select Actors", the Cores pane hidden and an Actors group with
/// one check box per actor. The official dialog custom-paints the checkbox
/// list; this uses the standard CheckedListBox for the same interaction.
/// </summary>
public sealed class SelectActorsForm : Form
{
    private readonly CheckedListBox _actors = new();
    private readonly Button _ok = new();
    private readonly Button _cancel = new();
    private readonly List<TraceActor> _order = new();

    public SelectActorsForm(IEnumerable<TraceActor> actors)
    {
        Text = "Select Actors";
        ClientSize = new Size(500, 560);
        MinimumSize = new Size(300, 300);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;

        var group = new GroupBox
        {
            Text = "Actors",
            Dock = DockStyle.Fill,
            Padding = new Padding(6),
        };
        _actors.Dock = DockStyle.Fill;
        _actors.CheckOnClick = true;
        _actors.IntegralHeight = false;
        _actors.BorderStyle = BorderStyle.None;
        _actors.Font = new Font("Segoe UI", 9f);
        foreach (TraceActor actor in (actors ?? Enumerable.Empty<TraceActor>())
                     .Where(a => a != null)
                     .OrderByDescending(a => a.Priority))
        {
            _order.Add(actor);
            _actors.Items.Add(actor.Name, actor.Visible);
        }
        if (_actors.Items.Count > 0) _actors.SelectedIndex = 0;
        group.Controls.Add(_actors);

        var buttons = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            BackColor = Color.White,
        };
        _ok.Text = "OK";
        _ok.Size = new Size(75, 25);
        _ok.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _ok.Location = new Point(ClientSize.Width - 170, 6);
        _ok.DialogResult = DialogResult.OK;
        _cancel.Text = "Cancel";
        _cancel.Size = new Size(75, 25);
        _cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _cancel.Location = new Point(ClientSize.Width - 88, 6);
        _cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(_ok);
        buttons.Controls.Add(_cancel);
        buttons.Resize += (_, _) =>
        {
            _ok.Left = Math.Max(8, buttons.Width - 170);
            _cancel.Left = Math.Max(90, buttons.Width - 88);
        };

        Controls.Add(group);
        Controls.Add(buttons);
        AcceptButton = _ok;
        CancelButton = _cancel;
    }

    /// <summary>Actors whose check box is checked when the dialog closes.</summary>
    public IReadOnlyList<TraceActor> SelectedActors
    {
        get
        {
            var selected = new List<TraceActor>();
            for (int i = 0; i < _order.Count && i < _actors.Items.Count; i++)
            {
                if (_actors.GetItemChecked(i)) selected.Add(_order[i]);
            }
            return selected;
        }
    }

    /// <summary>Sets every actor check box (probe and Select All support).</summary>
    public void SetAll(bool selected)
    {
        for (int i = 0; i < _actors.Items.Count; i++)
        {
            _actors.SetItemChecked(i, selected);
        }
    }
}
