using System;
using ZTraceStudio.Dock;

internal static class LayoutReservedProbe
{
    private static int _failures;

    private static void Check(string label, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + label + " :: " +
                          detail);
        if (!ok) _failures++;
    }

    private static int Main()
    {
        Check("autosave names are reserved",
            LayoutStore.IsReservedName("autosave") &&
            LayoutStore.IsReservedName("AUTOSAVE") &&
            LayoutStore.IsReservedName(" autosave ") &&
            !LayoutStore.IsReservedName("autosave 2"),
            "autosave/upper/trim/reserved2=" +
            LayoutStore.IsReservedName("autosave") + "/" +
            LayoutStore.IsReservedName("AUTOSAVE") + "/" +
            LayoutStore.IsReservedName(" autosave ") + "/" +
            LayoutStore.IsReservedName("autosave 2"));

        Check("reserved layout operations are rejected",
            !LayoutStore.SaveLayout("autosave", null) &&
            !LayoutStore.LoadLayout("autosave", null, null) &&
            !LayoutStore.DeleteLayout("autosave") &&
            !LayoutStore.RenameLayout("autosave", "renamed") &&
            !LayoutStore.RenameLayout("normal", "autosave"),
            "save/load/delete/rename guards");

        Console.WriteLine("RESULT failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }
}
