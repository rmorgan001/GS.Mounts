using System.Runtime.InteropServices;

namespace GS.Mounts.Desktop;

// Adds a line to the menu shown by right-clicking the window's title-bar icon.
internal static partial class SystemMenu
{
    private const uint WmSysCommand = 0x0112;
    private const uint MfString = 0x0000;
    private const uint MfSeparator = 0x0800;

    // Windows keeps the low four bits of a system command for itself.
    public const int ReloadCommand = 0x1000;

    public static void AddReload(IntPtr window, string text)
    {
        var menu = GetSystemMenu(window, false);
        if (menu == IntPtr.Zero) return;
        AppendMenu(menu, MfSeparator, 0, null);
        AppendMenu(menu, MfString, ReloadCommand, text);
    }

    public static bool IsReload(uint message, IntPtr wParam) =>
        message == WmSysCommand && ((int)wParam & 0xFFF0) == ReloadCommand;

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetSystemMenu(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool revert);

    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(IntPtr menu, uint flags, nuint id, string? text);
}
