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

internal static class FieldSetupProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic |
                                       BindingFlags.Instance |
                                       BindingFlags.Public;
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

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        PsfLoadResult loaded = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
        DemoTrace trace = loaded.Trace;
        TraceFormat.Configure(trace.Start, trace.End, trace.TickSeconds);

        using (var dialog = new FieldSetupForm(null, trace.Actors))
        {
            dialog.Show();
            Application.DoEvents();
            var fieldList = (ListBox)Field(dialog, "_fieldList");
            var actorList = (CheckedListBox)Field(dialog, "_actorList");
            var name = (TextBox)Field(dialog, "_name");
            var up = (Button)Field(dialog, "_up");
            var down = (Button)Field(dialog, "_down");
            var remove = (Button)Field(dialog, "_remove");
            Check("default single field",
                fieldList.Items.Count == 1 &&
                Convert.ToString(fieldList.Items[0]) == "Actors" &&
                actorList.Items.Count == trace.Actors.Count &&
                actorList.CheckedItems.Count == trace.Actors.Count,
                "fields=" + fieldList.Items.Count + " actors=" +
                actorList.Items.Count + " checked=" +
                actorList.CheckedItems.Count);

            dialog.AddField();
            Application.DoEvents();
            Check("Add Field creates a second field",
                fieldList.Items.Count == 2 &&
                Convert.ToString(fieldList.Items[1]) == "Field 2" &&
                fieldList.SelectedIndex == 1 &&
                actorList.CheckedItems.Count == 0,
                "fields=" + fieldList.Items.Count + " selected=" +
                fieldList.SelectedIndex + " checked=" +
                actorList.CheckedItems.Count);

            int p0 = actorList.Items.IndexOf("Philosopher 0");
            int p1 = actorList.Items.IndexOf("Philosopher 1");
            actorList.SetItemChecked(p0, true);
            actorList.SetItemChecked(p1, true);
            name.Text = "Philosophers";
            Application.DoEvents();
            Check("assign actors and rename",
                Convert.ToString(fieldList.Items[1]) == "Philosophers" &&
                actorList.CheckedItems.Count == 2,
                "field=" + Convert.ToString(fieldList.Items[1]) +
                " checked=" + actorList.CheckedItems.Count);

            var actorUp = (Button)Field(dialog, "_actorUp");
            var actorDown = (Button)Field(dialog, "_actorDown");
            actorList.SelectedIndex =
                actorList.Items.IndexOf("Philosopher 0");
            Application.DoEvents();
            bool downEnabled = actorDown.Enabled;
            actorDown.PerformClick();
            Application.DoEvents();
            Check("move actor down",
                downEnabled &&
                Convert.ToString(actorList.Items[0]) ==
                    "Philosopher 1" &&
                Convert.ToString(actorList.Items[1]) ==
                    "Philosopher 0" &&
                actorList.SelectedIndex == 1,
                "items=" + Convert.ToString(actorList.Items[0]) + "/" +
                Convert.ToString(actorList.Items[1]) + " selected=" +
                actorList.SelectedIndex);
            actorUp.PerformClick();
            Application.DoEvents();
            Check("move actor up",
                Convert.ToString(actorList.Items[0]) ==
                    "Philosopher 0" &&
                Convert.ToString(actorList.Items[1]) ==
                    "Philosopher 1" &&
                actorList.SelectedIndex == 0,
                "items=" + Convert.ToString(actorList.Items[0]) + "/" +
                Convert.ToString(actorList.Items[1]) + " selected=" +
                actorList.SelectedIndex);

            up.PerformClick();
            Application.DoEvents();
            Check("move field up",
                fieldList.SelectedIndex == 0 &&
                Convert.ToString(fieldList.Items[0]) == "Philosophers",
                "selected=" + fieldList.SelectedIndex + " first=" +
                Convert.ToString(fieldList.Items[0]));
            down.PerformClick();
            Application.DoEvents();
            Check("move field down",
                fieldList.SelectedIndex == 1 &&
                Convert.ToString(fieldList.Items[1]) == "Philosophers",
                "selected=" + fieldList.SelectedIndex + " second=" +
                Convert.ToString(fieldList.Items[1]));

            fieldList.SelectedIndex = 0;
            Application.DoEvents();
            var checkedNames = actorList.CheckedItems.Cast<object>()
                .Select(Convert.ToString).ToList();
            Check("actor can belong to only one field",
                checkedNames.Count == 8 &&
                !checkedNames.Contains("Philosopher 0") &&
                !checkedNames.Contains("Philosopher 1") &&
                checkedNames.Contains("main"),
                "checked=" + string.Join("/", checkedNames.ToArray()));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            using (var bitmap = new Bitmap(dialog.Width, dialog.Height))
            {
                dialog.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, dialog.Width, dialog.Height));
                bitmap.Save(
                    "D:/CrawlerLab/output/field-setup.png",
                    ImageFormat.Png);
            }

            Call(dialog, "Accept");
            Application.DoEvents();
            Check("result keeps fields and assignments",
                dialog.Result != null && dialog.Result.Count == 2 &&
                dialog.Result[0].Name == "Actors" &&
                dialog.Result[0].Actors.Contains("main") &&
                dialog.Result[1].Name == "Philosophers" &&
                dialog.Result[1].Actors.Contains("Philosopher 0") &&
                dialog.Result[1].Actors.Contains("Philosopher 1") &&
                dialog.Result[1].Actors.SequenceEqual(new[]
                {
                    "Philosopher 0", "Philosopher 1",
                }),
                "fields=" + (dialog.Result != null
                    ? dialog.Result.Count : -1) + " firstActors=" +
                (dialog.Result != null && dialog.Result.Count > 0
                    ? string.Join(",", dialog.Result[0].Actors.ToArray())
                    : "-") + " secondActors=" +
                (dialog.Result != null && dialog.Result.Count > 1
                    ? string.Join(",", dialog.Result[1].Actors.ToArray())
                    : "-"));
        }

        using (var form = new Form
               {
                   ClientSize = new Size(1000, 720),
                   Text = "Field Setup Probe",
               })
        {
            var viewer = new TraceViewerBox { Dock = DockStyle.Fill };
            form.Controls.Add(viewer);
            form.Show();
            Application.DoEvents();
            viewer.Vertical = false;
            var config = new List<TraceFieldConfig>
            {
                new TraceFieldConfig("Philosophers",
                    new[] { "Philosopher 0", "Philosopher 1" }),
                new TraceFieldConfig("System",
                    new[] { "main", "idle 00" }),
            };
            viewer.SetFieldConfig(config);
            viewer.UpdateTrace(trace, preserveView: false);
            viewer.Fit();
            Application.DoEvents();
            var visible = (List<TraceActor>)Field(viewer,
                "_paintVisibleActors");
            Check("viewer lanes follow field order",
                visible != null && visible.Count == trace.Actors.Count &&
                visible[0].Name == "Philosopher 0" &&
                visible[1].Name == "Philosopher 1" &&
                visible[2].Name == "main" &&
                visible[3].Name == "idle 00",
                "first=" + (visible != null && visible.Count > 0
                    ? visible[0].Name : "-") + "," +
                (visible != null && visible.Count > 1
                    ? visible[1].Name : "-") + "," +
                (visible != null && visible.Count > 2
                    ? visible[2].Name : "-") + "," +
                (visible != null && visible.Count > 3
                    ? visible[3].Name : "-"));

            Directory.CreateDirectory("D:/CrawlerLab/output");
            string png = "D:/CrawlerLab/output/field-viewer.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(png, ImageFormat.Png);
            }
            Check("field viewer screenshot", File.Exists(png) &&
                new FileInfo(png).Length > 0,
                png + " bytes=" + new FileInfo(png).Length);

            viewer.Vertical = true;
            Application.DoEvents();
            visible = (List<TraceActor>)Field(viewer,
                "_paintVisibleActors");
            Check("vertical lanes follow field order",
                visible != null && visible.Count == trace.Actors.Count &&
                visible[0].Name == "Philosopher 0" &&
                visible[1].Name == "Philosopher 1" &&
                visible[2].Name == "main",
                "first=" + (visible != null && visible.Count > 0
                    ? visible[0].Name : "-") + "," +
                (visible != null && visible.Count > 1
                    ? visible[1].Name : "-") + "," +
                (visible != null && visible.Count > 2
                    ? visible[2].Name : "-"));
            double verticalTop = (double)Field(viewer, "_dataTop");
            Check("vertical field header row",
                Math.Abs(verticalTop - 182.0) < 0.5,
                "dataTop=" + verticalTop);
            string verticalPng =
                "D:/CrawlerLab/output/field-viewer-vertical.png";
            using (var bitmap = new Bitmap(viewer.Width, viewer.Height))
            {
                viewer.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, viewer.Width, viewer.Height));
                bitmap.Save(verticalPng, ImageFormat.Png);
            }
            Check("vertical field screenshot",
                File.Exists(verticalPng) &&
                new FileInfo(verticalPng).Length > 0,
                verticalPng + " bytes=" +
                new FileInfo(verticalPng).Length);
        }

        string settingsPath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "settings.json");
        string autosavePath = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio", "Layouts", "autosave.layout.xml");
        string settingsBackup = File.Exists(settingsPath)
            ? Path.GetTempFileName() : null;
        string autosaveBackup = File.Exists(autosavePath)
            ? Path.GetTempFileName() : null;
        if (settingsBackup != null)
            File.Copy(settingsPath, settingsBackup, true);
        if (autosaveBackup != null)
            File.Copy(autosavePath, autosaveBackup, true);
        try
        {
            if (File.Exists(autosavePath)) File.Delete(autosavePath);
            ZTraceLayoutSettings settings = LayoutStore.LoadSettings();
            settings.Fields = new List<TraceFieldConfig>
            {
                new TraceFieldConfig("System",
                    new[] { "main", "idle 00" }),
                new TraceFieldConfig("Philosophers",
                    new[] { "Philosopher 0" }),
            };
            LayoutStore.SaveSettings(settings);
            ZTraceLayoutSettings reloaded = LayoutStore.LoadSettings();
            Check("field config JSON roundtrip",
                reloaded.Fields.Count == 2 &&
                reloaded.Fields[0].Name == "System" &&
                reloaded.Fields[0].Actors.Contains("main") &&
                reloaded.Fields[1].Actors.Contains("Philosopher 0"),
                "fields=" + reloaded.Fields.Count);

            using (var main = new MainForm())
            {
                main.Show();
                Application.DoEvents();
                main.OpenPath(
                    "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf");
                Application.DoEvents();
                var traceDoc = (TraceViewDocument)Field(main,
                    "_traceDoc");
                var applied = traceDoc.Viewer.FieldConfig;
                var visible = (List<TraceActor>)Field(traceDoc.Viewer,
                    "_paintVisibleActors");
                Check("MainForm applies saved fields",
                    applied.Count == 2 &&
                    applied[0].Name == "System" &&
                    visible != null && visible.Count > 0 &&
                    visible[0].Name == "main" &&
                    visible.Count > 1 && visible[1].Name == "idle 00",
                    "config=" + applied.Count + " first=" +
                    (visible != null && visible.Count > 0
                        ? visible[0].Name : "-") + "," +
                    (visible != null && visible.Count > 1
                        ? visible[1].Name : "-"));
            }
        }
        catch (Exception ex)
        {
            Check("field settings/MainForm", false, ex.ToString());
        }
        finally
        {
            try
            {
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
                Console.WriteLine("settings restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
