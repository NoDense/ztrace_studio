using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class ActorColorSchemeProbe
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

    private static DemoTrace Synthetic(params (string Name, int Prio)[] actors)
    {
        var trace = new DemoTrace();
        foreach (var (name, prio) in actors)
        {
            trace.Actors.Add(new TraceActor
            {
                Name = name,
                Priority = prio,
                Color = Color.Gray,
            });
        }
        return trace;
    }

    private static string Rgb(TraceActor actor) =>
        actor.Color.R + "," + actor.Color.G + "," + actor.Color.B;

    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        var spectrum = Synthetic(("High", 0), ("Mid1", 1), ("Mid2", 2),
            ("Low", 3), ("idle 0", 15));
        TraceActorColorScheme.Apply(spectrum, TraceColorStyle.Spectrum,
            null);
        Check("spectrum endpoints",
            spectrum.Actors[0].Color.ToArgb() == Color.Red.ToArgb() &&
            spectrum.Actors[3].Color.ToArgb() == Color.Blue.ToArgb(),
            "high=" + Rgb(spectrum.Actors[0]) + " low=" +
            Rgb(spectrum.Actors[3]));
        Check("spectrum idle gray",
            spectrum.Actors[4].Color.ToArgb() ==
                Color.FromArgb(240, 240, 240).ToArgb(),
            "idle=" + Rgb(spectrum.Actors[4]));

        var classic = Synthetic(("High", 0), ("Mid", 1), ("Low", 2),
            ("idle 0", 15));
        TraceActorColorScheme.Apply(classic, TraceColorStyle.Classic, null);
        Check("classic palette",
            classic.Actors[0].Color.ToArgb() == Color.Red.ToArgb() &&
            classic.Actors[1].Color.ToArgb() == Color.Blue.ToArgb() &&
            classic.Actors[2].Color.ToArgb() == Color.Green.ToArgb(),
            "colors=" + Rgb(classic.Actors[0]) + "/" +
            Rgb(classic.Actors[1]) + "/" + Rgb(classic.Actors[2]));

        var custom = Synthetic(("High", 0), ("Mid1", 1), ("Mid2", 2),
            ("Low", 3), ("idle 0", 15));
        TraceActorColorScheme.Apply(custom, TraceColorStyle.Custom,
            new System.Collections.Generic.Dictionary<string, int>
            {
                ["High"] = Color.Magenta.ToArgb(),
            });
        Check("custom override",
            custom.Actors[0].Color.ToArgb() == Color.Magenta.ToArgb() &&
            custom.Actors[3].Color.ToArgb() == Color.Blue.ToArgb(),
            "high=" + Rgb(custom.Actors[0]) + " low=" +
            Rgb(custom.Actors[3]));

        DemoTrace demo = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        TraceActor isr = demo.Actors.First(a => a.Name == "Zephyr ISR");
        TraceActor tz = demo.Actors.First(a => a.Name == "TzCtrl");
        TraceActor idle = demo.Actors.First(a => a.Name == "idle 00");
        Check("projector spectrum",
            isr.Color.ToArgb() == Color.Red.ToArgb() &&
            tz.Color.ToArgb() == Color.Blue.ToArgb() &&
            idle.Color.ToArgb() ==
                Color.FromArgb(240, 240, 240).ToArgb(),
            "isr=" + Rgb(isr) + " tz=" + Rgb(tz) + " idle=" +
            Rgb(idle));

        string appData = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData),
            "ZTraceStudio");
        string settingsPath = Path.Combine(appData, "settings.json");
        string autosavePath = Path.Combine(appData, "Layouts",
            "autosave.layout.xml");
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
            var form = new MainForm();
            form.Show();
            Application.DoEvents();
            Call(form, "ApplyTrace", demo, 0, false);
            Application.DoEvents();

            ToolStripMenuItem view = form.MainMenuStrip.Items
                .OfType<ToolStripMenuItem>()
                .First(item => item.Text == "&View");
            ToolStripMenuItem scheme = view.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Set Color Scheme");
            ToolStripMenuItem spectrumItem = scheme?.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Spectrum");
            ToolStripMenuItem classicItem = scheme?.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Classic");
            ToolStripMenuItem customItem = scheme?.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "Custom");
            Check("color scheme menu",
                scheme != null && spectrumItem != null &&
                classicItem != null && customItem != null,
                "items=" + (scheme == null ? 0 :
                    scheme.DropDownItems.Count));

            var settings = (ZTraceLayoutSettings)Field(form,
                "_layoutSettings");
            if (classicItem != null)
            {
                classicItem.PerformClick();
                Application.DoEvents();
                Check("classic applies",
                    settings.ColorStyle == TraceColorStyle.Classic &&
                    isr.Color.ToArgb() == Color.Red.ToArgb() &&
                    tz.Color.ToArgb() == Color.Green.ToArgb() &&
                    classicItem.Checked,
                    "style=" + settings.ColorStyle + " tz=" +
                    Rgb(tz) + " checked=" + classicItem.Checked);
                ZTraceLayoutSettings saved = LayoutStore.LoadSettings();
                Check("classic persisted",
                    saved.ColorStyle == TraceColorStyle.Classic,
                    "saved=" + saved.ColorStyle);
            }
            if (spectrumItem != null)
            {
                spectrumItem.PerformClick();
                Application.DoEvents();
                Check("spectrum restores",
                    settings.ColorStyle == TraceColorStyle.Spectrum &&
                    isr.Color.ToArgb() == Color.Red.ToArgb() &&
                    tz.Color.ToArgb() == Color.Blue.ToArgb() &&
                    spectrumItem.Checked,
                    "style=" + settings.ColorStyle + " tz=" + Rgb(tz));
            }
            if (customItem != null)
            {
                settings.ActorColors[isr.Name] = Color.Magenta.ToArgb();
                customItem.PerformClick();
                Application.DoEvents();
                Check("custom uses actor colors",
                    settings.ColorStyle == TraceColorStyle.Custom &&
                    isr.Color.ToArgb() == Color.Magenta.ToArgb() &&
                    tz.Color.ToArgb() == Color.Blue.ToArgb(),
                    "style=" + settings.ColorStyle + " isr=" +
                    Rgb(isr));
            }
            if (classicItem != null)
            {
                classicItem.PerformClick();
                Application.DoEvents();
                Check("classic ignores custom colors",
                    settings.ColorStyle == TraceColorStyle.Classic &&
                    isr.Color.ToArgb() == Color.Red.ToArgb(),
                    "style=" + settings.ColorStyle + " isr=" +
                    Rgb(isr));
            }

            form.Close();
            form.Dispose();
        }
        finally
        {
            Restore(settingsPath, settingsBackup);
            Restore(autosavePath, autosaveBackup);
        }

        Console.WriteLine(_failures == 0
            ? "RESULT failures=0"
            : "RESULT failures=" + _failures);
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
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }
}
