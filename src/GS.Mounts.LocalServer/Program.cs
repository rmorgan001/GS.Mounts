/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Diagnostics;
using System.Security.Principal;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;

namespace GS.Mounts.LocalServer;

internal static class Program
{
    // Named in the installer too, which will not run while the server holds it.
    private const string Mutex = @"Global\GreenSwampMounts.LocalServer";

    private static readonly TimeSpan ClosingServer = TimeSpan.FromSeconds(30);

    [MTAThread]
    private static int Main(string[] arguments)
    {
        try
        {
            var line = CommandLine.Parse(arguments);
            switch (line.Action)
            {
                case ServerAction.Register or ServerAction.Unregister when !IsElevated:
                    return RunElevated(arguments);
                case ServerAction.Register:
                    Register(machineWide: true);
                    return 0;
                case ServerAction.RegisterUser:
                    Register(machineWide: false);
                    return 0;
                case ServerAction.Unregister:
                    ComRegistration.Unregister(machineWide: true, line.Unprofile ? new AscomProfile() : null);
                    return 0;
                case ServerAction.UnregisterUser:
                    ComRegistration.Unregister(machineWide: false, new AscomProfile());
                    return 0;
                default:
                    // COM may start a server while the last one is still closing its mounts.
                    var again = false;
                    using (var only = SingleInstance.TryEnter(Mutex, line.Embedding ? ClosingServer : TimeSpan.Zero))
                    {
                        if (only is not null) again = Server.Run(line, arguments);
                    }
                    // Once the mounts are closed and the next server may take the name.
                    if (again)
                        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, line.ForRestart()))?.Dispose();
                    return 0;
            }
        }
        catch (Exception e)
        {
            // There is no window; the exit code and the debugger are what remain.
            Trace.TraceError(e.ToString());
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    private static void Register(bool machineWide)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("The program path is unknown");
        ComRegistration.Register(exe, machineWide, new AscomProfile());
    }

    private static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    private static int RunElevated(string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!, arguments) { UseShellExecute = true, Verb = "runas" };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
