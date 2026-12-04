using System.Runtime.InteropServices;

namespace NvidiaLauncher;

internal static class DarkScrollbars
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr window, string subAppName, string? subIdList);

    internal static void Apply(Control control)
    {
        // Keep native keyboard, wheel, dragging and accessibility behavior.
        // Reapply after handle recreation (DPI changes can recreate handles).
        control.HandleCreated += (_, _) => SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
        if (control.IsHandleCreated) SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
    }
}
