using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using ZTraceStudio.Live;

namespace ZTraceStudio.Controls;

/// <summary>
/// Live RTT/OpenOCD capture settings. Official Tracealyzer exposes these in
/// its recorder/target configuration pages; this compact dialog is the
/// internal equivalent for the single live source used here.
/// </summary>
public sealed class LiveConfigurationForm : Form
{
    private readonly TextBox _host = new();
    private readonly NumericUpDown _port = new();
    private readonly NumericUpDown _channel = new();
    private readonly TextBox _address = new();
    private readonly NumericUpDown _size = new();
    private readonly NumericUpDown _adapter = new();
    private readonly NumericUpDown _polling = new();
    private readonly NumericUpDown _bufferMb = new();
    private readonly TextBox _interface = new();
    private readonly TextBox _target = new();
    private readonly TextBox _firmwareElf = new();
    private readonly TextBox _captureDirectory = new();
    private readonly TextBox _openocd = new();
    private readonly Button _ok = new();
    private readonly Button _cancel = new();

    public LiveConfigurationForm(LiveSettings settings)
    {
        settings ??= new LiveSettings();
        Text = "Live Configuration";
        ClientSize = new Size(620, 505);
        MinimumSize = new Size(540, 465);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(12, 10, 12, 6),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190f));
        layout.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));

        var tips = new ToolTip();
        AddRow(layout, "Host", _host);
        _host.Text = settings.Host;
        tips.SetToolTip(_host,
            "Non-local hosts require OpenOCD to be started manually.");
        AddRow(layout, "Port", _port);
        _port.Minimum = 1;
        _port.Maximum = 65535;
        _port.Value = Math.Max(_port.Minimum,
            Math.Min(_port.Maximum, settings.Port));
        AddRow(layout, "RTT channel", _channel);
        _channel.Minimum = 0;
        _channel.Maximum = 15;
        _channel.Value = Math.Max(_channel.Minimum,
            Math.Min(_channel.Maximum, settings.Channel));
        var addressPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new Padding(0),
        };
        addressPanel.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        addressPanel.ColumnStyles.Add(
            new ColumnStyle(SizeType.Absolute, 86f));
        _address.Dock = DockStyle.Fill;
        _address.Text = settings.RttAddress;
        var fromElf = new Button
        {
            Text = "From ELF...",
            Dock = DockStyle.Fill,
        };
        fromElf.Click += (_, _) => ResolveRttFromElf();
        addressPanel.Controls.Add(_address, 0, 0);
        addressPanel.Controls.Add(fromElf, 1, 0);
        AddRow(layout, "RTT control block address", addressPanel);
        AddRow(layout, "RTT search size (hex)", _size);
        _size.Hexadecimal = true;
        _size.Minimum = 0x100;
        _size.Maximum = 0x100000;
        _size.Value = Math.Max(_size.Minimum,
            Math.Min(_size.Maximum, settings.RttSize));
        AddRow(layout, "Adapter speed (kHz)", _adapter);
        _adapter.Minimum = 100;
        _adapter.Maximum = 50000;
        _adapter.Value = Math.Max(_adapter.Minimum,
            Math.Min(_adapter.Maximum, settings.AdapterKhz));
        AddRow(layout, "RTT polling interval (ms)", _polling);
        _polling.Minimum = 1;
        _polling.Maximum = 1000;
        _polling.Value = Math.Max(_polling.Minimum,
            Math.Min(_polling.Maximum, settings.PollingIntervalMs));
        AddRow(layout, "Capture buffer (MB)", _bufferMb);
        _bufferMb.Minimum = 2;
        _bufferMb.Maximum = 16;
        _bufferMb.Value = Math.Max(_bufferMb.Minimum,
            Math.Min(_bufferMb.Maximum, settings.BufferMb));
        tips.SetToolTip(_bufferMb,
            "Larger buffers keep more live history but increase " +
            "per-refresh parse time.");
        AddRow(layout, "OpenOCD interface config", _interface);
        _interface.Text = settings.InterfaceConfig;
        AddRow(layout, "OpenOCD target config", _target);
        _target.Text = settings.TargetConfig;

        var elfPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new Padding(0),
        };
        elfPanel.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        elfPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78f));
        _firmwareElf.Dock = DockStyle.Fill;
        _firmwareElf.Text = settings.FirmwareElf;
        var browseElf = new Button
        {
            Text = "Browse...",
            Dock = DockStyle.Fill,
        };
        browseElf.Click += (_, _) => BrowseFirmwareElf();
        elfPanel.Controls.Add(_firmwareElf, 0, 0);
        elfPanel.Controls.Add(browseElf, 1, 0);
        AddRow(layout, "Firmware ELF (optional)", elfPanel);

        var capturePanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new Padding(0),
        };
        capturePanel.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        capturePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78f));
        _captureDirectory.Dock = DockStyle.Fill;
        _captureDirectory.Text = settings.CaptureDirectory ?? "";
        var browseCapture = new Button
        {
            Text = "Browse...",
            Dock = DockStyle.Fill,
        };
        browseCapture.Click += (_, _) => BrowseCaptureDirectory();
        capturePanel.Controls.Add(_captureDirectory, 0, 0);
        capturePanel.Controls.Add(browseCapture, 1, 0);
        AddRow(layout, "Live capture folder", capturePanel);

        var pathPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Margin = new Padding(0),
        };
        pathPanel.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 78f));
        _openocd.Dock = DockStyle.Fill;
        _openocd.Text = settings.OpenOcdPath;
        var browse = new Button
        {
            Text = "Browse...",
            Dock = DockStyle.Fill,
        };
        browse.Click += (_, _) => BrowseOpenOcd();
        pathPanel.Controls.Add(_openocd, 0, 0);
        pathPanel.Controls.Add(browse, 1, 0);
        AddRow(layout, "openocd.exe (optional)", pathPanel);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 6, 12, 0),
            BackColor = Color.White,
        };
        _ok.Text = "OK";
        _ok.Size = new Size(78, 26);
        _ok.Click += (_, _) => AcceptSettings();
        _cancel.Text = "Cancel";
        _cancel.Size = new Size(78, 26);
        _cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.Add(_ok);
        buttons.Controls.Add(_cancel);
        AcceptButton = _ok;
        CancelButton = _cancel;

        Controls.Add(layout);
        Controls.Add(buttons);
    }

    /// <summary>Validated settings, set when the dialog returns OK.</summary>
    public LiveSettings Settings { get; private set; }

    private static void AddRow(TableLayoutPanel layout, string label,
        Control control)
    {
        var text = new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 8, 4),
        };
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(0, 3, 0, 3);
        int row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 31f));
        layout.Controls.Add(text, 0, row);
        layout.Controls.Add(control, 1, row);
    }

    private void BrowseFirmwareElf()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select firmware ELF",
            Filter = "ELF files (*.elf)|*.elf|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _firmwareElf.Text = dialog.FileName;
            ResolveRttFromElf();
        }
    }

    private void BrowseCaptureDirectory()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description =
                "Folder for automatic live .psf archives and trace sidecars",
            ShowNewFolderButton = true,
        };
        string current = (_captureDirectory.Text ?? "").Trim();
        if (Directory.Exists(current)) dialog.SelectedPath = current;
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _captureDirectory.Text = dialog.SelectedPath;
    }

    private void ResolveRttFromElf()
    {
        string elf = _firmwareElf.Text.Trim();
        if (string.IsNullOrEmpty(elf))
        {
            MessageBox.Show(this, "Select a firmware ELF first.",
                "Live Configuration", MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }
        if (!ElfSymbolReader.TryFindSymbol(elf, "_SEGGER_RTT",
                out ulong value, out string error))
        {
            MessageBox.Show(this,
                "Could not find _SEGGER_RTT:\n" + error,
                "Live Configuration", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        _address.Text = "0x" + value.ToString("X");
    }

    private void BrowseOpenOcd()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select openocd.exe",
            Filter = "OpenOCD (openocd.exe)|openocd.exe|Executables (*.exe)|*.exe|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _openocd.Text = dialog.FileName;
        }
    }

    private void AcceptSettings()
    {
        var settings = new LiveSettings
        {
            Host = _host.Text.Trim(),
            Port = (int)_port.Value,
            Channel = (int)_channel.Value,
            RttAddress = _address.Text.Trim(),
            FirmwareElf = _firmwareElf.Text.Trim(),
            CaptureDirectory = _captureDirectory.Text.Trim(),
            RttSize = (int)_size.Value,
            AdapterKhz = (int)_adapter.Value,
            PollingIntervalMs = (int)_polling.Value,
            BufferMb = (int)_bufferMb.Value,
            InterfaceConfig = _interface.Text.Trim(),
            TargetConfig = _target.Text.Trim(),
            OpenOcdPath = _openocd.Text.Trim(),
        };
        if (!LiveSettings.Validate(settings, out string error))
        {
            MessageBox.Show(this, error, "Live Configuration",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        Settings = settings;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>Reads the numeric RTT size text for probe/help text.</summary>
    public string RttSizeText => "0x" +
        ((int)_size.Value).ToString("X", CultureInfo.InvariantCulture);
}
