using System;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio;

internal static class MenuAccelProbe
{
    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        int failures = 0;
        using (var form = new MainForm())
        {
            MenuStrip menu = form.MainMenuStrip;
            var texts = menu.Items.Cast<ToolStripItem>()
                .Select(item => item.Text).ToList();
            Console.WriteLine("menus: " + string.Join(" | ", texts));

            string[] expected =
            {
                "&File", "&View", "&Events", "F&ind", "&Bookmarks",
                "&Layout", "Vie&ws", "&Trace", "T&ools", "Wi&ndow",
                "&Help",
            };
            foreach (string text in expected)
            {
                bool ok = texts.Contains(text);
                Console.WriteLine((ok ? "PASS " : "FAIL ") + text);
                if (!ok) failures++;
            }

            var letters = texts.Where(t => t.IndexOf('&') >= 0)
                .Select(t => char.ToUpperInvariant(
                    t[t.IndexOf('&') + 1]))
                .ToList();
            bool unique = letters.Count == letters.Distinct().Count();
            Console.WriteLine((unique ? "PASS " : "FAIL ") +
                "alt letters: " + string.Join(",", letters));
            if (!unique) failures++;
        }

        Console.WriteLine("RESULT failures=" + failures);
        return failures == 0 ? 0 : 1;
    }
}
