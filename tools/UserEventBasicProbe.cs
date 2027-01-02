using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ZTraceStudio.Controls;
using ZTraceStudio.Dock;
using ZTraceStudio.Model;
using ZTraceStudio.Psf;

internal static class UserEventBasicProbe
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
        DemoTrace snapshot = PsfTraceLoader.Load(
            "D:/tracealyzer_analysis/extracted/Zephyr/demo_zephyr.psfs")
            .Trace;
        var userEvents = snapshot.Log.Where(entry =>
            entry.Kind == EventKind.UserEvent).ToList();
        Check("projector channel data", userEvents.Count == 20 &&
            userEvents.All(entry => !string.IsNullOrEmpty(entry.Channel) &&
                entry.ChannelValue.HasValue),
            "events=" + userEvents.Count);
        Check("channel values",
            userEvents.Select(entry => entry.ChannelValue!.Value)
                .Distinct().OrderBy(value => value).SequenceEqual(
                    Enumerable.Range(157, 10).Select(i => (double)i)) &&
            userEvents.Select(entry => entry.Channel).Distinct().Count() == 2,
            "values=" + string.Join(",",
                userEvents.Select(entry => entry.ChannelValue!.Value)
                    .Distinct().OrderBy(value => value).ToArray()));

        var channels = new System.Collections.Generic.Dictionary<
            string, UserEventSignal>();
        UserEventSignalAnalysis analysis =
            UserEventSignalParser.AnalyzeChannels(snapshot, channels);
        Check("basic parser", analysis.UserEventCount == 20 &&
            analysis.MatchedEventCount == 20 &&
            analysis.Samples.Count == 20 &&
            analysis.NoValue.Count == 0 && channels.Count == 2,
            "events=" + analysis.UserEventCount +
            " samples=" + analysis.Samples.Count +
            " channels=" + channels.Count);

        var panel = new UserEventSignalPanel();
        var host = new Form { ClientSize = new Size(900, 420) };
        panel.Dock = DockStyle.Fill;
        host.Controls.Add(panel);
        host.Show();
        Application.DoEvents();
        panel.UpdateTrace(snapshot, false);
        panel.BasicMode = true;
        Application.DoEvents();
        Check("basic panel", panel.SampleCount == 20 &&
            panel.SignalCount == 2 && panel.NoValueEventCount == 0 &&
            panel.ChannelSignals.Count() == 2,
            "samples=" + panel.SampleCount + " signals=" +
            panel.SignalCount);
        UserEventSignal channel = panel.ChannelSignals.First();
        panel.ToggleSignal(channel);
        panel.UpdateTrace(snapshot, preserveState: true);
        Check("basic live keeps channel filter",
            !panel.IsSignalVisible(channel) &&
            panel.SampleCount == 20 && panel.SignalCount == 2,
            "visible=" + panel.IsSignalVisible(channel) +
            " samples=" + panel.SampleCount);

        string output = "D:/CrawlerLab/output/user-event-basic.png";
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        using (var bitmap = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(bitmap,
                new Rectangle(Point.Empty, panel.Size));
            bitmap.Save(output, ImageFormat.Png);
        }
        Check("basic screenshot", File.Exists(output), output);

        var document = new UserEventSignalDocument();
        document.SetStore(new UserEventSignalStore(
            Path.Combine(Path.GetTempPath(),
                "ztrace_basic_signals.xml")));
        document.UpdateTrace(snapshot, false);
        document.SetBasicMode(true);
        ToolStrip tools = document.Controls.OfType<ToolStrip>()
            .FirstOrDefault();
        ToolStripDropDownButton view = tools?.Items
            .OfType<ToolStripDropDownButton>()
            .FirstOrDefault(button => button.Text == "View");
        ToolStripMenuItem basicItem = view?.DropDownItems
            .OfType<ToolStripMenuItem>()
            .FirstOrDefault(item => item.Text == "Basic Channels");
        ToolStripMenuItem advancedItem = view?.DropDownItems
            .OfType<ToolStripMenuItem>()
            .FirstOrDefault(item => item.Text == "Advanced Signals");
        ToolStripMenuItem setupItem = view?.DropDownItems
            .OfType<ToolStripMenuItem>()
            .FirstOrDefault(item => item.Text == "Signal Setup...");
        Check("document basic mode", document.BasicMode &&
            basicItem != null && basicItem.Checked &&
            advancedItem != null && !advancedItem.Checked &&
            setupItem != null && !setupItem.Enabled,
            "mode=" + document.BasicMode + " basic=" +
            basicItem?.Checked + " setup=" + setupItem?.Enabled);
        document.Dispose();

        DemoTrace demo = PsfTraceLoader.Load(
            "D:/ztrace_studio/src/ZTraceStudio/assets/demo_zephyr.psf")
            .Trace;
        var emptyPanel = new UserEventSignalPanel();
        emptyPanel.UpdateTrace(demo, false);
        emptyPanel.BasicMode = true;
        Check("basic empty trace", emptyPanel.SampleCount == 0 &&
            emptyPanel.SignalCount == 0 &&
            emptyPanel.NoValueEventCount == 0,
            "samples=" + emptyPanel.SampleCount);
        emptyPanel.Dispose();

        host.Close();
        host.Dispose();
        panel.Dispose();
        Console.WriteLine(_failures == 0
            ? "RESULT failures=0"
            : "RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
