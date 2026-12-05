using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class UserEventSignalProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
    private const string Fixture =
        "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs";
    private static int _failures;

    private static object Field(object target, string name)
    {
        FieldInfo info = target.GetType().GetField(name, Flags);
        if (info == null) throw new MissingFieldException(
            target.GetType().Name, name);
        return info.GetValue(target);
    }

    private static object Call(object target, string name,
        params object[] args)
    {
        MethodInfo method = target.GetType().GetMethod(name, Flags);
        if (method == null) throw new MissingMethodException(
            target.GetType().Name, name);
        return method.Invoke(target, args);
    }

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static UserEventSignal MakeSignal(string name, string pattern,
        UserEventSignalMatchType type, int color)
    {
        var signal = new UserEventSignal
        {
            Name = name,
            Pattern = pattern,
            ParseAs = type,
            ResultIndex = 1,
            Color = Color.FromArgb(color),
        };
        return signal;
    }

    private static DemoTrace Synthetic()
    {
        var actor = new TraceActor { Name = "main" };
        var trace = new DemoTrace
        {
            Start = 0,
            End = 10,
            Name = "synthetic.psf",
            TickSeconds = 1e-6,
        };
        trace.Actors.Add(actor);
        for (int i = 0; i < 5; i++)
        {
            trace.Log.Add(new TraceLogEntry
            {
                Time = 0.5 + i,
                Actor = actor,
                ActorName = "main",
                Text = "[SinWave] Value: " + (i * 10 - 20),
                Kind = EventKind.UserEvent,
                Category = "User events",
                SourceId = 900 + i,
            });
        }
        trace.Log.Add(new TraceLogEntry
        {
            Time = 6.5,
            Actor = actor,
            ActorName = "main",
            Text = "[other] no numeric value",
            Kind = EventKind.UserEvent,
            Category = "User events",
            SourceId = 910,
        });
        return trace;
    }

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        TraceFormat.Mode = TimeFormatMode.HumanReadable;
        TraceFormat.OffsetMode = TimestampOffsetMode.TraceStart;

        string appData = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio");
        string settingsPath = Path.Combine(appData, "settings.json");
        string autosavePath = Path.Combine(appData, "Layouts",
            "autosave.layout.xml");
        string signalsPath = Path.Combine(appData, "Signals",
            "signals.xml");
        string templatesPath = Path.Combine(appData, "Signals",
            "signal-templates.xml");
        string settingsBackup = File.Exists(settingsPath)
            ? Path.GetTempFileName() : null;
        string autosaveBackup = File.Exists(autosavePath)
            ? Path.GetTempFileName() : null;
        string signalsBackup = File.Exists(signalsPath)
            ? Path.GetTempFileName() : null;
        string templatesBackup = File.Exists(templatesPath)
            ? Path.GetTempFileName() : null;
        if (settingsBackup != null)
            File.Copy(settingsPath, settingsBackup, true);
        if (autosaveBackup != null)
            File.Copy(autosavePath, autosaveBackup, true);
        if (signalsBackup != null)
            File.Copy(signalsPath, signalsBackup, true);
        if (templatesBackup != null)
            File.Copy(templatesPath, templatesBackup, true);

        string temp = Path.Combine(Path.GetTempPath(),
            "ztrace_signal_probe");
        try
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
        }
        catch (Exception)
        {
        }
        Directory.CreateDirectory(temp);

        try
        {
            RunParserTests();
            RunStoreTests(temp);
            DemoTrace trace = LoadFixture();
            RunAnalysisTests(trace);
            RunPanelTests(trace, temp);
            RunExtremePanel(temp);
            RunSetupTests(temp);
            RunTemplateTests();
            RunMainFormTests(trace, signalsPath);
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
            Restore(signalsPath, signalsBackup);
            if (signalsBackup == null && File.Exists(signalsPath))
            {
                try { File.Delete(signalsPath); } catch (Exception) { }
            }
            Restore(templatesPath, templatesBackup);
            if (templatesBackup == null && File.Exists(templatesPath))
            {
                try { File.Delete(templatesPath); } catch (Exception) { }
            }
        }

        Console.WriteLine(_failures == 0
            ? "ALL PASS"
            : _failures + " FAILURE(S)");
        return _failures == 0 ? 0 : 1;
    }

    private static void Restore(string path, string backup)
    {
        try
        {
            if (backup != null)
            {
                File.Copy(backup, path, true);
                File.Delete(backup);
            }
        }
        catch (Exception)
        {
        }
    }

    private static void RunParserTests()
    {
        UserEventSignal signal = MakeSignal("Counter",
            @"counter:\s*(-?[0-9]+)",
            UserEventSignalMatchType.DecimalInteger, unchecked((int)0xFF2E7D32));
        string error;
        string[] groups;
        double? value = UserEventSignalParser.TryExtract(signal,
            "[thread_a_entry_point] counter: 157", out error, out groups);
        Check("parser decimal", value == 157,
            "value=" + value + " error=" + error);
        Check("parser groups", groups.Length == 2 &&
            groups[0] == "counter: 157" && groups[1] == "157",
            "groups=" + string.Join("|", groups));

        signal = MakeSignal("Hex", @"hex\s+(0x[0-9A-Fa-f]+)",
            UserEventSignalMatchType.HexInteger, unchecked((int)0xFF000000));
        value = UserEventSignalParser.TryExtract(signal, "hex 0x1F",
            out error, out groups);
        Check("parser hex", value == 31,
            "value=" + value + " error=" + error);

        signal = MakeSignal("Double", @"v=(-?[0-9.]+)",
            UserEventSignalMatchType.Double, unchecked((int)0xFF000000));
        value = UserEventSignalParser.TryExtract(signal, "v=-12.5",
            out error, out groups);
        Check("parser double", value.HasValue &&
            Math.Abs(value.Value + 12.5) < 1e-9,
            "value=" + value + " error=" + error);

        signal = MakeSignal("Bad", "(", UserEventSignalMatchType.DecimalInteger,
            unchecked((int)0xFF000000));
        value = UserEventSignalParser.TryExtract(signal, "x",
            out error, out groups);
        Check("parser invalid regex", !value.HasValue &&
            error.IndexOf("Invalid regular expression",
                StringComparison.Ordinal) >= 0,
            "error=" + error);

        signal = MakeSignal("Group", @"(a)(b)",
            UserEventSignalMatchType.DecimalInteger, unchecked((int)0xFF000000));
        signal.ResultIndex = 5;
        value = UserEventSignalParser.TryExtract(signal, "ab",
            out error, out groups);
        Check("parser group index", !value.HasValue &&
            error.IndexOf("Too large group ID",
                StringComparison.Ordinal) >= 0,
            "error=" + error);

        signal = MakeSignal("BadParse", @"x=(.*)",
            UserEventSignalMatchType.DecimalInteger,
            unchecked((int)0xFF000000));
        value = UserEventSignalParser.TryExtract(signal, "x=abc",
            out error, out groups);
        Check("parser parse failure", !value.HasValue &&
            error.IndexOf("cannot be parsed",
                StringComparison.Ordinal) >= 0,
            "error=" + error);

        signal = MakeSignal("NoMatch", @"zzz=(-?[0-9]+)",
            UserEventSignalMatchType.DecimalInteger,
            unchecked((int)0xFF000000));
        value = UserEventSignalParser.TryExtract(signal, "abc",
            out error, out groups);
        Check("parser no match", !value.HasValue &&
            error == "(No match.)", "error=" + error);

        signal = MakeSignal("Double", @"v=(\S+)",
            UserEventSignalMatchType.Double, unchecked((int)0xFF000000));
        value = UserEventSignalParser.TryExtract(signal, "v=NaN",
            out error, out groups);
        Check("parser rejects NaN", !value.HasValue,
            "value=" + value + " error=" + error);
        value = UserEventSignalParser.TryExtract(signal, "v=Infinity",
            out error, out groups);
        Check("parser rejects Infinity", !value.HasValue,
            "value=" + value + " error=" + error);
        value = UserEventSignalParser.TryExtract(signal, "v=1e308",
            out error, out groups);
        Check("parser keeps finite extreme", value.HasValue &&
            value.Value == 1e308,
            "value=" + value + " error=" + error);
    }

    private static void RunStoreTests(string temp)
    {
        string path = Path.Combine(temp, "signals.xml");
        if (File.Exists(path)) File.Delete(path);
        var store = new UserEventSignalStore(path);
        Check("store defaults", store.Signals.Count == 2 &&
            store.Signals[0].Name == "Counter" &&
            File.Exists(path),
            "count=" + store.Signals.Count);
        store.Add(MakeSignal("Hex", @"hex\s+(0x[0-9A-Fa-f]+)",
            UserEventSignalMatchType.HexInteger, unchecked((int)0xFF123456)));
        store.Signals[2].ExampleData = "[x] hex 0x2A";
        store.NotifyChanged();

        var reloaded = new UserEventSignalStore(path);
        Check("store roundtrip", reloaded.Signals.Count == 3 &&
            reloaded.Signals[2].Pattern == @"hex\s+(0x[0-9A-Fa-f]+)" &&
            reloaded.Signals[2].ParseAs ==
                UserEventSignalMatchType.HexInteger &&
            reloaded.Signals[2].Color.ToArgb() == unchecked((int)0xFF123456) &&
            reloaded.Signals[2].ExampleData == "[x] hex 0x2A",
            "count=" + reloaded.Signals.Count);

        string export = Path.Combine(temp, "export.xml");
        UserEventSignalStore.SaveFile(export, reloaded.Signals);
        List<UserEventSignal> imported =
            UserEventSignalStore.LoadFile(export);
        Check("store import/export", imported.Count == 3 &&
            imported[1].Name == "Value" &&
            imported[1].Pattern == @"\bValue:\s*(-?[0-9]+)",
            "count=" + imported.Count);

        reloaded.ReplaceAll(new UserEventSignal[0]);
        reloaded.NotifyChanged();
        var empty = new UserEventSignalStore(path);
        Check("store empty stays empty", empty.Signals.Count == 0,
            "count=" + empty.Signals.Count);

        string malformed = Path.Combine(temp, "malformed-signals.xml");
        File.WriteAllText(malformed,
            "<UserEventSignals>" +
            "<Signal><Name>A</Name><Color>-1</Color>" +
            "<Regex>(\\d+)</Regex><ResultIndex>1</ResultIndex>" +
            "<ParseAs>0</ParseAs></Signal>" +
            "<Signal><Name>B</Name><Color>-1</Color>" +
            "<Regex>(\\d+)</Regex><ResultIndex>1</ResultIndex>" +
            "<ParseAs>Bogus</ParseAs></Signal></UserEventSignals>");
        var tolerant = new UserEventSignalStore(malformed);
        Check("store tolerates unknown ParseAs",
            tolerant.Signals.Count == 2 &&
            tolerant.Signals[0].Name == "A" &&
            tolerant.Signals[1].Name == "B" &&
            tolerant.Signals[1].ParseAs ==
                UserEventSignalMatchType.DecimalInteger,
            "count=" + tolerant.Signals.Count);
    }

    private static DemoTrace LoadFixture()
    {
        if (!File.Exists(Fixture)) return Synthetic();
        PsfLoadResult result = PsfTraceLoader.Load(Fixture);
        return result.Trace;
    }

    private static void RunAnalysisTests(DemoTrace trace)
    {
        var signals = new List<UserEventSignal>
        {
            MakeSignal("Counter", @"counter:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF2E7D32)),
        };
        UserEventSignalAnalysis analysis =
            UserEventSignalParser.Analyze(trace, signals);
        bool snapshot = File.Exists(Fixture);
        int expected = snapshot
            ? 20
            : trace.Log.Count(e => e.Kind == EventKind.UserEvent);
        Check("analysis user events", analysis.UserEventCount == expected,
            "count=" + analysis.UserEventCount + " expected=" + expected);
        if (snapshot)
        {
            Check("analysis counter samples", analysis.Samples.Count == 20 &&
                analysis.MatchedEventCount == 20 &&
                analysis.NoValue.Count == 0 &&
                analysis.Samples[0].Value == 157 &&
                analysis.Samples[1].Value == 157 &&
                analysis.Samples[19].Value == 166,
                "samples=" + analysis.Samples.Count +
                " matched=" + analysis.MatchedEventCount +
                " noValue=" + analysis.NoValue.Count);
        }

        var two = new List<UserEventSignal>
        {
            signals[0],
            MakeSignal("Value", @"\bValue:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF1565C0)),
        };
        analysis = UserEventSignalParser.Analyze(trace,
            new[] { two[1] });
        Check("analysis no value", analysis.NoValue.Count ==
            (snapshot ? 20 : 1),
            "noValue=" + analysis.NoValue.Count);

        var invalid = new List<UserEventSignal>
        {
            MakeSignal("Bad", "(", UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF000000)),
            signals[0],
        };
        analysis = UserEventSignalParser.Analyze(trace, invalid);
        Check("analysis skips invalid", snapshot
                ? analysis.Samples.Count == 20
                : analysis.Samples.Count > 0,
            "samples=" + analysis.Samples.Count);
    }

    private static void RunPanelTests(DemoTrace trace, string temp)
    {
        string path = Path.Combine(temp, "panel-signals.xml");
        UserEventSignalStore.SaveFile(path, new[]
        {
            MakeSignal("Counter", @"counter:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF2E7D32)),
            MakeSignal("Value", @"\bValue:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF1565C0)),
        });
        var store = new UserEventSignalStore(path);
        var panel = new UserEventSignalPanel();
        var host = new Form
        {
            ClientSize = new Size(940, 480),
        };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();

        panel.SetStore(store);
        panel.UpdateTrace(trace, false);
        Application.DoEvents();
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }

        bool snapshot = File.Exists(Fixture);
        int expectedSamples = snapshot ? 20 : 0;
        Check("panel samples", panel.SampleCount == expectedSamples,
            "samples=" + panel.SampleCount +
            " expected=" + expectedSamples);
        Check("panel no value", panel.NoValueEventCount ==
            (snapshot ? 0 : 1),
            "noValue=" + panel.NoValueEventCount);

        IList drawn = (IList)Field(panel, "_drawn");
        Check("panel drawn points", drawn.Count == expectedSamples,
            "drawn=" + drawn.Count);
        if (drawn.Count > 0)
        {
            object item = drawn[0];
            object sample = Field(item, "Sample");
            RectangleF rect = (RectangleF)Field(item, "Rect");
            var point = new Point(
                (int)Math.Round(rect.X + rect.Width / 2),
                (int)Math.Round(rect.Y + rect.Height / 2));
            UserEventSignalSample hit = panel.HitTestSample(point);
            Check("panel hit test", hit != null &&
                ReferenceEquals(hit, sample),
                "hit=" + (hit == null ? "null" : hit.Time.ToString()));

            TraceLogEntry activated = null;
            EventHandler<TraceLogEntry> handler = (_, entry) =>
                activated = entry;
            panel.EventRequested += handler;
            panel.ActivateSampleAt(point);
            panel.EventRequested -= handler;
            Check("panel activation", activated != null &&
                activated.SourceId == ((UserEventSignalSample)sample)
                    .Entry.SourceId,
                "source=" + (activated == null
                    ? "null" : activated.SourceId.ToString()));

            UserEventSignalSample first = (UserEventSignalSample)sample;
            panel.HighlightEvent(first.Entry.SourceId);
            Check("panel highlight",
                (long)Field(panel, "_selectedSourceId") ==
                first.Entry.SourceId,
                "source=" + first.Entry.SourceId);
        }

        UserEventSignal counter = store.Signals[0];
        panel.ToggleSignal(counter);
        Check("panel legend hide",
            !panel.IsSignalVisible(counter),
            "visible=" + panel.IsSignalVisible(counter));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
        }
        drawn = (IList)Field(panel, "_drawn");
        Check("panel hidden redraw", drawn.Count == 0,
            "drawn=" + drawn.Count);
        panel.ToggleSignal(counter);

        panel.FitToFull();
        Check("panel range",
            panel.RangeEnd > panel.RangeStart,
            panel.RangeStart.ToString("F3") + ".." +
            panel.RangeEnd.ToString("F3"));

        host.Close();
        host.Dispose();
        panel.Dispose();
        store.Save();
    }

    private static void RunExtremePanel(string temp)
    {
        string path = Path.Combine(temp, "extreme-signals.xml");
        var signal = MakeSignal("Extreme", @"v=(\S+)",
            UserEventSignalMatchType.Double, unchecked((int)0xFF2E7D32));
        UserEventSignalStore.SaveFile(path, new[] { signal });
        var store = new UserEventSignalStore(path);

        var actor = new TraceActor { Name = "main" };
        var trace = new DemoTrace
        {
            Start = 0,
            End = 10,
            Name = "extreme.psf",
            TickSeconds = 1e-6,
        };
        trace.Actors.Add(actor);
        string[] texts = { "v=5", "v=1e308", "v=-1e308" };
        for (int i = 0; i < texts.Length; i++)
        {
            trace.Log.Add(new TraceLogEntry
            {
                Time = i + 1,
                Actor = actor,
                ActorName = "main",
                Text = texts[i],
                Kind = EventKind.UserEvent,
                Category = "User events",
                SourceId = 300 + i,
            });
        }

        var panel = new UserEventSignalPanel();
        var host = new Form { ClientSize = new Size(700, 360) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.SetStore(store);
        panel.UpdateTrace(trace, false);
        bool ok = true;
        string error = "";
        try
        {
            using (var bitmap = new Bitmap(panel.Width, panel.Height))
            {
                panel.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, panel.Size));
            }
        }
        catch (Exception exception)
        {
            ok = false;
            error = exception.Message;
        }
        Check("panel extreme finite values", ok &&
            panel.SampleCount == 3, "samples=" + panel.SampleCount +
            " error=" + error);
        host.Close();
        host.Dispose();
        panel.Dispose();
    }

    private static void RunSetupTests(string temp)
    {
        string path = Path.Combine(temp, "setup-signals.xml");
        UserEventSignalStore.SaveFile(path, new[]
        {
            MakeSignal("Counter", @"counter:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF2E7D32)),
            MakeSignal("Value", @"\bValue:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF1565C0)),
        });
        var store = new UserEventSignalStore(path);
        var form = new UserEventSignalSetupForm(store);
        form.Show();
        Application.DoEvents();
        ListBox list = (ListBox)Field(form, "_signalList");
        TextBox name = (TextBox)Field(form, "_nameBox");
        TextBox regex = (TextBox)Field(form, "_regexBox");
        TextBox example = (TextBox)Field(form, "_exampleBox");
        TextBox result = (TextBox)Field(form, "_resultValueBox");
        ListBox groups = (ListBox)Field(form, "_groupsBox");

        Check("setup list", list.Items.Count == 2 &&
            list.Items[0].ToString() == "Counter" &&
            name.Text == "Counter",
            "items=" + list.Items.Count + " name=" + name.Text);
        SaveForm(form, "D:/CrawlerLab/output/signal-setup.png");

        list.SelectedIndex = 1;
        Application.DoEvents();
        Check("setup selection", name.Text == "Value" &&
            regex.Text == @"\bValue:\s*(-?[0-9]+)" &&
            example.Text == "",
            "name=" + name.Text);

        example.Text = "[SinWave] Value: 9";
        Application.DoEvents();
        Check("setup tester", groups.Items.Count == 2 &&
            groups.Items[1].ToString() == "1: \"9\"" &&
            result.Text == "9" &&
            result.BackColor != Color.Salmon,
            "groups=" + groups.Items.Count + " result=" + result.Text +
            " groups1=" + (groups.Items.Count > 1
                ? groups.Items[1].ToString() : ""));

        regex.Text = "(";
        Application.DoEvents();
        Check("setup invalid regex", regex.BackColor == Color.Salmon &&
            result.Text.Length > 0,
            "result=" + result.Text);

        regex.Text = @"\bValue:\s*(-?[0-9]+)";
        form.Close();
        form.Dispose();
        Check("setup store untouched",
            store.Signals.Count == 2 &&
            store.Signals[1].Pattern == @"\bValue:\s*(-?[0-9]+)",
            "count=" + store.Signals.Count);
    }

    private static void RunTemplateTests()
    {
        List<UserEventSignalTemplate> templates =
            UserEventSignalTemplateStore.Load();
        var form = new SignalTemplateForm(templates);
        form.Show();
        Application.DoEvents();
        DataGridView grid = (DataGridView)Field(form, "_grid");
        Check("templates rows", grid.Rows.Count >= 4 &&
            grid.Rows[0].Cells[0].Value.ToString() ==
                "First value after channel ID",
            "rows=" + grid.Rows.Count + " first=" +
            grid.Rows[0].Cells[0].Value);
        SaveForm(form, "D:/CrawlerLab/output/signal-templates.png");

        grid.Rows.Clear();
        Application.DoEvents();
        var reset = (Button)Field(form, "_reset");
        reset.PerformClick();
        Application.DoEvents();
        List<UserEventSignalTemplate> savedTemplates =
            UserEventSignalTemplateStore.Load();
        Check("templates reset",
            grid.Rows.Count >= 4 &&
            grid.Rows[0].Cells[0].Value?.ToString() ==
                "First value after channel ID" &&
            grid.Rows[1].Cells[0].Value?.ToString() == "Last value" &&
            savedTemplates.Count >= 3 &&
            savedTemplates[0].Name == "First value after channel ID",
            "rows=" + grid.Rows.Count + " saved=" +
            savedTemplates.Count);

        grid.CurrentCell = grid.Rows[0].Cells[0];
        Call(form, "ApplySelected");
        Application.DoEvents();
        Check("templates apply", form.SelectedTemplate != null &&
            form.SelectedTemplate.Name == "First value after channel ID" &&
            form.SelectedTemplate.Pattern == @"^\[.*?\].*?(-?[0-9]+)",
            "selected=" + (form.SelectedTemplate == null
                ? "null" : form.SelectedTemplate.Name));
        form.Dispose();
    }

    private static void SaveForm(Form form, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, form.Size));
                bitmap.Save(path, ImageFormat.Png);
            }
            Check("screenshot " + Path.GetFileName(path),
                File.Exists(path), path);
        }
        catch (Exception exception)
        {
            Check("screenshot " + Path.GetFileName(path), false,
                exception.Message);
        }
    }

    private static void RunMainFormTests(DemoTrace trace, string signalsPath)
    {
        // The MainForm uses the real signals store; install a deterministic
        // setup for the duration of the test (the caller restores it).
        Directory.CreateDirectory(Path.GetDirectoryName(signalsPath));
        UserEventSignalStore.SaveFile(signalsPath, new[]
        {
            MakeSignal("Counter", @"counter:\s*(-?[0-9]+)",
                UserEventSignalMatchType.DecimalInteger,
                unchecked((int)0xFF2E7D32)),
        });

        var form = new MainForm();
        form.Show();
        Application.DoEvents();
        Call(form, "ApplyTrace", trace, 0, false);
        Application.DoEvents();

        MenuStrip menu = form.MainMenuStrip;
        ToolStripMenuItem views = menu.Items
            .OfType<ToolStripMenuItem>()
            .FirstOrDefault(item => item.Text == "Vie&ws");
        ToolStripMenuItem signalItem = views == null
            ? null
            : views.DropDownItems.OfType<ToolStripMenuItem>()
                .FirstOrDefault(item =>
                    item.Text == "User Event Signal Plot");
        Check("mainform menu", signalItem != null,
            "menu=" + (signalItem == null ? "missing" : signalItem.Text));
        if (signalItem != null) signalItem.PerformClick();
        Application.DoEvents();

        UserEventSignalDocument document =
            (UserEventSignalDocument)Field(form, "_signalDoc");
        Check("mainform document", document.Visible &&
            document.Text == "User Event Signal Plot",
            "visible=" + document.Visible + " title=" + document.Text);
        Check("mainform samples", document.Panel.SampleCount == 20 &&
            document.Panel.NoValueEventCount == 0,
            "samples=" + document.Panel.SampleCount +
            " noValue=" + document.Panel.NoValueEventCount);
        ToolStripButton sync = (ToolStripButton)Field(document, "_sync");
        Check("mainform sync default", sync.Checked &&
            document.Panel.SyncToView,
            "sync=" + sync.Checked);
        using (var second = new MainForm())
        {
            second.Show();
            Application.DoEvents();
            Check("signal store shared between windows",
                ReferenceEquals(Field(form, "_signalStore"),
                    Field(second, "_signalStore")),
                "shared=" + ReferenceEquals(Field(form, "_signalStore"),
                    Field(second, "_signalStore")));
            second.Close();
        }

        string output = "D:/CrawlerLab/output/user-event-signal.png";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            document.ClientSize = new Size(1000, 560);
            Application.DoEvents();
            using (var bitmap = new Bitmap(document.Width,
                document.Height))
            {
                document.DrawToBitmap(bitmap,
                    new Rectangle(Point.Empty, document.Size));
                bitmap.Save(output, ImageFormat.Png);
            }
            Check("mainform screenshot", File.Exists(output),
                output);
        }
        catch (Exception exception)
        {
            Check("mainform screenshot", false, exception.Message);
        }

        form.Close();
        form.Dispose();
    }
}
