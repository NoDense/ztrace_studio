using System;
using System.Linq;
using System.Windows.Forms;
using ZTraceStudio;

internal static class NewWindowProbe
{
    [STAThread]
    private static int Main()
    {
        Application.EnableVisualStyles();
        int failures = 0;
        using (var first = new MainForm())
        {
            MainForm second = first.CreateNewWindow();
            bool independent = second != null &&
                               !ReferenceEquals(first, second);
            Console.WriteLine((independent ? "PASS " : "FAIL ") +
                "CreateNewWindow returns independent form");
            if (!independent) failures++;

            var file = first.MainMenuStrip.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "&File");
            var newWindow = file?.DropDownItems
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == "New &Window");
            bool menuOk = newWindow != null &&
                          newWindow.ShortcutKeys ==
                          (Keys.Control | Keys.N);
            Console.WriteLine((menuOk ? "PASS " : "FAIL ") +
                "File > New Window Ctrl+N");
            if (!menuOk) failures++;

            second?.Dispose();
        }

        Console.WriteLine("RESULT failures=" + failures);
        return failures == 0 ? 0 : 1;
    }
}
