using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Newtonsoft.Json;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Raw state of the Event Log's advanced filter. Kept separate from the
/// compiled regexes so the dialog can be reopened without reparsing.
/// </summary>
public sealed class EventLogFilterState
{
    public string IncludePatterns = "";
    public string ExcludePatterns = "";
    public string ExcludeBefore = "";
    public string ExcludeAfter = "";
    public readonly HashSet<string> HiddenCategories =
        new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> HiddenActors =
        new(StringComparer.OrdinalIgnoreCase);
    public readonly HashSet<string> HiddenChannels =
        new(StringComparer.OrdinalIgnoreCase);

    public EventLogFilterState Clone()
    {
        var copy = new EventLogFilterState
        {
            IncludePatterns = IncludePatterns,
            ExcludePatterns = ExcludePatterns,
            ExcludeBefore = ExcludeBefore,
            ExcludeAfter = ExcludeAfter,
        };
        copy.HiddenCategories.UnionWith(HiddenCategories);
        copy.HiddenActors.UnionWith(HiddenActors);
        copy.HiddenChannels.UnionWith(HiddenChannels);
        return copy;
    }

    public void CopyFrom(EventLogFilterState other)
    {
        if (other == null) return;
        IncludePatterns = other.IncludePatterns;
        ExcludePatterns = other.ExcludePatterns;
        ExcludeBefore = other.ExcludeBefore;
        ExcludeAfter = other.ExcludeAfter;
        HiddenCategories.Clear();
        HiddenCategories.UnionWith(other.HiddenCategories);
        HiddenActors.Clear();
        HiddenActors.UnionWith(other.HiddenActors);
        HiddenChannels.Clear();
        HiddenChannels.UnionWith(other.HiddenChannels);
    }
}

/// <summary>
/// On-disk representation of an Event Log filter. Lists are used instead of
/// HashSet so a hand-edited JSON file stays readable and order-stable.
/// </summary>
public sealed class EventLogFilterFile
{
    public string IncludePatterns { get; set; } = "";
    public string ExcludePatterns { get; set; } = "";
    public string ExcludeBefore { get; set; } = "";
    public string ExcludeAfter { get; set; } = "";
    public List<string> HiddenCategories { get; set; } = new();
    public List<string> HiddenActors { get; set; } = new();
    public List<string> HiddenChannels { get; set; } = new();
}

/// <summary>
/// Official Event Log Advanced panel approximation: regex include/exclude,
/// timestamp exclusion and a Sources tree (event classes + actors).
/// The dialog is modeless; Apply updates the Event Log immediately.
/// Save/Load use a plain JSON file (official format unknown, recorded
/// simplification).
/// </summary>
public sealed class EventLogFilterForm : Form
{
    private const int EmSetCueBanner = 0x1501;
    private static readonly string[] Categories =
    {
        "Context switches", "User events", "Service", "Info / notice",
    };

    [System.Runtime.InteropServices.DllImport("user32.dll",
        CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
        IntPtr wParam, string lParam);

    private readonly EventLogPanel _panel;
    private readonly TextBox _include = new();
    private readonly TextBox _exclude = new();
    private readonly TextBox _before = new();
    private readonly TextBox _after = new();
    private readonly TreeView _sources = new();
    private readonly Label _status = new();
    private readonly Button _apply = new();
    private readonly Button _clear = new();
    private readonly Button _close = new();
    private readonly Button _save = new();
    private readonly Button _load = new();
    private readonly Font _mono = new("Consolas", 8.5f);
    private bool _updatingTree;

    public EventLogFilterForm(EventLogPanel panel)
    {
        _panel = panel;
        Text = "Event Log Filter";
        ClientSize = new Size(660, 560);
        MinimumSize = new Size(560, 460);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(8),
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 132));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 74));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        content.Controls.Add(BuildPatternBox(
            "Include (regex, one per line)", _include), 0, 0);
        content.Controls.Add(BuildPatternBox(
            "Exclude (regex, one per line)", _exclude), 1, 0);
        root.Controls.Add(content, 0, 0);

        var timeBox = new GroupBox
        {
            Dock = DockStyle.Fill,
            Text = "Exclude Events By Timestamp " +
                   "(m:ss.fff.uuu or seconds)",
            Padding = new Padding(8, 4, 8, 4),
        };
        var timeRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = true,
        };
        var beforeLabel = new Label
        {
            Text = "Exclude events before",
            AutoSize = true,
            Margin = new Padding(4, 8, 6, 0),
        };
        _before.Width = 150;
        _before.Margin = new Padding(0, 5, 12, 0);
        var afterLabel = new Label
        {
            Text = "and after",
            AutoSize = true,
            Margin = new Padding(4, 8, 6, 0),
        };
        _after.Width = 150;
        _after.Margin = new Padding(0, 5, 0, 0);
        timeRow.Controls.Add(beforeLabel);
        timeRow.Controls.Add(_before);
        timeRow.Controls.Add(afterLabel);
        timeRow.Controls.Add(_after);
        timeBox.Controls.Add(timeRow);
        root.Controls.Add(timeBox, 0, 1);

        var sourcesBox = new GroupBox
        {
            Dock = DockStyle.Fill,
            Text = "Sources",
            Padding = new Padding(8, 4, 8, 8),
        };
        _sources.Dock = DockStyle.Fill;
        _sources.CheckBoxes = true;
        _sources.HideSelection = false;
        _sources.Font = new Font("Segoe UI", 8.5f);
        _sources.AfterCheck += Sources_AfterCheck;
        sourcesBox.Controls.Add(_sources);
        root.Controls.Add(sourcesBox, 0, 2);

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _status.AutoSize = true;
        _status.Text = "Changes apply to the Event Log only.";
        _status.ForeColor = Color.DimGray;
        _status.Margin = new Padding(0, 10, 8, 0);
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
        };
        _apply.Text = "Apply";
        _apply.Size = new Size(78, 26);
        _apply.Click += (_, _) => ApplyState();
        _clear.Text = "Clear";
        _clear.Size = new Size(78, 26);
        _clear.Click += (_, _) => ClearState();
        _close.Text = "Close";
        _close.Size = new Size(78, 26);
        _close.Click += (_, _) => Close();
        _save.Text = "&Save...";
        _save.Size = new Size(78, 26);
        _save.Click += (_, _) => SaveWithDialog();
        _load.Text = "&Load...";
        _load.Size = new Size(78, 26);
        _load.Click += (_, _) => LoadWithDialog();
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_clear);
        buttons.Controls.Add(_apply);
        buttons.Controls.Add(_load);
        buttons.Controls.Add(_save);
        footer.Controls.Add(_status, 0, 0);
        footer.Controls.Add(buttons, 1, 0);
        root.Controls.Add(footer, 0, 3);

        Controls.Add(root);
        AcceptButton = _apply;
        CancelButton = _close;
        SetState(panel.AdvancedFilterState);
    }

    public void SetState(EventLogFilterState state)
    {
        if (state == null) return;
        _include.Text = state.IncludePatterns;
        _exclude.Text = state.ExcludePatterns;
        _before.Text = state.ExcludeBefore;
        _after.Text = state.ExcludeAfter;
        BuildTree(state);
        SetStatus("Changes apply to the Event Log only.", false);
    }

    /// <summary>
    /// Adds newly seen actors (and removes gone ones) without disturbing the
    /// user's current checks in the open dialog.
    /// </summary>
    public void RefreshActors(IEnumerable<TraceActor> actors)
    {
        TreeNode root = null;
        foreach (TreeNode node in _sources.Nodes)
        {
            if (string.Equals(node.Text, "Actors",
                    StringComparison.Ordinal))
            {
                root = node;
                break;
            }
        }
        if (root == null) return;

        var names = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);
        if (actors != null)
        {
            foreach (TraceActor actor in actors) names.Add(actor.Name);
        }
        EventLogFilterState state = _panel.AdvancedFilterState;

        _updatingTree = true;
        _sources.BeginUpdate();
        try
        {
            for (int i = root.Nodes.Count - 1; i >= 0; i--)
            {
                if (!names.Contains(root.Nodes[i].Text))
                {
                    root.Nodes.RemoveAt(i);
                }
            }
            foreach (string name in names.OrderBy(
                         n => n, StringComparer.OrdinalIgnoreCase))
            {
                bool exists = false;
                foreach (TreeNode child in root.Nodes)
                {
                    if (string.Equals(child.Text, name,
                            StringComparison.Ordinal))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    root.Nodes.Add(new TreeNode(name)
                    {
                        Checked = !state.HiddenActors.Contains(name),
                    });
                }
            }
            root.Checked = AllChecked(root);
            root.Expand();
        }
        finally
        {
            _sources.EndUpdate();
            _updatingTree = false;
        }
        RefreshChannels();
    }

    private void RefreshChannels()
    {
        var names = new HashSet<string>(
            _panel.UserEventChannels, StringComparer.OrdinalIgnoreCase);
        TreeNode root = null;
        foreach (TreeNode node in _sources.Nodes)
        {
            if (string.Equals(node.Text, "User event channels",
                    StringComparison.Ordinal))
            {
                root = node;
                break;
            }
        }
        if (names.Count == 0)
        {
            if (root != null) _sources.Nodes.Remove(root);
            return;
        }
        if (root == null)
        {
            root = new TreeNode("User event channels");
            _sources.Nodes.Add(root);
        }
        EventLogFilterState state = _panel.AdvancedFilterState;
        _updatingTree = true;
        _sources.BeginUpdate();
        try
        {
            for (int i = root.Nodes.Count - 1; i >= 0; i--)
            {
                if (!names.Contains(root.Nodes[i].Text))
                    root.Nodes.RemoveAt(i);
            }
            foreach (string name in names.OrderBy(
                         n => n, StringComparer.OrdinalIgnoreCase))
            {
                bool exists = false;
                foreach (TreeNode child in root.Nodes)
                {
                    if (string.Equals(child.Text, name,
                            StringComparison.Ordinal))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                {
                    root.Nodes.Add(new TreeNode(name)
                    {
                        Checked = !state.HiddenChannels.Contains(name),
                    });
                }
            }
            root.Checked = AllChecked(root);
            root.Expand();
        }
        finally
        {
            _sources.EndUpdate();
            _updatingTree = false;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_before.IsHandleCreated)
        {
            SendMessage(_before.Handle, EmSetCueBanner, (IntPtr)1,
                "0:01.000.000");
        }
        if (_after.IsHandleCreated)
        {
            SendMessage(_after.Handle, EmSetCueBanner, (IntPtr)1,
                "0:02.000.000");
        }
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _mono.Dispose();
    }

    private GroupBox BuildPatternBox(string title, TextBox box)
    {
        var group = new GroupBox
        {
            Dock = DockStyle.Fill,
            Text = title,
            Padding = new Padding(6, 4, 6, 6),
        };
        box.Dock = DockStyle.Fill;
        box.Multiline = true;
        box.AcceptsReturn = true;
        box.ScrollBars = ScrollBars.Vertical;
        box.Font = _mono;
        group.Controls.Add(box);
        return group;
    }

    private void BuildTree(EventLogFilterState state)
    {
        _updatingTree = true;
        _sources.BeginUpdate();
        try
        {
            _sources.Nodes.Clear();

            var types = new TreeNode("Event types");
            foreach (string category in Categories)
            {
                types.Nodes.Add(new TreeNode(category)
                {
                    Checked = !state.HiddenCategories.Contains(category),
                });
            }
            types.Checked = AllChecked(types);
            _sources.Nodes.Add(types);

            var actors = new TreeNode("Actors");
            foreach (TraceActor actor in _panel.ActorList
                         .OrderBy(a => a.Name,
                             StringComparer.OrdinalIgnoreCase))
            {
                actors.Nodes.Add(new TreeNode(actor.Name)
                {
                    Checked = !state.HiddenActors.Contains(actor.Name),
                });
            }
            actors.Checked = AllChecked(actors);
            _sources.Nodes.Add(actors);

            var channels = new TreeNode("User event channels");
            foreach (string channel in _panel.UserEventChannels)
            {
                channels.Nodes.Add(new TreeNode(channel)
                {
                    Checked = !state.HiddenChannels.Contains(channel),
                });
            }
            if (channels.Nodes.Count > 0)
            {
                channels.Checked = AllChecked(channels);
                _sources.Nodes.Add(channels);
            }

            types.Expand();
            actors.Expand();
            if (channels.Nodes.Count > 0) channels.Expand();
        }
        finally
        {
            _sources.EndUpdate();
            _updatingTree = false;
        }
    }

    private static bool AllChecked(TreeNode node)
    {
        foreach (TreeNode child in node.Nodes)
        {
            if (!child.Checked) return false;
        }
        return true;
    }

    private void Sources_AfterCheck(object sender, TreeViewEventArgs e)
    {
        if (_updatingTree) return;
        _updatingTree = true;
        try
        {
            SetDescendants(e.Node, e.Node.Checked);
            UpdateParent(e.Node.Parent);
        }
        finally
        {
            _updatingTree = false;
        }
    }

    private static void SetDescendants(TreeNode node, bool value)
    {
        foreach (TreeNode child in node.Nodes)
        {
            child.Checked = value;
            SetDescendants(child, value);
        }
    }

    private static void UpdateParent(TreeNode parent)
    {
        while (parent != null)
        {
            parent.Checked = AllChecked(parent);
            parent = parent.Parent;
        }
    }

    private EventLogFilterState ReadState()
    {
        var state = new EventLogFilterState
        {
            IncludePatterns = _include.Text,
            ExcludePatterns = _exclude.Text,
            ExcludeBefore = _before.Text,
            ExcludeAfter = _after.Text,
        };
        foreach (TreeNode root in _sources.Nodes)
        {
            foreach (TreeNode child in root.Nodes)
            {
                if (child.Checked) continue;
                if (string.Equals(root.Text, "Event types",
                        StringComparison.Ordinal))
                {
                    state.HiddenCategories.Add(child.Text);
                }
                else if (string.Equals(root.Text,
                             "User event channels",
                             StringComparison.Ordinal))
                {
                    state.HiddenChannels.Add(child.Text);
                }
                else
                {
                    state.HiddenActors.Add(child.Text);
                }
            }
        }
        return state;
    }

    private bool ApplyState()
    {
        EventLogFilterState state = ReadState();
        if (!_panel.ApplyAdvancedFilter(state, out string error))
        {
            SetStatus(error, true);
            return false;
        }
        SetStatus("Filter applied.", false);
        return true;
    }

    private void ClearState()
    {
        _include.Text = "";
        _exclude.Text = "";
        _before.Text = "";
        _after.Text = "";
        _updatingTree = true;
        try
        {
            foreach (TreeNode root in _sources.Nodes)
            {
                root.Checked = true;
                SetDescendants(root, true);
            }
        }
        finally
        {
            _updatingTree = false;
        }
        ApplyState();
    }

    /// <summary>Current dialog state, regardless of whether Apply was used.</summary>
    public EventLogFilterState CurrentState => ReadState();

    public void SaveStateTo(string path)
    {
        EventLogFilterState state = ReadState();
        var file = new EventLogFilterFile
        {
            IncludePatterns = state.IncludePatterns,
            ExcludePatterns = state.ExcludePatterns,
            ExcludeBefore = state.ExcludeBefore,
            ExcludeAfter = state.ExcludeAfter,
            HiddenCategories = state.HiddenCategories
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            HiddenActors = state.HiddenActors
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            HiddenChannels = state.HiddenChannels
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
        string json = JsonConvert.SerializeObject(file,
            Formatting.Indented);
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    public bool LoadStateFrom(string path, out string error)
    {
        error = null;
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            EventLogFilterFile file =
                JsonConvert.DeserializeObject<EventLogFilterFile>(json);
            if (file == null)
            {
                error = "Filter file is empty or invalid.";
                return false;
            }
            var state = new EventLogFilterState
            {
                IncludePatterns = file.IncludePatterns ?? "",
                ExcludePatterns = file.ExcludePatterns ?? "",
                ExcludeBefore = file.ExcludeBefore ?? "",
                ExcludeAfter = file.ExcludeAfter ?? "",
            };
            if (file.HiddenCategories != null)
                state.HiddenCategories.UnionWith(file.HiddenCategories);
            if (file.HiddenActors != null)
                state.HiddenActors.UnionWith(file.HiddenActors);
            if (file.HiddenChannels != null)
                state.HiddenChannels.UnionWith(file.HiddenChannels);

            SetState(state);
            if (!ApplyState())
            {
                error = "Filter loaded but could not be applied.";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void SaveWithDialog()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Save Event Log Filter",
            Filter = "Event Log Filter (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json",
            AddExtension = true,
            FileName = "event-log-filter.json",
            InitialDirectory = FilterDirectory(),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SaveStateTo(dialog.FileName);
            SetStatus("Filter saved.", false);
        }
        catch (Exception ex)
        {
            SetStatus("Save failed: " + ex.Message, true);
        }
    }

    private void LoadWithDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Load Event Log Filter",
            Filter = "Event Log Filter (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = "json",
            CheckFileExists = true,
            InitialDirectory = FilterDirectory(),
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (LoadStateFrom(dialog.FileName, out string error))
        {
            SetStatus("Filter loaded.", false);
        }
        else
        {
            SetStatus("Load failed: " + error, true);
        }
    }

    private static string FilterDirectory()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Filters");
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch
        {
            // Fall back to the dialog's default directory.
        }
        return dir;
    }

    private void SetStatus(string text, bool error)
    {
        _status.Text = text ?? "";
        _status.ForeColor = error ? Color.Firebrick : Color.DimGray;
    }
}
