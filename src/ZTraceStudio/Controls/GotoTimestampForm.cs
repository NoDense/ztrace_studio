using System;
using System.Drawing;
using System.Media;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Controls;

/// <summary>
/// Official Goto Timestamp dialog (Application.decompiled.cs:294640):
/// Timestamp entry, Trace Time / Wall Time choice, OK. Wall Time is
/// disabled because the model has no wall-clock timestamps yet.
/// </summary>
public sealed class GotoTimestampForm : Form
{
    private readonly TextBox _timestamp = new();
    private readonly RadioButton _traceTime = new();
    private readonly RadioButton _wallTime = new();
    private readonly Button _ok = new();

    public double Timestamp { get; private set; }

    public GotoTimestampForm()
    {
        Text = "Goto Timestamp";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        ClientSize = new Size(293, 96);
        Font = new Font("Segoe UI", 8.25f);
        MaximizeBox = false;
        MinimizeBox = false;

        var label = new Label
        {
            AutoSize = true,
            Location = new Point(12, 15),
            Text = "Timestamp",
        };

        _timestamp.Location = new Point(94, 12);
        _timestamp.Size = new Size(187, 20);
        _timestamp.TextChanged += (_, _) =>
            _timestamp.BackColor = SystemColors.Window;

        _traceTime.AutoSize = true;
        _traceTime.Checked = true;
        _traceTime.Location = new Point(94, 38);
        _traceTime.Text = "Trace Time";

        _wallTime.AutoSize = true;
        _wallTime.Enabled = false;
        _wallTime.Location = new Point(179, 38);
        _wallTime.Text = "Wall Time";

        _ok.Location = new Point(206, 61);
        _ok.Size = new Size(75, 23);
        _ok.Text = "OK";
        _ok.Click += (_, _) => Accept();

        Controls.Add(_ok);
        Controls.Add(_wallTime);
        Controls.Add(_traceTime);
        Controls.Add(_timestamp);
        Controls.Add(label);
        AcceptButton = _ok;
    }

    private void Accept()
    {
        if (!TraceFormat.TryParseClock(_timestamp.Text,
                out double seconds))
        {
            _timestamp.BackColor = Color.LightSalmon;
            SystemSounds.Beep.Play();
            _timestamp.Focus();
            _timestamp.SelectAll();
            return;
        }
        Timestamp = seconds;
        DialogResult = DialogResult.OK;
        Close();
    }
}
