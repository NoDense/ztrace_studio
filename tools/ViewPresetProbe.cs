using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;

internal static class ViewPresetProbe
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
        string path = ViewPresetStore.StorePath;
        string backup = null;
        if (File.Exists(path))
        {
            backup = Path.GetTempFileName();
            File.Copy(path, backup, true);
        }

        try
        {
            var presets = new List<ViewPreset>
            {
                new ViewPreset { Name = "Alpha", Start = 1.25, End = 2.5 },
                new ViewPreset { Name = "Beta", Start = 3.0, End = 4.0 },
            };
            ViewPresetStore.Save(presets);
            List<ViewPreset> loaded = ViewPresetStore.Load();
            Check("store roundtrip count", loaded.Count == 2,
                "count=" + loaded.Count);
            Check("store roundtrip values",
                loaded.Any(p => p.Name == "Alpha" &&
                    Math.Abs(p.Start - 1.25) < 1e-12 &&
                    Math.Abs(p.End - 2.5) < 1e-12),
                string.Join("; ", loaded.Select(p => p.Name + ":" +
                    p.Start + "-" + p.End)));

            File.WriteAllText(path, "{ broken");
            Check("corrupt store returns empty",
                ViewPresetStore.Load().Count == 0,
                "count=" + ViewPresetStore.Load().Count);
            ViewPresetStore.Save(presets);

            using (var form = new MainForm())
            {
                var traceDoc = (TraceViewDocument)Field(form,
                    "_traceDoc");
                var viewPresets = (List<ViewPreset>)Field(form,
                    "_viewPresets");
                Check("MainForm loaded presets", viewPresets.Count == 2,
                    "count=" + viewPresets.Count);

                ViewPreset beta = viewPresets.First(p =>
                    p.Name == "Beta");
                MethodInfo apply = typeof(MainForm).GetMethod(
                    "ApplyViewPreset", Flags);
                apply.Invoke(form, new object[] { beta });
                var range = traceDoc.Viewer.ViewRange;
                Check("apply preset sets view",
                    Math.Abs(range.Start - beta.Start) < 1e-6 &&
                    Math.Abs(range.End - beta.End) < 1e-6,
                    "start=" + range.Start.ToString("0.000000") +
                    " end=" + range.End.ToString("0.000000"));

                MethodInfo store = typeof(MainForm).GetMethod(
                    "StoreViewPreset", Flags, null,
                    new[] { typeof(string), typeof(double), typeof(double) },
                    null);
                MethodInfo storePreset = typeof(MainForm).GetMethod(
                    "StoreViewPreset", Flags, null,
                    new[] { typeof(ViewPreset) }, null);
                store.Invoke(form, new object[] { "Gamma", 5.0, 6.5 });
                Check("new preset in memory",
                    viewPresets.Any(p => p.Name == "Gamma"),
                    "names=" + string.Join(",", viewPresets.Select(
                        p => p.Name)));
                Check("new preset persisted",
                    ViewPresetStore.Load().Any(p => p.Name == "Gamma" &&
                        Math.Abs(p.Start - 5.0) < 1e-12 &&
                        Math.Abs(p.End - 6.5) < 1e-12),
                    "reloaded from " + path);

                store.Invoke(form, new object[] { "gamma", 7.0, 8.0 });
                Check("case-insensitive replace",
                    viewPresets.Count(p => string.Equals(p.Name,
                        "gamma", StringComparison.OrdinalIgnoreCase)) == 1 &&
                    viewPresets.Any(p => p.Name == "gamma" &&
                        Math.Abs(p.Start - 7.0) < 1e-12),
                    "names=" + string.Join(",", viewPresets.Select(
                        p => p.Name)));

                MethodInfo rebuild = typeof(MainForm).GetMethod(
                    "RebuildViewPresetsMenu", Flags);
                rebuild.Invoke(form, null);
                var menu = (ToolStripMenuItem)Field(form,
                    "_viewPresetsMenu");
                Check("menu lists preset", menu.DropDownItems
                        .OfType<ToolStripMenuItem>()
                        .Any(item => item.Text == "gamma"),
                    "items=" + menu.DropDownItems.Count);

                var statePreset = new ViewPreset
                {
                    Name = "State",
                    Start = traceDoc.Viewer.ViewRange.Start,
                    End = traceDoc.Viewer.ViewRange.End,
                    Vertical = false,
                    Mode = TraceViewMode.Flat,
                    TimeFormat = TimeFormatMode.Ticks,
                    TimeOffset = TimestampOffsetMode.Absolute,
                };
                storePreset.Invoke(form, new object[] { statePreset });
                apply.Invoke(form, new object[] { statePreset });
                Check("preset state applied",
                    !traceDoc.Viewer.Vertical &&
                    traceDoc.Viewer.Mode == TraceViewMode.Flat &&
                    TraceFormat.Mode == TimeFormatMode.Ticks &&
                    TraceFormat.OffsetMode == TimestampOffsetMode.Absolute,
                    "vertical=" + traceDoc.Viewer.Vertical +
                    " mode=" + traceDoc.Viewer.Mode +
                    " format=" + TraceFormat.Mode +
                    " offset=" + TraceFormat.OffsetMode);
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
                if (backup != null)
                {
                    File.Copy(backup, path, true);
                    File.Delete(backup);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("restore failed: " + ex.Message);
            }
        }

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
