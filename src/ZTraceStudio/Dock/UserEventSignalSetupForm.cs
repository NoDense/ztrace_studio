using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official 4.12 Signal Setup dialog: signals on the left, Signal Editor
/// and Signal Tester on the right. Changes are applied/saved automatically
/// when Auto Apply is checked, otherwise with Apply.
/// </summary>
public sealed class UserEventSignalSetupForm : Form
{
    private static readonly Color ErrorColor = Color.Salmon;

    private readonly UserEventSignalStore _store;
    private readonly ListBox _signalList = new();
    private readonly TextBox _nameBox = new();
    private readonly TextBox _regexBox = new();
    private readonly NumericUpDown _resultIndex = new();
    private readonly ComboBox _parseAs = new();
    private readonly Button _colorButton = new();
    private readonly CheckBox _autoApply = new();
    private readonly Button _applyButton = new();
    private readonly TextBox _exampleBox = new();
    private readonly ListBox _groupsBox = new();
    private readonly TextBox _resultValueBox = new();
    private readonly Timer _applyTimer = new() { Interval = 350 };
    private readonly Button _deleteButton = new();

    private UserEventSignal _current;
    private bool _updating;

    public UserEventSignalSetupForm(UserEventSignalStore store)
    {
        _store = store ?? new UserEventSignalStore();
        Text = "Signal Setup";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = true;
        MaximizeBox = false;
        ClientSize = new Size(800, 560);
        MinimumSize = new Size(800, 560);
        Font = new Font("Segoe UI", 9f);

        BuildSignalsGroup();
        BuildEditorGroup();
        BuildTesterGroup();
        _applyTimer.Tick += (_, _) =>
        {
            _applyTimer.Stop();
            CommitEditor();
        };
        ReloadSignalList(null);
        FormClosed += (_, _) =>
        {
            CommitEditor();
            _applyTimer.Stop();
        };
    }

    public UserEventSignalStore Store => _store;

    public UserEventSignal SelectedSignal => _current;

    private void BuildSignalsGroup()
    {
        var group = new GroupBox
        {
            Text = "Signals",
            Location = new Point(10, 10),
            Size = new Size(300, 540),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                     AnchorStyles.Left,
        };
        _signalList.Location = new Point(8, 20);
        _signalList.Size = new Size(284, 460);
        _signalList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                             AnchorStyles.Left | AnchorStyles.Right;
        _signalList.IntegralHeight = false;
        _signalList.SelectedIndexChanged += SignalList_SelectedIndexChanged;

        var newButton = MakeButton("New", 8, 487);
        newButton.Click += (_, _) => CreateSignal(copy: false);
        var copyButton = MakeButton("Copy", 60, 487);
        copyButton.Click += (_, _) => CreateSignal(copy: true);
        var importButton = MakeButton("Import", 112, 487);
        importButton.Width = 54;
        importButton.Click += (_, _) => ImportSignals();
        var exportButton = MakeButton("Export", 170, 487);
        exportButton.Width = 54;
        exportButton.Click += (_, _) => ExportSignals();
        _deleteButton.Text = "Delete";
        _deleteButton.Location = new Point(236, 487);
        _deleteButton.Size = new Size(56, 23);
        _deleteButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _deleteButton.Click += (_, _) => DeleteSignal();

        group.Controls.Add(_signalList);
        group.Controls.Add(newButton);
        group.Controls.Add(copyButton);
        group.Controls.Add(importButton);
        group.Controls.Add(exportButton);
        group.Controls.Add(_deleteButton);
        Controls.Add(group);
    }

    private static Button MakeButton(string text, int x, int y) => new()
    {
        Text = text,
        Location = new Point(x, y),
        Size = new Size(48, 23),
        Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
    };

    private void BuildEditorGroup()
    {
        var group = new GroupBox
        {
            Text = "Signal Editor",
            Location = new Point(318, 10),
            Size = new Size(472, 276),
            Anchor = AnchorStyles.Top | AnchorStyles.Left |
                     AnchorStyles.Right,
        };

        AddLabel(group, "Name", 10, 29);
        _nameBox.Location = new Point(112, 26);
        _nameBox.Size = new Size(240, 20);
        _nameBox.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                          AnchorStyles.Right;
        _nameBox.TextChanged += EditorTextChanged;

        var useTemplate = new Button
        {
            Text = "Use Template",
            Location = new Point(360, 25),
            Size = new Size(100, 23),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        useTemplate.Click += (_, _) => UseTemplate();

        AddLabel(group, "Regex Pattern", 10, 59);
        _regexBox.Location = new Point(112, 56);
        _regexBox.Size = new Size(348, 64);
        _regexBox.Multiline = true;
        _regexBox.ScrollBars = ScrollBars.Vertical;
        _regexBox.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                           AnchorStyles.Right;
        _regexBox.TextChanged += EditorTextChanged;

        AddLabel(group, "Result Index", 10, 132);
        _resultIndex.Location = new Point(112, 129);
        _resultIndex.Size = new Size(80, 20);
        _resultIndex.Minimum = 0;
        _resultIndex.Maximum = 999;
        _resultIndex.ValueChanged += (_, _) => ImmediateChange();

        AddLabel(group, "Parse Match As", 10, 160);
        _parseAs.Location = new Point(112, 157);
        _parseAs.Size = new Size(160, 21);
        _parseAs.DropDownStyle = ComboBoxStyle.DropDownList;
        _parseAs.Items.AddRange(new object[]
        {
            "DecimalInteger", "HexInteger", "Double",
        });
        _parseAs.SelectedIndexChanged += (_, _) => ImmediateChange();

        AddLabel(group, "Presentation Color", 10, 188);
        _colorButton.Location = new Point(112, 185);
        _colorButton.Size = new Size(160, 23);
        _colorButton.UseVisualStyleBackColor = false;
        _colorButton.Click += (_, _) => PickColor();

        var saveTemplate = new Button
        {
            Text = "Save as Template",
            Location = new Point(280, 185),
            Size = new Size(160, 23),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        saveTemplate.Click += (_, _) => SaveAsTemplate();

        _autoApply.Text = "Auto Apply";
        _autoApply.AutoSize = true;
        _autoApply.Checked = true;
        _autoApply.Location = new Point(250, 222);
        _autoApply.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _autoApply.CheckedChanged += (_, _) =>
        {
            _applyButton.Enabled = !_autoApply.Checked;
            if (_autoApply.Checked) ImmediateChange();
        };

        _applyButton.Text = "Apply";
        _applyButton.Location = new Point(360, 218);
        _applyButton.Size = new Size(100, 23);
        _applyButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _applyButton.Enabled = false;
        _applyButton.Click += (_, _) => CommitEditor();

        group.Controls.Add(_nameBox);
        group.Controls.Add(useTemplate);
        group.Controls.Add(_regexBox);
        group.Controls.Add(_resultIndex);
        group.Controls.Add(_parseAs);
        group.Controls.Add(_colorButton);
        group.Controls.Add(saveTemplate);
        group.Controls.Add(_autoApply);
        group.Controls.Add(_applyButton);
        Controls.Add(group);
    }

    private void BuildTesterGroup()
    {
        var group = new GroupBox
        {
            Text = "Signal Tester",
            Location = new Point(318, 292),
            Size = new Size(472, 258),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom |
                     AnchorStyles.Left | AnchorStyles.Right,
        };

        var exampleLabel = new LinkLabel
        {
            Text = "Example Data",
            AutoSize = true,
            Location = new Point(10, 28),
            LinkBehavior = LinkBehavior.HoverUnderline,
        };
        exampleLabel.LinkClicked += (_, _) =>
        {
            // The official link opens the Event Log to copy a user event
            // string; the internal build focuses the editable field instead.
            _exampleBox.Focus();
            _exampleBox.SelectAll();
        };

        _exampleBox.Location = new Point(112, 25);
        _exampleBox.Size = new Size(348, 52);
        _exampleBox.Multiline = true;
        _exampleBox.ScrollBars = ScrollBars.Vertical;
        _exampleBox.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                             AnchorStyles.Right;
        _exampleBox.TextChanged += (_, _) => UpdateTester();

        AddLabel(group, "Groups", 10, 96);
        _groupsBox.Location = new Point(112, 88);
        _groupsBox.Size = new Size(348, 74);
        _groupsBox.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                            AnchorStyles.Right;
        _groupsBox.IntegralHeight = false;

        AddLabel(group, "Resulting Value", 10, 180);
        _resultValueBox.Location = new Point(112, 177);
        _resultValueBox.Size = new Size(348, 20);
        _resultValueBox.ReadOnly = true;
        _resultValueBox.Anchor = AnchorStyles.Top | AnchorStyles.Left |
                                 AnchorStyles.Right;

        group.Controls.Add(exampleLabel);
        group.Controls.Add(_exampleBox);
        group.Controls.Add(_groupsBox);
        group.Controls.Add(_resultValueBox);
        Controls.Add(group);
    }

    private static void AddLabel(Control parent, string text, int x, int y)
    {
        parent.Controls.Add(new Label
        {
            Text = text,
            AutoSize = true,
            Location = new Point(x, y),
        });
    }

    private void ReloadSignalList(UserEventSignal select)
    {
        _updating = true;
        try
        {
            _signalList.BeginUpdate();
            _signalList.Items.Clear();
            foreach (UserEventSignal signal in _store.Signals)
            {
                _signalList.Items.Add(DisplayName(signal));
            }
            _signalList.EndUpdate();
            int index = select == null
                ? (_signalList.Items.Count > 0 ? 0 : -1)
                : IndexOf(select);
            if (index >= 0 && index < _signalList.Items.Count)
                _signalList.SelectedIndex = index;
            else if (_signalList.Items.Count > 0)
                _signalList.SelectedIndex = 0;
        }
        finally
        {
            _updating = false;
        }
        LoadSelected();
    }

    private static string DisplayName(UserEventSignal signal) =>
        string.IsNullOrWhiteSpace(signal.Name)
            ? "(unnamed signal)"
            : signal.Name;

    private int IndexOf(UserEventSignal signal)
    {
        for (int i = 0; i < _store.Signals.Count; i++)
        {
            if (ReferenceEquals(_store.Signals[i], signal)) return i;
        }
        return -1;
    }

    private void SignalList_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_updating) return;
        CommitEditor();
        LoadSelected();
    }

    private void LoadSelected()
    {
        int index = _signalList.SelectedIndex;
        _current = index >= 0 && index < _store.Signals.Count
            ? _store.Signals[index]
            : null;
        _updating = true;
        try
        {
            bool enabled = _current != null;
            _nameBox.Enabled = enabled;
            _regexBox.Enabled = enabled;
            _resultIndex.Enabled = enabled;
            _parseAs.Enabled = enabled;
            _colorButton.Enabled = enabled;
            _applyButton.Enabled = enabled && !_autoApply.Checked;
            _deleteButton.Enabled = enabled;
            if (_current == null)
            {
                _nameBox.Text = "";
                _regexBox.Text = "";
                _resultIndex.Value = 1;
                _parseAs.SelectedIndex = 0;
                _colorButton.BackColor = Color.White;
                _exampleBox.Text = "";
                _groupsBox.Items.Clear();
                _resultValueBox.Text = "";
                return;
            }
            _nameBox.Text = _current.Name ?? "";
            _regexBox.Text = _current.Pattern ?? "";
            _resultIndex.Value = Math.Max(_resultIndex.Minimum,
                Math.Min(_resultIndex.Maximum, _current.ResultIndex));
            _parseAs.SelectedIndex = (int)_current.ParseAs;
            _colorButton.BackColor = _current.Color;
            _exampleBox.Text = _current.ExampleData ?? "";
        }
        finally
        {
            _updating = false;
        }
        UpdateTester();
    }

    private void EditorTextChanged(object sender, EventArgs e)
    {
        if (_updating) return;
        UpdateTester();
        if (!_autoApply.Checked) return;
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void ImmediateChange()
    {
        if (_updating) return;
        UpdateTester();
        if (_autoApply.Checked) CommitEditor();
    }

    private void CommitEditor()
    {
        if (_current == null || _updating) return;
        _applyTimer.Stop();
        if (!HasEditorChanges()) return;
        _current.Name = _nameBox.Text.Trim();
        _current.Pattern = _regexBox.Text;
        _current.ResultIndex = (int)_resultIndex.Value;
        _current.ParseAs = (UserEventSignalMatchType)
            Math.Max(0, _parseAs.SelectedIndex);
        _current.ExampleData = _exampleBox.Text;
        _current.Color = _colorButton.BackColor;

        int index = IndexOf(_current);
        if (index >= 0)
        {
            _updating = true;
            try
            {
                _signalList.Items[index] = DisplayName(_current);
            }
            finally
            {
                _updating = false;
            }
        }
        _store.NotifyChanged();
    }

    private bool HasEditorChanges()
    {
        if (_current == null) return false;
        UserEventSignalMatchType parseAs =
            (UserEventSignalMatchType)Math.Max(0, _parseAs.SelectedIndex);
        return !string.Equals(_current.Name, _nameBox.Text.Trim(),
                   StringComparison.Ordinal) ||
               !string.Equals(_current.Pattern, _regexBox.Text,
                   StringComparison.Ordinal) ||
               _current.ResultIndex != (int)_resultIndex.Value ||
               _current.ParseAs != parseAs ||
               !string.Equals(_current.ExampleData, _exampleBox.Text,
                   StringComparison.Ordinal) ||
               _current.Color.ToArgb() != _colorButton.BackColor.ToArgb();
    }

    private void UpdateTester()
    {
        string pattern = _regexBox.Text;
        string example = _exampleBox.Text;
        Regex regex = null;
        string patternError = null;
        if (!string.IsNullOrEmpty(pattern))
        {
            try
            {
                regex = new Regex(pattern, RegexOptions.None,
                    TimeSpan.FromMilliseconds(
                        UserEventSignalParser.RegexTimeoutMilliseconds));
            }
            catch (ArgumentException exception)
            {
                patternError = exception.Message;
            }
        }
        else
        {
            patternError = "Empty regular expression.";
        }
        _regexBox.BackColor = patternError == null ? Color.White : ErrorColor;

        _groupsBox.BeginUpdate();
        try
        {
            _groupsBox.Items.Clear();
            if (regex != null)
            {
                try
                {
                    Match match = regex.Match(example ?? "");
                    if (match.Success)
                    {
                        for (int i = 0; i < match.Groups.Count; i++)
                        {
                            _groupsBox.Items.Add(
                                i + ": \"" + match.Groups[i].Value + "\"");
                        }
                    }
                    else
                    {
                        _groupsBox.Items.Add("(No match.)");
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    _groupsBox.Items.Add(
                        "(Regular expression timed out.)");
                }
            }
            else if (patternError != null)
            {
                _groupsBox.Items.Add("(" + patternError + ")");
            }
        }
        finally
        {
            _groupsBox.EndUpdate();
        }

        var probe = new UserEventSignal
        {
            Pattern = pattern,
            ResultIndex = (int)_resultIndex.Value,
            ParseAs = (UserEventSignalMatchType)
                Math.Max(0, _parseAs.SelectedIndex),
        };
        double? value = UserEventSignalParser.TryExtract(probe, example,
            out string error, out _);
        if (value.HasValue)
        {
            _resultValueBox.Text = FormatValue(probe.ParseAs, value.Value);
            _resultValueBox.ForeColor = SystemColors.WindowText;
            _resultValueBox.BackColor = SystemColors.Window;
        }
        else
        {
            _resultValueBox.Text = error ?? "";
            _resultValueBox.ForeColor = Color.Firebrick;
            _resultValueBox.BackColor = ErrorColor;
        }
    }

    private static string FormatValue(UserEventSignalMatchType type,
        double value) =>
        type == UserEventSignalMatchType.Double
            ? value.ToString("0.###", CultureInfo.InvariantCulture)
            : ((long)value).ToString(CultureInfo.InvariantCulture);

    private void PickColor()
    {
        using var dialog = new ColorDialog
        {
            Color = _colorButton.BackColor,
            FullOpen = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _colorButton.BackColor = dialog.Color;
        if (_current != null)
        {
            _current.Color = dialog.Color;
            _store.NotifyChanged();
        }
    }

    private void CreateSignal(bool copy)
    {
        CommitEditor();
        UserEventSignal signal;
        if (copy && _current != null)
        {
            signal = _current.Clone();
            signal.Name = (_current.Name ?? "Signal") + " copy";
        }
        else
        {
            signal = new UserEventSignal
            {
                Name = "Signal " + (_store.Signals.Count + 1),
                Pattern = "(-?[0-9]+)",
                ResultIndex = 1,
                ParseAs = UserEventSignalMatchType.DecimalInteger,
                Color = Color.FromArgb(0xD8, 0x1B, 0x60),
            };
        }
        _store.Add(signal);
        _store.NotifyChanged();
        ReloadSignalList(signal);
    }

    private void DeleteSignal()
    {
        if (_current == null) return;
        UserEventSignal removed = _current;
        int index = IndexOf(removed);
        _store.Remove(removed);
        _store.NotifyChanged();
        _current = null;
        _updating = true;
        try
        {
            if (index >= 0) _signalList.Items.RemoveAt(index);
            if (_signalList.Items.Count > 0)
            {
                _signalList.SelectedIndex = Math.Min(index,
                    _signalList.Items.Count - 1);
            }
        }
        finally
        {
            _updating = false;
        }
        LoadSelected();
    }

    private void ImportSignals()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Signal setup (*.xml)|*.xml|All files (*.*)|*.*",
            Title = "Import Signals",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            List<UserEventSignal> imported =
                UserEventSignalStore.LoadFile(dialog.FileName);
            UserEventSignal first = null;
            foreach (UserEventSignal signal in imported)
            {
                UserEventSignal copy = signal.Clone();
                _store.Add(copy);
                first ??= copy;
            }
            _store.NotifyChanged();
            ReloadSignalList(first);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this,
                "Could not import signals:\n" + exception.Message,
                "Signal Setup", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void ExportSignals()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "Signal setup (*.xml)|*.xml|All files (*.*)|*.*",
            FileName = "signals.xml",
            Title = "Export Signals",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            UserEventSignalStore.SaveFile(dialog.FileName,
                _store.Signals);
        }
        catch (Exception exception)
        {
            MessageBox.Show(this,
                "Could not export signals:\n" + exception.Message,
                "Signal Setup", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void UseTemplate()
    {
        List<UserEventSignalTemplate> templates =
            UserEventSignalTemplateStore.Load();
        using var dialog = new SignalTemplateForm(templates);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        UserEventSignalTemplate template = dialog.SelectedTemplate;
        if (template == null) return;
        _regexBox.Text = template.Pattern ?? "";
        _resultIndex.Value = Math.Max(_resultIndex.Minimum,
            Math.Min(_resultIndex.Maximum, template.ResultIndex));
        _parseAs.SelectedIndex = (int)template.ParseAs;
        _exampleBox.Text = template.ExampleData ?? "";
        UpdateTester();
        if (_autoApply.Checked) CommitEditor();
    }

    private void SaveAsTemplate()
    {
        if (_current == null) return;
        List<UserEventSignalTemplate> templates =
            UserEventSignalTemplateStore.Load();
        templates.Add(new UserEventSignalTemplate
        {
            Name = string.IsNullOrWhiteSpace(_current.Name)
                ? "Signal template"
                : _current.Name,
            Description = "",
            Pattern = _regexBox.Text,
            ResultIndex = (int)_resultIndex.Value,
            ParseAs = (UserEventSignalMatchType)
                Math.Max(0, _parseAs.SelectedIndex),
            ExampleData = _exampleBox.Text,
        });
        UserEventSignalTemplateStore.Save(
            UserEventSignalTemplateStore.DefaultPath, templates);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _applyTimer.Stop();
            _applyTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
