using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Internal Field Setup dialog: named Trace View fields with an ordered
/// actor assignment. The official dialog also configures field types and
/// per-field display options; this implementation covers the core
/// name/order/actor grouping used by Trace View (recorded simplification).
/// </summary>
public sealed class FieldSetupForm : Form
{
    private readonly List<TraceFieldConfig> _fields;
    private readonly List<TraceActor> _actors;
    private readonly ListBox _fieldList = new();
    private readonly TextBox _name = new();
    private readonly CheckedListBox _actorList = new();
    private readonly Button _remove;
    private readonly Button _up;
    private readonly Button _down;
    private readonly Button _actorUp;
    private readonly Button _actorDown;
    private bool _updating;

    public List<TraceFieldConfig> Result { get; private set; }

    public FieldSetupForm(IEnumerable<TraceFieldConfig> fields,
        IEnumerable<TraceActor> actors)
    {
        Text = "Setup Fields";
        ClientSize = new Size(620, 460);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        Font = new Font("Segoe UI", 9f);

        _actors = actors == null
            ? new List<TraceActor>() : actors.ToList();
        _fields = fields == null
            ? new List<TraceFieldConfig>()
            : fields.Select(f => f.Clone()).ToList();
        if (_fields.Count == 0)
        {
            _fields.Add(new TraceFieldConfig("Actors",
                _actors.Select(a => a.Name)));
        }
        else
        {
            var assigned = new HashSet<string>(_fields
                .SelectMany(f => f.Actors), StringComparer.Ordinal);
            var missing = _actors.Select(a => a.Name)
                .Where(n => !assigned.Contains(n)).ToList();
            if (missing.Count > 0)
            {
                _fields.Add(new TraceFieldConfig("Unassigned", missing));
            }
        }

        var left = new GroupBox
        {
            Text = "Fields",
            Dock = DockStyle.Left,
            Width = 260,
            Padding = new Padding(8, 18, 8, 8),
        };
        var leftLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
        };
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
        _name.Dock = DockStyle.Fill;
        _name.Margin = new Padding(0, 0, 0, 4);
        _name.TextChanged += (_, _) =>
        {
            if (_updating || _fieldList.SelectedIndex < 0) return;
            TraceFieldConfig field =
                _fields[_fieldList.SelectedIndex];
            field.Name = _name.Text;
            RefreshFieldList(_fieldList.SelectedIndex);
        };
        leftLayout.Controls.Add(_name, 0, 0);

        _fieldList.Dock = DockStyle.Fill;
        _fieldList.IntegralHeight = false;
        _fieldList.SelectedIndexChanged += (_, _) =>
            LoadSelectedField();
        leftLayout.Controls.Add(_fieldList, 0, 1);

        var buttons = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
        };
        for (int i = 0; i < 4; i++)
        {
            buttons.ColumnStyles.Add(new ColumnStyle(
                SizeType.Percent, 25f));
        }
        var add = new Button { Text = "Add", Dock = DockStyle.Fill };
        _remove = new Button { Text = "Remove", Dock = DockStyle.Fill };
        _up = new Button { Text = "Up", Dock = DockStyle.Fill };
        _down = new Button { Text = "Down", Dock = DockStyle.Fill };
        add.Click += (_, _) => AddField();
        _remove.Click += (_, _) => RemoveField();
        _up.Click += (_, _) => MoveField(-1);
        _down.Click += (_, _) => MoveField(1);
        buttons.Controls.Add(add, 0, 0);
        buttons.Controls.Add(_remove, 1, 0);
        buttons.Controls.Add(_up, 2, 0);
        buttons.Controls.Add(_down, 3, 0);
        leftLayout.Controls.Add(buttons, 0, 2);
        left.Controls.Add(leftLayout);

        var right = new GroupBox
        {
            Text = "Actors in field",
            Dock = DockStyle.Fill,
            Padding = new Padding(8, 18, 8, 8),
        };
        _actorList.Dock = DockStyle.Fill;
        _actorList.CheckOnClick = true;
        _actorList.IntegralHeight = false;
        _actorList.ItemCheck += ActorList_ItemCheck;
        _actorList.SelectedIndexChanged += (_, _) => UpdateActorButtons();
        _actorUp = new Button
        {
            Text = "Move Up",
            Dock = DockStyle.Fill,
        };
        _actorDown = new Button
        {
            Text = "Move Down",
            Dock = DockStyle.Fill,
        };
        _actorUp.Click += (_, _) => MoveActor(-1);
        _actorDown.Click += (_, _) => MoveActor(1);
        var actorTools = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 0),
        };
        actorTools.ColumnStyles.Add(new ColumnStyle(
            SizeType.Percent, 50f));
        actorTools.ColumnStyles.Add(new ColumnStyle(
            SizeType.Percent, 50f));
        actorTools.Controls.Add(_actorUp, 0, 0);
        actorTools.Controls.Add(_actorDown, 1, 0);
        right.Controls.Add(_actorList);
        right.Controls.Add(actorTools);

        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(right);
        body.Controls.Add(left);

        var bottom = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 42,
            Padding = new Padding(8, 6, 8, 6),
        };
        var ok = new Button
        {
            Text = "OK",
            Dock = DockStyle.Right,
            Width = 86,
            DialogResult = DialogResult.OK,
        };
        var cancel = new Button
        {
            Text = "Cancel",
            Dock = DockStyle.Right,
            Width = 86,
            DialogResult = DialogResult.Cancel,
        };
        ok.Click += (_, _) => Accept();
        bottom.Controls.Add(ok);
        bottom.Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(body);
        Controls.Add(bottom);

        RefreshFieldList(0);
    }

    /// <summary>Adds and selects a new empty field (Add Field... command).</summary>
    public void AddField()
    {
        int number = _fields.Count + 1;
        string name;
        do
        {
            name = "Field " + number++;
        } while (_fields.Any(f => string.Equals(f.Name, name,
                     StringComparison.OrdinalIgnoreCase)));
        _fields.Add(new TraceFieldConfig(name, null));
        RefreshFieldList(_fields.Count - 1);
        _name.Focus();
        _name.SelectAll();
    }

    private void RemoveField()
    {
        int index = _fieldList.SelectedIndex;
        if (index < 0 || _fields.Count <= 1) return;
        _fields.RemoveAt(index);
        RefreshFieldList(Math.Min(index, _fields.Count - 1));
    }

    private void MoveField(int delta)
    {
        int index = _fieldList.SelectedIndex;
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _fields.Count) return;
        TraceFieldConfig field = _fields[index];
        _fields.RemoveAt(index);
        _fields.Insert(target, field);
        RefreshFieldList(target);
    }

    private void RefreshFieldList(int select)
    {
        _updating = true;
        try
        {
            _fieldList.Items.Clear();
            foreach (TraceFieldConfig field in _fields)
            {
                _fieldList.Items.Add(field.Name);
            }
            if (_fieldList.Items.Count > 0)
            {
                _fieldList.SelectedIndex = Math.Max(0,
                    Math.Min(select, _fieldList.Items.Count - 1));
            }
            _remove.Enabled = _fields.Count > 1;
            _up.Enabled = _fieldList.SelectedIndex > 0;
            _down.Enabled = _fieldList.SelectedIndex >= 0 &&
                            _fieldList.SelectedIndex <
                            _fields.Count - 1;
        }
        finally
        {
            _updating = false;
        }
        LoadSelectedField();
    }

    private void LoadSelectedField()
    {
        if (_updating) return;
        int index = _fieldList.SelectedIndex;
        if (index < 0 || index >= _fields.Count)
        {
            _actorList.Items.Clear();
            return;
        }
        TraceFieldConfig field = _fields[index];
        _updating = true;
        try
        {
            _name.Text = field.Name;
            _actorList.Items.Clear();
            var ordered = new List<string>();
            foreach (string name in field.Actors)
            {
                if (_actors.Any(actor => string.Equals(actor.Name,
                        name, StringComparison.Ordinal)))
                {
                    ordered.Add(name);
                }
            }
            foreach (TraceActor actor in _actors)
            {
                if (!ordered.Contains(actor.Name)) ordered.Add(actor.Name);
            }
            foreach (string name in ordered)
            {
                _actorList.Items.Add(name,
                    field.Actors.Contains(name));
            }
            _up.Enabled = index > 0;
            _down.Enabled = index < _fields.Count - 1;
            _remove.Enabled = _fields.Count > 1;
        }
        finally
        {
            _updating = false;
        }
        UpdateActorButtons();
    }

    private void ActorList_ItemCheck(object sender,
        ItemCheckEventArgs e)
    {
        if (_updating) return;
        int index = _fieldList.SelectedIndex;
        if (index < 0 || index >= _fields.Count) return;
        if (e.Index < 0 || e.Index >= _actorList.Items.Count) return;
        string actor = Convert.ToString(_actorList.Items[e.Index]);
        TraceFieldConfig current = _fields[index];
        if (e.NewValue == CheckState.Checked)
        {
            foreach (TraceFieldConfig field in _fields)
            {
                field.Actors.RemoveAll(n => string.Equals(n, actor,
                    StringComparison.Ordinal));
            }
            current.Actors.Add(actor);
        }
        else
        {
            current.Actors.RemoveAll(n => string.Equals(n, actor,
                StringComparison.Ordinal));
        }
        UpdateActorButtons();
    }

    private void MoveActor(int delta)
    {
        int fieldIndex = _fieldList.SelectedIndex;
        if (fieldIndex < 0 || fieldIndex >= _fields.Count) return;
        int itemIndex = _actorList.SelectedIndex;
        if (itemIndex < 0 || itemIndex >= _actorList.Items.Count) return;
        string name = Convert.ToString(_actorList.Items[itemIndex]);
        TraceFieldConfig field = _fields[fieldIndex];
        int position = field.Actors.IndexOf(name);
        int target = position + delta;
        if (position < 0 || target < 0 || target >= field.Actors.Count)
            return;
        field.Actors.RemoveAt(position);
        field.Actors.Insert(target, name);
        LoadSelectedField();
        int newIndex = _actorList.Items.IndexOf(name);
        if (newIndex >= 0)
        {
            _actorList.SelectedIndex = newIndex;
            _actorList.SetItemChecked(newIndex, true);
        }
        UpdateActorButtons();
    }

    private void UpdateActorButtons()
    {
        if (_actorUp == null || _actorDown == null) return;
        int fieldIndex = _fieldList.SelectedIndex;
        int itemIndex = _actorList.SelectedIndex;
        if (fieldIndex < 0 || fieldIndex >= _fields.Count ||
            itemIndex < 0 || itemIndex >= _actorList.Items.Count)
        {
            _actorUp.Enabled = false;
            _actorDown.Enabled = false;
            return;
        }
        string name = Convert.ToString(_actorList.Items[itemIndex]);
        List<string> actors = _fields[fieldIndex].Actors;
        int position = actors.IndexOf(name);
        _actorUp.Enabled = position > 0;
        _actorDown.Enabled = position >= 0 &&
                             position < actors.Count - 1;
    }

    private void Accept()
    {
        foreach (TraceFieldConfig field in _fields)
        {
            if (string.IsNullOrWhiteSpace(field.Name))
            {
                MessageBox.Show(this, "Every field needs a name.",
                    "Setup Fields", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
        }
        Result = _fields.Select(f => f.Clone()).ToList();
        DialogResult = DialogResult.OK;
        Close();
    }
}
