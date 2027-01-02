using System;
using System.Linq;
using System.Windows.Forms;

namespace ZTraceStudio;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var form = new MainForm();
        bool live = args.Any(a => string.Equals(a, "--live",
            StringComparison.OrdinalIgnoreCase));
        bool horizontal = args.Any(a => string.Equals(a, "--horizontal",
            StringComparison.OrdinalIgnoreCase));
        int openIndex = Array.FindIndex(args, a => string.Equals(a, "--open",
            StringComparison.OrdinalIgnoreCase));
        string openPath = openIndex >= 0 && openIndex + 1 < args.Length
            ? args[openIndex + 1]
            : null;
        int elfIndex = Array.FindIndex(args, a => string.Equals(a, "--elf",
            StringComparison.OrdinalIgnoreCase));
        string elfPath = elfIndex >= 0 && elfIndex + 1 < args.Length
            ? args[elfIndex + 1]
            : null;
        if (elfPath != null) form.ApplyLiveElfOverride(elfPath);

        if (live || horizontal || openPath != null)
        {
            form.Shown += (_, _) =>
            {
                if (openPath != null) form.OpenPath(openPath);
                if (horizontal) form.StartHorizontal();
                if (live) form.StartLive();
            };
        }
        Application.Run(form);
    }
}
