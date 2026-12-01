using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Export Actor Data dialog: select actors, filter the list by a
/// name prefix/substring, choose tab or space columns and optionally include
/// the statistics summary.
/// </summary>
public sealed class ExportActorDataForm : Form
{
    private readonly DemoTrace _trace;
    private readonly ListBox _actors = new();
    private readonly TextBox _filter = new();
    private readonly RadioButton _startsWith = new();
    private readonly RadioButton _contains = new();
    private readonly RadioButton _tab = new();
    private readonly RadioButton _space = new();
    private readonly CheckBox _statistics = new();
    private readonly HashSet<TraceActor> _selected = new();
    private readonly List<TraceActor> _visible = new();
    private bool _suppress;

    public IReadOnlyList<TraceActor> SelectedActors { get; private set; } =
        Array.Empty<TraceActor>();

    public bool TabSeparated => _tab.Checked;

    public bool IncludeStatistics => _statistics.Checked;

    public ExportActorDataForm(DemoTrace trace)
    {
        _trace = trace ?? new DemoTrace();
        Text = "Export Actor Data";
        ClientSize = new Size(600, 550);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9f);

        _actors.Location = new Point(12, 12);
        _actors.Size = new Size(576, 390);
        _actors.SelectionMode = SelectionMode.MultiExtended;
        _actors.IntegralHeight = false;
        _actors.HorizontalScrollbar = true;
        _actors.SelectedIndexChanged += (_, _) => CaptureSelection();

        var filterLabel = new Label
        {
            Text = "Name filter:",
            AutoSize = true,
            Location = new Point(12, 422),
        };
        _filter.Location = new Point(84, 419);
        _filter.Width = 504;
        _filter.TextChanged += (_, _) => RebuildList();

        // Filter radios and column radios are separate groups, so checking
        // the TAB/SPACE option does not clear the name-filter mode.
        var filterModes = new Panel
        {
            Location = new Point(84, 446),
            Size = new Size(420, 20),
        };
        _startsWith.Text = "Starts with";
        _startsWith.AutoSize = true;
        _startsWith.Checked = true;
        _startsWith.Location = new Point(0, 0);
        _startsWith.CheckedChanged += (_, _) => RebuildList();

        _contains.Text = "Contains";
        _contains.AutoSize = true;
        _contains.Location = new Point(236, 0);
        _contains.CheckedChanged += (_, _) => RebuildList();
        filterModes.Controls.Add(_startsWith);
        filterModes.Controls.Add(_contains);

        var selectAll = new Button
        {
            Text = "Select all in view",
            Location = new Point(12, 470),
            Size = new Size(140, 26),
        };
        selectAll.Click += (_, _) =>
        {
            _selected.UnionWith(_visible);
            RebuildList();
        };

        var invert = new Button
        {
            Text = "Invert selection",
            Location = new Point(250, 470),
            Size = new Size(120, 26),
        };
        invert.Click += (_, _) =>
        {
            foreach (TraceActor actor in _visible)
            {
                if (!_selected.Remove(actor)) _selected.Add(actor);
            }
            RebuildList();
        };

        var clear = new Button
        {
            Text = "Clear",
            Location = new Point(512, 470),
            Size = new Size(76, 26),
        };
        clear.Click += (_, _) =>
        {
            _selected.Clear();
            RebuildList();
        };

        var columnModes = new Panel
        {
            Location = new Point(12, 500),
            Size = new Size(400, 46),
        };
        _tab.Text = "TAB separated columns (easier import into other tools)";
        _tab.AutoSize = true;
        _tab.Checked = true;
        _tab.Location = new Point(0, 0);

        _space.Text = "SPACE separated columns (looks better)";
        _space.AutoSize = true;
        _space.Location = new Point(0, 22);
        columnModes.Controls.Add(_tab);
        columnModes.Controls.Add(_space);

        _statistics.Text = "Include Statistics Summary";
        _statistics.AutoSize = true;
        _statistics.Location = new Point(420, 502);

        var cancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(400, 521),
            Size = new Size(88, 26),
        };
        var ok = new Button
        {
            Text = "OK",
            Location = new Point(500, 521),
            Size = new Size(88, 26),
        };
        ok.Click += (_, _) => AcceptDialog();

        Controls.Add(_actors);
        Controls.Add(filterLabel);
        Controls.Add(_filter);
        Controls.Add(filterModes);
        Controls.Add(selectAll);
        Controls.Add(invert);
        Controls.Add(clear);
        Controls.Add(columnModes);
        Controls.Add(_statistics);
        Controls.Add(cancel);
        Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = cancel;

        foreach (TraceActor actor in _trace.Actors)
        {
            _selected.Add(actor);
        }
        RebuildList();
    }

    private void RebuildList()
    {
        _suppress = true;
        _actors.BeginUpdate();
        try
        {
            _actors.Items.Clear();
            _visible.Clear();
            string filter = _filter.Text.Trim();
            bool starts = _startsWith.Checked;
            foreach (TraceActor actor in _trace.Actors)
            {
                if (filter.Length > 0)
                {
                    bool match = starts
                        ? actor.Name.StartsWith(filter,
                            StringComparison.OrdinalIgnoreCase)
                        : actor.Name.IndexOf(filter,
                            StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!match) continue;
                }
                _visible.Add(actor);
                var item = new ActorItem(actor);
                int index = _actors.Items.Add(item);
                if (_selected.Contains(actor))
                {
                    _actors.SelectedIndices.Add(index);
                }
            }
        }
        finally
        {
            _actors.EndUpdate();
            _suppress = false;
        }
    }

    private void CaptureSelection()
    {
        if (_suppress) return;
        foreach (TraceActor actor in _visible)
        {
            _selected.Remove(actor);
        }
        foreach (object item in _actors.SelectedItems)
        {
            if (item is ActorItem actorItem)
            {
                _selected.Add(actorItem.Actor);
            }
        }
    }

    private void AcceptDialog()
    {
        CaptureSelection();
        SelectedActors = _trace.Actors
            .Where(_selected.Contains)
            .ToList();
        if (SelectedActors.Count == 0)
        {
            MessageBox.Show(this, "Select at least one actor.",
                "Export Actor Data", MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    private sealed class ActorItem
    {
        public readonly TraceActor Actor;

        public ActorItem(TraceActor actor)
        {
            Actor = actor;
        }

        public override string ToString() =>
            (Actor.IsIsr ? "Interrupt " : "Task ") + Actor.Name;
    }
}
