using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Model;

namespace ZTraceStudio.Dock;

/// <summary>
/// Official Trace Details tool window: details and statistics about the
/// current trace. The internal build lists the metadata the projector keeps
/// (source/platform/PSF, counts, time range, warnings, bookmarks); the
/// official exact row set is not published, so this is a documented
/// internal approximation.
/// </summary>
public sealed class TraceDetailsDocument : DockContent
{
    private readonly DataGridView _grid = new();
    private DemoTrace _trace;
    private IList<TraceBookmark> _bookmarks;

    public TraceDetailsDocument()
    {
        Text = "Trace Details";
        TabText = Text;
        HideOnClose = true;
        CloseButton = true;
        CloseButtonVisible = true;
        BackColor = Color.White;
        Padding = new Padding(2);

        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false;
        _grid.AutoSizeColumnsMode =
            DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.MultiSelect = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Property",
            HeaderText = "Property",
            FillWeight = 34,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Value",
            HeaderText = "Value",
            FillWeight = 66,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        _grid.RowsDefaultCellStyle.WrapMode =
            DataGridViewTriState.False;
        Controls.Add(_grid);
    }

    protected override string GetPersistString() => "TraceDetails";

    public void SetTrace(DemoTrace trace,
        IList<TraceBookmark> bookmarks)
    {
        _trace = trace;
        _bookmarks = bookmarks;
        Rebuild();
    }

    public void RefreshTimeFormat() => Rebuild();

    private void Rebuild()
    {
        _grid.Rows.Clear();
        if (_trace == null)
        {
            AddRow("Trace", "(none)");
            return;
        }

        AddRow("Source", string.IsNullOrEmpty(_trace.SourcePath)
            ? _trace.Name : _trace.SourcePath);
        AddRow("Name", _trace.Name);
        AddRow("Platform", _trace.PlatformVersion);
        AddRow("PSF format version", "0x" +
            _trace.PsfVersion.ToString("X2"));
        AddRow("Word width", _trace.WordWidth + " bytes");
        AddRow("Cores", _trace.CoreCount.ToString());
        AddRow("Trace start", TraceFormat.Clock(_trace.Start));
        AddRow("Trace end", TraceFormat.Clock(_trace.End));
        AddRow("Duration", TraceFormat.Duration(
            _trace.End - _trace.Start));
        AddRow("Records", _trace.RecordCount.ToString("N0"));
        AddRow("Event labels", _trace.Events.Count.ToString("N0"));
        AddRow("Event log entries", _trace.Log.Count.ToString("N0"));
        AddRow("Actors", _trace.Actors.Count.ToString("N0"));
        AddRow("Kernel objects", _trace.Objects.Count.ToString("N0"));
        AddRow("Actor instances", _trace.Actors
            .Sum(actor => actor.Instances.Count).ToString("N0"));
        AddRow("Context switches",
            _trace.ContextSwitches.Count.ToString("N0"));
        AddRow("Recorder warnings",
            _trace.Warnings.Count.ToString("N0"));
        AddRow("Bookmarks",
            (_bookmarks?.Count ?? 0).ToString("N0"));
        AddRow("Timestamp frequency",
            _trace.TimestampFrequency.ToString("N0") + " Hz");
        AddRow("Timestamp tick",
            TraceFormat.MeasureDuration(_trace.TickSeconds));
        AddRow("Heaps", _trace.Heaps.Count.ToString("N0"));
    }

    private void AddRow(string property, string value)
    {
        _grid.Rows.Add(property, value ?? "");
    }
}
