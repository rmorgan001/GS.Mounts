using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>Starts the server when the person signs in to Windows, through their own Run entry (no elevation).</summary>
public static class WindowsStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GreenSwampMounts";

    /// <summary>The command Windows runs at sign-in: the server, told not to open anything.</summary>
    public static string Command(string program) => $"\"{program}\" /atlogin";

    /// <summary>Adds or removes the entry. Does nothing if the server's program file is not known.</summary>
    /// <exception cref="UnauthorizedAccessException">The entry cannot be written.</exception>
    public static void Apply(bool on, string? program = null)
    {
        program ??= Environment.ProcessPath;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (!on)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        // A server run through the dotnet host (a build from source) is not one to start at sign-in.
        if (program is null || !Path.GetFileName(program).Equals("GS.Mounts.LocalServer.exe", StringComparison.OrdinalIgnoreCase)) return;
        key.SetValue(ValueName, Command(program));
    }
}
