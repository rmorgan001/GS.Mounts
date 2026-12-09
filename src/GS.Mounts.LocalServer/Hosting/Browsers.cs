using System.Diagnostics;
using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>A web browser installed on this computer.</summary>
/// <param name="Name">The name Windows lists it under.</param>
/// <param name="Path">Its program file.</param>
public sealed record Browser(string Name, string Path);

/// <summary>Finds the browsers Windows lists, and opens a page in one of them.</summary>
public static class Browsers
{
    private const string ClientsKey = @"SOFTWARE\Clients\StartMenuInternet";

    /// <summary>The installed browsers, by name. Empty if Windows lists none.</summary>
    public static IReadOnlyList<Browser> Installed()
    {
        var found = new List<Browser>();
        foreach (var root in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            using var clients = root.OpenSubKey(ClientsKey);
            if (clients is null) continue;
            foreach (var id in clients.GetSubKeyNames())
            {
                using var browser = clients.OpenSubKey(id);
                using var command = browser?.OpenSubKey(@"shell\open\command");
                var path = ProgramOf(command?.GetValue(null) as string);
                var name = browser?.GetValue(null) as string ?? id;
                if (path is not null && File.Exists(path) &&
                    !found.Any(b => string.Equals(b.Path, path, StringComparison.OrdinalIgnoreCase)))
                    found.Add(new Browser(name, path));
            }
        }

        return [.. found.OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The program in a registered command, which may be quoted and may have arguments after it.</summary>
    public static string? ProgramOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }

        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe < 0 ? command : command[..(exe + 4)];
    }

    /// <summary>Opens the address in the given browser.</summary>
    public static void Open(string browser, string address)
    {
        var start = new ProcessStartInfo(browser) { ArgumentList = { address } };
        Process.Start(start)?.Dispose();
    }
}
