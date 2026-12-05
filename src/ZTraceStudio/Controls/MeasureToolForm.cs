using System;
using System.Drawing;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official "Set Selected Interval" measure tool (Tracealyzer 4.12 class lg).
/// Modeless, one instance per view; Ready Time is disabled because the
/// current model has no activation/ready timestamp.
/// </summary>
public sealed class MeasureToolForm : Form
{
    private readonly TraceViewerBox _view;
    private readonly TextBox _selectionBox = new();
    private readonly GroupBox _usedGroup = new();
    private readonly RadioButton _readyRadio = new();
    private readonly RadioButton _startRadio = new();
    private readonly RadioButton _endRadio = new();
    private readonly Label _startLabel = new();
    private readonly TextBox _startBox = new();
    private readonly Button _useStart = new();
    private readonly Label _endLabel = new();
    private readonly TextBox _endBox = new();
    private readonly Button _useEnd = new();
    private readonly Label _lengthLabel = new();
    private readonly TextBox _lengthBox = new();
    private readonly Button _okButton = new();
    private readonly Button _applyButton = new();
    private readonly Button _cancelButton = new();
    private readonly System.Windows.Forms.Timer _startTimer = new()
    {
        Interval = 250,
    };
    private readonly System.Windows.Forms.Timer _endTimer = new()
    {
        Interval = 250,
    };

    private double _start;
    private double _end;
    private bool _updating;
    private bool _initialized;

    public MeasureToolForm(TraceViewerBox view)
    {
        _view = view ?? throw new ArgumentNullException(nameof(view));
        Text = "Set Selected Interval";
        Name = "MeasureTool";
        ClientSize = new Size(478, 251);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        Font = new Font("Segoe UI", 9f);

        _selectionBox.SetBounds(83, 3, 392, 20);
        _selectionBox.ReadOnly = true;
        Controls.Add(_selectionBox);

        _usedGroup.Text = "Used Value";
        _usedGroup.SetBounds(3, 29, 472, 87);
        Controls.Add(_usedGroup);

        _readyRadio.Text = "Ready Time";
        _readyRadio.SetBounds(3, 19, 200, 20);
        _readyRadio.Enabled = false;
        _usedGroup.Controls.Add(_readyRadio);

        _startRadio.Text = "Start Time";
        _startRadio.SetBounds(3, 41, 200, 20);
        _usedGroup.Controls.Add(_startRadio);

        _endRadio.Text = "End Time";
        _endRadio.SetBounds(3, 63, 200, 20);
        _usedGroup.Controls.Add(_endRadio);

        _startLabel.Text = "Interval Start:";
        _startLabel.SetBounds(3, 126, 78, 20);
        Controls.Add(_startLabel);
        _startBox.SetBounds(83, 123, 312, 20);
        _startBox.TextChanged += StartBox_TextChanged;
        Controls.Add(_startBox);
        _useStart.Text = "Use";
        _useStart.SetBounds(401, 122, 74, 24);
        _useStart.Click += (_, _) => UseEndpoint(start: true);
        Controls.Add(_useStart);

        _endLabel.Text = "Interval End:";
        _endLabel.SetBounds(3, 156, 78, 20);
        Controls.Add(_endLabel);
        _endBox.SetBounds(83, 153, 312, 20);
        _endBox.TextChanged += EndBox_TextChanged;
        Controls.Add(_endBox);
        _useEnd.Text = "Use";
        _useEnd.SetBounds(401, 152, 74, 24);
        _useEnd.Click += (_, _) => UseEndpoint(start: false);
        Controls.Add(_useEnd);

        _lengthLabel.Text = "Length:";
        _lengthLabel.SetBounds(3, 186, 78, 20);
        Controls.Add(_lengthLabel);
        _lengthBox.SetBounds(83, 182, 392, 20);
        _lengthBox.ReadOnly = true;
        Controls.Add(_lengthBox);

        _okButton.Text = "OK";
        _okButton.SetBounds(3, 224, 74, 24);
        _okButton.Click += (_, _) => { Apply(); Close(); };
        Controls.Add(_okButton);

        _applyButton.Text = "Apply";
        _applyButton.SetBounds(202, 224, 74, 24);
        _applyButton.Click += (_, _) => Apply();
        Controls.Add(_applyButton);

        _cancelButton.Text = "Cancel";
        _cancelButton.SetBounds(401, 224, 74, 24);
        _cancelButton.DialogResult = DialogResult.Cancel;
        _cancelButton.Click += (_, _) => Close();
        Controls.Add(_cancelButton);

        AcceptButton = _okButton;
        CancelButton = _cancelButton;

        _startTimer.Tick += (_, _) => ApplyStartText();
        _endTimer.Tick += (_, _) => ApplyEndText();
        _view.SelectionChanged += View_Changed;
        _view.TimeSelectionChanged += View_Changed;
        FormClosed += (_, _) =>
        {
            _view.SelectionChanged -= View_Changed;
            _view.TimeSelectionChanged -= View_Changed;
            _startTimer.Stop();
            _endTimer.Stop();
        };
        RefreshFromView();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _startTimer.Stop();
            _startTimer.Dispose();
            _endTimer.Stop();
            _endTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private void View_Changed(object sender, EventArgs e) => RefreshFromView();

    /// <summary>Refreshes the displayed clocks after a Time Format change.</summary>
    public void RefreshTimeFormat() => RefreshFromView();

    private void RefreshFromView()
    {
        if (_updating) return;
        _startTimer.Stop();
        _endTimer.Stop();
        _updating = true;
        try
        {
            var timeSelection = _view.TimeSelection;
            bool hasInterval = timeSelection.HasValue &&
                timeSelection.Value.End - timeSelection.Value.Start > 1e-12;
            if (hasInterval)
            {
                _start = timeSelection.Value.Start;
                _end = timeSelection.Value.End;
            }
            else
            {
                var selection = _view.Selection;
                if (selection?.Fragment != null)
                {
                    _start = selection.Fragment.Start;
                    _end = selection.Fragment.End;
                }
                else if (selection?.Label != null)
                {
                    _start = _end = selection.Label.Time;
                }
                else if (selection != null)
                {
                    _start = _end = selection.Time;
                }
                else if (!_initialized)
                {
                    var range = _view.ViewRange;
                    _start = range.Start;
                    _end = range.End;
                }
            }
            _initialized = true;

            var current = _view.Selection;
            bool hasStart = current?.Fragment != null ||
                            current?.Label != null;
            bool hasEnd = current?.Fragment != null;
            _startRadio.Enabled = hasStart;
            _endRadio.Enabled = hasEnd;
            _startRadio.Text = "Start Time" +
                (current?.Fragment != null
                    ? " (" + TraceFormat.Clock(current.Fragment.Start) + ")"
                    : "");
            _endRadio.Text = "End Time" +
                (current?.Fragment != null
                    ? " (" + TraceFormat.Clock(current.Fragment.End) + ")"
                    : "");
            if (hasStart && !_startRadio.Checked && !_endRadio.Checked)
            {
                _startRadio.Checked = true;
            }

            _selectionBox.Text = hasInterval
                ? TraceFormat.Clock(_start) + " to " + TraceFormat.Clock(_end)
                : (timeSelection.HasValue
                    ? TraceFormat.Clock(timeSelection.Value.Start)
                    : "");
            SyncBoxes();
        }
        finally
        {
            _updating = false;
        }
    }

    private void SyncBoxes()
    {
        _startTimer.Stop();
        _endTimer.Stop();
        _updating = true;
        try
        {
            _startBox.BackColor = SystemColors.Window;
            _endBox.BackColor = SystemColors.Window;
            _startBox.Text = TraceFormat.Clock(_start);
            _endBox.Text = TraceFormat.Clock(_end);
            _lengthBox.Text = TraceFormat.MeasureDuration(
                Math.Abs(_end - _start));
        }
        finally
        {
            _updating = false;
        }
    }

    private void StartBox_TextChanged(object sender, EventArgs e)
    {
        if (_updating) return;
        // Official Measure Tool debounces both clock boxes by 250 ms.
        _startTimer.Stop();
        _startTimer.Start();
    }

    private void EndBox_TextChanged(object sender, EventArgs e)
    {
        if (_updating) return;
        _endTimer.Stop();
        _endTimer.Start();
    }

    private void ApplyStartText()
    {
        _startTimer.Stop();
        if (!TraceFormat.TryParseClock(_startBox.Text, out double value))
        {
            _startBox.BackColor = Color.Salmon;
            return;
        }
        _startBox.BackColor = SystemColors.Window;
        _start = value;
        if (_end < _start) _end = _start;
        _lengthBox.Text = TraceFormat.MeasureDuration(_end - _start);
    }

    private void ApplyEndText()
    {
        _endTimer.Stop();
        if (!TraceFormat.TryParseClock(_endBox.Text, out double value))
        {
            _endBox.BackColor = Color.Salmon;
            return;
        }
        _endBox.BackColor = SystemColors.Window;
        _end = value;
        if (_end < _start) _end = _start;
        _lengthBox.Text = TraceFormat.MeasureDuration(_end - _start);
    }

    /// <summary>
    /// Applies pending debounced edits before OK/Apply so a click right after
    /// typing uses the numbers on screen.
    /// </summary>
    private void FlushPendingText()
    {
        if (_startTimer.Enabled)
        {
            _startTimer.Stop();
            ApplyStartText();
        }
        if (_endTimer.Enabled)
        {
            _endTimer.Stop();
            ApplyEndText();
        }
    }

    private void UseEndpoint(bool start)
    {
        var selection = _view.Selection;
        if (selection == null) return;
        bool useEnd = _endRadio.Checked && selection.Fragment != null;
        double value;
        if (selection.Fragment != null)
        {
            value = useEnd ? selection.Fragment.End : selection.Fragment.Start;
        }
        else if (selection.Label != null)
        {
            value = selection.Label.Time;
        }
        else
        {
            value = selection.Time;
        }

        if (start)
        {
            double length = Math.Max(0, _end - _start);
            _start = value;
            _end = _start + length;
        }
        else
        {
            _end = Math.Max(_start, value);
        }
        SyncBoxes();
    }

    private void Apply()
    {
        FlushPendingText();
        if (_startBox.BackColor == Color.Salmon ||
            _endBox.BackColor == Color.Salmon)
        {
            return;
        }
        if (_end < _start) (_start, _end) = (_end, _start);
        _view.SetTimeSelection(_start, _end);
        _view.EnsureTimeRangeVisible(_start, _end);
    }
}
