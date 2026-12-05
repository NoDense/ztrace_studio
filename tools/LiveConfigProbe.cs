using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Live;

internal static class LiveConfigProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance;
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

    private static LiveSettings Custom() => new LiveSettings
    {
        Host = "192.0.2.10",
        Port = 9191,
        Channel = 2,
        RttAddress = "0x20000200",
        RttSize = 0x2000,
        AdapterKhz = 1234,
        PollingIntervalMs = 7,
        BufferMb = 8,
        InterfaceConfig = "interface/test.cfg",
        TargetConfig = "target/test.cfg",
        OpenOcdPath = "",
    };

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        string livePath = LiveSettingsStore.StorePath;
        string settingsPath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "settings.json");
        string autosavePath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Layouts", "autosave.layout.xml");
        string liveBackup = File.Exists(livePath)
            ? Path.GetTempFileName() : null;
        string settingsBackup = File.Exists(settingsPath)
            ? Path.GetTempFileName() : null;
        string autosaveBackup = File.Exists(autosavePath)
            ? Path.GetTempFileName() : null;
        if (liveBackup != null) File.Copy(livePath, liveBackup, true);
        if (settingsBackup != null)
            File.Copy(settingsPath, settingsBackup, true);
        if (autosaveBackup != null)
            File.Copy(autosavePath, autosaveBackup, true);

        try
        {
            if (File.Exists(livePath)) File.Delete(livePath);
            LiveSettings defaults = LiveSettingsStore.Load();
            Check("defaults when missing",
                defaults.Host == "127.0.0.1" &&
                defaults.Port == 9090 &&
                defaults.Channel == 1 &&
                defaults.RttAddress == "0x20000110" &&
                defaults.RttSize == 0x1000 &&
                defaults.AdapterKhz == 4000 &&
                defaults.PollingIntervalMs == 5 &&
                defaults.BufferMb == 4 &&
                defaults.InterfaceConfig == "interface/stlink-dap.cfg" &&
                defaults.TargetConfig == "target/stm32f4x.cfg",
                "host=" + defaults.Host + " port=" + defaults.Port +
                " addr=" + defaults.RttAddress);

            LiveSettings custom = Custom();
            LiveSettingsStore.Save(custom);
            LiveSettings loaded = LiveSettingsStore.Load();
            Check("store roundtrip",
                loaded.Host == custom.Host && loaded.Port == custom.Port &&
                loaded.Channel == custom.Channel &&
                loaded.RttAddress == custom.RttAddress &&
                loaded.RttSize == custom.RttSize &&
                loaded.AdapterKhz == custom.AdapterKhz &&
                loaded.PollingIntervalMs == custom.PollingIntervalMs &&
                loaded.BufferMb == custom.BufferMb &&
                loaded.InterfaceConfig == custom.InterfaceConfig &&
                loaded.TargetConfig == custom.TargetConfig,
                "host=" + loaded.Host + " port=" + loaded.Port);

            File.WriteAllText(livePath, "{ broken");
            LiveSettings fallback = LiveSettingsStore.Load();
            Check("corrupt store falls back",
                fallback.Port == 9090 && fallback.Channel == 1,
                "port=" + fallback.Port);

            Check("validation accepts custom",
                LiveSettings.Validate(custom, out string error),
                "error=" + error);
            var invalid = new (string Label, Action<LiveSettings> Apply)[]
            {
                ("empty host", s => s.Host = ""),
                ("port 0", s => s.Port = 0),
                ("channel 16", s => s.Channel = 16),
                ("bad address", s => s.RttAddress = "zzz"),
                ("small rtt size", s => s.RttSize = 0x10),
                ("slow adapter", s => s.AdapterKhz = 10),
                ("polling 0", s => s.PollingIntervalMs = 0),
                ("buffer 1", s => s.BufferMb = 1),
                ("buffer 17", s => s.BufferMb = 17),
                ("empty interface", s => s.InterfaceConfig = ""),
                ("missing openocd",
                    s => s.OpenOcdPath = @"Z:\does\not\exist.exe"),
            };
            int rejected = 0;
            foreach (var item in invalid)
            {
                LiveSettings copy = custom.Clone();
                item.Apply(copy);
                if (!LiveSettings.Validate(copy, out _)) rejected++;
            }
            Check("validation rejects bad values",
                rejected == invalid.Length,
                "rejected=" + rejected + "/" + invalid.Length);

            const string demoElf =
                "D:/zephyr_app/build_percepio_trace_demo/zephyr/zephyr.elf";
            const string alarmElf =
                "D:/zephyr_app/build_alarm_manager_f411re_rtt/zephyr/zephyr.elf";
            bool demoFound = ElfSymbolReader.TryFindSymbol(demoElf,
                "_SEGGER_RTT", out ulong demoRtt, out string elfError);
            Check("ELF demo RTT symbol",
                demoFound && demoRtt == 0x20000110UL,
                "value=0x" + demoRtt.ToString("X") + " error=" +
                elfError);
            bool alarmFound = ElfSymbolReader.TryFindSymbol(alarmElf,
                "_SEGGER_RTT", out ulong alarmRtt, out error);
            Check("ELF alarm RTT symbol",
                alarmFound && alarmRtt == 0x20001010UL,
                "value=0x" + alarmRtt.ToString("X") + " error=" +
                error);
            string invalidElf = Path.Combine(Path.GetTempPath(),
                "ztrace_invalid.elf");
            File.WriteAllText(invalidElf, "not an elf");
            Check("ELF invalid rejected",
                !ElfSymbolReader.TryFindSymbol(invalidElf, "_SEGGER_RTT",
                    out _, out error),
                "error=" + error);

            LiveSettings auto = custom.Clone();
            auto.RttAddress = "auto";
            auto.FirmwareElf = demoElf;
            Check("auto RTT resolves",
                auto.GetRttAddress() == "0x20000110" &&
                LiveSettings.Validate(auto, out error) &&
                OpenOcdRunner.BuildConfig(auto).Contains(
                    "rtt setup 0x20000110 0x2000"),
                "address=" + auto.GetRttAddress() + " error=" + error);
            LiveSettings noElf = auto.Clone();
            noElf.FirmwareElf = @"Z:\missing\zephyr.elf";
            Check("auto RTT needs existing ELF",
                !LiveSettings.Validate(noElf, out error),
                "error=" + error);
            bool connectGuard = false;
            try
            {
                OpenOcdRunner.EnsureRunning(noElf);
            }
            catch (InvalidOperationException guardError)
            {
                connectGuard = guardError.Message.Contains("ELF");
            }
            Check("connect rejects unresolved auto address",
                connectGuard, "guard=" + connectGuard);

            string config = OpenOcdRunner.BuildConfig(custom);
            Check("OpenOCD config",
                config.Contains("adapter speed 1234") &&
                config.Contains("rtt setup 0x20000200 0x2000") &&
                config.Contains("rtt polling_interval 7") &&
                config.Contains("rtt server start 9191 2"),
                config.Replace("\n", " | "));
            string arguments = OpenOcdRunner.BuildArguments(custom,
                @"C:\temp\ztrace_rtt_demo.cfg");
            Check("OpenOCD arguments",
                arguments == "-f interface/test.cfg -f target/test.cfg " +
                             "-f \"C:\\temp\\ztrace_rtt_demo.cfg\"",
                arguments);

            LiveSettings dialogSettings = custom.Clone();
            dialogSettings.FirmwareElf = demoElf;
            using (var dialog = new LiveConfigurationForm(dialogSettings))
            {
                dialog.Show();
                Application.DoEvents();
                Check("dialog fields",
                    ((TextBox)Field(dialog, "_host")).Text ==
                        "192.0.2.10" &&
                    (int)((NumericUpDown)Field(dialog, "_port")).Value ==
                        9191 &&
                    (int)((NumericUpDown)Field(dialog, "_channel")).Value ==
                        2 &&
                    ((TextBox)Field(dialog, "_address")).Text ==
                        "0x20000200" &&
                    (int)((NumericUpDown)Field(dialog,
                        "_bufferMb")).Value == 8 &&
                    ((TextBox)Field(dialog, "_interface")).Text ==
                        "interface/test.cfg" &&
                    ((TextBox)Field(dialog, "_target")).Text ==
                        "target/test.cfg",
                    "host=" + ((TextBox)Field(dialog, "_host")).Text +
                    " port=" + ((NumericUpDown)Field(dialog,
                        "_port")).Value);
                Check("dialog rtt size text",
                    dialog.RttSizeText == "0x2000", dialog.RttSizeText);
                var elfField = (TextBox)Field(dialog, "_firmwareElf");
                Check("dialog firmware ELF field",
                    elfField.Text == demoElf, elfField.Text);
                var addressField = (TextBox)Field(dialog, "_address");
                addressField.Text = "auto";
                Call(dialog, "ResolveRttFromElf");
                Check("dialog resolves RTT from ELF",
                    addressField.Text == "0x20000110",
                    addressField.Text);

                Directory.CreateDirectory("D:/CrawlerLab/output");
                string png = "D:/CrawlerLab/output/live-config.png";
                using (var bitmap = new Bitmap(dialog.Width,
                           dialog.Height))
                {
                    dialog.DrawToBitmap(bitmap,
                        new Rectangle(0, 0, dialog.Width,
                            dialog.Height));
                    bitmap.Save(png, ImageFormat.Png);
                }
                Check("dialog screenshot", File.Exists(png) &&
                    new FileInfo(png).Length > 0, png);

                Call(dialog, "AcceptSettings");
                Check("dialog accepts settings",
                    dialog.DialogResult == DialogResult.OK &&
                    dialog.Settings != null &&
                    dialog.Settings.Port == 9191 &&
                    dialog.Settings.RttAddress == "0x20000110" &&
                    dialog.Settings.FirmwareElf == demoElf,
                    "result=" + dialog.DialogResult + " port=" +
                    (dialog.Settings?.Port.ToString() ?? "-") +
                    " address=" +
                    (dialog.Settings?.RttAddress ?? "-"));
            }

            using (var form = new MainForm())
            {
                form.Show();
                Application.DoEvents();
                var traceMenu = form.MainMenuStrip.Items
                    .OfType<ToolStripMenuItem>()
                    .FirstOrDefault(i => i.Text == "&Trace");
                bool menuItem = traceMenu != null &&
                    traceMenu.DropDownItems.OfType<ToolStripMenuItem>()
                        .Any(i => i.Text == "Live Configuration...");
                Check("Trace menu item", menuItem, "items=" +
                    (traceMenu == null ? "" : string.Join("/",
                        traceMenu.DropDownItems.Cast<ToolStripItem>()
                            .Select(i => i.Text).ToArray())));

                LiveSettings applied = Custom();
                applied.Host = "198.51.100.7";
                Call(form, "ApplyLiveSettings", applied);
                LiveSettings live = (LiveSettings)Field(form,
                    "_liveSettings");
                var status = (ToolStripStatusLabel)Field(form, "_status");
                Check("MainForm applies settings",
                    live.Host == "198.51.100.7" &&
                    live.Port == 9191 && live.BufferMb == 8 &&
                    LiveSettingsStore.Load().Host == "198.51.100.7",
                    "host=" + live.Host + " port=" + live.Port);
                Check("MainForm status",
                    status.Text == "Live configuration saved",
                    "status=" + status.Text);
            }
        }
        catch (Exception ex)
        {
            Check("probe exception", false, ex.ToString());
        }
        finally
        {
            try
            {
                if (liveBackup != null)
                {
                    File.Copy(liveBackup, livePath, true);
                    File.Delete(liveBackup);
                }
                else if (File.Exists(livePath))
                {
                    File.Delete(livePath);
                }
                if (settingsBackup != null)
                {
                    File.Copy(settingsBackup, settingsPath, true);
                    File.Delete(settingsBackup);
                }
                else if (File.Exists(settingsPath))
                {
                    File.Delete(settingsPath);
                }
                if (autosaveBackup != null)
                {
                    File.Copy(autosaveBackup, autosavePath, true);
                    File.Delete(autosaveBackup);
                }
                else if (File.Exists(autosavePath))
                {
                    File.Delete(autosavePath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("config restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
