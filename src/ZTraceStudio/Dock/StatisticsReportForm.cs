using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Modeless Report Viewer for <see cref="StatisticsReport"/>. The official
/// viewer is a report document; this window keeps the generated HTML and
/// offers Save/Refresh/Close (documented internal approximation).
/// </summary>
public sealed class StatisticsReportForm : Form
{
    private readonly WebBrowser _browser = new();
    private DemoTrace _trace;
    private List<TraceBookmark> _bookmarks = new List<TraceBookmark>();

    public string CurrentHtml { get; private set; } = "";

    public StatisticsReportForm(DemoTrace trace,
        IEnumerable<TraceBookmark> bookmarks)
    {
        Text = "Statistics Report";
        ClientSize = new Size(1100, 760);
        MinimumSize = new Size(720, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Font = new Font("Segoe UI", 9f);

        var tools = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
            Padding = new Padding(6, 3, 6, 3),
        };
        var save = new ToolStripButton("Save...");
        save.Click += (_, _) => SaveReport();
        var refresh = new ToolStripButton("Refresh");
        refresh.Click += (_, _) => RefreshReport();
        var print = new ToolStripButton("Print...");
        print.Click += (_, _) => PrintReport();
        var close = new ToolStripButton("Close");
        close.Click += (_, _) => Close();
        tools.Items.Add(save);
        tools.Items.Add(refresh);
        tools.Items.Add(print);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(close);

        _browser.Dock = DockStyle.Fill;
        _browser.ScriptErrorsSuppressed = true;
        _browser.AllowNavigation = false;
        _browser.IsWebBrowserContextMenuEnabled = false;

        Controls.Add(_browser);
        Controls.Add(tools);
        SetTrace(trace, bookmarks);
    }

    public void SetTrace(DemoTrace trace,
        IEnumerable<TraceBookmark> bookmarks)
    {
        _trace = trace;
        _bookmarks = bookmarks == null
            ? new List<TraceBookmark>()
            : bookmarks.Where(b => b != null).ToList();
        RefreshReport();
    }

    private void RefreshReport()
    {
        CurrentHtml = StatisticsReport.BuildHtml(_trace, _bookmarks);
        _browser.DocumentText = CurrentHtml;
        Text = "Statistics Report" +
               (string.IsNullOrEmpty(_trace?.Name)
                   ? ""
                   : " - " + _trace.Name);
    }

    /// <summary>Official Report Viewer print action (HTML print dialog).</summary>
    private void PrintReport()
    {
        if (string.IsNullOrEmpty(CurrentHtml)) return;
        try
        {
            _browser.ShowPrintDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Unable to print the report: " +
                ex.Message, "Statistics Report", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void SaveReport()
    {
        if (string.IsNullOrEmpty(CurrentHtml)) return;
        using var dialog = new SaveFileDialog
        {
            Title = "Save Statistics Report",
            Filter = "HTML report (*.html)|*.html|All files (*.*)|*.*",
            DefaultExt = "html",
            AddExtension = true,
            FileName = "trace-report.html",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(dialog.FileName, CurrentHtml,
            new UTF8Encoding(false));
    }
}
