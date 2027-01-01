using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using ZTraceStudio.Psf;

namespace ZTraceStudio.Controls;

/// <summary>
/// Minimal post-disconnect Trace Preview. The archive on disk is the source
/// of truth; selecting a row loads only that time window (TraceArchive),
/// instead of keeping the whole history in the live in-memory model.
/// </summary>
public sealed class TracePreviewForm : Form
{
    private readonly ListBox _sections = new();
    private readonly Button _load = new();

    public TraceSection SelectedSection =>
        _sections.SelectedItem as TraceSection;

    public TracePreviewForm(string archivePath, TraceArchiveInfo info,
        double preferredSeconds)
    {
        if (info == null) throw new ArgumentNullException(nameof(info));
        Text = "Trace Preview - select a section";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 440);
        MinimumSize = new Size(520, 360);
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Font;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(14, 12, 14, 8),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var explanation = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(600, 0),
            Text = "The live capture has been saved to disk:\r\n" + archivePath +
                   "\r\n\r\nChoose a section to load. Labels, Event Log and views "
                   + "are rebuilt only for the selected window; the complete PSF "
                   + "remains on disk in the same folder.",
        };
        layout.Controls.Add(explanation, 0, 0);

        var summary = new Label
        {
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 8, 0, 8),
            Text = string.Format(CultureInfo.InvariantCulture,
                "Duration {0}   |   {1:N0} records   |   sections ≤ {2:0.#} s / {3:N0} records",
                TraceArchive.FormatTime(info.EndSeconds - info.StartSeconds),
                info.RecordCount, TraceArchive.DefaultSectionSeconds,
                TraceArchive.DefaultSectionRecords),
        };
        summary.Text += "   |   bar = busy";
        layout.Controls.Add(summary, 0, 1);

        _sections.Dock = DockStyle.Fill;
        _sections.IntegralHeight = false;
        _sections.Font = new Font("Consolas", 10f);
        _sections.DrawMode = DrawMode.OwnerDrawFixed;
        _sections.ItemHeight = 28;
        _sections.DrawItem += DrawSectionItem;
        _sections.DoubleClick += (_, _) => AcceptSelected();
        layout.Controls.Add(_sections, 0, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 40,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(0, 8, 0, 0),
        };
        _load.Text = "Load section";
        _load.AutoSize = true;
        _load.Click += (_, _) => AcceptSelected();
        var cancel = new Button
        {
            Text = "Stay on live tail",
            AutoSize = true,
            DialogResult = DialogResult.Cancel,
        };
        buttons.Controls.Add(_load);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 0, 3);

        Controls.Add(layout);
        AcceptButton = _load;
        CancelButton = cancel;

        var allSections = info.CreateSections(TraceArchive.DefaultSectionSeconds);
        int selected = allSections.Count - 1;
        if (!double.IsNaN(preferredSeconds) && !double.IsInfinity(preferredSeconds))
        {
            for (int i = 0; i < allSections.Count; i++)
            {
                if (preferredSeconds < allSections[i].StartSeconds) break;
                if (preferredSeconds <= allSections[i].EndSeconds)
                {
                    selected = i;
                    break;
                }
            }
        }
        foreach (TraceSection section in allSections) _sections.Items.Add(section);
        if (_sections.Items.Count > 0) _sections.SelectedIndex = selected;
        UpdateLoadEnabled();
        _sections.SelectedIndexChanged += (_, _) => UpdateLoadEnabled();
    }

    private void UpdateLoadEnabled()
    {
        _load.Enabled = _sections.SelectedItem != null;
    }

    private void DrawSectionItem(object sender, DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index < 0 || e.Index >= _sections.Items.Count) return;
        TraceSection section = (TraceSection)_sections.Items[e.Index];
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color foreground = selected
            ? SystemColors.HighlightText
            : SystemColors.ControlText;
        Color muted = selected
            ? SystemColors.HighlightText
            : SystemColors.GrayText;

        int barWidth = 110;
        int barLeft = e.Bounds.Right - barWidth - 26;
        var textBounds = new Rectangle(e.Bounds.X + 3, e.Bounds.Y,
            Math.Max(60, barLeft - e.Bounds.X - 8), e.Bounds.Height);
        string text = section.RangeText + "   " +
            section.RecordCount.ToString("N0", CultureInfo.InvariantCulture) +
            " records   " + section.WarningCount.ToString(
                "N0", CultureInfo.InvariantCulture) + " warnings";
        TextRenderer.DrawText(e.Graphics, text, e.Font, textBounds, foreground,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);

        // CPU busy mini bar: non-idle fraction of this section.
        int barTop = e.Bounds.Y + (e.Bounds.Height - 9) / 2;
        var bar = new Rectangle(barLeft, barTop, barWidth, 9);
        using (var background = new SolidBrush(selected
                   ? Color.FromArgb(0x66, 0x77, 0x88)
                   : Color.FromArgb(0xE2, 0xE6, 0xEB)))
        using (var fill = new SolidBrush(selected
                   ? Color.FromArgb(0xBD, 0xD7, 0xFF)
                   : Color.FromArgb(0x36, 0x9E, 0x4D)))
        {
            e.Graphics.FillRectangle(background, bar);
            int filled = (int)Math.Round(barWidth * section.BusyPercent / 100.0);
            if (filled > 0)
                e.Graphics.FillRectangle(fill, barLeft, barTop, filled, bar.Height);
        }
        var percentBounds = new Rectangle(e.Bounds.Right - 36, e.Bounds.Y,
            38, e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics,
            section.BusyPercent.ToString("0", CultureInfo.InvariantCulture) + "%",
            e.Font, percentBounds, muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        e.DrawFocusRectangle();
    }

    private void AcceptSelected()
    {
        if (SelectedSection == null) return;
        DialogResult = DialogResult.OK;
        Close();
    }
}
