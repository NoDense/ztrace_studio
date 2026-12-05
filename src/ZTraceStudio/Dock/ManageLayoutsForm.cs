using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Layout > Manage Layout tool: lists the saved layouts, saves a
/// new one, renames/removes existing entries and marks the default layout
/// used by Reset to Default Layout / startup. The official dialog is a
/// modeless tool window; this implementation mirrors that behavior.
/// </summary>
public sealed class ManageLayoutsForm : Form
{
    private readonly Func<DockPanel> _dockProvider;
    private readonly ZTraceLayoutSettings _settings;
    private readonly ListView _list = new();
    private readonly TextBox _newName = new();
    private readonly Button _saveNew = new();
    private readonly Button _rename = new();
    private readonly Button _remove = new();
    private readonly Button _setDefault = new();
    private readonly Button _close = new();
    private readonly Label _status = new();

    public event EventHandler LayoutsChanged;

    public ManageLayoutsForm(Func<DockPanel> dockProvider,
        ZTraceLayoutSettings settings)
    {
        _dockProvider = dockProvider ??
            throw new ArgumentNullException(nameof(dockProvider));
        _settings = settings;

        Text = "Manage Layouts";
        ClientSize = new Size(420, 326);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA);

        var layoutLabel = new Label
        {
            Text = "Saved layouts",
            AutoSize = true,
            Location = new Point(12, 10),
            ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B),
        };

        _list.Location = new Point(12, 30);
        _list.Size = new Size(396, 176);
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        _list.Columns.Add("Name", 300);
        _list.Columns.Add("Default", 70);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => SetDefault();

        var newLabel = new Label
        {
            Text = "New layout name",
            AutoSize = true,
            Location = new Point(12, 216),
            ForeColor = Color.FromArgb(0x55, 0x5F, 0x6B),
        };
        _newName.Location = new Point(12, 236);
        _newName.Width = 300;
        _newName.Text = "New Layout";
        _newName.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            SaveNewLayout();
            e.SuppressKeyPress = true;
        };

        _saveNew.Text = "Save New";
        _saveNew.Location = new Point(320, 234);
        _saveNew.Size = new Size(88, 25);
        _saveNew.Click += (_, _) => SaveNewLayout();

        _rename.Text = "Rename...";
        _rename.Location = new Point(12, 272);
        _rename.Size = new Size(88, 25);
        _rename.Click += (_, _) => RenameLayout();

        _remove.Text = "Remove";
        _remove.Location = new Point(108, 272);
        _remove.Size = new Size(88, 25);
        _remove.Click += (_, _) => RemoveLayout();

        _setDefault.Text = "Set Default";
        _setDefault.Location = new Point(204, 272);
        _setDefault.Size = new Size(92, 25);
        _setDefault.Click += (_, _) => SetDefault();

        _close.Text = "Close";
        _close.Location = new Point(320, 272);
        _close.Size = new Size(88, 25);
        _close.Click += (_, _) => Close();

        _status.AutoSize = false;
        _status.Location = new Point(12, 302);
        _status.Size = new Size(396, 16);
        _status.ForeColor = Color.FromArgb(0x6B, 0x72, 0x80);
        _status.Text = "Double-click a layout to make it the default.";

        Controls.Add(layoutLabel);
        Controls.Add(_list);
        Controls.Add(newLabel);
        Controls.Add(_newName);
        Controls.Add(_saveNew);
        Controls.Add(_rename);
        Controls.Add(_remove);
        Controls.Add(_setDefault);
        Controls.Add(_close);
        Controls.Add(_status);

        Shown += (_, _) =>
        {
            RefreshList();
            _newName.Focus();
            _newName.SelectAll();
        };
    }

    public void RefreshList()
    {
        string selected = SelectedName();
        string selectedOrDefault = selected ?? _settings.DefaultLayoutName;
        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (string name in LayoutStore.ListLayouts())
            {
                var item = new ListViewItem(name);
                item.SubItems.Add(string.Equals(name,
                    _settings.DefaultLayoutName,
                    StringComparison.OrdinalIgnoreCase) ? "Yes" : "");
                item.Tag = name;
                _list.Items.Add(item);
                if (string.Equals(name, selectedOrDefault,
                    StringComparison.OrdinalIgnoreCase))
                {
                    item.Selected = true;
                }
            }
        }
        finally
        {
            _list.EndUpdate();
        }
        UpdateButtons();
    }

    private string SelectedName() =>
        _list.SelectedItems.Count > 0
            ? _list.SelectedItems[0].Tag as string
            : null;

    private void UpdateButtons()
    {
        bool hasSelection = SelectedName() != null;
        _rename.Enabled = hasSelection;
        _remove.Enabled = hasSelection;
        _setDefault.Enabled = hasSelection;
    }

    private void SaveNewLayout()
    {
        string name = _newName.Text.Trim();
        if (name.Length == 0)
        {
            _status.Text = "Enter a layout name.";
            return;
        }
        string sanitized = LayoutStore.Sanitize(name);
        if (LayoutStore.IsReservedName(sanitized))
        {
            _status.Text = "\"autosave\" is reserved for the automatic layout.";
            return;
        }
        if (LayoutStore.ListLayouts().Any(existing =>
                string.Equals(existing, sanitized,
                    StringComparison.OrdinalIgnoreCase)))
        {
            DialogResult overwrite = MessageBox.Show(this,
                $"A layout named \"{sanitized}\" already exists. Overwrite it?",
                "Save New Layout", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (overwrite != DialogResult.Yes) return;
        }
        if (!LayoutStore.SaveLayout(sanitized, _dockProvider()))
        {
            MessageBox.Show(this, "Unable to save new layout",
                "Layout Error", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }
        _status.Text = "Saved layout \"" + sanitized + "\".";
        RefreshList();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RenameLayout()
    {
        string oldName = SelectedName();
        if (oldName == null) return;
        string newName = LayoutNameDialog.Prompt(this, "Rename Layout",
            oldName);
        if (string.IsNullOrWhiteSpace(newName)) return;
        newName = LayoutStore.Sanitize(newName);
        if (LayoutStore.IsReservedName(newName))
        {
            _status.Text = "\"autosave\" is reserved for the automatic layout.";
            return;
        }
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
            return;
        if (LayoutStore.ListLayouts().Any(existing =>
                string.Equals(existing, newName,
                    StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this,
                $"A layout named \"{newName}\" already exists.",
                "Rename Layout", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        if (!LayoutStore.RenameLayout(oldName, newName))
        {
            MessageBox.Show(this, "Unable to rename layout",
                "Layout Error", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }
        if (string.Equals(_settings.DefaultLayoutName, oldName,
            StringComparison.OrdinalIgnoreCase))
        {
            _settings.DefaultLayoutName = newName;
            LayoutStore.SaveSettings(_settings);
        }
        _status.Text = $"Renamed \"{oldName}\" to \"{newName}\".";
        RefreshList();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveLayout()
    {
        string name = SelectedName();
        if (name == null) return;
        DialogResult confirm = MessageBox.Show(this,
            $"Are you sure you want to remove layout {name}?",
            "Confirm Remove", MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning);
        if (confirm != DialogResult.OK) return;
        if (!LayoutStore.DeleteLayout(name))
        {
            MessageBox.Show(this, "Unable to remove layout",
                "Layout Warning", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        if (string.Equals(_settings.DefaultLayoutName, name,
            StringComparison.OrdinalIgnoreCase))
        {
            _settings.DefaultLayoutName = null;
            LayoutStore.SaveSettings(_settings);
        }
        _status.Text = "Removed layout \"" + name + "\".";
        RefreshList();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetDefault()
    {
        string name = SelectedName();
        if (name == null) return;
        _settings.DefaultLayoutName = name;
        LayoutStore.SaveSettings(_settings);
        _status.Text = "\"" + name + "\" is now the default layout.";
        RefreshList();
        LayoutsChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Small name editor shared by Save New Layout and Rename.</summary>
public static class LayoutNameDialog
{
    public static string Prompt(IWin32Window owner, string title,
        string initial)
    {
        using var dialog = new Form
        {
            Text = title,
            ClientSize = new Size(320, 112),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            Font = new Font("Segoe UI", 9f),
        };
        var label = new Label
        {
            Text = "Layout Name",
            AutoSize = true,
            Location = new Point(12, 12),
        };
        var box = new TextBox
        {
            Location = new Point(12, 34),
            Width = 296,
            Text = initial ?? "",
        };
        var ok = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(150, 72),
            Size = new Size(74, 24),
        };
        var cancel = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(232, 72),
            Size = new Size(74, 24),
        };
        dialog.Controls.Add(label);
        dialog.Controls.Add(box);
        dialog.Controls.Add(ok);
        dialog.Controls.Add(cancel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        box.SelectAll();
        return dialog.ShowDialog(owner) == DialogResult.OK
            ? box.Text.Trim()
            : null;
    }
}
