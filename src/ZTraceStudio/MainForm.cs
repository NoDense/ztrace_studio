using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using WeifenLuo.WinFormsUI.Docking;
using ZTraceStudio.Controls;
using ZTraceStudio.Demo;
using ZTraceStudio.Dock;
using ZTraceStudio.Live;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;
using ZTraceStudio.Theme;

namespace ZTraceStudio;

public sealed class MainForm : Form
{
    private DockPanel _dock = new();
    private readonly TraceViewDocument _traceDoc = new();
    private readonly CpuLoadDocument _cpuDoc = new();
    private readonly StackUsageDocument _stackDoc = new();
    private readonly ActorInstanceGraphDocument _graphsDoc = new();
    private readonly BlockingTimeGraphDocument _blockingDoc = new();
    private readonly ServiceCallIntensityDocument _serviceCallDoc = new();
    private readonly ServiceCallIntensityDocument _serviceBlockDoc = new(
        "Service Call Block Time", "ServiceCallBlockTime",
        ServiceCallMetric.BlockTime);
    private readonly IntensityGraphDocument _eventIntensityDoc = new(
        "Event Intensity", "EventIntensity", IntensityGraphMode.Events);
    private readonly IntensityGraphDocument _contextSwitchDoc = new(
        "Context Switch Intensity", "ContextSwitchIntensity",
        IntensityGraphMode.ContextSwitches);
    private readonly CommunicationFlowDocument _communicationDoc = new();
    private readonly ObjectUtilizationDocument _objectUtilizationDoc = new();
    private readonly HeapUtilizationDocument _heapDoc = new();
    private readonly PriorityChangesDocument _priorityDoc = new();
    private readonly UserEventSignalDocument _signalDoc = new();
    // Signal setup is application-wide (one signals.xml); sharing the
    // store keeps File > New Window from overwriting the other window's
    // edits with a stale in-memory copy.
    private static readonly UserEventSignalStore SharedSignalStore =
        new UserEventSignalStore();
    private readonly UserEventSignalStore _signalStore =
        SharedSignalStore;
    private readonly TraceWarningsDocument _warningsDoc = new();
    private readonly TraceDetailsDocument _traceDetailsDoc = new();
    private readonly ViewPortOverviewDocument _viewPortDoc = new();
    private readonly UserEventLogDocument _userEventLog = new();
    private readonly ObjectListDocument _objectListDoc = new();
    private readonly ObjectHistoryDocument _objectHistoryDoc = new();
    private readonly PerformedEventsDocument _performedEvents = new();
    private readonly EventLogPanel _eventLog = new();
    private readonly SelectionDetailsPanel _selection = new();
    private readonly ActorInformationPanel _actorInfo = new();
    private readonly FilterPanel _filter = new();
    private readonly DockedLegendPanel _dockedLegend = new();
    private FinderForm _finder;
    private QuickFinderForm _quickFinder;
    private TraceOverviewForm _overviewForm;
    private StatisticsReportForm _statisticsReport;
    private HelpViewerForm _helpViewer;
    private readonly List<TraceBookmark> _bookmarks = new();
    private string _bookmarkKey;
    private BookmarkOrganizerForm _bookmarkOrganizer;
    private readonly ToolStripStatusLabel _status = new();
    private readonly ToolStripComboBox _windowCombo = new();
    private readonly ToolStripComboBox _orientationCombo = new();
    private readonly ToolStripComboBox _modeCombo = new();
    private readonly ToolStripButton _followButton = new();
    private readonly ToolStripButton _dynamicLegendButton = new();
    private ToolStripMenuItem _dynamicLegendItem;
    private ToolStripDropDownButton _actorsButton;
    private ToolStripButton _connectButton;
    private ToolStripButton _disconnectButton;
    private ToolStripButton _recordButton;
    private RttLiveSession _live;
    private Process _openOcd;
    private byte[] _rawTraceBytes;
    private bool _traceIsLive;
    private bool _liveViewInitialized;
    private bool _connecting;
    private bool _cancelConnect;
    private ToolStripMenuItem _connectMenuItem;
    private LiveTraceUpdate _pendingLiveUpdate;
    private bool _liveUpdateQueued;
    private int _liveUpdateEpoch;
    private LiveSettings _liveSettings = LiveSettingsStore.Load();
    private LiveSettings _activeLiveSettings;
    private TraceArchiveLiveIndexer _liveIndexer;
    private string _liveIndexerPath;
    private string _archiveSectionsPath;
    private List<TraceSection> _archiveSections;
    private int _archiveSectionIndex = -1;
    private bool _archiveSectionLoading;
    private bool _archiveFullLoading;
    private readonly System.Windows.Forms.Timer _openOcdWatchdog = new()
    {
        Interval = 5000,
    };
    private bool _restartingOpenOcd;
    private ToolStripMenuItem _verticalItem;
    private ToolStripMenuItem _horizontalItem;
    private ToolStripMenuItem _ganttItem;
    private ToolStripMenuItem _flatItem;
    private ToolStripMenuItem _hideAlwaysItem;
    private ToolStripMenuItem _hideNeverItem;
    private ToolStripMenuItem _hideAutoItem;
    private ToolStripMenuItem[] _displaySizeItems;
    private ToolStripMenuItem _ganttDisplayItem;
    private ToolStripMenuItem _compactDisplayItem;
    private ToolStripMenuItem _mergedDisplayItem;
    private ToolStripMenuItem[] _colorSchemeItems;
    private ToolStripMenuItem _hotspotsItem;
    private ToolStripMenuItem _smallMarkersItem;
    private ToolStripMenuItem[] _timeFormatItems;
    private ToolStripMenuItem[] _timeOffsetItems;
    private MeasureToolForm _measureTool;
    private readonly ZTraceLayoutSettings _layoutSettings = LayoutStore.LoadSettings();
    private ToolStripMenuItem _rememberLayoutItem;
    private ToolStripMenuItem _lockLayoutItem;
    private ToolStripMenuItem _layoutsMenu;
    private ToolStripMenuItem _recentMenu;
    private ManageLayoutsForm _manageLayoutsForm;
    private readonly List<ViewPreset> _viewPresets = ViewPresetStore.Load();
    private ToolStripMenuItem _viewPresetsMenu;
    private ViewPresetManagerForm _viewPresetManager;
    private readonly HashSet<Control> _dropTargets = new();
    private DemoTrace _trace;
    private bool _syncing;

    public MainForm()
    {
        Text = "ZTrace Studio";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1540, 920);
        MinimumSize = new Size(1120, 680);
        Font = new Font("Segoe UI", 9f);
        BackColor = Color.FromArgb(0xEE, 0xF2, 0xF6);

        _trace = DemoTraceFactory.Create();

        // One filter state shared by the Filter panel, the canvas and the
        // Event Log; the Filter panel owns the instance.
        _traceDoc.Viewer.Filter = _filter.Filter;
        _eventLog.Filter = _filter.Filter;
        _objectListDoc.Filter = _filter.Filter;
        _objectHistoryDoc.Filter = _filter.Filter;
        _objectUtilizationDoc.Filter = _filter.Filter;
        _communicationDoc.Panel.Filter = _filter.Filter;
        _signalDoc.Panel.Filter = _filter.Filter;
        _traceDoc.Viewer.Bookmarks = _bookmarks;
        _signalDoc.SetStore(_signalStore);
        _viewPortDoc.Provider = BuildViewPorts;

        // Restore the per-user display options before the menus/toolbars are
        // built so their initial check marks match the viewer state.
        ApplyStoredPreferences();

        MainMenuStrip = BuildMenu();
        // WinForms lays docked controls out from the last-added child to
        // the first. The Fill dock must therefore be added first (it is
        // laid out last) or the toolbars/status bar overlap the top of the
        // DockPanel and cover every pane caption / document tab strip there.
        Controls.Add(_dock);
        Controls.Add(BuildToolBar());
        Controls.Add(BuildStatusBar());
        Controls.Add(MainMenuStrip);
        SetOrientation(_layoutSettings.VerticalView);
        SetMode(_layoutSettings.ViewMode);
        AllowDrop = true;
        DragEnter += MainForm_DragEnter;
        DragDrop += MainForm_DragDrop;

        BuildDock();
        _dock.AllowEndUserDocking = !_layoutSettings.LockLayout;
        WireEvents();
        LoadTrace();

        Shown += (_, _) =>
        {
            RestoreWindowBounds();
            SyncWindowCombo();
            ApplyRememberedLayout();
        };
        _openOcdWatchdog.Tick += async (_, _) =>
        {
            try
            {
                await CheckOpenOcdAsync();
            }
            catch
            {
                // The form can be disposed while the restart task is in
                // flight; async void must not let that reach the UI thread.
            }
        };
        FormClosing += (_, _) => SaveLayoutState();
        FormClosed += (_, _) => DisconnectLive(reviewArchive: false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _openOcdWatchdog.Stop();
            _openOcdWatchdog.Dispose();
            // Release process-wide/shared references so a closed window
            // does not retain its trace or receive signal-store events.
            _signalDoc.Panel.SetStore(null);
            _viewPortDoc.Provider = null;
        }
        base.Dispose(disposing);
    }

    private MenuStrip BuildMenu()
    {
        var menu = new MenuStrip
        {
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
            Padding = new Padding(4, 2, 0, 2),
        };

        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add(new ToolStripMenuItem("New &Window", null,
            (_, _) => NewWindow(), Keys.Control | Keys.N));
        file.DropDownItems.Add(new ToolStripMenuItem("Open Trace...", null,
            (_, _) => OpenTraceDialog(), Keys.Control | Keys.O));
        _recentMenu = new ToolStripMenuItem("Recent Traces");
        _recentMenu.DropDownOpening += (_, _) => RebuildRecentMenu();
        file.DropDownItems.Add(_recentMenu);
        file.DropDownItems.Add(new ToolStripMenuItem(
            "Session &Description...", null,
            (_, _) => ShowSessionDescription()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Save Trace As...", null,
            (_, _) => SaveTraceAs()));
        file.DropDownItems.Add(new ToolStripMenuItem(
            "Export Event Log...", null, (_, _) => ExportEventLog()));
        file.DropDownItems.Add(new ToolStripMenuItem(
            "Export Trace View Image...", null,
            (_, _) => ExportTraceViewImage()));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(new ToolStripMenuItem("Exit", null,
            (_, _) => Close()));

        var view = new ToolStripMenuItem("&View");
        _verticalItem = new ToolStripMenuItem("Vertical View", null,
            (_, _) => SetOrientation(true));
        _horizontalItem = new ToolStripMenuItem("Horizontal View", null,
            (_, _) => SetOrientation(false));
        _ganttItem = new ToolStripMenuItem("Gantt", null,
            (_, _) => SetMode(TraceViewMode.Gantt));
        _flatItem = new ToolStripMenuItem("Flat", null,
            (_, _) => SetMode(TraceViewMode.Flat));
        view.DropDownItems.Add(_verticalItem);
        view.DropDownItems.Add(_horizontalItem);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(_ganttItem);
        view.DropDownItems.Add(_flatItem);
        view.DropDownItems.Add(new ToolStripSeparator());

        // Official View > Display Size / Display Mode.
        var displaySize = new ToolStripMenuItem("Display Size");
        string[] sizeNames = { "Minimum", "Small", "Medium", "Large" };
        _displaySizeItems = new ToolStripMenuItem[sizeNames.Length];
        for (int i = 0; i < sizeNames.Length; i++)
        {
            var size = (TraceDisplaySize)i;
            var item = new ToolStripMenuItem(sizeNames[i], null,
                (_, _) => SetDisplaySize(size));
            _displaySizeItems[i] = item;
            displaySize.DropDownItems.Add(item);
        }
        view.DropDownItems.Add(displaySize);

        var displayMode = new ToolStripMenuItem("Display Mode");
        _ganttDisplayItem = new ToolStripMenuItem("Gantt", null,
            (_, _) => SetFieldDisplayMode(TraceFieldDisplayMode.Gantt));
        _compactDisplayItem = new ToolStripMenuItem("Compact", null,
            (_, _) => SetFieldDisplayMode(TraceFieldDisplayMode.Compact));
        _compactDisplayItem.ToolTipText =
            "Draw with as few sections as possible";
        _mergedDisplayItem = new ToolStripMenuItem("Merged")
        {
            Enabled = false,
            ToolTipText = "Merged is not supported for single-actor fields",
        };
        displayMode.DropDownItems.Add(_ganttDisplayItem);
        displayMode.DropDownItems.Add(_compactDisplayItem);
        displayMode.DropDownItems.Add(_mergedDisplayItem);
        view.DropDownItems.Add(displayMode);

        var colorScheme = new ToolStripMenuItem("Set Color Scheme");
        string[] colorNames = { "Spectrum", "Classic", "Custom" };
        _colorSchemeItems = new ToolStripMenuItem[colorNames.Length];
        for (int i = 0; i < colorNames.Length; i++)
        {
            var style = (TraceColorStyle)i;
            var item = new ToolStripMenuItem(colorNames[i], null,
                (_, _) => SetColorStyle(style));
            item.ToolTipText = style switch
            {
                TraceColorStyle.Classic => "Red / blue / green",
                TraceColorStyle.Custom =>
                    "Use per-actor colors from Docked Legend",
                _ => "Red / yellow / green / blue (default)",
            };
            _colorSchemeItems[i] = item;
            colorScheme.DropDownItems.Add(item);
        }
        view.DropDownItems.Add(colorScheme);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(new ToolStripMenuItem(
            "Add Field...", null, (_, _) => ShowFieldSetup(true)));
        view.DropDownItems.Add(new ToolStripMenuItem(
            "Setup Fields...", null, (_, _) => ShowFieldSetup(false)));

        // Official View > Time Format / Time Offset. Event Index maps a
        // timestamp to the last PSF record index at or before it; Wall Clock
        // needs a wall-clock anchor the PSF header does not expose.
        var timeFormat = new ToolStripMenuItem("Time Format");
        _timeFormatItems = new ToolStripMenuItem[4];
        string[] formatNames =
        {
            "Trace Time", "Native Ticks", "Event Index", "Wall Clock Time",
        };
        for (int i = 0; i < formatNames.Length; i++)
        {
            var mode = (TimeFormatMode)i;
            var item = new ToolStripMenuItem(formatNames[i], null,
                (_, _) => SetTimeFormat(mode));
            if (mode == TimeFormatMode.WallTime)
            {
                item.Enabled = false;
                item.ToolTipText = "Not available for this trace data";
            }
            _timeFormatItems[i] = item;
            timeFormat.DropDownItems.Add(item);
        }
        view.DropDownItems.Add(timeFormat);

        var timeOffset = new ToolStripMenuItem("Time Offset");
        _timeOffsetItems = new ToolStripMenuItem[3];
        string[] offsetNames =
        {
            "Relative Earliest Event", "Relative Last Event", "Absolute",
        };
        for (int i = 0; i < offsetNames.Length; i++)
        {
            var mode = (TimestampOffsetMode)i;
            var item = new ToolStripMenuItem(offsetNames[i], null,
                (_, _) => SetTimeOffset(mode));
            _timeOffsetItems[i] = item;
            timeOffset.DropDownItems.Add(item);
        }
        view.DropDownItems.Add(timeOffset);

        _hotspotsItem = new ToolStripMenuItem("Event Hotspots")
        {
            Checked = true,
            CheckOnClick = true,
            ShortcutKeys = Keys.Control | Keys.D,
        };
        _hotspotsItem.Click += (_, _) =>
        {
            _traceDoc.Viewer.ShowEventHotspots = _hotspotsItem.Checked;
            SyncDisplayMenus();
        };
        view.DropDownItems.Add(_hotspotsItem);

        _smallMarkersItem = new ToolStripMenuItem("Small Fragment Markers")
        {
            CheckOnClick = true,
            ShortcutKeys = Keys.Control | Keys.L,
        };
        _smallMarkersItem.Click += (_, _) =>
        {
            _traceDoc.Viewer.ShowSmallFragmentMarkers =
                _smallMarkersItem.Checked;
            SyncDisplayMenus();
        };
        view.DropDownItems.Add(_smallMarkersItem);
        var instanceLines = new ToolStripMenuItem("Instance Lines")
        {
            Checked = _traceDoc.Viewer.ShowInstanceLines,
            CheckOnClick = true,
        };
        instanceLines.Click += (_, _) =>
        {
            _traceDoc.Viewer.ShowInstanceLines = instanceLines.Checked;
            SaveUserSettings();
        };
        view.DropDownItems.Add(instanceLines);
        view.DropDownItems.Add(new ToolStripSeparator());
        // Official View > Measure opens the modeless "Set Selected Interval".
        view.DropDownItems.Add(new ToolStripMenuItem("Measure", null,
            (_, _) => ShowMeasureTool()));
        // Esc itself is handled by TraceViewerBox.ProcessCmdKey (the
        // ToolStripMenuItem shortcut API rejects a bare Escape).
        view.DropDownItems.Add(new ToolStripMenuItem(
            "Clear Selection", null,
            (_, _) => _traceDoc.Viewer.ClearSelection()));
        view.DropDownItems.Add(new ToolStripSeparator());
        _dynamicLegendButton.Checked = _traceDoc.Viewer.ShowDynamicLegend;
        _dynamicLegendItem = new ToolStripMenuItem("Show Dynamic Legend")
        {
            Checked = _traceDoc.Viewer.ShowDynamicLegend,
            CheckOnClick = true,
        };
        _dynamicLegendItem.Click += (_, _) =>
            SetDynamicLegend(_dynamicLegendItem.Checked);
        view.DropDownItems.Add(_dynamicLegendItem);
        view.DropDownItems.Add(new ToolStripMenuItem(
            "Select Legend Mode...", null,
            (_, _) => ShowLegendLayoutDialog()));
        var navigationBar = new ToolStripMenuItem("Navigation Bar")
        {
            Checked = _traceDoc.NavigationBar.Visible,
            CheckOnClick = true,
        };
        navigationBar.Click += (_, _) =>
            SetNavigationBarVisible(navigationBar.Checked);
        view.DropDownItems.Add(navigationBar);
        // Official View menu group "Empty Columns" (jb), order
        // Always / Never / Auto. Default Never (jf.r).
        var emptyColumns = new ToolStripMenuItem("Empty Columns");
        _hideAlwaysItem = new ToolStripMenuItem(
            "Always Hide Inactive Actors", null,
            (_, _) => SetHideInactiveMode(HideInactiveMode.Always));
        _hideNeverItem = new ToolStripMenuItem(
            "Never Hide Inactive Actors", null,
            (_, _) => SetHideInactiveMode(HideInactiveMode.Never));
        _hideAutoItem = new ToolStripMenuItem(
            "Auto Hide Inactive Actors", null,
            (_, _) => SetHideInactiveMode(HideInactiveMode.Auto));
        emptyColumns.DropDownItems.Add(_hideAlwaysItem);
        emptyColumns.DropDownItems.Add(_hideNeverItem);
        emptyColumns.DropDownItems.Add(_hideAutoItem);
        view.DropDownItems.Add(emptyColumns);
        view.DropDownItems.Add(new ToolStripSeparator());
        var syncOnClick = new ToolStripMenuItem("Sync on Click")
        {
            Checked = _eventLog.SyncOnClick,
            CheckOnClick = true,
            ToolTipText = "Clicking an Event Log item selects and highlights " +
                          "it in the Trace View",
        };
        syncOnClick.Click += (_, _) =>
            _eventLog.SyncOnClick = syncOnClick.Checked;
        view.DropDownItems.Add(syncOnClick);
        view.DropDownItems.Add(new ToolStripMenuItem("Set View Area to Current",
            null, (_, _) => SetViewAreaToLogTop()));
        view.DropDownItems.Add(new ToolStripMenuItem("Get View Area from Current",
            null, (_, _) => GetViewAreaFromTrace()));

        // Official Event Log View menu (location simplified to top-level View).
        var eventLogView = new ToolStripMenuItem("Event Log");
        var showTimestamps = new ToolStripMenuItem("Show Timestamps")
        {
            Checked = _eventLog.ShowTimestamps,
            CheckOnClick = true,
        };
        showTimestamps.Click += (_, _) =>
            _eventLog.ShowTimestamps = showTimestamps.Checked;
        var showActorColumn = new ToolStripMenuItem("Show Actor")
        {
            Checked = _eventLog.ShowActor,
            CheckOnClick = true,
        };
        showActorColumn.Click += (_, _) =>
            _eventLog.ShowActor = showActorColumn.Checked;
        var showCpu = new ToolStripMenuItem("Show CPU")
        {
            Checked = _eventLog.ShowCpu,
            CheckOnClick = true,
        };
        showCpu.Click += (_, _) =>
            _eventLog.ShowCpu = showCpu.Checked;
        var showStartEnd = new ToolStripMenuItem("Show Start and End")
        {
            Checked = _eventLog.ShowStartEnd,
            CheckOnClick = true,
            ToolTipText = "Toggle if the Trace Start and Trace End entries " +
                          "are shown",
        };
        showStartEnd.Click += (_, _) =>
            _eventLog.ShowStartEnd = showStartEnd.Checked;
        var showEventTypeMarker =
            new ToolStripMenuItem("Show Event Type Marker")
            {
                Checked = _eventLog.ShowEventTypeMarker,
                CheckOnClick = true,
                ToolTipText = "Show a marker with the event type color in " +
                              "the Event Text column",
            };
        showEventTypeMarker.Click += (_, _) =>
            _eventLog.ShowEventTypeMarker = showEventTypeMarker.Checked;
        var showActorMarker = new ToolStripMenuItem("Show Actor Marker")
        {
            Checked = _eventLog.ShowActorMarker,
            CheckOnClick = true,
            ToolTipText = "Show the actor color marker in the Event Text " +
                          "column when the Actor column is hidden",
        };
        showActorMarker.Click += (_, _) =>
            _eventLog.ShowActorMarker = showActorMarker.Checked;
        eventLogView.DropDownItems.Add(showTimestamps);
        eventLogView.DropDownItems.Add(showActorColumn);
        eventLogView.DropDownItems.Add(showCpu);
        eventLogView.DropDownItems.Add(new ToolStripSeparator());
        eventLogView.DropDownItems.Add(showStartEnd);
        eventLogView.DropDownItems.Add(showEventTypeMarker);
        eventLogView.DropDownItems.Add(showActorMarker);
        view.DropDownItems.Add(new ToolStripSeparator());
        view.DropDownItems.Add(eventLogView);
        view.DropDownItems.Add(new ToolStripSeparator());
        _viewPresetsMenu = new ToolStripMenuItem("View Presets");
        _viewPresetsMenu.DropDownOpening += (_, _) =>
            RebuildViewPresetsMenu();
        view.DropDownItems.Add(_viewPresetsMenu);

        // Official View > Tool Windows (first group).
        var toolWindows = new ToolStripMenuItem("Tool Windows");
        var showSelection = new ToolStripMenuItem("Show Selection Details",
            null, (_, _) => ShowPanel(_selection));
        var showFilter = new ToolStripMenuItem("Show Filter", null,
            (_, _) => ShowPanel(_filter));
        var showActor = new ToolStripMenuItem("Show Actor Overview", null,
            (_, _) => ShowPanel(_actorInfo));
        var showFinder = new ToolStripMenuItem("Show Finder", null,
            (_, _) => ShowFinder());
        toolWindows.DropDownItems.Add(showSelection);
        toolWindows.DropDownItems.Add(showFilter);
        toolWindows.DropDownItems.Add(showActor);
        toolWindows.DropDownItems.Add(showFinder);
        toolWindows.DropDownOpening += (_, _) =>
        {
            showSelection.Checked = _selection.Visible;
            showFilter.Checked = _filter.Visible;
            showActor.Checked = _actorInfo.Visible;
            showFinder.Checked = _finder?.Visible == true;
        };
        view.DropDownItems.Insert(0, toolWindows);

        // Official Finder commands: Ctrl+F opens the Quick Finder over the
        // trace view, F3 / Shift+F3 cycle results and Ctrl+G goes to a
        // timestamp. Views > Finder / Show Finder keep the full Finder.
        // Official Events menu location for the Event Log filter/export;
        // File > Export Event Log is kept as a compatibility duplicate.
        var events = new ToolStripMenuItem("&Events");
        events.DropDownItems.Add(new ToolStripMenuItem(
            "&Advanced Filter...", null,
            (_, _) => _eventLog.OpenAdvancedFilter()));
        events.DropDownItems.Add(new ToolStripMenuItem(
            "&Export Event Log...", null,
            (_, _) => ExportEventLog()));

        var find = new ToolStripMenuItem("F&ind");
        find.DropDownItems.Add(new ToolStripMenuItem("Find...", null,
            (_, _) => ShowQuickFinder(), Keys.Control | Keys.F));
        find.DropDownItems.Add(new ToolStripMenuItem("Find Next", null,
            (_, _) => FindNext(), Keys.F3));
        find.DropDownItems.Add(new ToolStripMenuItem("Find Previous", null,
            (_, _) => FindPrevious(), Keys.Shift | Keys.F3));
        find.DropDownItems.Add(new ToolStripSeparator());
        find.DropDownItems.Add(new ToolStripMenuItem(
            "Go to Timestamp...", null, (_, _) => ShowGotoTimestamp(),
            Keys.Control | Keys.G));

        var bookmarks = new ToolStripMenuItem("&Bookmarks");
        bookmarks.DropDownItems.Add(new ToolStripMenuItem(
            "Add Bookmark", null, (_, _) => AddBookmark(),
            Keys.Control | Keys.B));
        bookmarks.DropDownItems.Add(new ToolStripMenuItem(
            "Bookmark Organizer...", null,
            (_, _) => ShowBookmarkOrganizer()));
        bookmarks.DropDownItems.Add(new ToolStripSeparator());
        bookmarks.DropDownItems.Add(new ToolStripMenuItem(
            "Export Bookmarks...", null, (_, _) => ExportBookmarks()));
        bookmarks.DropDownItems.Add(new ToolStripMenuItem(
            "Import Bookmarks...", null, (_, _) => ImportBookmarks()));

        var layout = new ToolStripMenuItem("&Layout");
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Reset to Default Layout", null, (_, _) =>
                ResetToDefaultLayout()));
        layout.DropDownItems.Add(new ToolStripSeparator());
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Save Remembered Now", null, (_, _) =>
            {
                bool ok = LayoutStore.SaveAutosave(_dock);
                _status.Text = ok
                    ? "Remembered Layout Saved"
                    : "Unable to save Remembered layout";
            }));
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Load Remembered Now", null, (_, _) =>
            {
                if (LoadDockLayout(d =>
                        LayoutStore.LoadAutosave(d, ResolveContent)))
                {
                    _status.Text = "Remembered Layout loaded";
                }
                else
                {
                    ApplyDefaultOrBuiltinLayout();
                    _status.Text = "No remembered layout";
                }
            }));
        _rememberLayoutItem = new ToolStripMenuItem("Remember Layout")
        {
            Checked = _layoutSettings.RememberLayout,
            CheckOnClick = true,
            ToolTipText = "If checked the layout will be saved when " +
                          "closing and loaded when starting",
        };
        _rememberLayoutItem.Click += (_, _) =>
        {
            _layoutSettings.RememberLayout = _rememberLayoutItem.Checked;
            if (_rememberLayoutItem.Checked)
            {
                LayoutStore.SaveAutosave(_dock);
            }
            SaveUserSettings();
        };
        layout.DropDownItems.Add(_rememberLayoutItem);
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Clear Default Layout", null, (_, _) => ClearDefaultLayout()));
        _lockLayoutItem = new ToolStripMenuItem("Lock Layout")
        {
            Checked = _layoutSettings.LockLayout,
            CheckOnClick = true,
            ToolTipText = "If checked, the user cannot change the layout " +
                          "with drag/drop",
        };
        _lockLayoutItem.Click += (_, _) =>
        {
            _dock.AllowEndUserDocking = !_lockLayoutItem.Checked;
            _layoutSettings.LockLayout = _lockLayoutItem.Checked;
            SaveUserSettings();
        };
        layout.DropDownItems.Add(_lockLayoutItem);
        layout.DropDownItems.Add(new ToolStripSeparator());
        _layoutsMenu = new ToolStripMenuItem("Layouts");
        _layoutsMenu.DropDownOpening += (_, _) => RebuildLayoutsMenu();
        layout.DropDownItems.Add(_layoutsMenu);
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Save New Layout...", null, (_, _) => SaveNewLayout()));
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Manage Layout...", null, (_, _) => ShowManageLayouts()));
        layout.DropDownItems.Add(new ToolStripSeparator());
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Export Layout...", null, (_, _) => ExportLayoutArchive()));
        layout.DropDownItems.Add(new ToolStripMenuItem(
            "Import Layout...", null, (_, _) => ImportLayoutArchive()));

        var views = new ToolStripMenuItem("Vie&ws");
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Trace View, Vertical", null, (_, _) =>
            {
                ShowPanel(_traceDoc);
                SetOrientation(true);
            }));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Trace View, Horizontal", null, (_, _) =>
            {
                ShowPanel(_traceDoc);
                SetOrientation(false);
            }));
        views.DropDownItems.Add(new ToolStripSeparator());
        views.DropDownItems.Add(new ToolStripMenuItem(
            "CPU Load Graphs", null, (_, _) => ShowPanel(_cpuDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Stack Usage - Unused Stack", null,
            (_, _) => ShowPanel(_stackDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Actor Instance Graphs", null,
            (_, _) => ShowPanel(_graphsDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Blocking Time Graph", null,
            (_, _) => ShowPanel(_blockingDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Priority Changes", null,
            (_, _) => ShowPanel(_priorityDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Service Call Intensity", null,
            (_, _) => ShowPanel(_serviceCallDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Service Call Block Time", null,
            (_, _) => ShowPanel(_serviceBlockDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Event Intensity", null,
            (_, _) => ShowPanel(_eventIntensityDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Context Switch Intensity", null,
            (_, _) => ShowPanel(_contextSwitchDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Communication Flow", null,
            (_, _) => ShowPanel(_communicationDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Object Utilization", null,
            (_, _) => ShowPanel(_objectUtilizationDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Memory Heap Utilization", null,
            (_, _) => ShowPanel(_heapDoc)));
        views.DropDownItems.Add(new ToolStripSeparator());
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Event Log", null, (_, _) => ShowPanel(_eventLog)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Trace Warnings", null, (_, _) => ShowPanel(_warningsDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "User Events (custom)", null,
            (_, _) => ShowPanel(_userEventLog)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "User Event Signal Plot", null,
            (_, _) => ShowPanel(_signalDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Object List", null, (_, _) => ShowPanel(_objectListDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Object History", null, (_, _) => ShowPanel(_objectHistoryDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Trace Details", null, (_, _) => ShowPanel(_traceDetailsDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "View Port Overview", null,
            (_, _) => ShowPanel(_viewPortDoc)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Trace Overview", null, (_, _) => ShowTraceOverview()));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Finder", null, (_, _) => ShowFinder()));
        views.DropDownItems.Add(new ToolStripSeparator());
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Selection Details", null, (_, _) => ShowPanel(_selection)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Filter", null, (_, _) => ShowPanel(_filter)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Actor Overview", null, (_, _) => ShowPanel(_actorInfo)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Performed Events", null,
            (_, _) => ShowPanel(_performedEvents)));
        views.DropDownItems.Add(new ToolStripMenuItem(
            "Docked Legend", null, (_, _) => ShowPanel(_dockedLegend)));

        var trace = new ToolStripMenuItem("&Trace");
        trace.DropDownItems.Add(new ToolStripMenuItem("Zoom In", null,
            (_, _) => ZoomIn(), Keys.Control | Keys.Oemplus));
        trace.DropDownItems.Add(new ToolStripMenuItem("Zoom Out", null,
            (_, _) => ZoomOut(), Keys.Control | Keys.OemMinus));
        trace.DropDownItems.Add(new ToolStripMenuItem("Fit Trace", null,
            (_, _) => FitTrace()));
        trace.DropDownItems.Add(new ToolStripSeparator());
        _connectMenuItem = new ToolStripMenuItem("Connect Live RTT...",
            null, (_, _) => ConnectLiveAsync());
        trace.DropDownItems.Add(_connectMenuItem);
        trace.DropDownItems.Add(new ToolStripMenuItem("Disconnect Live", null,
            (_, _) => DisconnectLive()));
        trace.DropDownItems.Add(new ToolStripMenuItem(
            "Live Configuration...", null,
            (_, _) => ShowLiveConfiguration()));
        trace.DropDownItems.Add(new ToolStripMenuItem("Start/Stop Recording", null,
            (_, _) => ToggleRecording()));

        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(new ToolStripMenuItem("About ZTrace Studio", null,
            (_, _) => MessageBox.Show(this,
                "ZTrace Studio " + Application.ProductVersion +
                "\nInternal Tracealyzer-compatible trace viewer\n" +
                "WinForms / DockPanelSuite / GDI+",
                "About", MessageBoxButtons.OK, MessageBoxIcon.Information)));

        menu.Items.Add(file);
        menu.Items.Add(view);
        menu.Items.Add(events);
        menu.Items.Add(find);
        menu.Items.Add(bookmarks);
        menu.Items.Add(layout);
        menu.Items.Add(views);
        menu.Items.Add(trace);
        var tools = new ToolStripMenuItem("T&ools");
        tools.DropDownItems.Add(new ToolStripMenuItem(
            "Statistics Report...", null,
            (_, _) => ShowStatisticsReport()));
        tools.DropDownItems.Add(new ToolStripSeparator());
        tools.DropDownItems.Add(new ToolStripMenuItem(
            "Export Actor Data...", null,
            (_, _) => ExportActorData()));
        menu.Items.Add(tools);
        var windowMenu = new ToolStripMenuItem("Wi&ndow");
        windowMenu.DropDownItems.Add(new ToolStripMenuItem(
            "New Window", null, (_, _) => NewWindow()));
        windowMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Close Window", null, (_, _) => Close(),
            Keys.Control | Keys.Shift | Keys.W));
        windowMenu.DropDownItems.Add(new ToolStripSeparator());
        windowMenu.DropDownOpening += (_, _) =>
            RebuildWindowList(windowMenu);
        menu.Items.Add(windowMenu);
        menu.Items.Add(help);
        return menu;
    }

    private ToolStrip BuildToolBar()
    {
        var tools = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
            Padding = new Padding(6, 3, 6, 3),
            ImageScalingSize = new Size(16, 16),
        };

        var open = new ToolStripButton("Open", IconFactory.Create(IconFactory.Kind.Open))
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            ToolTipText = "Open a trace",
        };
        open.Click += (_, _) => OpenTraceDialog();

        _connectButton = new ToolStripButton("Connect",
            IconFactory.Create(IconFactory.Kind.Connect))
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            ToolTipText = "Start OpenOCD RTT and read the Percepio stream",
        };
        _connectButton.Click += (_, _) => ConnectLiveAsync();

        _disconnectButton = new ToolStripButton("Disconnect")
        {
            Enabled = false,
        };
        _disconnectButton.Click += (_, _) => DisconnectLive();

        _recordButton = new ToolStripButton("Record",
            IconFactory.Create(IconFactory.Kind.Record))
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            ToolTipText = "Record the live RTT stream to a .psf file",
        };
        _recordButton.Click += (_, _) => ToggleRecording();

        var zoomOut = new ToolStripButton(null, IconFactory.Create(IconFactory.Kind.ZoomOut))
        {
            ToolTipText = "Zoom out (Ctrl+-)",
        };
        zoomOut.Click += (_, _) => ZoomOut();

        var zoomIn = new ToolStripButton(null, IconFactory.Create(IconFactory.Kind.ZoomIn))
        {
            ToolTipText = "Zoom in (Ctrl++)",
        };
        zoomIn.Click += (_, _) => ZoomIn();

        var fit = new ToolStripButton("Fit", IconFactory.Create(IconFactory.Kind.Fit))
        {
            DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            ToolTipText = "Fit the whole trace",
        };
        fit.Click += (_, _) => FitTrace();

        // Official Zoom Preset is an editable DropDown with 100 us / 1 ms /
        // 10 ms / 100 ms / 1 s defaults; values can be typed too.
        _windowCombo.DropDownStyle = ComboBoxStyle.DropDown;
        _windowCombo.Width = 92;
        _windowCombo.ToolTipText = "Zoom Preset";
        // Official default entries are tick counts with dot separators;
        // applying them converts through the trace's TickSeconds. The edit
        // text is refreshed to the formatted actual duration.
        _windowCombo.Items.AddRange(new object[]
        {
            "100", "1.000", "10.000", "100.000", "1.000.000",
        });
        foreach (string preset in _layoutSettings.ZoomPresets)
        {
            AddZoomPresetItem(preset);
        }
        _windowCombo.SelectedIndex = 0;
        _windowCombo.SelectedIndexChanged += (_, _) => ApplyWindowPreset();
        _windowCombo.ComboBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            ApplyWindowPreset(remember: true);
            e.SuppressKeyPress = true;
        };

        _orientationCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _orientationCombo.Width = 100;
        _orientationCombo.Items.AddRange(new object[] { "Vertical", "Horizontal" });
        _orientationCombo.SelectedIndex = 0;
        _orientationCombo.SelectedIndexChanged += (_, _) =>
            SetOrientation(_orientationCombo.SelectedIndex == 0);

        _modeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _modeCombo.Width = 80;
        _modeCombo.Items.AddRange(new object[] { "Gantt", "Flat" });
        _modeCombo.SelectedIndex = 0;
        _modeCombo.SelectedIndexChanged += (_, _) =>
            SetMode(_modeCombo.SelectedIndex == 0 ? TraceViewMode.Gantt : TraceViewMode.Flat);

        _followButton.CheckOnClick = true;
        _followButton.Checked = true;
        _followButton.Text = "Follow";
        _followButton.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            _traceDoc.Viewer.Follow = _followButton.Checked;
        };

        _dynamicLegendButton.CheckOnClick = true;
        _dynamicLegendButton.Checked = _traceDoc.Viewer.ShowDynamicLegend;
        _dynamicLegendButton.Text = "Legend";
        _dynamicLegendButton.ToolTipText =
            "Toggle dynamic/background legend (L)";
        _dynamicLegendButton.CheckedChanged += (_, _) =>
        {
            _traceDoc.Viewer.ShowDynamicLegend =
                _dynamicLegendButton.Checked;
            if (_dynamicLegendItem != null)
            {
                _dynamicLegendItem.Checked =
                    _dynamicLegendButton.Checked;
            }
        };

        tools.Items.Add(open);
        tools.Items.Add(_connectButton);
        tools.Items.Add(_disconnectButton);
        tools.Items.Add(_recordButton);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(zoomOut);
        tools.Items.Add(zoomIn);
        tools.Items.Add(fit);
        var measure = new ToolStripButton("Measure");
        measure.Click += (_, _) => ShowMeasureTool();
        tools.Items.Add(measure);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripLabel("Window"));
        tools.Items.Add(_windowCombo);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(_followButton);
        tools.Items.Add(_dynamicLegendButton);

        _actorsButton = new ToolStripDropDownButton("Actors");
        _actorsButton.DropDownOpening += (_, _) => RebuildActorMenu();
        tools.Items.Add(_actorsButton);
        tools.Items.Add(new ToolStripSeparator());
        tools.Items.Add(new ToolStripLabel("View"));
        tools.Items.Add(_modeCombo);
        tools.Items.Add(new ToolStripLabel("Orient"));
        tools.Items.Add(_orientationCombo);
        tools.Items.Add(new ToolStripSeparator());
        var find = new ToolStripButton(null, IconFactory.Create(IconFactory.Kind.Find))
        {
            ToolTipText = "Find (Ctrl+F)",
        };
        find.Click += (_, _) => ShowQuickFinder();
        tools.Items.Add(find);
        return tools;
    }

    private StatusStrip BuildStatusBar()
    {
        var status = new StatusStrip
        {
            BackColor = Color.FromArgb(0xF7, 0xF8, 0xFA),
            SizingGrip = false,
        };
        _status.Spring = true;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        _status.Text = "Ready";
        status.Items.Add(_status);
        status.Items.Add(new ToolStripStatusLabel(
            "Left-drag: select interval   Middle-drag: pan   Ctrl+Wheel: zoom"));
        return status;
    }

    private void BuildDock()
    {
        ConfigureDock(_dock);
        _traceDoc.Viewer.Dock = DockStyle.Fill;
        // Contents are shown by ApplyRememberedLayout on Shown: DockPanelSuite
        // only accepts LoadFromXml on a panel that has no contents yet.
    }

    private static void ConfigureDock(DockPanel dock)
    {
        dock.Dock = DockStyle.Fill;
        dock.DocumentStyle = DocumentStyle.DockingWindow;
        dock.Theme = new VS2015LightTheme();
        dock.DockRightPortion = 0.26;
        dock.DockBottomPortion = 0.27;
    }

    private DockPanel CreateDockPanel()
    {
        var dock = new DockPanel
        {
            AllowEndUserDocking = !_layoutSettings.LockLayout,
        };
        ConfigureDock(dock);
        return dock;
    }

    /// <summary>
    /// Replaces the DockPanel and loads a saved layout into it. The official
    /// DockPanelSuite loader rejects a panel that already contains content,
    /// so the existing DockContent objects are detached first and the old
    /// (empty) panel is discarded. Panels that are not part of the loaded
    /// layout stay detached and can be reopened from the Views menu.
    /// </summary>
    private bool LoadDockLayout(Func<DockPanel, bool> loader)
    {
        DockPanel old = _dock;
        int index = Controls.GetChildIndex(old);
        var contents = new List<DockContent>();
        foreach (IDockContent content in old.Contents)
        {
            contents.Add((DockContent)content);
        }
        foreach (DockContent content in contents)
        {
            content.DockPanel = null;
        }

        DockPanel dock = CreateDockPanel();
        Controls.Add(dock);
        Controls.SetChildIndex(dock, index);
        _dock = dock;

        bool ok;
        try
        {
            ok = loader(dock);
        }
        catch
        {
            ok = false;
        }
        if (!ok)
        {
            // A partially loaded layout may have left content behind.
            var partial = new List<DockContent>();
            foreach (IDockContent content in dock.Contents)
            {
                partial.Add((DockContent)content);
            }
            foreach (DockContent content in partial)
            {
                content.DockPanel = null;
            }
        }

        Controls.Remove(old);
        old.Dispose();
        EnableTraceFileDrop(dock);
        // Panels not referenced by the loaded layout stay detached; Hide()
        // is invalid once DockPanel is null. They are reopened from the
        // Views menu through Show(), which reattaches them.
        return ok;
    }

    /// <summary>
    /// Hard-coded default composition (simplified official default: Trace
    /// View document, Event Log bottom, CPU Load and the tool windows right).
    /// </summary>
    private void ApplyDefaultLayout()
    {
        _dock.SuspendLayout();
        try
        {
            HideAllPanels();
            _traceDoc.Show(_dock, DockState.Document);
            _eventLog.Show(_dock, DockState.DockBottom);
            _cpuDoc.Show(_dock, DockState.DockRight);
            _selection.Show(_cpuDoc.Pane, DockAlignment.Bottom, 0.60);
            _actorInfo.Show(_selection.Pane, _selection);
            _filter.Show(_selection.Pane, _selection);
            _selection.Pane.ActiveContent = _selection;
        }
        finally
        {
            _dock.ResumeLayout(true);
        }
        EnableTraceFileDrop(_dock);
    }

    private void HideAllPanels()
    {
        foreach (DockContent panel in AllPanels())
        {
            if (panel.DockPanel != null) panel.Hide();
        }
    }

    private DockContent[] AllPanels() => new DockContent[]
    {
        _traceDoc, _cpuDoc, _stackDoc, _graphsDoc, _blockingDoc,
        _serviceCallDoc, _serviceBlockDoc, _eventIntensityDoc,
        _contextSwitchDoc, _communicationDoc, _objectUtilizationDoc,
        _heapDoc, _priorityDoc, _signalDoc, _warningsDoc,
        _traceDetailsDoc, _viewPortDoc, _userEventLog, _objectListDoc,
        _objectHistoryDoc,
        _performedEvents, _eventLog, _selection, _actorInfo, _filter,
        _dockedLegend,
    };

    private void ShowPanel(DockContent panel)
    {
        if (panel == null) return;
        // A panel whose layout was not part of the last loaded layout stays
        // detached (DockPanel == null) even though its Visible flag may be
        // stale; Show() reattaches it to the current panel.
        if (panel.Visible && panel.DockPanel != null)
        {
            panel.Activate();
            return;
        }
        DockState state = panel == _traceDoc || panel == _graphsDoc ||
                          panel == _heapDoc || panel == _priorityDoc ||
                          panel == _signalDoc || panel == _eventIntensityDoc ||
                          panel == _contextSwitchDoc ||
                          panel == _communicationDoc
            ? DockState.Document
            : panel == _eventLog ? DockState.DockBottom
            : panel == _userEventLog || panel == _objectListDoc ||
              panel == _objectHistoryDoc || panel == _viewPortDoc
                ? DockState.Float
            : DockState.DockRight;
        panel.Show(_dock, state);
        EnableTraceFileDrop(_dock);
    }

    private void ShowCommunicationFlowRange(double start, double end)
    {
        ShowPanel(_communicationDoc);
        _communicationDoc.SetRange(start, end);
        _status.Text = "Communication Flow: " +
            TraceFormat.Clock(start) + " - " + TraceFormat.Clock(end);
    }

    private IDockContent ResolveContent(string persistString)
    {
        switch (persistString)
        {
            case "TraceView": return _traceDoc;
            case "CPU": return _cpuDoc;
            case "StackUsage": return _stackDoc;
            case "ActorGraphs": return _graphsDoc;
            case "BlockingTimeGraph": return _blockingDoc;
            case "ServiceCallIntensity": return _serviceCallDoc;
            case "ServiceCallBlockTime": return _serviceBlockDoc;
            case "EventIntensity": return _eventIntensityDoc;
            case "ContextSwitchIntensity": return _contextSwitchDoc;
            case "CommunicationFlow": return _communicationDoc;
            case "ObjectUtilization": return _objectUtilizationDoc;
            case "MemoryHeapUtilization": return _heapDoc;
            case "PriorityChanges": return _priorityDoc;
            case "UserEventSignalPlot": return _signalDoc;
            case "TraceWarnings": return _warningsDoc;
            case "TraceDetails": return _traceDetailsDoc;
            case "ViewPortOverview": return _viewPortDoc;
            case "UserEventLog": return _userEventLog;
            case "ObjectList": return _objectListDoc;
            case "ObjectHistory": return _objectHistoryDoc;
            case "PerformedEvents": return _performedEvents;
            case "EventLog": return _eventLog;
            case "SelectionDetails": return _selection;
            case "FilterTool": return _filter;
            case "ActorInformation": return _actorInfo;
            case "DockedLegend": return _dockedLegend;
            default: return null;
        }
    }

    private void ApplyRememberedLayout()
    {
        if (_layoutSettings.RememberLayout &&
            LoadDockLayout(d =>
                LayoutStore.LoadAutosave(d, ResolveContent)))
        {
            return;
        }
        if (!string.IsNullOrWhiteSpace(_layoutSettings.DefaultLayoutName) &&
            LoadDockLayout(d => LayoutStore.LoadLayout(
                _layoutSettings.DefaultLayoutName, d, ResolveContent)))
        {
            _status.Text = "Default layout applied";
            return;
        }
        ApplyDefaultLayout();
        if (_layoutSettings.RememberLayout)
        {
            _status.Text = "No remembered layout; using default layout";
        }
    }

    private void RestoreWindowBounds()
    {
        if (_layoutSettings.Width > 0 && _layoutSettings.Height > 0 &&
            _layoutSettings.X != int.MinValue)
        {
            var bounds = new Rectangle(_layoutSettings.X, _layoutSettings.Y,
                _layoutSettings.Width, _layoutSettings.Height);
            bool visible = Screen.AllScreens.Any(screen =>
                screen.WorkingArea.IntersectsWith(bounds));
            if (visible)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
            }
        }
        if (_layoutSettings.Maximized)
        {
            WindowState = FormWindowState.Maximized;
        }
    }

    private void SaveLayoutState()
    {
        if (_layoutSettings.RememberLayout)
        {
            LayoutStore.SaveAutosave(_dock);
        }
        PersistPreferences();
        Rectangle bounds = WindowState == FormWindowState.Normal
            ? Bounds
            : RestoreBounds;
        _layoutSettings.X = bounds.X;
        _layoutSettings.Y = bounds.Y;
        _layoutSettings.Width = bounds.Width;
        _layoutSettings.Height = bounds.Height;
        _layoutSettings.Maximized =
            WindowState == FormWindowState.Maximized;
        _layoutSettings.LockLayout = _lockLayoutItem?.Checked ?? false;
        _layoutSettings.RememberLayout =
            _rememberLayoutItem?.Checked ?? _layoutSettings.RememberLayout;
        LayoutStore.SaveSettings(_layoutSettings);
    }

    /// <summary>
    /// Applies the persisted display options before the first trace is
    /// projected so the canvas and the menus start with the same state.
    /// </summary>
    private void ApplyStoredPreferences()
    {
        var viewer = _traceDoc.Viewer;
        var settings = _layoutSettings;
        viewer.DisplaySize = settings.DisplaySize;
        viewer.FieldDisplayMode =
            settings.DisplayMode == TraceFieldDisplayMode.Merged
                ? TraceFieldDisplayMode.Gantt
                : settings.DisplayMode;
        viewer.ShowEventHotspots = settings.ShowEventHotspots;
        viewer.ShowInstanceLines = settings.ShowInstanceLines;
        viewer.ShowSmallFragmentMarkers = settings.ShowSmallFragmentMarkers;
        viewer.ShowDynamicLegend = settings.ShowDynamicLegend;
        viewer.ShowBookmarks = settings.ShowBookmarks;
        viewer.ShowEvents = settings.ShowEvents;
        viewer.ShowActorNames = settings.ShowActorNames;
        _traceDoc.NavigationBar.Visible = settings.ShowNavigationBar;
        viewer.HideInactiveActors = settings.HideInactiveActors;
        _eventLog.ShowTimestamps = settings.EventLogShowTimestamps;
        _eventLog.ShowActor = settings.EventLogShowActor;
        _eventLog.ShowCpu = settings.EventLogShowCpu;
        _eventLog.ShowStartEnd = settings.EventLogShowStartEnd;
        _eventLog.ShowEventTypeMarker =
            settings.EventLogShowEventTypeMarker;
        _eventLog.ShowActorMarker = settings.EventLogShowActorMarker;
        _eventLog.SyncOnClick = settings.EventLogSyncOnClick;
        _userEventLog.ShowTimestamp = settings.UserEventLogTimestamp;
        _userEventLog.ShowActor = settings.UserEventLogActor;
        _userEventLog.UseTabs = settings.UserEventLogTab;
    }

    private void PersistPreferences()
    {
        var viewer = _traceDoc.Viewer;
        _layoutSettings.DisplaySize = viewer.DisplaySize;
        _layoutSettings.DisplayMode = viewer.FieldDisplayMode;
        _layoutSettings.ShowEventHotspots = viewer.ShowEventHotspots;
        _layoutSettings.ShowInstanceLines = viewer.ShowInstanceLines;
        _layoutSettings.ShowSmallFragmentMarkers =
            viewer.ShowSmallFragmentMarkers;
        _layoutSettings.ShowDynamicLegend = viewer.ShowDynamicLegend;
        _layoutSettings.ShowBookmarks = viewer.ShowBookmarks;
        _layoutSettings.ShowEvents = viewer.ShowEvents;
        _layoutSettings.ShowActorNames = viewer.ShowActorNames;
        _layoutSettings.ShowNavigationBar =
            _traceDoc.NavigationBar.Visible;
        _layoutSettings.HideInactiveActors = viewer.HideInactiveActors;
        _layoutSettings.VerticalView = viewer.Vertical;
        _layoutSettings.ViewMode = viewer.Mode;
        _layoutSettings.EventLogShowTimestamps = _eventLog.ShowTimestamps;
        _layoutSettings.EventLogShowActor = _eventLog.ShowActor;
        _layoutSettings.EventLogShowCpu = _eventLog.ShowCpu;
        _layoutSettings.EventLogShowStartEnd = _eventLog.ShowStartEnd;
        _layoutSettings.EventLogShowEventTypeMarker =
            _eventLog.ShowEventTypeMarker;
        _layoutSettings.EventLogShowActorMarker =
            _eventLog.ShowActorMarker;
        _layoutSettings.EventLogSyncOnClick = _eventLog.SyncOnClick;
        _layoutSettings.UserEventLogTimestamp = _userEventLog.ShowTimestamp;
        _layoutSettings.UserEventLogActor = _userEventLog.ShowActor;
        _layoutSettings.UserEventLogTab = _userEventLog.UseTabs;
    }

    private void SaveUserSettings()
    {
        PersistPreferences();
        LayoutStore.SaveSettings(_layoutSettings);
    }

    private static bool IsTraceFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string extension = Path.GetExtension(path);
        return string.Equals(extension, ".psf",
                   StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".psfs",
                   StringComparison.OrdinalIgnoreCase) ||
               string.Equals(extension, ".bin",
                   StringComparison.OrdinalIgnoreCase);
    }

    private void MainForm_DragEnter(object sender, DragEventArgs e)
    {
        e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) &&
                   e.Data.GetData(DataFormats.FileDrop) is string[] files &&
                   files.Any(IsTraceFile)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void MainForm_DragDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        string path = files.FirstOrDefault(IsTraceFile);
        if (path != null) OpenTraceFile(path);
    }

    /// <summary>
    /// WinForms only raises drag events on controls that have AllowDrop;
    /// register the docked views (including panes created by a layout load)
    /// so a trace can be dropped anywhere over the workspace. Text editors
    /// are skipped so they keep their normal text drag/drop behavior.
    /// </summary>
    private void EnableTraceFileDrop(Control root)
    {
        if (root == null || root is TextBoxBase || root is ComboBox) return;
        if (_dropTargets.Add(root))
        {
            root.AllowDrop = true;
            root.DragEnter += MainForm_DragEnter;
            root.DragDrop += MainForm_DragDrop;
            // Layout reloads dispose the old DockPanel and rebuild the view
            // tree; drop the disposed control so this set cannot grow for
            // the lifetime of the process.
            root.Disposed += (_, _) => _dropTargets.Remove(root);
        }
        foreach (Control child in root.Controls)
        {
            EnableTraceFileDrop(child);
        }
    }

    private void AddRecentTrace(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch
        {
            return;
        }
        _layoutSettings.RecentTraces ??= new List<string>();
        _layoutSettings.RecentTraces.RemoveAll(existing =>
            string.Equals(existing, full, StringComparison.OrdinalIgnoreCase));
        _layoutSettings.RecentTraces.Insert(0, full);
        while (_layoutSettings.RecentTraces.Count > 10)
        {
            _layoutSettings.RecentTraces.RemoveAt(
                _layoutSettings.RecentTraces.Count - 1);
        }
        SaveUserSettings();
    }

    private void RebuildRecentMenu()
    {
        if (_recentMenu == null) return;
        _recentMenu.DropDownItems.Clear();
        var recent = _layoutSettings.RecentTraces ?? new List<string>();
        if (recent.Count == 0)
        {
            _recentMenu.DropDownItems.Add(new ToolStripMenuItem(
                "(no recent traces)") { Enabled = false });
            return;
        }
        foreach (string path in recent.ToList())
        {
            string captured = path;
            var item = new ToolStripMenuItem(Path.GetFileName(path))
            {
                ToolTipText = path,
            };
            item.Click += (_, _) => OpenRecentTrace(captured);
            _recentMenu.DropDownItems.Add(item);
        }
        _recentMenu.DropDownItems.Add(new ToolStripSeparator());
        var clear = new ToolStripMenuItem("Clear Recent Traces");
        clear.Click += (_, _) => ClearRecentTraces();
        _recentMenu.DropDownItems.Add(clear);
    }

    private void OpenRecentTrace(string path)
    {
        if (!File.Exists(path))
        {
            MessageBox.Show(this,
                $"Recent trace file \"{path}\" not found.",
                "Recent Traces", MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            _layoutSettings.RecentTraces?.RemoveAll(existing =>
                string.Equals(existing, path,
                    StringComparison.OrdinalIgnoreCase));
            SaveUserSettings();
            return;
        }
        OpenTraceFile(path);
    }

    private void ClearRecentTraces()
    {
        _layoutSettings.RecentTraces?.Clear();
        SaveUserSettings();
        _status.Text = "Recent traces cleared";
    }

    private void ExportTraceViewImage()
    {
        string baseName = _trace == null
            ? "trace"
            : Path.GetFileNameWithoutExtension(_trace.Name);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "trace";
        using var dialog = new SaveFileDialog
        {
            Filter = "PNG image (*.png)|*.png",
            DefaultExt = "png",
            FileName = baseName + "-trace.png",
            Title = "Export Trace View Image",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ShowPanel(_traceDoc);
            ExportTraceViewImageTo(dialog.FileName);
            _status.Text = "Exported Trace View image to " +
                           Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not export the Trace View image:\n" + ex.Message,
                "ZTrace Studio", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    /// <summary>Renders the current Trace View client area to a PNG.</summary>
    private void ExportTraceViewImageTo(string path)
    {
        var viewer = _traceDoc.Viewer;
        if (viewer.Width <= 0 || viewer.Height <= 0)
        {
            throw new InvalidOperationException(
                "The Trace View has no visible area.");
        }
        using var bitmap = new Bitmap(viewer.Width, viewer.Height);
        viewer.DrawToBitmap(bitmap,
            new Rectangle(Point.Empty, viewer.Size));
        bitmap.Save(path, ImageFormat.Png);
    }

    private void WireEvents()
    {
        _cpuDoc.Panel.SetViewer(_traceDoc.Viewer);
        _stackDoc.Panel.SetViewer(_traceDoc.Viewer);
        _graphsDoc.Panel.SetViewer(_traceDoc.Viewer);
        _heapDoc.Panel.SetViewer(_traceDoc.Viewer);
        _priorityDoc.Panel.SetViewer(_traceDoc.Viewer);
        _signalDoc.Panel.SetViewer(_traceDoc.Viewer);
        _blockingDoc.SetViewer(_traceDoc.Viewer);
        _serviceCallDoc.SetViewer(_traceDoc.Viewer);
        _serviceBlockDoc.SetViewer(_traceDoc.Viewer);
        _eventIntensityDoc.Panel.SetViewer(_traceDoc.Viewer);
        _contextSwitchDoc.Panel.SetViewer(_traceDoc.Viewer);
        _dockedLegend.SetViewer(_traceDoc.Viewer);
        _dockedLegend.ActorColorChanged += (_, actor) =>
        {
            _layoutSettings.ActorColors[actor.Name] = actor.Color.ToArgb();
            _layoutSettings.ColorStyle = TraceColorStyle.Custom;
            SaveUserSettings();
            RefreshActorColors();
            SyncDisplayMenus();
        };
        _dockedLegend.ActorOrderChanged += (_, _) =>
        {
            _traceDoc.Viewer.Invalidate();
            _cpuDoc.Panel.Invalidate();
            _stackDoc.Panel.Invalidate();
            _actorInfo.SetTrace(_trace);
        };
        _blockingDoc.Panel.InstanceRequested += (_, instance) =>
            _traceDoc.Viewer.SelectInstance(instance);
        _graphsDoc.Panel.InstanceRequested += (_, instance) =>
            _traceDoc.Viewer.SelectInstance(instance);
        _warningsDoc.WarningActivated += (_, warning) =>
        {
            _traceDoc.Viewer.GoToTime(warning.Time);
            _traceDoc.Viewer.SetTimeSelection(warning.Time, warning.Time);
        };
        _objectHistoryDoc.TimeActivated += (_, time) =>
        {
            _traceDoc.Viewer.GoToTime(time);
            _traceDoc.Viewer.SetTimeSelection(time, time);
        };
        _objectUtilizationDoc.TimeActivated += (_, time) =>
        {
            _traceDoc.Viewer.GoToTime(time);
            _traceDoc.Viewer.SetTimeSelection(time, time);
        };
        _communicationDoc.ObjectActivated += (_, obj) =>
        {
            ShowPanel(_objectHistoryDoc);
            _objectHistoryDoc.SelectObject(obj);
        };
        _communicationDoc.ActorActivated += (_, ev) =>
        {
            TraceEventLabel label = ev.SourceId == 0 || _trace == null
                ? null
                : _trace.Events.FirstOrDefault(item =>
                    item.SourceId == ev.SourceId);
            if (label != null)
            {
                _traceDoc.Viewer.SelectEvent(label);
            }
            else
            {
                _traceDoc.Viewer.GoToTime(ev.Time);
            }
        };
        _userEventLog.EventActivated += (_, entry) =>
            ActivateLogEntry(entry);
        _signalDoc.EventActivated += (_, entry) =>
            ActivateLogEntry(entry);
        _heapDoc.HeapSampleActivated += (_, sample) =>
        {
            TraceEventLabel label = sample.SourceId == 0 || _trace == null
                ? null
                : _trace.Events.FirstOrDefault(ev =>
                    ev.SourceId == sample.SourceId);
            if (label != null)
            {
                _traceDoc.Viewer.SelectEvent(label);
            }
            else
            {
                _traceDoc.Viewer.GoToTime(sample.Time);
            }
        };
        _priorityDoc.PriorityChangeActivated += (_, change) =>
        {
            TraceEventLabel label = change.SourceId == 0 || _trace == null
                ? null
                : _trace.Events.FirstOrDefault(ev =>
                    ev.SourceId == change.SourceId);
            if (label != null)
            {
                _traceDoc.Viewer.SelectEvent(label);
            }
            else
            {
                _traceDoc.Viewer.GoToTime(change.Time);
            }
        };
        _performedEvents.EventActivated += (_, entry) =>
        {
            TraceEventLabel label = entry.SourceId == 0 || _trace == null
                ? null
                : _trace.Events.FirstOrDefault(ev =>
                    ev.SourceId == entry.SourceId);
            if (label != null)
            {
                _traceDoc.Viewer.SelectEvent(label);
            }
            else
            {
                _traceDoc.Viewer.GoToTime(entry.Time);
            }
        };
        _cpuDoc.Panel.SelectionChanged += (_, e) =>
            _traceDoc.Viewer.SelectSelection(e);
        _cpuDoc.Panel.CommunicationFlowRequested += (_, e) =>
            ShowCommunicationFlowRange(e.Start, e.End);
        _traceDoc.Viewer.CommunicationFlowRequested += (_, e) =>
            ShowCommunicationFlowRange(e.Start, e.End);
        _cpuDoc.ResetAllViewsRequested += (_, _) => ResetAllViewPorts();
        _traceDoc.Viewer.AddFieldRequested += (_, _) =>
            ShowFieldSetup(addField: true);
        _traceDoc.Viewer.FieldsSetupRequested += (_, _) =>
            ShowFieldSetup(addField: false);
        _traceDoc.Viewer.LegendLayoutRequested += (_, _) =>
            ShowLegendLayoutDialog();
        _traceDoc.Viewer.ObjectHistoryRequested += (_, actor) =>
        {
            ShowPanel(_objectHistoryDoc);
            _objectHistoryDoc.SelectObject(actor.Name);
        };
        _traceDoc.Viewer.BlockingTimeRequested += (_, actor) =>
        {
            ShowPanel(_blockingDoc);
            _blockingDoc.SetActor(actor);
        };
        _traceDoc.Viewer.ActorOverviewRequested += (_, actor) =>
        {
            ShowPanel(_actorInfo);
            _actorInfo.ShowActor(actor);
        };
        _traceDoc.Viewer.InstanceDetailsRequested += (_, selection) =>
        {
            if (selection?.Actor == null) return;
            ShowPanel(_actorInfo);
            _actorInfo.ShowActor(selection.Actor,
                selection.Fragment?.Start ?? selection.Time);
        };
        _traceDoc.Viewer.SelectionChanged += (_, e) =>
        {
            _selection.UpdateSelections(
                _traceDoc.Viewer.Selections, _trace);
            _actorInfo.UpdateSelection(e, _trace);
            _performedEvents.UpdateSelection(e, _trace);
            if (e == null)
            {
                _status.Text = "Ready";
            }
            else if (e.Bookmark != null)
            {
                _status.Text = "Bookmark: " + e.Bookmark.Name + "  ·  " +
                               TraceFormat.Clock(e.Time);
            }
            else if (e.Actor != null)
            {
                _status.Text = $"{e.Actor.Name}  ·  " +
                    $"{TraceFormat.Clock(e.Time)}" +
                    (e.Fragment == null ? "" :
                        $"  ·  {TraceFormat.Duration(e.Fragment.End - e.Fragment.Start)}");
            }
            // Official ct(m8<m7>) only syncs data-event selections
            // (Application.decompiled.cs:282021); fragment/actor/context
            // selections leave the Event Log row untouched.
            if (e != null && e.Source == TraceSelectionSource.Event &&
                _eventLog.SyncOnClick)
            {
                _eventLog.SelectEventRow(e.Label);
            }
            if (_finder != null && !_finder.IsDisposed)
            {
                _finder.SyncSelection(e);
            }
            _userEventLog.SyncSelection(e);
            long selectedSourceId =
                e != null && e.Source == TraceSelectionSource.Event &&
                e.Label != null ? e.Label.SourceId : 0;
            _signalDoc.Panel.HighlightEvent(selectedSourceId);
            _heapDoc.Panel.HighlightEvent(selectedSourceId);
        };
        _traceDoc.Viewer.TimeSelectionChanged += (_, _) =>
            _selection.UpdateTimeSelection(_traceDoc.Viewer.TimeSelection,
                _trace);
        _traceDoc.Viewer.BookmarkRequested += (_, time) =>
            AddBookmarkAt(time);
        _traceDoc.Viewer.BookmarkRemoveRequested += (_, bookmark) =>
            RemoveBookmark(bookmark);
        _traceDoc.Viewer.MeasureRequested += (_, _) => ShowMeasureTool();
        _traceDoc.Viewer.RelativeTimeZeroRequested += (_, time) =>
        {
            TraceFormat.CustomOffset = time;
            TraceFormat.OffsetMode = TimestampOffsetMode.Offset;
            RefreshTimeDisplay();
            _status.Text = "Relative time zero set";
        };
        _selection.InstanceRequested += (_, instance) =>
            _traceDoc.Viewer.SelectInstance(instance);
        _selection.NodeActivated += (_, tag) =>
        {
            switch (tag)
            {
                case double time:
                    _traceDoc.Viewer.GoToTime(time);
                    break;
                case TraceInstance instance:
                    _traceDoc.Viewer.SelectInstance(instance);
                    break;
                case TraceEventLabel label:
                    _traceDoc.Viewer.SelectEvent(label);
                    break;
                case TraceBookmark bookmark:
                    _traceDoc.Viewer.SelectBookmark(bookmark);
                    break;
            }
        };
        _actorInfo.NavigateRequested += (_, e) =>
        {
            if (e.Actor == null) return;
            if (e.Fragment != null)
            {
                _traceDoc.Viewer.SelectFragment(e.Fragment, e.Time);
            }
            else
            {
                _traceDoc.Viewer.SelectActorAt(e.Actor, e.Time);
            }
        };
        _actorInfo.EventActivated += (_, entry) =>
        {
            TraceEventLabel label = null;
            if (entry.SourceId != 0)
            {
                label = _trace.Events.FirstOrDefault(ev =>
                    ev.SourceId == entry.SourceId);
            }
            label ??= new TraceEventLabel
            {
                Time = entry.Time,
                Actor = entry.Actor,
                Text = entry.Text,
                Kind = entry.Kind,
                SourceId = entry.SourceId,
            };
            _traceDoc.Viewer.SelectEvent(label);
        };
        _traceDoc.Viewer.ViewChanged += (_, _) =>
        {
            SyncWindowCombo();
            EnsureReplayCoverageForView();
            if (_finder != null && !_finder.IsDisposed)
            {
                _finder.ViewStart = _traceDoc.Viewer.ViewStart;
            }
        };
        _traceDoc.Viewer.ViewBoundaryRequested +=
            direction => RequestAdjacentArchiveSection(direction);
        _traceDoc.Viewer.ViewTimeRequested +=
            time => RequestArchiveTime(time);
        _traceDoc.Viewer.ViewOptionsChanged += (_, _) =>
        {
            SyncHideInactiveMenu();
            SyncDisplayMenus();
            SyncLegendMenus();
        };
        _traceDoc.Viewer.VisibilityChanged += (_, _) =>
        {
            UpdateActorVisibility();
            _eventLog.RefreshView();
        };
        _eventLog.EventActivated += (_, ev) => _traceDoc.Viewer.SelectEvent(ev);
        _eventLog.ContextSwitchActivated += (_, cs) =>
            _traceDoc.Viewer.SelectContextSwitch(cs);
        _eventLog.TimeActivated += (_, time) =>
        {
            _traceDoc.Viewer.GoToTime(time);
            _traceDoc.Viewer.SetTimeSelection(time, time);
        };
        _filter.FilterChanged += (_, _) =>
        {
            UpdateActorVisibility();
            _eventLog.RefreshView();
            _objectListDoc.RefreshFilter();
            _objectHistoryDoc.RefreshFilter();
            _objectUtilizationDoc.RefreshFilter();
            _communicationDoc.RefreshFilter();
            _signalDoc.Panel.RefreshFilter();
        };
        SyncHideInactiveMenu();
        SyncDisplayMenus();
        SyncTimeMenus();
    }

    /// <summary>
    /// Selects the canvas label for a log/user-event row, falling back to
    /// the timestamp when the event is outside the retained label budget.
    /// </summary>
    private void ActivateLogEntry(TraceLogEntry entry)
    {
        if (entry == null) return;
        TraceEventLabel label = entry.SourceId == 0 || _trace == null
            ? null
            : _trace.Events.FirstOrDefault(ev =>
                ev.SourceId == entry.SourceId);
        if (label != null)
        {
            _traceDoc.Viewer.SelectEvent(label);
        }
        else
        {
            _traceDoc.Viewer.GoToTime(entry.Time);
        }
    }

    private void NewWindow()
    {
        CreateNewWindow().Show();
    }

    /// <summary>
    /// Opens an independent viewer window. Each window owns its trace and
    /// document panels; the time format and persisted layout settings are
    /// process-wide (documented simplification of multi-document support).
    /// </summary>
    public MainForm CreateNewWindow() => new MainForm();

    /// <summary>Title used by the Window menu (trace name when loaded).</summary>
    public string WindowTitle => Text;

    private void RebuildWindowList(ToolStripMenuItem windowMenu)
    {
        while (windowMenu.DropDownItems.Count > 3)
        {
            windowMenu.DropDownItems.RemoveAt(3);
        }
        List<MainForm> forms = Application.OpenForms
            .OfType<MainForm>().ToList();
        if (forms.Count == 0)
        {
            windowMenu.DropDownItems.Add(new ToolStripMenuItem(
                "(no windows)") { Enabled = false });
            return;
        }
        foreach (MainForm form in forms)
        {
            var item = new ToolStripMenuItem(form.WindowTitle)
            {
                Checked = ReferenceEquals(form, ActiveForm),
            };
            item.Click += (_, _) =>
            {
                if (form.WindowState == FormWindowState.Minimized)
                    form.WindowState = FormWindowState.Normal;
                form.Activate();
            };
            windowMenu.DropDownItems.Add(item);
        }
    }

    private void LoadTrace()
    {
        string[] candidates =
        {
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "assets", "demo_zephyr.psf"),
            "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psf",
        };

        foreach (string path in candidates)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var result = PsfTraceLoader.Load(path);
                _rawTraceBytes = result.RawBytes;
                ApplyTrace(result.Trace, result.Warnings.Count);
                LoadBookmarksFor(path);
                return;
            }
            catch (Exception ex)
            {
                _status.Text = "PSF demo failed: " + ex.Message;
            }
        }

        _rawTraceBytes = null;
        ApplyTrace(DemoTraceFactory.Create(), 0);
        LoadBookmarksFor(null);
    }

    private void OpenTraceDialog()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Percepio traces (*.psf;*.psfs;*.bin)|" +
                     "*.psf;*.psfs;*.bin|All files (*.*)|*.*",
            Title = "Open a Percepio PSF trace",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        OpenTraceFile(dialog.FileName);
    }

    private void OpenTraceFile(string path)
    {
        if (_live != null) DisconnectLive(reviewArchive: false);
        ClearArchiveNavigation();
        if (IsArchiveCandidate(path))
        {
            _ = OpenArchiveFileAsync(path);
            return;
        }
        try
        {
            var options = new PsfLoadOptions
            {
                FunctionSymbols = LoadFunctionSymbols(
                    (_activeLiveSettings ?? _liveSettings)?.FirmwareElf),
            };
            var result = PsfTraceLoader.Load(path, options);
            _rawTraceBytes = result.RawBytes;
            ApplyTrace(result.Trace, result.Warnings.Count);
            LoadBookmarksFor(path);
            AddRecentTrace(path);
            _status.Text += $"  ·  loaded {Path.GetFileName(path)}";
            if (result.Snapshot != null)
            {
                _status.Text +=
                    $"  ·  snapshot {result.Snapshot.CoreCount} core(s) · " +
                    $"{result.Snapshot.Cores[0].RetainedBytes / 1024} KB retained";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                $"Could not load {Path.GetFileName(path)}:\n{ex.Message}",
                "ZTrace Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Flat PSFs with a sidecar (or large captures such as crash leftovers)
    /// go through the index/preview path. Small unindexed files keep the
    /// immediate whole-file load shortcut.
    /// </summary>
    private static bool IsArchiveCandidate(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".psf",
                StringComparison.OrdinalIgnoreCase))
            return false;
        if (File.Exists(TraceArchiveIndexStore.IndexPathFor(path))) return true;
        try
        {
            return new FileInfo(path).Length >= 4L * 1024 * 1024;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private async Task OpenArchiveFileAsync(string path)
    {
        LoadBookmarksFor(path);
        AddRecentTrace(path);
            await ReviewArchiveAsync(path);
    }

    private void ClearArchiveNavigation()
    {
        _archiveSectionsPath = null;
        _archiveSections = null;
        _archiveSectionIndex = -1;
    }

    /// <summary>
    /// Returns an address-to-function resolver for the Percepio "fn" user
    /// events, or null when no ELF is configured/readable (raw addresses are
    /// then displayed unchanged).
    /// </summary>
    private static Func<ulong, string> LoadFunctionSymbols(string elfPath)
    {
        if (string.IsNullOrWhiteSpace(elfPath) || !File.Exists(elfPath))
            return null;
        try
        {
            return FunctionSymbols.Load(elfPath).Resolve;
        }
        catch
        {
            return null;
        }
    }

    private void ApplyTrace(DemoTrace trace, int warningCount,
        bool live = false, double? timeOrigin = null,
        double? timeEnd = null)
    {
        var previousSelections = _traceDoc.Viewer.Selections.ToList();
        _trace = trace;
        _traceIsLive = live;
        ApplyActorColors();
        double displayOrigin = timeOrigin ?? _trace.Start;
        double displayEnd = timeEnd ?? _trace.End;
        TraceFormat.Configure(displayOrigin, displayEnd,
            _trace.TickSeconds, _trace.RecordStamps);
        if (!live || !_liveViewInitialized)
        {
            // A custom relative-zero belongs to the previous trace/session;
            // make a newly opened file or live session start at its own
            // earliest retained event.
            TraceFormat.CustomOffset = displayOrigin;
        }
        // Apply the retained filter selection to the freshly projected
        // actors before the canvas reads their Visible flags.
        _filter.SetTrace(_trace);
        // Live snapshots must not snap the user's zoom/pan back on every
        // refresh; only the first live snapshot initializes the view.
        _traceDoc.Viewer.UpdateTrace(_trace,
            preserveView: live && _liveViewInitialized);
        if (timeOrigin.HasValue && timeEnd.HasValue)
            _traceDoc.Viewer.SetArchiveTimeRange(displayOrigin, displayEnd);
        else
            _traceDoc.Viewer.SetArchiveTimeRange(null, null);
        _traceDoc.Viewer.SetFieldConfig(_layoutSettings.Fields);
        _traceDoc.NavigationBar.SetTrace(_trace);
        _cpuDoc.Panel.UpdateTrace(_trace, preserveState: live);
        _stackDoc.Panel.UpdateTrace(_trace, live);
        _graphsDoc.Panel.UpdateTrace(_trace, preserveState: live);
        _blockingDoc.UpdateTrace(_trace, preserveState: live);
        _serviceCallDoc.UpdateTrace(_trace, preserveState: live);
        _serviceBlockDoc.UpdateTrace(_trace, preserveState: live);
        _eventIntensityDoc.UpdateTrace(_trace, preserveState: live);
        _contextSwitchDoc.UpdateTrace(_trace, preserveState: live);
        _communicationDoc.UpdateTrace(_trace, preserveState: live);
        _objectUtilizationDoc.UpdateTrace(_trace, preserveState: live);
        _heapDoc.UpdateTrace(_trace, preserveState: live);
        _priorityDoc.UpdateTrace(_trace, preserveState: live);
        _signalDoc.UpdateTrace(_trace, preserveState: live);
        _dockedLegend.SetTrace(_trace);
        _warningsDoc.SetTrace(_trace);
        _traceDetailsDoc.SetTrace(_trace, _bookmarks);
        _viewPortDoc.SetTrace(_trace);
        _userEventLog.SetTrace(_trace);
        _objectListDoc.SetTrace(_trace);
        _objectHistoryDoc.SetTrace(_trace);
        _performedEvents.SetTrace(_trace);
        _eventLog.SetTrace(_trace, live);
        if (_overviewForm != null && !_overviewForm.IsDisposed)
        {
            _overviewForm.SetTrace(_trace, _bookmarks);
        }
        if (!live && _statisticsReport != null &&
            !_statisticsReport.IsDisposed)
        {
            _statisticsReport.SetTrace(_trace, _bookmarks);
        }
        if (_finder != null && !_finder.IsDisposed)
        {
            _finder.SetTrace(_trace);
        }
        if (_quickFinder != null && !_quickFinder.IsDisposed)
        {
            _quickFinder.SetTrace(_trace);
        }
        _actorInfo.SetTrace(_trace);
        _selection.UpdateSelection(null, _trace);
        _actorInfo.UpdateSelection(null, _trace);
        if (live && previousSelections.Count > 0)
        {
            _traceDoc.Viewer.RestoreSelections(previousSelections);
        }

        if (live)
        {
            if (!_liveViewInitialized)
            {
                _traceDoc.Viewer.WindowSeconds = 1.0;
                _traceDoc.Viewer.Follow = true;
                _liveViewInitialized = true;
            }
        }
        else
        {
            _liveViewInitialized = false;
            double duration = _trace.End - _trace.Start;
            if (duration > 1.5)
            {
                double start = _trace.Start +
                    Math.Min(4.0, duration * 0.25);
                _traceDoc.Viewer.SetView(start, start + 1.0);
            }
            else
            {
                _traceDoc.Viewer.Fit();
            }
        }
        SyncWindowCombo();
        SyncTimeMenus();
        UpdateActorVisibility();
        Text = "ZTrace Studio - " + _trace.Name;
        _status.Text = $"{_trace.Name}  ·  {_trace.Actors.Count} actors  ·  " +
                       $"{_trace.Events.Count} events  ·  " +
                       $"{_trace.ContextSwitches.Count} context switches" +
                       (warningCount > 0 ? $"  ·  {warningCount} warnings" : "");
        _traceDoc.Viewer.Invalidate();
        _cpuDoc.Panel.Invalidate();
    }

    public void StartLive() => ConnectLiveAsync();

    /// <summary>
    /// One-run live override from --elf: resolve _SEGGER_RTT from the same
    /// zephyr.elf that was flashed. The override is not persisted to
    /// live-settings.json; the normal Live Configuration remains untouched.
    /// </summary>
    public void ApplyLiveElfOverride(string elfPath)
    {
        if (string.IsNullOrWhiteSpace(elfPath)) return;
        _liveSettings = (_liveSettings ?? new LiveSettings()).Clone();
        _liveSettings.FirmwareElf = Path.GetFullPath(elfPath);
        _liveSettings.RttAddress = "auto";
    }

    private void ShowLiveConfiguration()
    {
        using var dialog = new LiveConfigurationForm(_liveSettings);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ApplyLiveSettings(dialog.Settings);
    }

    /// <summary>
    /// Stores the Live Configuration dialog result. An active connection
    /// keeps its current host/port until the next Connect Live.
    /// </summary>
    private void ApplyLiveSettings(LiveSettings settings)
    {
        if (settings == null) return;
        _liveSettings = settings.Clone();
        LiveSettingsStore.Save(_liveSettings);
        _status.Text = "Live configuration saved" +
            (_live != null ? " (takes effect on next connection)" : "");
    }

    private async void ConnectLiveAsync()
    {
        if (_live != null || _connecting) return;
        ClearArchiveNavigation();
        DropLiveIndexer();
        _liveUpdateEpoch++;
        _pendingLiveUpdate = null;
        _connecting = true;
        _cancelConnect = false;
        LoadBookmarksFor(null);
        _connectButton.Enabled = false;
        if (_connectMenuItem != null) _connectMenuItem.Enabled = false;
        _status.Text = "Starting OpenOCD RTT server...";
        try
        {
            LiveSettings settings = (_liveSettings ?? new LiveSettings())
                .Clone();
            _activeLiveSettings = settings;
            string captureDirectory = ResolveCaptureDirectory(settings);
            var start = await Task.Run(() =>
                OpenOcdRunner.EnsureRunning(settings));
            if (_cancelConnect || IsDisposed)
            {
                // Disconnect/close won the race with the OpenOCD start; the
                // session must not come up after the user cancelled it.
                try { start.Process?.Kill(); } catch { }
                return;
            }
            _openOcd = start.Process;
            _live = new RttLiveSession(
                Math.Max(2, settings.BufferMb) * 1024 * 1024,
                LoadFunctionSymbols(settings.FirmwareElf));
            _live.Updated += Live_Updated;
            _live.Status += Live_Status;
            if (!string.IsNullOrWhiteSpace(captureDirectory))
            {
                // The archive starts on the first valid PSF header and keeps
                // writing raw stream bytes even when the live in-memory view
                // trims its 4 MB tail.
                _live.EnableAutoRecording(captureDirectory);
            }
            _live.Connect(settings.Host, settings.Port);
            _disconnectButton.Enabled = true;
            // Only supervise an OpenOCD instance this app started.
            if (_openOcd != null) _openOcdWatchdog.Start();
            _status.Text = $"Live RTT {settings.Host}:{settings.Port} · " +
                           "waiting for PSF data" +
                           (captureDirectory == null
                               ? "  (auto archive disabled)"
                               : "");
        }
        catch (Exception ex)
        {
            _live?.Dispose();
            _live = null;
            _activeLiveSettings = null;
            if (_cancelConnect || IsDisposed)
            {
                if (!IsDisposed) _status.Text = "Live connect cancelled";
                return;
            }
            _status.Text = "Live connect failed";
            MessageBox.Show(this,
                "Could not start live RTT:\n" + ex.Message,
                "ZTrace Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _connecting = false;
            _cancelConnect = false;
            if (!IsDisposed)
            {
                _connectButton.Enabled = _live == null;
                if (_connectMenuItem != null)
                    _connectMenuItem.Enabled = _live == null;
            }
        }
    }

    /// <summary>
    /// Resolves the always-on capture folder. If none is configured, asks once
    /// and remembers it. The PSF and its future sidecar index/preview files
    /// stay in this same folder (normally the HDD that owns the trace).
    /// </summary>
    private string ResolveCaptureDirectory(LiveSettings settings)
    {
        string dir = (settings.CaptureDirectory ?? "").Trim();
        if (dir.Length == 0)
        {
            string initial = "";
            if (!string.IsNullOrWhiteSpace(_trace?.SourcePath))
                initial = Path.GetDirectoryName(_trace.SourcePath) ?? "";
            if (initial.Length == 0 &&
                !string.IsNullOrWhiteSpace(settings.FirmwareElf))
                initial = Path.GetDirectoryName(settings.FirmwareElf) ?? "";
            using var dialog = new FolderBrowserDialog
            {
                Description = "Folder for the automatic live PSF archive " +
                    "(the same folder will hold its sidecar files)",
                ShowNewFolderButton = true,
            };
            if (initial.Length > 0 && Directory.Exists(initial))
                dialog.SelectedPath = initial;
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                _status.Text = "No capture folder selected; full history " +
                               "will not be saved";
                return null;
            }
            dir = dialog.SelectedPath.Trim();
            settings.CaptureDirectory = dir;
            _liveSettings.CaptureDirectory = dir;
            LiveSettingsStore.Save(_liveSettings);
        }
        try
        {
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not use the capture folder:\n" + ex.Message +
                "\n\n" + dir,
                "ZTrace Studio", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
    }

    private async Task CheckOpenOcdAsync()
    {
        if (_live == null || _openOcd == null || _restartingOpenOcd) return;
        if (!_openOcd.HasExited) return;

        _restartingOpenOcd = true;
        _openOcd = null;
        _status.Text = "OpenOCD exited · restarting...";
        try
        {
            LiveSettings active = _activeLiveSettings ?? _liveSettings;
            var start = await Task.Run(() =>
                OpenOcdRunner.EnsureRunning(active));
            if (_live == null)
            {
                try { start.Process?.Kill(); } catch { }
                return;
            }
            _openOcd = start.Process;
            if (_openOcd == null)
            {
                _openOcdWatchdog.Stop();
            }
            _status.Text = "OpenOCD restarted · reconnecting RTT";
        }
        catch (Exception ex)
        {
            _status.Text = "OpenOCD restart failed: " + ex.Message;
        }
        finally
        {
            _restartingOpenOcd = false;
        }
    }

    private void Live_Updated(object sender, LiveTraceUpdate update)
    {
        if (!IsHandleCreated || IsDisposed) return;
        // A slow repaint must not build a queue of stale snapshots: keep only
        // the newest update and let one UI callback drain it.
        _pendingLiveUpdate = update;
        if (_liveUpdateQueued) return;
        _liveUpdateQueued = true;
        int updateEpoch = _liveUpdateEpoch;
        TryBeginInvoke(new Action(() =>
        {
            _liveUpdateQueued = false;
            LiveTraceUpdate latest = _pendingLiveUpdate;
            _pendingLiveUpdate = null;
            if (IsDisposed || _live == null || latest == null ||
                updateEpoch != _liveUpdateEpoch) return;
            ApplyTrace(latest.Result.Trace, latest.Result.Warnings.Count,
                live: true);
            SyncLiveIndexer();
            _status.Text = $"Live RTT · {latest.Result.RecordCount} records · " +
                           $"{latest.Result.Trace.Actors.Count} actors · " +
                           $"{latest.Result.Trace.Events.Count} events · " +
                           $"{latest.Bytes / 1024} KB" +
                           (latest.Result.Warnings.Count > 0
                               ? $" · {latest.Result.Warnings.Count} warnings"
                               : "");
        }));
    }

    /// <summary>
    /// Keeps a background index builder in step with the current auto-archive
    /// file. The path appears after the first parsed header; if the file is
    /// not readable yet the next live update retries.
    /// </summary>
    private void SyncLiveIndexer()
    {
        string path = _live?.LastRecordingPath;
        if (string.IsNullOrWhiteSpace(path)) return;
        if (path == _liveIndexerPath && _liveIndexer != null) return;
        if (_liveIndexer != null)
        {
            _liveIndexer.Dispose();
            _liveIndexer = null;
            _liveIndexerPath = null;
        }
        TraceArchiveLiveIndexer indexer = TraceArchiveLiveIndexer.TryStart(path);
        if (indexer == null) return;
        _liveIndexer = indexer;
        _liveIndexerPath = path;
    }

    private void DropLiveIndexer()
    {
        try { _liveIndexer?.Dispose(); } catch { }
        _liveIndexer = null;
        _liveIndexerPath = null;
    }

    private void TryBeginInvoke(Action action)
    {
        try
        {
            BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // Form is closing.
        }
    }

    private void Live_Status(object sender, string message)
    {
        if (!IsHandleCreated || IsDisposed) return;
        try
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                _status.Text = message;
                // Auto archive starts on the first PSF header and may stop on
                // a reconnect; keep the Record indicator in sync with it.
                if (_live != null) SetRecordingUi(_live.IsRecording);
            }));
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void DisconnectLive(bool reviewArchive = true)
    {
        if (_connecting)
        {
            // Cancel the pending OpenOCD/session start; ConnectLiveAsync
            // kills the process it just started and resets the UI.
            _cancelConnect = true;
            _status.Text = "Cancelling live connection...";
            return;
        }
        _openOcdWatchdog.Stop();
        _restartingOpenOcd = false;
        ClearArchiveNavigation();
        // Invalidate a queued Live_Updated callback from the closing session
        // so it cannot later replace a loaded archive section with a stale tail.
        _liveUpdateEpoch++;
        _pendingLiveUpdate = null;
        string archivePath = null;
        if (_live != null)
        {
            archivePath = _live.LastRecordingPath;
            // Keep the last stream so Save Trace As still works after
            // disconnecting.
            _rawTraceBytes = _live.GetSnapshot() ?? _rawTraceBytes;
            // Must happen before StopRecording/Dispose: a final read chunk
            // must not re-arm auto recording after the user stopped.
            _live.DisableAutoRecording();
            if (_live.IsRecording)
            {
                _live.StopRecording();
                SetRecordingUi(false);
            }
        }
        _live?.Dispose();
        _live = null;
        _activeLiveSettings = null;
        TraceArchiveLiveIndexer finishedIndexer = _liveIndexer;
        _liveIndexer = null;
        _liveIndexerPath = null;
        if (_openOcd != null)
        {
            try
            {
                if (!_openOcd.HasExited) _openOcd.Kill();
            }
            catch
            {
            }
            _openOcd = null;
        }
        _disconnectButton.Enabled = false;
        _connectButton.Enabled = true;
        if (_connectMenuItem != null) _connectMenuItem.Enabled = true;
        _status.Text = "Live stopped (trace remains on screen)";
        if (reviewArchive && !string.IsNullOrWhiteSpace(archivePath) &&
            File.Exists(archivePath))
        {
            _ = ReviewArchiveAsync(archivePath);
        }
        else
        {
            try { finishedIndexer?.Dispose(); } catch { }
        }
    }

    /// <summary>
    /// Post-disconnect archive replay entry. Sections are an internal loading
    /// unit only: there is no chooser. It immediately loads the section
    /// containing the previous view (the last section for a fresh live
    /// capture); adjacent sections then arrive automatically when the
    /// viewport reaches a boundary. The PSF is the source of truth; a
    /// malformed/failed section load never replaces the current trace.
    /// </summary>
    private async Task ReviewArchiveAsync(string archivePath)
    {
        try
        {
            _status.Text = "Preparing replay: " +
                           Path.GetFileName(archivePath) + " ...";
            TraceArchiveInfo info = await Task.Run(() =>
            {
                // Safety net: finalize every indexer thread still registered
                // for this PSF, not only the MainForm field captured at
                // Disconnect. Otherwise a surviving worker could overwrite
                // the complete index with a later partial snapshot.
                TraceArchiveLiveIndexer.FinishAllForPath(archivePath);
                return TraceArchive.ReadInfo(archivePath);
            });
            if (IsDisposed) return;
            _status.Text = "Loading full trace " +
                           Path.GetFileName(archivePath) + " ...";
            var options = new PsfLoadOptions
            {
                FunctionSymbols = LoadFunctionSymbols(_liveSettings.FirmwareElf),
                MaxEventLabels = int.MaxValue,
                MaxLogEntries = int.MaxValue,
            };
            PsfLoadResult result = await Task.Run(() =>
                PsfTraceLoader.Load(archivePath, options));
            if (IsDisposed) return;
            _rawTraceBytes = result.RawBytes;
            ApplyTrace(result.Trace, result.Warnings.Count);
            ClearArchiveNavigation();
            _status.Text = "Full trace · " + result.Trace.Name + " · " +
                           result.RecordCount.ToString("N0") + " records";
        }
        catch (Exception ex)
        {
            _status.Text = "Archive preview failed";
            if (!IsDisposed)
            {
                MessageBox.Show(this,
                    "Could not open the archive:\n" + ex.Message,
                    "ZTrace Studio", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
    }

    private static int ChooseDefaultArchiveSection(TraceArchiveInfo info,
        double preferredSeconds)
    {
        if (info.Sections.Count == 0) return -1;
        int selected = info.Sections.Count - 1;
        if (double.IsNaN(preferredSeconds) || double.IsInfinity(preferredSeconds))
            return selected;
        for (int i = 0; i < info.Sections.Count; i++)
        {
            TraceSection section = info.Sections[i];
            if (preferredSeconds < section.StartSeconds) break;
            if (preferredSeconds <= section.EndSeconds)
            {
                selected = i;
                break;
            }
        }
        return selected;
    }

    private async Task LoadArchiveSectionAsync(string archivePath,
        List<TraceSection> sections, int index, bool paging = false,
        double? seekSeconds = null)
    {
        if (sections == null || index < 0 || index >= sections.Count) return;
        TraceSection section = sections[index];
        double originalWindow = _traceDoc.Viewer.WindowSeconds;
        int originalIndex = _archiveSectionIndex;
        _archiveSectionLoading = true;
        try
        {
            _status.Text = "Loading replay range " + section.RangeText + " ...";
            var functionSymbols = LoadFunctionSymbols(_liveSettings.FirmwareElf);
            PsfLoadResult result = await Task.Run(() => TraceArchive.LoadSection(
                archivePath, section.StartSeconds, section.EndSeconds,
                functionSymbols));
            if (IsDisposed) return;

            result.Trace.Name = Path.GetFileName(archivePath);
            _rawTraceBytes = null;
            ApplyTrace(result.Trace, result.Warnings.Count,
                timeOrigin: sections[0].StartSeconds,
                timeEnd: sections[sections.Count - 1].EndSeconds);
            _archiveSectionsPath = archivePath;
            _archiveSections = sections;
            _archiveSectionIndex = index;
            if (seekSeconds.HasValue)
            {
                double seekWindow = originalWindow;
                double maxSeekStart = Math.Max(result.Trace.Start,
                    result.Trace.End - seekWindow);
                double seekStart = Math.Max(result.Trace.Start,
                    Math.Min(maxSeekStart, seekSeconds.Value));
                double seekEnd = Math.Min(result.Trace.End,
                    seekStart + seekWindow);
                if (seekEnd > seekStart)
                    _traceDoc.Viewer.SetView(seekStart, seekEnd);
            }
            else if (paging && originalIndex >= 0 && index != originalIndex)
            {
                // Continue at the same visual edge: entering the next section
                // shows its beginning; going backwards shows its tail.
                double window = originalWindow;
                double viewStart, viewEnd;
                if (index > originalIndex)
                {
                    viewStart = result.Trace.Start;
                    viewEnd = Math.Min(result.Trace.End,
                        result.Trace.Start + window);
                }
                else
                {
                    viewEnd = result.Trace.End;
                    viewStart = Math.Max(result.Trace.Start,
                        result.Trace.End - window);
                }
                if (viewEnd > viewStart)
                    _traceDoc.Viewer.SetView(viewStart, viewEnd);
            }
            else if (!paging)
            {
                // The archive time axis is global, so NormalizeWindow no
                // longer clamps a fresh section view to that section by itself.
                // Start a fresh replay at the whole of its anchor section.
                _traceDoc.Viewer.SetView(result.Trace.Start, result.Trace.End);
            }
            _status.Text = "Replay " + section.RangeText + " · " +
                           result.RecordCount.ToString("N0") + " records · " +
                           result.LabelCount.ToString("N0") + " labels · " +
                           result.Warnings.Count + " warnings";
        }
        catch (Exception ex)
        {
            _status.Text = "Replay range load failed";
            if (!IsDisposed)
            {
                MessageBox.Show(this,
                    "Could not load the archive replay range:\n" + ex.Message,
                    "ZTrace Studio", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _archiveSectionLoading = false;
        }
    }

    /// <summary>
    /// Single coverage gate for archive replay. Every viewport mutation ends
    /// here: load the whole PSF when the requested window is wider than the
    /// loaded section, jump to the section under the viewport for long jumps,
    /// or page one adjacent section for an edge gesture. The viewer's time
    /// axis stays global; it never treats the section as the full trace.
    /// </summary>
    private void EnsureReplayCoverageForView()
    {
        if (_traceIsLive || _archiveSectionLoading || _archiveFullLoading ||
            _trace == null || _archiveSections == null ||
            _archiveSections.Count < 2 ||
            string.IsNullOrWhiteSpace(_archiveSectionsPath)) return;
        var view = _traceDoc.Viewer.ViewRange;
        double window = _traceDoc.Viewer.WindowSeconds;
        double span = _trace.End - _trace.Start;
        if (window > span + 1e-9)
        {
            _ = LoadFullArchiveAsync();
            return;
        }
        double margin = window / 5.0;
        if (view.Start >= _trace.End + margin - 1e-9 ||
            view.End <= _trace.Start - margin + 1e-9)
        {
            // A GoTo/search/bookmark jump landed wholly in another time
            // region (not a boundary gesture). Global navigation needs the
            // global timeline: load the whole PSF once and keep the exact
            // requested view, instead of hopping section-to-section.
            _ = LoadFullArchiveAsync();
            return;
        }
        if (view.Start < _trace.Start - margin + 1e-9)
            RequestAdjacentArchiveSection(-1);
        else if (view.End > _trace.End + margin - 1e-9)
            RequestAdjacentArchiveSection(1);
    }

    /// <summary>
    /// Zooming out past the current section needs more data than one section
    /// holds. Load the whole PSF once, then let the normal full-trace viewer
    /// own zoom, measurement, and the scrollbar. This keeps the user-facing
    /// time axis global instead of implicitly snapping back to the section.
    /// </summary>
    private async Task LoadFullArchiveAsync()
    {
        if (_archiveFullLoading || _traceIsLive || _archiveSections == null ||
            string.IsNullOrWhiteSpace(_archiveSectionsPath)) return;
        string path = _archiveSectionsPath;
        _archiveFullLoading = true;
        try
        {
            _status.Text = "Loading full trace " + Path.GetFileName(path) + " ...";
            var options = new PsfLoadOptions
            {
                FunctionSymbols = LoadFunctionSymbols(_liveSettings.FirmwareElf),
                MaxEventLabels = int.MaxValue,
                MaxLogEntries = int.MaxValue,
            };
            PsfLoadResult result = await Task.Run(() =>
                PsfTraceLoader.Load(path, options));
            if (IsDisposed) return;
            double wantWindow = _traceDoc.Viewer.WindowSeconds;
            double wantStart = _traceDoc.Viewer.ViewStart;
            _rawTraceBytes = result.RawBytes;
            ApplyTrace(result.Trace, result.Warnings.Count);
            ClearArchiveNavigation();
            double total = result.Trace.End - result.Trace.Start;
            double window = Math.Min(wantWindow, total);
            double start = Math.Max(result.Trace.Start,
                Math.Min(wantStart, result.Trace.End - window));
            _traceDoc.Viewer.SetView(start, start + window);
            _status.Text = "Full trace · " + result.Trace.Name + " · " +
                           result.RecordCount.ToString("N0") + " records";
        }
        catch (Exception ex)
        {
            _status.Text = "Full trace load failed";
            if (!IsDisposed)
            {
                MessageBox.Show(this,
                    "Could not load the full trace:\n" + ex.Message,
                    "ZTrace Studio", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _archiveFullLoading = false;
        }
    }

    /// <summary>
    /// The replay scrollbar represents the whole archive, not the currently
    /// loaded section. A drag can therefore land outside the loaded section;
    /// load the section containing that absolute time and keep the thumb at
    /// the requested position.
    /// </summary>
    private void RequestArchiveTime(double time)
    {
        if (_traceIsLive || _archiveSectionLoading || _archiveFullLoading ||
            _trace == null ||
            _archiveSections == null || _archiveSections.Count == 0 ||
            string.IsNullOrWhiteSpace(_archiveSectionsPath) ||
            double.IsNaN(time) || double.IsInfinity(time))
            return;
        int index = -1;
        for (int i = 0; i < _archiveSections.Count; i++)
        {
            TraceSection s = _archiveSections[i];
            if (time < s.StartSeconds - 1e-9) break;
            if (time < s.EndSeconds - 1e-9 || i == _archiveSections.Count - 1)
            {
                index = i;
                break;
            }
        }
        if (index < 0) return;
        double window = _traceDoc.Viewer.WindowSeconds;
        if (index == _archiveSectionIndex)
        {
            double maxStart = Math.Max(_trace.Start, _trace.End - window);
            double start = Math.Max(_trace.Start, Math.Min(maxStart, time));
            double end = Math.Min(_trace.End, start + window);
            if (end > start) _traceDoc.Viewer.SetView(start, end);
            return;
        }
        _ = LoadArchiveSectionAsync(_archiveSectionsPath, _archiveSections,
            index, paging: true, seekSeconds: time);
    }

    private void RequestAdjacentArchiveSection(int direction)
    {
        if (_traceIsLive || _archiveSectionLoading || _archiveFullLoading ||
            _archiveSections == null ||
            string.IsNullOrWhiteSpace(_archiveSectionsPath))
            return;
        int next = _archiveSectionIndex + direction;
        if (next < 0 || next >= _archiveSections.Count) return;
        _ = LoadArchiveSectionAsync(_archiveSectionsPath, _archiveSections,
            next, paging: true);
    }

    private void SaveTraceAs()
    {
        byte[] data = _live != null ? _live.GetSnapshot() : _rawTraceBytes;
        if (data == null || data.Length == 0)
        {
            _status.Text = _traceIsLive
                ? "Save Trace As: live trace has no retained PSF data"
                : "Save Trace As: this trace was not loaded from PSF data";
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "Percepio trace (*.psf;*.psfs)|*.psf;*.psfs|" +
                     "All files (*.*)|*.*",
            DefaultExt = "psf",
            FileName = _trace?.Name ?? "trace.psf",
            Title = "Save trace as",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            File.WriteAllBytes(dialog.FileName, data);
            _status.Text = $"Saved {data.Length / 1024} KB to " +
                           Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not save trace:\n" + ex.Message,
                "ZTrace Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ExportActorData()
    {
        if (_trace == null)
        {
            _status.Text = "Export Actor Data: no trace loaded";
            return;
        }
        using var dialog = new ExportActorDataForm(_trace);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        string baseName = Path.GetFileNameWithoutExtension(_trace.Name);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "trace";
        using var save = new SaveFileDialog
        {
            Filter = "Text document (*.txt)|*.txt|All files (*.*)|*.*",
            DefaultExt = "txt",
            FileName = baseName + "_actordata.txt",
            Title = "Export Actor Data",
            AddExtension = true,
        };
        if (save.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            UseWaitCursor = true;
            ActorDataExportResult result = ActorDataExporter.Export(
                save.FileName, dialog.SelectedActors,
                dialog.TabSeparated, dialog.IncludeStatistics);
            _status.Text = $"Exported {result.ActorCount} actors / " +
                           $"{result.InstanceCount} instances to " +
                           Path.GetFileName(save.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not export Actor Data:\n" + ex.Message,
                "ZTrace Studio", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private void ExportEventLog()
    {
        if (_trace == null) return;
        string baseName = Path.GetFileNameWithoutExtension(_trace.Name);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "trace";
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv|Text (*.txt)|*.txt",
            DefaultExt = "csv",
            FileName = baseName + "-events.csv",
            Title = "Export Event Log",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            UseWaitCursor = true;
            int count = _eventLog.Export(dialog.FileName);
            _status.Text = $"Exported {count} events to " +
                           Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not export Event Log:\n" + ex.Message,
                "ZTrace Studio", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private void ToggleRecording()
    {
        if (_live == null)
        {
            _status.Text = "Recording needs a live RTT connection";
            return;
        }

        if (_live.IsRecording)
        {
            _live.StopRecording();
            SetRecordingUi(false);
            _status.Text = "Recording stopped";
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "Percepio trace (*.psf)|*.psf|All files (*.*)|*.*",
            DefaultExt = "psf",
            FileName = $"trace_{DateTime.Now:yyyyMMdd_HHmmss}.psf",
            Title = "Record live trace",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            _live.StartRecording(dialog.FileName);
            SetRecordingUi(true);
            _status.Text = "Recording to " + Path.GetFileName(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Could not start recording:\n" + ex.Message,
                "ZTrace Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SetRecordingUi(bool recording)
    {
        if (_recordButton == null) return;
        _recordButton.Text = recording ? "Stop Rec" : "Record";
        _recordButton.Checked = recording;
    }

    private void RebuildActorMenu()
    {
        if (_actorsButton == null || _trace == null) return;
        _actorsButton.DropDownItems.Clear();
        foreach (var actor in _trace.Actors.OrderByDescending(a => a.Priority))
        {
            var item = new ToolStripMenuItem(actor.Name)
            {
                Checked = actor.Visible,
                CheckOnClick = false,
            };
            item.Click += (_, _) =>
            {
                actor.Visible = !actor.Visible;
                UpdateActorVisibility();
                _eventLog.RefreshView();
            };
            _actorsButton.DropDownItems.Add(item);
        }
        _actorsButton.DropDownItems.Add(new ToolStripSeparator());
        var showAll = new ToolStripMenuItem("Show All Actors");
        showAll.Click += (_, _) =>
        {
            foreach (var actor in _trace.Actors) actor.Visible = true;
            UpdateActorVisibility();
            _eventLog.RefreshView();
        };
        _actorsButton.DropDownItems.Add(showAll);
        _actorsButton.DropDownItems.Add(new ToolStripMenuItem(
            "Select Actors", null, (_, _) => ShowSelectActors()));
    }

    private void ShowSelectActors()
    {
        if (_trace == null) return;
        using var dialog = new SelectActorsForm(_trace.Actors);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ApplyActorSelection(dialog.SelectedActors);
    }

    /// <summary>
    /// Applies the Select Actors dialog result to every actor's Visible flag
    /// and mirrors it into the Filter panel, legend and menu count.
    /// </summary>
    private void ApplyActorSelection(IEnumerable<TraceActor> selected)
    {
        if (_trace == null) return;
        // The modal dialog can sit open while a live refresh replaces every
        // TraceActor object; match the saved selection by name, not by the
        // stale references captured when the dialog opened.
        var visible = new HashSet<string>(
            (selected ?? Enumerable.Empty<TraceActor>())
                .Where(a => a != null && a.Name != null)
                .Select(a => a.Name),
            StringComparer.Ordinal);
        foreach (TraceActor actor in _trace.Actors)
        {
            actor.Visible = visible.Contains(actor.Name);
        }
        UpdateActorVisibility();
        _eventLog.RefreshView();
        _status.Text = _trace.Actors.Count(a => a.Visible) +
                       " actor(s) selected";
    }

    private void ApplyActorColors()
    {
        if (_trace == null) return;
        TraceActorColorScheme.Apply(_trace, _layoutSettings.ColorStyle,
            _layoutSettings.ActorColors);
    }

    private void UpdateActorVisibility()
    {
        if (_trace == null) return;
        // Lane-header and Actors-menu toggles land here; mirror them into
        // the Filter panel and its retained hidden-name set.
        _filter.SyncActorChecks();
        int hidden = _trace.Actors.Count(a => !a.Visible);
        if (_actorsButton != null)
        {
            _actorsButton.Text = hidden > 0
                ? $"Actors ({hidden} hidden)"
                : "Actors";
        }
        _traceDoc.Viewer.Invalidate();
        _cpuDoc.Panel.Invalidate();
        _dockedLegend.RefreshActors();
    }

    private void ApplyWindowPreset(bool remember = false)
    {
        if (_syncing) return;
        string text = _windowCombo.Text;
        if (!TryParseSpan(text, out double seconds)) return;
        if (remember) RememberZoomPreset(text);
        _traceDoc.Viewer.SetWindowLengthPreservingStart(seconds);
        SyncWindowCombo();
    }

    private void AddZoomPresetItem(string preset)
    {
        preset = (preset ?? "").Trim();
        if (preset.Length == 0) return;
        foreach (object item in _windowCombo.Items)
        {
            if (string.Equals(Convert.ToString(item), preset,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        _windowCombo.Items.Add(preset);
    }

    /// <summary>
    /// Remembers a user-typed Zoom Preset in settings.json. The five built-in
    /// tick presets are not duplicated; at most 20 user entries are kept.
    /// </summary>
    private void RememberZoomPreset(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        foreach (object item in _windowCombo.Items)
        {
            if (string.Equals(Convert.ToString(item), text,
                    StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        _layoutSettings.ZoomPresets ??= new List<string>();
        if (_layoutSettings.ZoomPresets.Count >= 20)
        {
            string oldest = _layoutSettings.ZoomPresets[0];
            _layoutSettings.ZoomPresets.RemoveAt(0);
            _windowCombo.Items.Remove(oldest);
        }
        _windowCombo.Items.Add(text);
        _layoutSettings.ZoomPresets.Add(text);
        SaveUserSettings();
    }

    private void SyncWindowCombo()
    {
        _syncing = true;
        try
        {
            _windowCombo.Text = FormatWindow(
                _traceDoc.Viewer.WindowSeconds);
        }
        finally
        {
            _syncing = false;
        }
    }

    private static string FormatWindow(double seconds)
    {
        if (seconds < 0.001)
        {
            return (seconds * 1e6).ToString("0.###",
                CultureInfo.InvariantCulture) + " us";
        }
        if (seconds < 1)
        {
            return (seconds * 1e3).ToString("0.###",
                CultureInfo.InvariantCulture) + " ms";
        }
        return seconds.ToString("0.###", CultureInfo.InvariantCulture) +
            " s";
    }

    /// <summary>
    /// Parses a duration ("100 us" / "1 ms" / "10 s") or a raw tick count
    /// ("100", "1.000" with dot thousand separators), as the official Zoom
    /// Preset editor does.
    /// </summary>
    private bool TryParseSpan(string text, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim().ToLowerInvariant().Replace("µ", "u");
        double scale = 1;
        bool hasUnit = true;
        if (text.EndsWith("us", StringComparison.Ordinal))
        {
            scale = 1e-6;
            text = text.Substring(0, text.Length - 2);
        }
        else if (text.EndsWith("ms", StringComparison.Ordinal))
        {
            scale = 1e-3;
            text = text.Substring(0, text.Length - 2);
        }
        else if (text.EndsWith("s", StringComparison.Ordinal))
        {
            text = text.Substring(0, text.Length - 1);
        }
        else if (text.EndsWith("m", StringComparison.Ordinal))
        {
            scale = 60;
            text = text.Substring(0, text.Length - 1);
        }
        else
        {
            hasUnit = false;
        }

        if (!hasUnit)
        {
            string ticksText = text.Replace(".", "").Replace(",", "")
                .Trim();
            if (!long.TryParse(ticksText, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out long ticks) || ticks <= 0)
            {
                return false;
            }
            seconds = ticks * (_trace?.TickSeconds ?? 1e-6);
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double value))
        {
            return false;
        }
        seconds = value * scale;
        return seconds > 0;
    }

    public void StartHorizontal() => SetOrientation(false);

    public void OpenPath(string path) => OpenTraceFile(path);

    private void SetOrientation(bool vertical)
    {
        _traceDoc.Viewer.Vertical = vertical;
        _traceDoc.Text = vertical ? "Trace View - Vertical" : "Trace View - Horizontal";
        _traceDoc.TabText = _traceDoc.Text;
        _orientationCombo.SelectedIndex = vertical ? 0 : 1;
        _verticalItem.Checked = vertical;
        _horizontalItem.Checked = !vertical;
        _traceDoc.Viewer.Invalidate();
    }

    private void SetMode(TraceViewMode mode)
    {
        _traceDoc.Viewer.Mode = mode;
        _modeCombo.SelectedIndex = mode == TraceViewMode.Gantt ? 0 : 1;
        _ganttItem.Checked = mode == TraceViewMode.Gantt;
        _flatItem.Checked = mode == TraceViewMode.Flat;
    }

    private void ZoomIn() => _traceDoc.Viewer.ZoomIn(animate: true);
    private void ZoomOut() => _traceDoc.Viewer.ZoomOut(animate: true);

    private void FitTrace()
    {
        if (!_traceIsLive && _archiveSections != null &&
            _archiveSections.Count > 1)
        {
            // Fit means the whole PSF, not just the loaded section. Widen the
            // viewport to the archive span; ViewChanged then upgrades the
            // replay to one full-trace model.
            _traceDoc.Viewer.WindowSeconds =
                _archiveSections[_archiveSections.Count - 1].EndSeconds -
                _archiveSections[0].StartSeconds;
            return;
        }
        _traceDoc.Viewer.Fit();
        SyncWindowCombo();
        _status.Text = $"Full trace  ·  {TraceFormat.Span(_trace.End - _trace.Start)}";
    }

    private void RebuildLayoutsMenu()
    {
        if (_layoutsMenu == null) return;
        _layoutsMenu.DropDownItems.Clear();
        var names = LayoutStore.ListLayouts();
        if (names.Count == 0)
        {
            _layoutsMenu.DropDownItems.Add(new ToolStripMenuItem(
                "(no saved layouts)") { Enabled = false });
            return;
        }
        foreach (string name in names)
        {
            string captured = name;
            var item = new ToolStripMenuItem(
                name, null, (_, _) => LoadNamedLayout(captured));
            item.Checked = string.Equals(name,
                _layoutSettings.DefaultLayoutName,
                StringComparison.OrdinalIgnoreCase);
            _layoutsMenu.DropDownItems.Add(item);
        }
    }

    private void ResetToDefaultLayout()
    {
        ApplyDefaultOrBuiltinLayout();
    }

    /// <summary>
    /// Loads the layout marked as default in the Manage Layouts dialog;
    /// falls back to the built-in composition when none is available.
    /// </summary>
    private void ApplyDefaultOrBuiltinLayout()
    {
        string name = _layoutSettings.DefaultLayoutName;
        if (!string.IsNullOrWhiteSpace(name) &&
            LoadDockLayout(d => LayoutStore.LoadLayout(name, d,
                ResolveContent)))
        {
            if (_layoutSettings.RememberLayout)
            {
                LayoutStore.SaveAutosave(_dock);
            }
            _status.Text = $"Default layout \"{name}\" applied";
            return;
        }
        ApplyDefaultLayout();
        _status.Text = string.IsNullOrWhiteSpace(name)
            ? "Default layout applied"
            : $"Default layout \"{name}\" not found; built-in layout applied";
        if (_layoutSettings.RememberLayout)
        {
            LayoutStore.SaveAutosave(_dock);
        }
    }

    private void ClearDefaultLayout()
    {
        if (string.IsNullOrWhiteSpace(_layoutSettings.DefaultLayoutName))
        {
            _status.Text = "No default layout is set";
            return;
        }
        string name = _layoutSettings.DefaultLayoutName;
        _layoutSettings.DefaultLayoutName = null;
        SaveUserSettings();
        RebuildLayoutsMenu();
        _manageLayoutsForm?.RefreshList();
        _status.Text = $"Cleared default layout \"{name}\"";
    }

    private void ShowManageLayouts()
    {
        // The dialog persists the shared settings object when it changes the
        // default layout; make sure it carries the current display options.
        PersistPreferences();
        if (_manageLayoutsForm == null || _manageLayoutsForm.IsDisposed)
        {
            _manageLayoutsForm = new ManageLayoutsForm(
                () => _dock, _layoutSettings);
            _manageLayoutsForm.LayoutsChanged += (_, _) =>
                RebuildLayoutsMenu();
            _manageLayoutsForm.FormClosed += (_, _) =>
                _manageLayoutsForm = null;
            _manageLayoutsForm.Show(this);
        }
        else
        {
            _manageLayoutsForm.Activate();
        }
    }

    private void LoadNamedLayout(string name)
    {
        if (!LoadDockLayout(d => LayoutStore.LoadLayout(name, d,
                ResolveContent)))
        {
            MessageBox.Show(this, "Unable to load layout", "Layout Error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            ApplyDefaultLayout();
            return;
        }
        _status.Text = "Layout loaded: " + name;
        if (_layoutSettings.RememberLayout)
        {
            LayoutStore.SaveAutosave(_dock);
        }
    }

    private void SaveNewLayout()
    {
        string name = LayoutNameDialog.Prompt(this, "Save New Layout",
            "New Layout");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = LayoutStore.Sanitize(name);
        if (!LayoutStore.SaveLayout(name, _dock))
        {
            MessageBox.Show(this, "Unable to save new layout",
                "Layout Error", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }
        if (_layoutSettings.RememberLayout)
        {
            LayoutStore.SaveAutosave(_dock);
        }
        RebuildLayoutsMenu();
        _manageLayoutsForm?.RefreshList();
        _status.Text = "Layout Saved";
    }

    private void ExportLayoutArchive()
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Export Layout",
            Filter = "Tracealyzer layout (*.layout)|*.layout|" +
                     "ZIP archive (*.zip)|*.zip",
            DefaultExt = "layout",
            AddExtension = true,
            FileName = "layout.layout",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!LayoutStore.SaveLayoutArchive(_dock, dialog.FileName))
        {
            MessageBox.Show(this, "Unable to export layout",
                "Layout Error", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }
        _status.Text = "Layout exported: " +
            Path.GetFileName(dialog.FileName);
    }

    private void ImportLayoutArchive()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Import Layout",
            Filter = "Tracealyzer layout (*.layout;*.zip)|" +
                     "*.layout;*.zip|All files (*.*)|*.*",
            DefaultExt = "layout",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string path = dialog.FileName;
        if (!LoadDockLayout(d => LayoutStore.LoadLayoutArchive(path, d,
                ResolveContent)))
        {
            MessageBox.Show(this, "Unable to import layout",
                "Layout Error", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }
        if (_layoutSettings.RememberLayout)
        {
            LayoutStore.SaveAutosave(_dock);
        }
        _status.Text = "Layout imported: " + Path.GetFileName(path);
    }

    private void ShowMeasureTool()
    {
        if (_measureTool == null || _measureTool.IsDisposed)
        {
            _measureTool = new MeasureToolForm(_traceDoc.Viewer);
            _measureTool.FormClosed += (_, _) => _measureTool = null;
            _measureTool.Show(this);
        }
        else
        {
            _measureTool.Activate();
            _measureTool.BringToFront();
        }
    }

    private void SetNavigationBarVisible(bool visible)
    {
        _traceDoc.NavigationBar.Visible = visible;
        _layoutSettings.ShowNavigationBar = visible;
        SaveUserSettings();
    }

    private void SetHideInactiveMode(HideInactiveMode mode)
    {
        _traceDoc.Viewer.HideInactiveActors = mode;
        SyncHideInactiveMenu();
    }

    private void SyncHideInactiveMenu()
    {
        if (_hideAlwaysItem == null) return;
        var mode = _traceDoc.Viewer.HideInactiveActors;
        _hideAlwaysItem.Checked = mode == HideInactiveMode.Always;
        _hideNeverItem.Checked = mode == HideInactiveMode.Never;
        _hideAutoItem.Checked = mode == HideInactiveMode.Auto;
    }

    private void SetDisplaySize(TraceDisplaySize size)
    {
        _traceDoc.Viewer.DisplaySize = size;
        SyncDisplayMenus();
    }

    private void SetFieldDisplayMode(TraceFieldDisplayMode mode)
    {
        _traceDoc.Viewer.FieldDisplayMode = mode;
        SyncDisplayMenus();
    }

    private void SetColorStyle(TraceColorStyle style)
    {
        _layoutSettings.ColorStyle = style;
        SaveUserSettings();
        ApplyActorColors();
        RefreshActorColors();
        SyncDisplayMenus();
        _status.Text = "Color scheme: " + style;
    }

    /// <summary>Repaints every view that derives colors from the actors.</summary>
    private void RefreshActorColors()
    {
        if (_trace == null) return;
        _traceDoc.Viewer.Invalidate();
        _cpuDoc.Panel.Invalidate();
        _stackDoc.Panel.Invalidate();
        _graphsDoc.Panel.Invalidate();
        _blockingDoc.Panel.Invalidate();
        _serviceCallDoc.Panel.Invalidate();
        _serviceBlockDoc.Panel.Invalidate();
        _eventIntensityDoc.Panel.Invalidate();
        _contextSwitchDoc.Panel.Invalidate();
        _priorityDoc.Panel.Invalidate();
        _objectUtilizationDoc.Panel.Invalidate();
        _heapDoc.Panel.Invalidate();
        _signalDoc.Panel.Invalidate();
        _eventLog.RefreshView();
        _actorInfo.SetTrace(_trace);
        _communicationDoc.UpdateTrace(_trace, preserveState: true);
        _dockedLegend.RefreshActors();
    }

    private void SyncDisplayMenus()
    {
        if (_displaySizeItems == null) return;
        var viewer = _traceDoc.Viewer;
        for (int i = 0; i < _displaySizeItems.Length; i++)
        {
            _displaySizeItems[i].Checked =
                (TraceDisplaySize)i == viewer.DisplaySize;
        }
        if (_ganttDisplayItem != null)
        {
            _ganttDisplayItem.Checked =
                viewer.FieldDisplayMode == TraceFieldDisplayMode.Gantt;
            _compactDisplayItem.Checked =
                viewer.FieldDisplayMode == TraceFieldDisplayMode.Compact;
        }
        if (_colorSchemeItems != null)
        {
            for (int i = 0; i < _colorSchemeItems.Length; i++)
            {
                _colorSchemeItems[i].Checked =
                    (TraceColorStyle)i == _layoutSettings.ColorStyle;
            }
        }
        if (_hotspotsItem != null)
        {
            _hotspotsItem.Checked = viewer.ShowEventHotspots;
        }
        if (_smallMarkersItem != null)
        {
            _smallMarkersItem.Checked = viewer.ShowSmallFragmentMarkers;
        }
    }

    private void SetTimeFormat(TimeFormatMode mode)
    {
        TraceFormat.Mode = mode;
        RefreshTimeDisplay();
    }

    private void SetTimeOffset(TimestampOffsetMode mode)
    {
        TraceFormat.OffsetMode = mode;
        RefreshTimeDisplay();
    }

    private void SyncTimeMenus()
    {
        if (_timeFormatItems != null)
        {
            for (int i = 0; i < _timeFormatItems.Length; i++)
            {
                _timeFormatItems[i].Checked =
                    (TimeFormatMode)i == TraceFormat.Mode;
            }
        }
        if (_timeOffsetItems != null)
        {
            bool offsetsAvailable =
                TraceFormat.Mode != TimeFormatMode.Order;
            for (int i = 0; i < _timeOffsetItems.Length; i++)
            {
                _timeOffsetItems[i].Checked =
                    (TimestampOffsetMode)i == TraceFormat.OffsetMode;
                // Official Event Index has no offset; the offset choices
                // are unavailable while it is selected.
                _timeOffsetItems[i].Enabled = offsetsAvailable;
            }
        }
    }

    /// <summary>Re-renders every view after a Time Format/Offset change.</summary>
    private void RefreshTimeDisplay()
    {
        SyncTimeMenus();
        _traceDoc.Viewer.Invalidate();
        _traceDoc.NavigationBar.Invalidate();
        _cpuDoc.Panel.Invalidate();
        _stackDoc.RefreshTimeFormat();
        _graphsDoc.RefreshTimeFormat();
        _blockingDoc.RefreshTimeFormat();
        _serviceCallDoc.RefreshTimeFormat();
        _serviceBlockDoc.RefreshTimeFormat();
        _eventIntensityDoc.RefreshTimeFormat();
        _contextSwitchDoc.RefreshTimeFormat();
        _communicationDoc.RefreshTimeFormat();
        _objectUtilizationDoc.RefreshTimeFormat();
        _heapDoc.RefreshTimeFormat();
        _priorityDoc.RefreshTimeFormat();
        _signalDoc.RefreshTimeFormat();
        _warningsDoc.RefreshTimeFormat();
        _traceDetailsDoc.RefreshTimeFormat();
        _viewPortDoc.RefreshPorts();
        _objectHistoryDoc.RefreshTimeFormat();
        _userEventLog.RefreshTimeFormat();
        _performedEvents.RefreshTimeFormat();
        _overviewForm?.RefreshTimeFormat();
        _eventLog.RefreshView();
        TraceSelectionEventArgs selection = _traceDoc.Viewer.Selection;
        _selection.UpdateSelections(_traceDoc.Viewer.Selections, _trace);
        _actorInfo.UpdateSelection(selection, _trace);
        if (_finder != null && !_finder.IsDisposed)
        {
            _finder.RefreshTimeFormat();
        }
        if (_quickFinder != null && !_quickFinder.IsDisposed)
        {
            _quickFinder.RefreshTimeFormat();
        }
        _measureTool?.RefreshTimeFormat();
        _bookmarkOrganizer?.RefreshList();
        if (selection?.Actor != null)
        {
            _status.Text = $"{selection.Actor.Name}  ·  " +
                TraceFormat.Clock(selection.Time) +
                (selection.Fragment == null ? "" :
                    $"  ·  {TraceFormat.Duration(
                        selection.Fragment.End - selection.Fragment.Start)}");
        }
        else if (selection?.Bookmark != null)
        {
            _status.Text = "Bookmark: " + selection.Bookmark.Name + "  ·  " +
                           TraceFormat.Clock(selection.Time);
        }
    }

    private static readonly Color[] ViewPortPalette =
    {
        Color.FromArgb(0x19, 0x3B, 0x8A),
        Color.FromArgb(0x6A, 0x1B, 0x9A),
        Color.FromArgb(0x00, 0x7A, 0x8A),
        Color.FromArgb(0xC6, 0x4A, 0x00),
        Color.FromArgb(0xB7, 0x1C, 0x1C),
        Color.FromArgb(0x2E, 0x7D, 0x32),
    };

    /// <summary>
    /// Collects the visible time range of every view for View Port
    /// Overview. Views sharing the same range are merged into one port.
    /// </summary>
    private IReadOnlyList<ViewPortInfo> BuildViewPorts()
    {
        var ports = new List<ViewPortInfo>();
        if (_trace == null) return ports;

        var entries = new List<PortEntry>();
        var traceRange = _traceDoc.Viewer.ViewRange;
        AddPort(entries, "Trace View", traceRange.Start, traceRange.End);
        AddPort(entries, "CPU Load Graphs", _cpuDoc.Panel.RangeStart,
            _cpuDoc.Panel.RangeEnd);
        AddPort(entries, "Stack Usage", _stackDoc.Panel.RangeStart,
            _stackDoc.Panel.RangeEnd);
        AddPort(entries, "Actor Instance Graphs",
            _graphsDoc.Panel.RangeStart, _graphsDoc.Panel.RangeEnd);
        AddPort(entries, "Blocking Time Graph",
            _blockingDoc.Panel.RangeStart, _blockingDoc.Panel.RangeEnd);
        AddPort(entries, "Service Call Intensity",
            _serviceCallDoc.Panel.RangeStart,
            _serviceCallDoc.Panel.RangeEnd);
        AddPort(entries, "Service Call Block Time",
            _serviceBlockDoc.Panel.RangeStart,
            _serviceBlockDoc.Panel.RangeEnd);
        AddPort(entries, "Event Intensity",
            _eventIntensityDoc.Panel.RangeStart,
            _eventIntensityDoc.Panel.RangeEnd);
        AddPort(entries, "Context Switch Intensity",
            _contextSwitchDoc.Panel.RangeStart,
            _contextSwitchDoc.Panel.RangeEnd);
        AddPort(entries, "Priority Changes", _priorityDoc.Panel.RangeStart,
            _priorityDoc.Panel.RangeEnd);
        AddPort(entries, "Memory Heap Utilization",
            _heapDoc.Panel.RangeStart, _heapDoc.Panel.RangeEnd);
        AddPort(entries, "User Event Signal Plot",
            _signalDoc.Panel.RangeStart, _signalDoc.Panel.RangeEnd);

        var groups = new List<PortEntry>();
        foreach (PortEntry entry in entries)
        {
            PortEntry group = groups.FirstOrDefault(candidate =>
                Math.Abs(candidate.Start - entry.Start) < 1e-9 &&
                Math.Abs(candidate.End - entry.End) < 1e-9);
            if (group == null)
            {
                group = new PortEntry
                {
                    Start = entry.Start,
                    End = entry.End,
                };
                groups.Add(group);
            }
            group.Names.Add(entry.Name);
        }

        for (int i = 0; i < groups.Count; i++)
        {
            PortEntry group = groups[i];
            string name = group.Names[0];
            if (group.Names.Count > 1)
            {
                name += " +" + (group.Names.Count - 1).ToString(
                    CultureInfo.InvariantCulture);
            }
            ports.Add(new ViewPortInfo
            {
                Name = name,
                Start = group.Start,
                End = group.End,
                Color = ViewPortPalette[i % ViewPortPalette.Length],
            });
        }
        return ports;
    }

    private static void AddPort(List<PortEntry> ports, string name,
        double start, double end)
    {
        if (double.IsNaN(start) || double.IsNaN(end) ||
            double.IsInfinity(start) || double.IsInfinity(end) ||
            end <= start)
        {
            return;
        }
        ports.Add(new PortEntry
        {
            Name = name,
            Start = start,
            End = end,
        });
    }

    private sealed class PortEntry
    {
        public string Name = "";
        public double Start;
        public double End;
        public readonly List<string> Names = new();
    }

    /// <summary>
    /// Official CPU Load Sync > Reset all views to default View Port:
    /// every analysis view returns to the full trace.
    /// </summary>
    private void ResetAllViewPorts()
    {
        if (_trace == null) return;
        _traceDoc.Viewer.Fit();
        _cpuDoc.Panel.FitToFull();
        _stackDoc.Panel.FitToFull();
        _eventIntensityDoc.Panel.FitToFull();
        _contextSwitchDoc.Panel.FitToFull();
        _communicationDoc.Panel.Fit();
        _graphsDoc.Panel.FitToFull();
        _heapDoc.Panel.FitToFull();
        _priorityDoc.Panel.FitToFull();
        _signalDoc.Panel.FitToFull();
        _status.Text = "All views reset to default View Port";
    }

    private void SetDynamicLegend(bool enabled)
    {
        _traceDoc.Viewer.ShowDynamicLegend = enabled;
        SyncLegendMenus();
    }

    private void ShowLegendLayoutDialog()
    {
        using var form = new LegendLayoutForm(
            _traceDoc.Viewer.ShowDynamicLegend);
        if (form.ShowDialog(this) == DialogResult.OK)
        {
            SetDynamicLegend(form.DynamicLegend);
        }
    }

    private void SyncLegendMenus()
    {
        bool enabled = _traceDoc.Viewer.ShowDynamicLegend;
        if (_dynamicLegendButton.Checked != enabled)
        {
            _dynamicLegendButton.Checked = enabled;
        }
        if (_dynamicLegendItem != null)
        {
            _dynamicLegendItem.Checked = enabled;
        }
    }

    /// <summary>Official e5: view area starts at the top Event Log row.</summary>
    private void SetViewAreaToLogTop()
    {
        if (_trace == null) return;
        if (_eventLog.TopRowTime is not double top) return;
        _traceDoc.Viewer.SetView(top,
            top + _traceDoc.Viewer.WindowSeconds);
    }

    /// <summary>Official e4: select the Event Log row at the view area start.</summary>
    private void GetViewAreaFromTrace()
    {
        _eventLog.SelectRowAtTime(_traceDoc.Viewer.ViewStart, true);
    }

    private void RebuildViewPresetsMenu()
    {
        _viewPresetsMenu.DropDownItems.Clear();
        _viewPresetsMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Save Current View...", null,
            (_, _) => SaveCurrentViewPreset()));
        _viewPresetsMenu.DropDownItems.Add(new ToolStripMenuItem(
            "Manage Presets...", null,
            (_, _) => ShowViewPresetManager()));
        if (_viewPresets.Count == 0) return;
        _viewPresetsMenu.DropDownItems.Add(new ToolStripSeparator());
        foreach (ViewPreset preset in _viewPresets
                     .OrderBy(p => p.Name,
                         StringComparer.OrdinalIgnoreCase))
        {
            var item = new ToolStripMenuItem(preset.Name);
            item.ToolTipText = TraceFormat.Clock(preset.Start) + " - " +
                               TraceFormat.Clock(preset.End);
            item.Click += (_, _) => ApplyViewPreset(preset);
            _viewPresetsMenu.DropDownItems.Add(item);
        }
    }

    private void SaveCurrentViewPreset()
    {
        var (start, end) = _traceDoc.Viewer.ViewRange;
        using var dialog = new ViewPresetNameForm(
            "Preset " + (_viewPresets.Count + 1),
            TraceFormat.Clock(start) + " - " + TraceFormat.Clock(end));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string name = dialog.PresetName;
        if (name.Length == 0) return;
        StoreViewPreset(new ViewPreset
        {
            Name = name,
            Start = start,
            End = end,
            Vertical = _traceDoc.Viewer.Vertical,
            Mode = _traceDoc.Viewer.Mode,
            TimeFormat = TraceFormat.Mode,
            TimeOffset = TraceFormat.OffsetMode,
        });
        _status.Text = "View preset saved: " + name;
    }

    private void StoreViewPreset(string name, double start, double end) =>
        StoreViewPreset(new ViewPreset
        {
            Name = name,
            Start = start,
            End = end,
        });

    private void StoreViewPreset(ViewPreset preset)
    {
        if (preset == null || string.IsNullOrWhiteSpace(preset.Name))
            return;
        _viewPresets.RemoveAll(p => string.Equals(p.Name, preset.Name,
            StringComparison.OrdinalIgnoreCase));
        _viewPresets.Add(preset);
        ViewPresetStore.Save(_viewPresets);
        if (_viewPresetManager != null &&
            !_viewPresetManager.IsDisposed)
        {
            _viewPresetManager.RefreshList();
        }
    }

    private void ApplyViewPreset(ViewPreset preset)
    {
        if (preset == null) return;
        if (preset.Vertical.HasValue)
            SetOrientation(preset.Vertical.Value);
        if (preset.Mode.HasValue) SetMode(preset.Mode.Value);
        if (preset.TimeFormat.HasValue)
            SetTimeFormat(preset.TimeFormat.Value);
        if (preset.TimeOffset.HasValue)
            SetTimeOffset(preset.TimeOffset.Value);
        _traceDoc.Viewer.SetView(preset.Start, preset.End);
        _status.Text = "View preset: " + preset.Name;
    }

    private void ShowViewPresetManager()
    {
        if (_viewPresetManager == null || _viewPresetManager.IsDisposed)
        {
            _viewPresetManager = new ViewPresetManagerForm(_viewPresets);
            _viewPresetManager.FormClosed += (_, _) =>
                _viewPresetManager = null;
            _viewPresetManager.Show(this);
        }
        else
        {
            _viewPresetManager.Activate();
            _viewPresetManager.RefreshList();
        }
    }

    private QuickFinderForm EnsureQuickFinder()
    {
        if (_quickFinder == null || _quickFinder.IsDisposed)
        {
            _quickFinder = new QuickFinderForm();
            _quickFinder.SetTrace(_trace);
            // The pin is a saved preference like the official
            // FinderPinnedByDefault; set it before listening so creation
            // does not write settings back.
            _quickFinder.Pinned = _layoutSettings.FinderPinnedByDefault;
            _quickFinder.ResultActivated += (_, result) =>
                ActivateFinderResult(result);
            _quickFinder.PopOutRequested += (_, query) =>
                PopOutQuickFinder(query);
            _quickFinder.PinChanged += (_, pinned) =>
            {
                _layoutSettings.FinderPinnedByDefault = pinned;
                SaveUserSettings();
            };
        }
        return _quickFinder;
    }

    /// <summary>
    /// Official Find... command: the Quick Finder floats 20 px below the top
    /// edge of the active view, centered and 80% of its width.
    /// </summary>
    private void ShowQuickFinder()
    {
        QuickFinderForm quick = EnsureQuickFinder();
        quick.ShowBar(this, QuickFinderAnchor());
    }

    private Rectangle QuickFinderAnchor()
    {
        Control viewer = _traceDoc.Viewer;
        if (viewer.IsHandleCreated && viewer.Visible &&
            viewer.Width > 0 && viewer.Height > 0)
        {
            return viewer.RectangleToScreen(viewer.ClientRectangle);
        }
        return RectangleToScreen(new Rectangle(0, 0, ClientSize.Width,
            ClientSize.Height));
    }

    private void PopOutQuickFinder(string query)
    {
        _quickFinder?.HideBar();
        FinderForm finder = EnsureFinder();
        finder.SetQuery(query ?? "");
        if (!finder.Visible) finder.Show(this);
        else finder.Activate();
        finder.FocusSearch();
    }

    private FinderForm EnsureFinder()
    {
        if (_finder == null || _finder.IsDisposed)
        {
            _finder = new FinderForm();
            _finder.ResultActivated += (_, result) =>
                ActivateFinderResult(result);
            _finder.GoToTimestampRequested += (_, _) =>
                ShowGotoTimestamp();
            _finder.ViewStart = _traceDoc.Viewer.ViewStart;
            _finder.SetTrace(_trace);
        }
        return _finder;
    }

    private void ShowFinder()
    {
        FinderForm finder = EnsureFinder();
        if (!finder.Visible) finder.Show(this);
        else finder.Activate();
        finder.FocusSearch();
    }

    private void FindNext()
    {
        if (FindInOpenQuickFinder(next: true)) return;
        FinderForm finder = EnsureFinder();
        if (!finder.Visible) finder.Show(this);
        if (!finder.FindNext()) finder.FocusSearch();
    }

    private void FindPrevious()
    {
        if (FindInOpenQuickFinder(next: false)) return;
        FinderForm finder = EnsureFinder();
        if (!finder.Visible) finder.Show(this);
        if (!finder.FindPrevious()) finder.FocusSearch();
    }

    /// <summary>
    /// Find Next/Previous from the menu or F3 while the workspace has focus
    /// follows the Quick Finder once it is open; an open full Finder keeps
    /// ownership so both windows can coexist.
    /// </summary>
    private bool FindInOpenQuickFinder(bool next)
    {
        if (_finder != null && !_finder.IsDisposed && _finder.Visible)
        {
            return false;
        }
        if (_quickFinder == null || _quickFinder.IsDisposed ||
            !_quickFinder.Visible)
        {
            return false;
        }
        bool moved = next
            ? _quickFinder.FindNext()
            : _quickFinder.FindPrevious();
        if (!moved) _quickFinder.FocusSearch();
        return true;
    }

    private void AddBookmark()
    {
        if (_trace == null) return;
        AddBookmarkAt(_traceDoc.Viewer.CurrentTimeForBookmark);
    }

    private void AddBookmarkAt(double time)
    {
        if (_trace == null) return;
        string suggested = "Bookmark " + (_bookmarks.Count + 1);
        using var dialog = new BookmarkCreationForm(suggested);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        time = Math.Max(_trace.Start, Math.Min(_trace.End, time));
        string name = string.IsNullOrWhiteSpace(dialog.BookmarkName)
            ? suggested
            : dialog.BookmarkName;
        _bookmarks.Add(new TraceBookmark
        {
            Time = time,
            Name = name,
            Comment = dialog.Comment,
        });
        _bookmarks.Sort((a, b) => a.Time.CompareTo(b.Time));
        _traceDoc.Viewer.Invalidate();
        _bookmarkOrganizer?.RefreshList();
        SaveBookmarks();
        UpdateBookmarkConsumers();
        _status.Text = "Bookmark added at " + TraceFormat.Clock(time);
    }

    private void ShowBookmarkOrganizer()
    {
        if (_bookmarkOrganizer == null ||
            _bookmarkOrganizer.IsDisposed)
        {
            _bookmarkOrganizer = new BookmarkOrganizerForm(
                _bookmarks, BookmarksChanged,
                bookmark => _traceDoc.Viewer.SelectBookmark(bookmark));
            _bookmarkOrganizer.FormClosed += (_, _) =>
                _bookmarkOrganizer = null;
            _bookmarkOrganizer.Show(this);
        }
        else
        {
            _bookmarkOrganizer.Activate();
        }
    }

    /// <summary>
    /// Official Time > Remove Bookmark: removes the bookmark hit on the
    /// canvas and clears its selection when it was the selected object.
    /// </summary>
    private void RemoveBookmark(TraceBookmark bookmark)
    {
        if (bookmark == null || !_bookmarks.Remove(bookmark)) return;
        if (ReferenceEquals(_traceDoc.Viewer.SelectedBookmark, bookmark))
        {
            _traceDoc.Viewer.ClearSelection();
        }
        _traceDoc.Viewer.Invalidate();
        _bookmarkOrganizer?.RefreshList();
        SaveBookmarks();
        UpdateBookmarkConsumers();
        _status.Text = "Bookmark removed";
    }

    private void BookmarksChanged()
    {
        _traceDoc.Viewer.Invalidate();
        SaveBookmarks();
        UpdateBookmarkConsumers();
    }

    private void UpdateBookmarkConsumers()
    {
        if (_overviewForm != null && !_overviewForm.IsDisposed)
        {
            _overviewForm.SetTrace(_trace, _bookmarks);
        }
        if (_statisticsReport != null && !_statisticsReport.IsDisposed)
        {
            _statisticsReport.SetTrace(_trace, _bookmarks);
        }
        _traceDetailsDoc.SetTrace(_trace, _bookmarks);
    }

    /// <summary>
    /// Writes the current bookmarks to a standalone JSON file. Official
    /// Tracealyzer exports .bmkxml/.bmk; this JSON format is a documented
    /// simplification using absolute trace seconds.
    /// </summary>
    public int ExportBookmarksTo(string path)
    {
        if (_trace == null)
        {
            throw new InvalidOperationException("No trace loaded");
        }
        BookmarkFile.Save(path, _bookmarks);
        return _bookmarks.Count;
    }

    /// <summary>
    /// Imports bookmarks from a file, clamps them to the current trace and
    /// skips exact duplicates. Returns the number of added bookmarks.
    /// </summary>
    public int ImportBookmarksFrom(string path)
    {
        if (_trace == null)
        {
            throw new InvalidOperationException("No trace loaded");
        }
        List<TraceBookmark> imported = BookmarkFile.Load(path);
        int added = 0;
        foreach (TraceBookmark source in imported)
        {
            if (source == null) continue;
            double time = Math.Max(_trace.Start,
                Math.Min(_trace.End, source.Time));
            bool duplicate = _bookmarks.Any(existing =>
                Math.Abs(existing.Time - time) <= _trace.TickSeconds * 0.5 &&
                string.Equals(existing.Name, source.Name,
                    StringComparison.Ordinal) &&
                string.Equals(existing.Comment, source.Comment,
                    StringComparison.Ordinal));
            if (duplicate) continue;
            _bookmarks.Add(new TraceBookmark
            {
                Time = time,
                Name = string.IsNullOrWhiteSpace(source.Name)
                    ? "Bookmark " + (_bookmarks.Count + 1)
                    : source.Name,
                Comment = source.Comment ?? "",
            });
            added++;
        }
        if (added > 0)
        {
            _bookmarks.Sort((a, b) => a.Time.CompareTo(b.Time));
            _traceDoc.Viewer.Invalidate();
            _bookmarkOrganizer?.RefreshList();
            SaveBookmarks();
            UpdateBookmarkConsumers();
            _status.Text = $"Imported {added} bookmark(s)";
        }
        else
        {
            _status.Text = "No new bookmarks imported";
        }
        return added;
    }

    private void ExportBookmarks()
    {
        if (_trace == null)
        {
            _status.Text = "No trace loaded";
            return;
        }
        if (_bookmarks.Count == 0)
        {
            MessageBox.Show(this, "Trace has no bookmarks.",
                "Bookmark export", MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Title = "Export Bookmarks",
            Filter = "Bookmark files (*.bookmarks.json)|*.bookmarks.json|" +
                     "Tracealyzer bookmark XML (*.bmkxml)|*.bmkxml|" +
                     "JSON files (*.json)|*.json|All files (*.*)|*.*",
            FileName = Path.GetFileNameWithoutExtension(_trace.Name) +
                       ".bookmarks.json",
            AddExtension = true,
            DefaultExt = "json",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            int count = ExportBookmarksTo(dialog.FileName);
            _status.Text = $"Exported {count} bookmark(s)";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Unable to export bookmarks: " + ex.Message,
                "Bookmark export", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void ImportBookmarks()
    {
        if (_trace == null)
        {
            _status.Text = "No trace loaded";
            return;
        }
        using var dialog = new OpenFileDialog
        {
            Title = "Import Bookmarks",
            Filter = "Bookmark files (*.bookmarks.json;*.bmkxml)|" +
                     "*.bookmarks.json;*.bmkxml|" +
                     "JSON files (*.json)|*.json|All files (*.*)|*.*",
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ImportBookmarksFrom(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "Failed to import bookmarks!\n\n" + ex.Message,
                "Bookmark import", MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void SaveBookmarks()
    {
        if (string.IsNullOrEmpty(_bookmarkKey)) return;
        BookmarkStore.Save(_bookmarkKey, _bookmarks);
    }

    private void LoadBookmarksFor(string path)
    {
        _bookmarkKey = string.IsNullOrEmpty(path)
            ? null
            : Path.GetFullPath(path);
        _bookmarks.Clear();
        if (_bookmarkKey != null)
        {
            _bookmarks.AddRange(BookmarkStore.Load(_bookmarkKey));
        }
        _traceDoc.Viewer.Invalidate();
        _bookmarkOrganizer?.RefreshList();
        if (_overviewForm != null && !_overviewForm.IsDisposed)
        {
            _overviewForm.SetTrace(_trace, _bookmarks);
        }
        _traceDetailsDoc.SetTrace(_trace, _bookmarks);
    }

    private void ShowSessionDescription()
    {
        if (_trace == null) return;
        string key = SessionDescriptionStore.KeyFor(_trace);
        using var dialog = new SessionDescriptionForm(
            SessionDescriptionStore.Load(key));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        SessionDescriptionStore.Save(key, dialog.Description);
        _overviewForm?.SetTrace(_trace, _bookmarks);
        if (_statisticsReport != null && !_statisticsReport.IsDisposed)
        {
            _statisticsReport.SetTrace(_trace, _bookmarks);
        }
        _status.Text = "Session description saved";
    }

    private void ShowStatisticsReport()
    {
        if (_statisticsReport == null || _statisticsReport.IsDisposed)
        {
            _statisticsReport = new StatisticsReportForm(_trace,
                _bookmarks);
            _statisticsReport.FormClosed += (_, _) =>
                _statisticsReport = null;
            _statisticsReport.Show(this);
        }
        else
        {
            _statisticsReport.SetTrace(_trace, _bookmarks);
            _statisticsReport.Activate();
        }
    }

    private void ShowFieldSetup(bool addField)
    {
        if (_trace == null) return;
        using var dialog = new FieldSetupForm(_layoutSettings.Fields,
            _trace.Actors);
        if (addField) dialog.AddField();
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _layoutSettings.Fields = dialog.Result;
        SaveUserSettings();
        _traceDoc.Viewer.SetFieldConfig(_layoutSettings.Fields);
        _traceDoc.Viewer.Invalidate();
        _status.Text = "Trace View fields saved";
    }

    private void ShowTraceOverview()
    {
        if (_overviewForm == null || _overviewForm.IsDisposed)
        {
            _overviewForm = new TraceOverviewForm();
            _overviewForm.TimeActivated += (_, time) =>
            {
                _traceDoc.Viewer.GoToTime(time);
                _traceDoc.Viewer.SetTimeSelection(time, time);
            };
            _overviewForm.FormClosed += (_, _) => _overviewForm = null;
            _overviewForm.SetTrace(_trace, _bookmarks);
            _overviewForm.Show(this);
        }
        else
        {
            _overviewForm.Activate();
        }
    }

    private void ShowGotoTimestamp()
    {
        if (_trace == null) return;
        using var dialog = new GotoTimestampForm();
        Form owner = _finder != null && _finder.Visible &&
                     ActiveForm == _finder
            ? _finder
            : this;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;

        double time = Math.Max(_trace.Start,
            Math.Min(_trace.End, dialog.Timestamp));
        _traceDoc.Viewer.GoToTime(time);
        _traceDoc.Viewer.SetTimeSelection(time, time);
        _status.Text = "Timestamp " + TraceFormat.Clock(time);
    }

    private void ActivateFinderResult(TraceSearchResult result)
    {
        if (result == null || _trace == null) return;
        switch (result.Kind)
        {
            case TraceSearchKind.Timestamp:
                _traceDoc.Viewer.GoToTime(result.Time);
                _traceDoc.Viewer.SetTimeSelection(result.Time, result.Time);
                break;

            case TraceSearchKind.Interval:
                _traceDoc.Viewer.SetTimeSelection(result.Time,
                    result.EndTime);
                _traceDoc.Viewer.EnsureTimeRangeVisible(result.Time,
                    result.EndTime);
                break;

            case TraceSearchKind.Help:
            {
                string title = "Help - " + result.HelpTitle;
                if (_helpViewer == null || _helpViewer.IsDisposed)
                {
                    _helpViewer = new HelpViewerForm(title,
                        result.HelpBody);
                    _helpViewer.FormClosed += (_, _) =>
                        _helpViewer = null;
                    _helpViewer.Show(this);
                }
                else
                {
                    _helpViewer.SetTopic(title, result.HelpBody);
                    _helpViewer.Activate();
                }
                break;
            }

            case TraceSearchKind.Instance:
                if (result.Instance != null)
                {
                    _traceDoc.Viewer.SelectInstance(result.Instance);
                }
                break;

            case TraceSearchKind.Event:
                if (result.IsContextSwitch)
                {
                    _traceDoc.Viewer.SelectContextSwitch(
                        result.ContextSwitch);
                    break;
                }
                TraceActor actor = result.Actor ??
                    _trace.Actors.FirstOrDefault(a => string.Equals(
                        a.Name, result.ActorName,
                        StringComparison.Ordinal));
                if (actor == null)
                {
                    _traceDoc.Viewer.GoToTime(result.Time);
                    break;
                }
                TraceEventLabel label = null;
                if (result.SourceId != 0)
                {
                    label = _trace.Events.FirstOrDefault(e =>
                        e.SourceId == result.SourceId);
                }
                label ??= result.Event;
                if (label == null)
                {
                    label = new TraceEventLabel
                    {
                        Time = result.Time,
                        Actor = actor,
                        Text = result.LogEntry?.Text ?? "",
                        Kind = result.LogEntry != null
                            ? result.LogEntry.Kind
                            : EventKind.Notice,
                        SourceId = result.SourceId,
                    };
                }
                _traceDoc.Viewer.SelectEvent(label);
                break;
        }
    }
}
