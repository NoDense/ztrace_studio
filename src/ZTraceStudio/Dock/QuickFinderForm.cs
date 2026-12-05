using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ZTraceStudio.Model;
using ZTraceStudio.Theme;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Quick Finder (decompiled class lp): a border-less, top-most
/// search bar shown over the active view at 80% of its width and 20 px below
/// its top. It hosts a compact query box, a "Found N matches" counter, a
/// help button, a detach button, a pin and a close button. Typing searches
/// through the same TraceSearchEngine as the full Finder and shows the hits
/// in a Time/Text/Description drop-down.
///
/// Simplifications (documented in AGENTS.md): the official cheat sheet is a
/// generated help page, here a read-only form with the same query syntax;
/// selecting a hit shows no separate details tooltip; the drop-down draws
/// no per-result icon in its 18 px leading column.
/// </summary>
public sealed class QuickFinderForm : Form
{
    private const int EmSetCueBanner = 0x1501;
    private const int BarHeight = 56;
    private const int DebounceMs = 450;
    private const int MaxResults = TraceSearchEngine.DefaultMaxResults;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg,
        IntPtr wParam, string lParam);

    private readonly TextBox _query = new();
    private readonly Panel _queryBox = new();
    private readonly Label _more = new();
    private readonly Label _count = new();
    private readonly Button _helpButton = new();
    private readonly Button _popOutButton = new();
    private readonly CheckBox _pin = new();
    private readonly Button _closeButton = new();
    private readonly ToolTip _tips = new();
    private readonly ToolTip _resultTip = new();
    private readonly QuickResultPopup _popup = new();
    private readonly Timer _debounce = new() { Interval = DebounceMs };

    private DemoTrace _trace;
    private TraceSearchResponse _response = new();
    private int _current = -1;
    private bool _dirty = true;
    private bool _suppressTextChanged;
    private bool _modalOpen;

    /// <summary>Raised on Enter/Tab/F3/click; MainForm navigates the views.</summary>
    public event EventHandler<TraceSearchResult> ResultActivated;

    /// <summary>"D": the caller opens the full Finder with this query.</summary>
    public event EventHandler<string> PopOutRequested;

    public event EventHandler<bool> PinChanged;

    public QuickFinderForm()
    {
        Text = "Quick Finder";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        ShowIcon = false;
        TopMost = true;
        KeyPreview = true;
        ClientSize = new Size(500, BarHeight);
        MinimumSize = new Size(300, BarHeight);
        MaximumSize = new Size(1000, BarHeight);
        SizeGripStyle = SizeGripStyle.Hide;
        // The app uses Segoe UI everywhere; without this the query box
        // inherits the zh-CN system default (SimSun), whose bold marker
        // does not fit the official compact bar.
        Font = new Font("Segoe UI", 9f);

        var border = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 3,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        for (int i = 0; i < 4; i++)
        {
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 20f));
        }
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _count.AutoSize = true;
        _count.Margin = new Padding(3, 3, 3, 0);
        _count.Font = new Font("Microsoft Sans Serif", 6.75f);
        _count.Text = "";

        ConfigureBarButton(_helpButton, "?");
        _helpButton.Click += (_, _) => ShowCheatSheet();
        _tips.SetToolTip(_helpButton, "Click for help");

        ConfigureBarButton(_popOutButton, "D");
        _popOutButton.Click += (_, _) =>
        {
            string query = _query.Text;
            PopOutRequested?.Invoke(this, query);
        };
        _tips.SetToolTip(_popOutButton, "Detach to Finder window");

        _pin.Appearance = Appearance.Button;
        _pin.AutoSize = true;
        _pin.Dock = DockStyle.Fill;
        _pin.Margin = new Padding(1);
        _pin.Text = "";
        _pin.Image = IconFactory.Create(IconFactory.Kind.Pin);
        _pin.ImageAlign = ContentAlignment.MiddleCenter;
        _pin.UseVisualStyleBackColor = true;
        _pin.CheckedChanged += (_, _) =>
            PinChanged?.Invoke(this, _pin.Checked);
        _tips.SetToolTip(_pin, "Check to keep open");

        ConfigureBarButton(_closeButton, "X");
        _closeButton.Click += (_, _) => HideBar();
        _tips.SetToolTip(_closeButton, "Close Quick Finder");

        layout.Controls.Add(_count, 0, 0);
        layout.Controls.Add(_helpButton, 1, 0);
        layout.Controls.Add(_popOutButton, 2, 0);
        layout.Controls.Add(_pin, 3, 0);
        layout.Controls.Add(_closeButton, 4, 0);

        // Official query box (class lq): bordered panel, border-less text
        // box, and the "[...]" drop-down marker in a 25 px column.
        _queryBox.Dock = DockStyle.Fill;
        _queryBox.BorderStyle = BorderStyle.FixedSingle;
        _queryBox.Padding = new Padding(3);
        _queryBox.Margin = new Padding(2);
        var queryLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
        };
        queryLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        // The official marker column is 25 px; bold "[...]" needs a few
        // more pixels with the default font or the label wraps.
        queryLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34f));
        _query.BorderStyle = BorderStyle.None;
        _query.Dock = DockStyle.Fill;
        _query.Margin = new Padding(2);
        _query.HandleCreated += (_, _) =>
            SendMessage(_query.Handle, EmSetCueBanner, (IntPtr)1,
                "Type to find");
        _query.TextChanged += (_, _) =>
        {
            if (_suppressTextChanged) return;
            _dirty = true;
            _current = -1;
            HideResultTip();
            _popup.HidePopup();
            _debounce.Stop();
            _debounce.Start();
        };
        _more.Dock = DockStyle.Fill;
        _more.Margin = new Padding(0);
        _more.Text = "[...]";
        // Official label uses Control.DefaultFont bold; pin the Latin font
        // so "[...]" stays one line on zh-CN systems too.
        _more.Font = new Font("Microsoft Sans Serif", 8.25f,
            FontStyle.Bold);
        _more.TextAlign = ContentAlignment.MiddleCenter;
        _more.Cursor = Cursors.Hand;
        _more.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_query.Text))
            {
                FocusSearch();
                return;
            }
            if (_dirty) RunSearch(preserveSelection: true);
            ShowPopup();
        };
        queryLayout.Controls.Add(_query, 0, 0);
        queryLayout.Controls.Add(_more, 1, 0);
        _queryBox.Controls.Add(queryLayout);
        layout.Controls.Add(_queryBox, 0, 1);
        layout.SetColumnSpan(_queryBox, 5);

        border.Controls.Add(layout);
        Controls.Add(border);

        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            RunSearch(preserveSelection: true);
        };

        _popup.RowActivated += (_, index) =>
        {
            _current = index;
            ActivateCurrent();
        };
        _popup.SelectionChanged += (_, index) =>
        {
            if (index < 0) return;
            _current = index;
            ShowResultTip(index);
        };
        _popup.EscapeRequested += (_, _) => HideBar();
        _popup.CommandKey += (_, key) =>
        {
            if (key == Keys.F3)
            {
                if ((ModifierKeys & Keys.Shift) != 0) FindPrevious();
                else FindNext();
            }
        };
    }

    public bool Pinned
    {
        get => _pin.Checked;
        set => _pin.Checked = value;
    }

    public string Query => _query.Text;

    public int ResultCount => _response.Results.Count;

    public int TotalMatches => _response.Total;

    /// <summary>Positions and shows the bar over the supplied view bounds.</summary>
    public void ShowBar(Form owner, Rectangle anchor)
    {
        if (owner != null && !Visible && Owner != owner) Owner = owner;
        Rectangle working = Screen.FromRectangle(anchor).WorkingArea;
        int width = Math.Max(MinimumSize.Width,
            Math.Min(MaximumSize.Width, (int)(anchor.Width * 0.8)));
        int left = anchor.X + anchor.Width / 2 - width / 2;
        left = Math.Max(working.Left,
            Math.Min(left, working.Right - width));
        int top = Math.Max(working.Top, anchor.Y + 20);
        top = Math.Min(top, working.Bottom - BarHeight);
        Bounds = new Rectangle(left, top, width, BarHeight);

        if (!Visible)
        {
            if (Owner != null) Show(Owner);
            else Show();
        }
        else
        {
            BringToFront();
        }
        FocusSearch();
    }

    public void HideBar()
    {
        _debounce.Stop();
        HideResultTip();
        _popup.HidePopup();
        if (Visible) Hide();
        _suppressTextChanged = true;
        try
        {
            _query.Text = "";
        }
        finally
        {
            _suppressTextChanged = false;
        }
        _response = new TraceSearchResponse();
        _current = -1;
        _dirty = true;
        UpdateCount();
    }

    public void SetTrace(DemoTrace trace)
    {
        _trace = trace;
        _dirty = true;
        if (Visible && !string.IsNullOrWhiteSpace(_query.Text))
        {
            // Live refresh keeps the bar's contents current but must not
            // re-open a drop-down the user has dismissed.
            RunSearch(preserveSelection: true, showPopup: false);
        }
        else
        {
            _popup.HidePopup();
            UpdateCount();
        }
    }

    public void SetQuery(string query)
    {
        _suppressTextChanged = true;
        try
        {
            _query.Text = query ?? "";
        }
        finally
        {
            _suppressTextChanged = false;
        }
        _debounce.Stop();
        RunSearch(preserveSelection: false);
    }

    public void RefreshTimeFormat()
    {
        if (Visible && !string.IsNullOrWhiteSpace(_query.Text))
        {
            RunSearch(preserveSelection: true, showPopup: false);
        }
        else
        {
            _dirty = true;
        }
    }

    public void FocusSearch()
    {
        if (!Visible) return;
        _query.Focus();
        _query.SelectAll();
    }

    public bool FindNext() => MoveResult(+1);

    public bool FindPrevious() => MoveResult(-1);

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible)
        {
            _debounce.Stop();
            HideResultTip();
            _popup.HidePopup();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_modalOpen || !IsHandleCreated) return;
        BeginInvoke((Action)CheckFocusLoss);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _debounce.Dispose();
            _tips.Dispose();
            _resultTip.Dispose();
            _popup.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key == Keys.Enter || key == Keys.Tab)
        {
            ActivateFromQuery();
            return true;
        }
        if (key == Keys.Escape)
        {
            HideBar();
            return true;
        }
        if (key == Keys.F3)
        {
            if ((keyData & Keys.Shift) != 0) FindPrevious();
            else FindNext();
            return true;
        }
        if (key == Keys.F1)
        {
            ShowCheatSheet();
            return true;
        }
        if (key == Keys.Down || key == Keys.Up ||
            key == Keys.PageDown || key == Keys.PageUp ||
            key == Keys.Home || key == Keys.End)
        {
            MoveSelectionForKey(key);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static void ConfigureBarButton(Button button, string text)
    {
        button.Dock = DockStyle.Fill;
        button.Font = new Font("Microsoft Sans Serif", 6.75f,
            FontStyle.Bold);
        button.Margin = new Padding(1);
        button.Text = text;
        button.UseVisualStyleBackColor = true;
        button.TabStop = false;
    }

    private void CheckFocusLoss()
    {
        if (IsDisposed || !Visible || _modalOpen) return;
        if (ContainsFocus) return;
        if (_popup.Visible && _popup.ContainsFocus) return;
        // The pin keeps the bar open, not the transient result drop-down.
        HideResultTip();
        _popup.HidePopup();
        if (_pin.Checked) return;
        HideBar();
    }

    private void RunSearch(bool preserveSelection, bool showPopup = true)
    {
        TraceSearchResult previous = preserveSelection
            ? CurrentResult()
            : null;
        if (_trace == null)
        {
            _response = new TraceSearchResponse();
            _dirty = false;
            _popup.SetResults(_response.Results, null);
            _current = -1;
            _popup.HidePopup();
            UpdateCount();
            return;
        }

        bool popupWasVisible = _popup.Visible;
        _response = TraceSearchEngine.Search(_trace, _query.Text, MaxResults);
        _dirty = false;
        _current = _popup.SetResults(_response.Results, previous);

        if (string.IsNullOrWhiteSpace(_query.Text) ||
            _response.Results.Count == 0)
        {
            HideResultTip();
            _popup.HidePopup();
        }
        else if (showPopup || popupWasVisible)
        {
            ShowPopup();
        }
        UpdateCount();
    }

    private void ShowPopup()
    {
        if (!Visible || _response.Results.Count == 0) return;
        Rectangle anchor = _queryBox.RectangleToScreen(
            _queryBox.ClientRectangle);
        Rectangle working = Screen.FromControl(this).WorkingArea;
        int width = Math.Min(800, (int)(working.Width * 0.7));
        int left = anchor.Left;
        if (left + width > working.Right)
        {
            left = Math.Max(working.Left, working.Right - width);
        }
        int top = anchor.Bottom;
        int available = working.Bottom - top;
        int height = _popup.DesiredHeight;
        if (available > 0) height = Math.Min(height, available);
        _popup.ShowPopup(this,
            new Rectangle(left, top, width, Math.Max(24, height)));
    }

    private void MoveSelectionForKey(Keys key)
    {
        if (_dirty || _response.Results.Count == 0)
        {
            RunSearch(preserveSelection: true);
        }
        int count = _response.Results.Count;
        if (count == 0) return;
        int index = _current;
        switch (key)
        {
            case Keys.Down:
                index = index < 0 ? 0 : Math.Min(count - 1, index + 1);
                break;
            case Keys.Up:
                index = index < 0 ? count - 1 : Math.Max(0, index - 1);
                break;
            case Keys.PageDown:
                index = index < 0 ? 0 : Math.Min(count - 1, index + 10);
                break;
            case Keys.PageUp:
                index = index < 0 ? count - 1 : Math.Max(0, index - 10);
                break;
            case Keys.Home:
                index = 0;
                break;
            case Keys.End:
                index = count - 1;
                break;
        }
        if (index < 0 || index >= count) return;
        _current = index;
        _popup.SelectRow(index);
        if (!_popup.Visible) ShowPopup();
        ShowResultTip(index);
        _query.Focus();
    }

    private bool MoveResult(int delta)
    {
        bool rehydrated = _dirty;
        if (rehydrated || _response.Results.Count == 0)
        {
            RunSearch(preserveSelection: true);
        }
        int count = _response.Results.Count;
        if (count == 0)
        {
            FocusSearch();
            return false;
        }
        int index;
        if (_current < 0)
        {
            index = delta > 0 ? 0 : count - 1;
        }
        else if (rehydrated)
        {
            index = _current;
        }
        else
        {
            index = (_current + delta + count) % count;
        }
        _current = index;
        _popup.SelectRow(index);
        ShowResultTip(index);
        ActivateCurrent();
        return true;
    }

    private void ActivateFromQuery()
    {
        if (_dirty && !string.IsNullOrWhiteSpace(_query.Text))
        {
            RunSearch(preserveSelection: false);
        }
        if (_response.Results.Count == 0)
        {
            FocusSearch();
            return;
        }
        if (_current < 0)
        {
            _current = 0;
            _popup.SelectRow(0);
        }
        if (_current >= 0) ShowResultTip(_current);
        ActivateCurrent();
    }

    private void ActivateCurrent()
    {
        TraceSearchResult result = CurrentResult();
        if (result != null) ResultActivated?.Invoke(this, result);
    }

    /// <summary>
    /// Official lp.d(): the selected hit's details are shown as a tooltip
    /// anchored at the bar's top-right for five seconds.
    /// </summary>
    private void ShowResultTip(int index)
    {
        if (index < 0 || index >= _response.Results.Count)
        {
            HideResultTip();
            return;
        }
        TraceSearchResult result = _response.Results[index];
        _resultTip.ToolTipTitle = FinderForm.TypeText(result);
        _resultTip.Show(FinderForm.Describe(result), this,
            Math.Max(0, Width - 10), 10, 5000);
    }

    private void HideResultTip()
    {
        _resultTip.Hide(this);
    }

    private TraceSearchResult CurrentResult()
    {
        if (_current < 0 || _current >= _response.Results.Count) return null;
        return _response.Results[_current];
    }

    private void UpdateCount()
    {
        if (string.IsNullOrWhiteSpace(_query.Text))
        {
            _count.Text = "";
            return;
        }
        if (_response.Total <= 0)
        {
            _count.Text = "Found no matches";
            return;
        }
        string text = "Found " + _response.Total + " match" +
            (_response.Total == 1 ? "" : "es");
        if (_response.Results.Count != _response.Total)
        {
            text += " (showing " + _response.Results.Count + ")";
        }
        _count.Text = text;
    }

    private void ShowCheatSheet()
    {
        _modalOpen = true;
        try
        {
            using var sheet = new HelpViewerForm(
                "Quick Finder Cheat Sheet", FinderForm.HelpText);
            sheet.ShowDialog(this);
        }
        finally
        {
            _modalOpen = false;
            if (Visible) FocusSearch();
        }
    }

    /// <summary>
    /// Border-less Time/Text/Description list shown just below the query box
    /// (official class lq's inner window). It does not take activation when
    /// shown so the caret stays in the query box.
    /// </summary>
    private sealed class QuickResultPopup : Form
    {
        private enum ResultIcon
        {
            Call,
            Block,
            Return,
            Timeout,
            User,
            Notice,
            Error,
            Instance,
            Timestamp,
            Interval,
            Help,
            ContextSwitch,
        }

        private readonly ListView _list = new();
        private readonly ColumnHeader _iconColumn = new();
        private readonly ColumnHeader _timeColumn = new();
        private readonly ColumnHeader _textColumn = new();
        private readonly ColumnHeader _descColumn = new();
        private readonly ImageList _icons = BuildIcons();
        private bool _suppressSelection;

        public event EventHandler<int> RowActivated;
        public event EventHandler<int> SelectionChanged;
        public event EventHandler EscapeRequested;
        public event EventHandler<Keys> CommandKey;

        public QuickResultPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            ShowIcon = false;
            KeyPreview = true;
            BackColor = Color.White;

            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.FullRowSelect = true;
            _list.MultiSelect = false;
            _list.HideSelection = false;
            _list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            _list.BorderStyle = BorderStyle.FixedSingle;
            _list.Font = new Font("Segoe UI", 8.5f);
            _list.SmallImageList = _icons;
            _iconColumn.Text = "";
            _iconColumn.Width = 18;
            _timeColumn.Text = "Time";
            _timeColumn.Width = 150;
            _textColumn.Text = "Text";
            _descColumn.Text = "Description";
            _descColumn.Width = 150;
            _list.Columns.AddRange(new ColumnHeader[]
            {
                _iconColumn, _timeColumn, _textColumn, _descColumn,
            });
            _list.Resize += (_, _) => ResizeTextColumn();
            _list.SelectedIndexChanged += (_, _) =>
            {
                if (_suppressSelection) return;
                if (_list.SelectedIndices.Count == 0) return;
                SelectionChanged?.Invoke(this,
                    _list.SelectedIndices[0]);
            };
            _list.DoubleClick += (_, _) => ActivateSelected();
            _list.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    ActivateSelected();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    EscapeRequested?.Invoke(this, EventArgs.Empty);
                }
                else if (e.KeyCode == Keys.F3)
                {
                    e.SuppressKeyPress = true;
                    CommandKey?.Invoke(this, Keys.F3);
                }
            };
            Controls.Add(_list);
            ResizeTextColumn();
        }

        protected override bool ShowWithoutActivation => true;

        public int DesiredHeight
        {
            get
            {
                int rowHeight = Math.Max(16, _list.Font.Height + 4);
                int header = _list.Font.Height + 10;
                return header + rowHeight * Math.Min(
                    Math.Max(_list.Items.Count, 1), 40) +
                    SystemInformation.HorizontalScrollBarHeight;
            }
        }

        public int SetResults(IReadOnlyList<TraceSearchResult> results,
            TraceSearchResult previous)
        {
            _suppressSelection = true;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (TraceSearchResult result in results)
                {
                    var item = new ListViewItem("")
                    {
                        Tag = result,
                        ImageIndex = (int)IconFor(result),
                    };
                    item.SubItems.Add(result.Kind == TraceSearchKind.Help
                        ? "" : TraceFormat.Clock(result.Time));
                    item.SubItems.Add(QuickText(result));
                    item.SubItems.Add(
                        FinderForm.DescriptionText(result));
                    _list.Items.Add(item);
                }
            }
            finally
            {
                _list.EndUpdate();
            }

            int index = -1;
            if (previous != null)
            {
                for (int i = 0; i < results.Count; i++)
                {
                    if (FinderForm.SameResult(results[i], previous))
                    {
                        index = i;
                        break;
                    }
                }
            }
            if (index >= 0) SelectRow(index);
            else _list.SelectedIndices.Clear();
            _suppressSelection = false;
            ResizeTextColumn();
            return index;
        }

        public void SelectRow(int index)
        {
            if (index < 0 || index >= _list.Items.Count) return;
            _suppressSelection = true;
            try
            {
                _list.SelectedIndices.Clear();
                _list.SelectedIndices.Add(index);
                _list.EnsureVisible(index);
            }
            finally
            {
                _suppressSelection = false;
            }
        }

        public void ShowPopup(Form owner, Rectangle bounds)
        {
            if (Visible)
            {
                Bounds = bounds;
                return;
            }
            if (owner != null && Owner != owner) Owner = owner;
            Bounds = bounds;
            if (Owner != null) Show(Owner);
            else Show();
            ResizeTextColumn();
        }

        public void HidePopup()
        {
            if (Visible) Hide();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _icons.Dispose();
            base.Dispose(disposing);
        }

        private static ResultIcon IconFor(TraceSearchResult result)
        {
            switch (result.Kind)
            {
                case TraceSearchKind.Instance:
                    return ResultIcon.Instance;
                case TraceSearchKind.Timestamp:
                    return ResultIcon.Timestamp;
                case TraceSearchKind.Interval:
                    return ResultIcon.Interval;
                case TraceSearchKind.Help:
                    return ResultIcon.Help;
            }
            if (result.IsContextSwitch) return ResultIcon.ContextSwitch;
            EventKind kind = result.LogEntry != null
                ? result.LogEntry.Kind
                : result.Event != null
                    ? result.Event.Kind
                    : EventKind.Notice;
            switch (kind)
            {
                case EventKind.Block: return ResultIcon.Block;
                case EventKind.Return: return ResultIcon.Return;
                case EventKind.Timeout: return ResultIcon.Timeout;
                case EventKind.UserEvent: return ResultIcon.User;
                case EventKind.Notice: return ResultIcon.Notice;
                case EventKind.Error: return ResultIcon.Error;
                default: return ResultIcon.Call;
            }
        }

        /// <summary>
        /// Fifteen-pixel icons for the official 18 px leading column. Colors
        /// follow the canvas label fills; the shapes are our own
        /// approximations (no Percepio image assets are used).
        /// </summary>
        private static ImageList BuildIcons()
        {
            var icons = new ImageList
            {
                ImageSize = new Size(16, 16),
                ColorDepth = ColorDepth.Depth32Bit,
            };
            icons.Images.Add(Swatch(Color.White, Color.Gray));
            icons.Images.Add(Swatch(Color.FromArgb(0xFA, 0x80, 0x72),
                Color.Red));
            icons.Images.Add(Swatch(Color.FromArgb(0x98, 0xFB, 0x98),
                Color.FromArgb(0x22, 0x8B, 0x22)));
            icons.Images.Add(Swatch(Color.FromArgb(0xFF, 0xA5, 0x00),
                Color.Orange));
            icons.Images.Add(Swatch(Color.FromArgb(0xFF, 0xFF, 0x00),
                Color.Gray));
            icons.Images.Add(Swatch(Color.FromArgb(0xB4, 0xD2, 0xFF),
                Color.Gray));
            icons.Images.Add(Swatch(Color.FromArgb(0xCD, 0x5C, 0x5C),
                Color.FromArgb(0xCD, 0x5C, 0x5C)));
            icons.Images.Add(Diamond(Color.FromArgb(0x4A, 0x7E, 0xB8)));
            icons.Images.Add(Clock());
            icons.Images.Add(IntervalMark());
            icons.Images.Add(HelpPage());
            icons.Images.Add(ContextSwitchMark());
            return icons;
        }

        private static Bitmap Swatch(Color fill, Color border)
        {
            var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(border);
            g.FillRectangle(brush, 3, 3, 10, 10);
            g.DrawRectangle(pen, 3, 3, 10, 10);
            return bmp;
        }

        private static Bitmap Diamond(Color color)
        {
            var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            var points = new[]
            {
                new Point(8, 2), new Point(14, 8),
                new Point(8, 14), new Point(2, 8),
            };
            using var brush = new SolidBrush(color);
            using var pen = new Pen(color);
            g.FillPolygon(brush, points);
            g.DrawPolygon(pen, points);
            return bmp;
        }

        private static Bitmap Clock()
        {
            var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            using var pen = new Pen(Color.FromArgb(0x55, 0x5F, 0x6B),
                1.4f);
            g.DrawEllipse(pen, 3, 3, 10, 10);
            g.DrawLine(pen, 8, 8, 8, 5);
            g.DrawLine(pen, 8, 8, 10.5f, 9);
            return bmp;
        }

        private static Bitmap IntervalMark()
        {
            var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            using var pen = new Pen(Color.FromArgb(0x55, 0x5F, 0x6B),
                1.6f);
            g.DrawLine(pen, 3, 8, 13, 8);
            g.DrawLine(pen, 3, 5, 3, 11);
            g.DrawLine(pen, 13, 5, 13, 11);
            return bmp;
        }

        private static Bitmap HelpPage()
        {
            var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            var page = new[]
            {
                new Point(4, 2), new Point(10, 2), new Point(13, 5),
                new Point(13, 14), new Point(4, 14),
            };
            using var brush = new SolidBrush(Color.White);
            using var pen = new Pen(Color.FromArgb(0x4A, 0x7E, 0xB8),
                1.2f);
            g.FillPolygon(brush, page);
            g.DrawPolygon(pen, page);
            g.DrawLine(pen, 10, 2, 10, 5);
            g.DrawLine(pen, 10, 5, 13, 5);
            g.DrawLine(pen, 6, 8, 11, 8);
            g.DrawLine(pen, 6, 10, 11, 10);
            g.DrawLine(pen, 6, 12, 9, 12);
            return bmp;
        }

        private static Bitmap ContextSwitchMark()
        {
            var bmp = new Bitmap(16, 16);
            using var g = Graphics.FromImage(bmp);
            using var pen = new Pen(Color.FromArgb(0x55, 0x5F, 0x6B),
                1.2f);
            g.DrawLine(pen, 2, 6, 12, 6);
            g.DrawLine(pen, 12, 6, 9, 3);
            g.DrawLine(pen, 12, 6, 9, 9);
            g.DrawLine(pen, 14, 10, 4, 10);
            g.DrawLine(pen, 4, 10, 7, 7);
            g.DrawLine(pen, 4, 10, 7, 13);
            return bmp;
        }

        private void ActivateSelected()
        {
            if (_list.SelectedIndices.Count == 0) return;
            int index = _list.SelectedIndices[0];
            RowActivated?.Invoke(this, index);
        }

        private void ResizeTextColumn()
        {
            int width = _list.ClientSize.Width - _iconColumn.Width -
                        _timeColumn.Width - _descColumn.Width -
                        SystemInformation.VerticalScrollBarWidth - 6;
            _textColumn.Width = Math.Max(120, width);
        }

        private static string QuickText(TraceSearchResult result)
        {
            switch (result.Kind)
            {
                case TraceSearchKind.Event:
                {
                    string text = result.IsContextSwitch
                        ? "Context switch on CPU " +
                          result.ContextSwitch.Cpu + " to " +
                          result.ContextSwitch.To
                        : result.LogEntry?.Text ??
                          result.Event?.Text ?? "";
                    return string.IsNullOrWhiteSpace(text)
                        ? result.Event?.Kind.ToString() ?? "Event"
                        : text;
                }
                case TraceSearchKind.Instance:
                    return (result.Actor?.Name ?? result.ActorName) +
                           " instance " +
                           (result.Instance != null
                               ? (result.Instance.Index + 1).ToString()
                               : "?");
                case TraceSearchKind.Timestamp:
                    return "Timestamp";
                case TraceSearchKind.Interval:
                    return "Interval";
                case TraceSearchKind.Help:
                    return result.HelpTitle;
                default:
                    return "";
            }
        }
    }
}

/// <summary>
/// Read-only help page used by the Quick Finder cheat sheet and by Finder
/// help results. The official Tracealyzer opens generated help pages; this
/// internal viewer shows the matching built-in topic text instead.
/// </summary>
internal sealed class HelpViewerForm : Form
{
    private readonly TextBox _text;

    public HelpViewerForm(string title, string body)
    {
        Text = string.IsNullOrEmpty(title) ? "Help" : title;
        ClientSize = new Size(560, 520);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ShowIcon = false;
        Font = new Font("Segoe UI", 9f);

        _text = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Font = new Font("Consolas", 9f),
            Text = body ?? "",
        };
        var close = new Button
        {
            Text = "Close",
            Dock = DockStyle.Right,
            Width = 90,
            DialogResult = DialogResult.OK,
        };
        var buttons = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 38,
            Padding = new Padding(6),
        };
        buttons.Controls.Add(close);
        Controls.Add(_text);
        Controls.Add(buttons);
        AcceptButton = close;
        CancelButton = close;
        Shown += (_, _) =>
        {
            _text.SelectionLength = 0;
            close.Focus();
        };
    }

    public void SetTopic(string title, string body)
    {
        Text = string.IsNullOrEmpty(title) ? "Help" : title;
        _text.Text = body ?? "";
        _text.SelectionLength = 0;
    }
}
