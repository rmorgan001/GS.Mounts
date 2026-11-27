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
using GS.Mounts.LocalServer;
using GS.Mounts.LocalServer.Com;

internal static class Program
{
    [MTAThread]
    private static int Main(string[] args)
    {
        var options = args.Select(a => a.TrimStart('-', '/').ToLowerInvariant()).ToHashSet();
        Log.Write($"start args=[{string.Join(' ', args)}] elevated={IsElevated} .NET {Environment.Version}");
        try
        {
            if (options.Contains("registeruser")) { ComRegistration.Register(perUser: true); return 0; }
            if (options.Contains("unregisteruser")) { ComRegistration.Unregister(perUser: true, removeProfile: true); return 0; }
            if (options.Contains("register") || options.Contains("regserver"))
                return IsElevated ? Run(() => ComRegistration.Register(perUser: false)) : Elevate(args);
            if (options.Contains("unregister") || options.Contains("unregserver"))
                return IsElevated
                    ? Run(() => ComRegistration.Unregister(perUser: false, options.Contains("unprofile")))
                    : Elevate(args);

            using var mutex = new Mutex(true, @"Global\GreenSwampMounts.LocalServer", out var first);
            if (!first) return 0;

            ServerLifetime.StartedByCom = options.Contains("embedding");
            var cookies = new[]
            {
                ClassFactory.Register(typeof(Telescope1), () => new Telescope1()),
                ClassFactory.Register(typeof(Telescope2), () => new Telescope2())
            };
            ServerLifetime.Start();
            Marshal(ClassFactory.CoResumeClassObjects());
            ServerLifetime.Shutdown.Wait();

            ClassFactory.CoSuspendClassObjects();
            foreach (var cookie in cookies) ClassFactory.CoRevokeClassObject(cookie);
            Log.Write("shutdown");
            return 0;
        }
        catch (Exception e)
        {
            Log.Write($"fatal: {e}");
            return 1;
        }
    }

    private static void Marshal(int hr) => System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(hr);

    private static int Run(Action action) { action(); return 0; }

    private static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    private static int Elevate(string[] args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas" };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
