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
using System.Globalization;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using GS.Mounts.Infrastructure.Support;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// The account of the computer written at each start, as GSServer writes: GSSEnvironment{date}_{time}.log in the
/// server's folder of the log folder, the last three kept, those of earlier versions in the log folder itself included. The user's, computer's and domain's names are masked, in paths too.
/// </summary>
public static class EnvironmentFile
{
    /// <summary>The files kept.</summary>
    public const int Kept = 3;

    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(15);

    // Queries stop being begun once the whole file has taken this long.
    private static readonly TimeSpan Allowed = TimeSpan.FromSeconds(30);

    /// <summary>Writes the file and removes the oldest beyond three. Returns its path.</summary>
    /// <param name="logFolder">The log folder.</param>
    /// <param name="arguments">The server's arguments.</param>
    /// <exception cref="IOException">It cannot be written.</exception>
    public static string Write(string logFolder, IReadOnlyList<string> arguments)
    {
        var folder = Path.Combine(logFolder, GS.Mounts.Infrastructure.Logging.LogFiles.FolderOf(0));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder,
            string.Create(CultureInfo.InvariantCulture,
                $"{SnapshotService.EnvironmentPrefix}{DateTime.Now:yyyy-MM-dd_HHmmss}.log"));
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Text(arguments), new UTF8Encoding(true));
        File.Move(temporary, path, overwrite: true);
        // Their names give their order.
        foreach (var old in SnapshotService.EnvironmentFiles(logFolder).Skip(Kept))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("{0} could not be removed: {1}", Path.GetFileName(old), e.Message);
            }
        }
        return path;
    }

    /// <summary>The first and last letters of a name, with stars between.</summary>
    public static string Mask(string text) =>
        text.Length < 3 ? text : text[0] + new string('*', text.Length - 2) + text[^1];

    /// <summary>A path, or any text, with the name after each \Users\ masked.</summary>
    public static string MaskPath(string path)
    {
        const string users = "\\Users\\";
        var at = path.IndexOf(users, StringComparison.OrdinalIgnoreCase);
        while (at >= 0)
        {
            var start = at + users.Length;
            var end = path.IndexOf('\\', start);
            if (end < 0) end = path.Length;
            path = path[..start] + Mask(path[start..end]) + path[end..];
            at = path.IndexOf(users, start, StringComparison.OrdinalIgnoreCase);
        }
        return path;
    }

    private static string Text(IReadOnlyList<string> arguments)
    {
        var started = Stopwatch.StartNew();
        var text = new StringBuilder();
        void Line(FormattableString line) => text.AppendLine(FormattableString.Invariant(line));
        // One section's failure does not lose the others.
        void Section(string title, Action body)
        {
            text.Append("--- ").Append(title).AppendLine(" ---");
            try
            {
                body();
            }
            catch (Exception e)
            {
                Line($"Error: {e.Message}");
            }
            text.AppendLine();
        }

        text.AppendLine("=== GS MOUNTS ENVIRONMENT LOG ===");
        Line($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line($"UTC: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine();

        Section("Application", () =>
        {
            var assembly = typeof(EnvironmentFile).Assembly;
            var program = Environment.ProcessPath ?? "";
            Line($"Name: {assembly.GetName().Name}");
            Line($"Version: {assembly.GetName().Version}");
            Line($"File Version: {assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version}");
            Line($"Product Version: {assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}");
            Line($"Copyright: {assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright}");
            var file = Path.Combine(AppContext.BaseDirectory, assembly.GetName().Name + ".dll");
            if (File.Exists(file)) Line($"Build Date: {File.GetLastWriteTime(file):yyyy-MM-dd HH:mm:ss}");
            Line($"Location: {MaskPath(program)}");
        });
        Section("Operating System", () =>
        {
            Line($"OS: {Environment.OSVersion}");
            Line($"Version: {Environment.OSVersion.Version}");
            Line($"Platform: {Environment.OSVersion.Platform}");
            Line($"Service Pack: {Environment.OSVersion.ServicePack}");
            Line($"64-bit OS: {Environment.Is64BitOperatingSystem}");
            Line($"Machine Name: {Mask(Environment.MachineName)}");
            Line($"User Domain: {Mask(Environment.UserDomainName)}");
            Line($"User Name: {Mask(Environment.UserName)}");
            Line($"System Directory: {Environment.SystemDirectory}");
            Line($"Uptime: {TimeSpan.FromMilliseconds(Environment.TickCount64):dd\\:hh\\:mm\\:ss}");
        });
        Section("Runtime", () =>
        {
            Line($"CLR Version: {Environment.Version}");
            Line($"Framework: {RuntimeInformation.FrameworkDescription}");
            Line($"64-bit Process: {Environment.Is64BitProcess}");
            Line($"Processor Count: {Environment.ProcessorCount}");
            Line($"System Page Size: {Environment.SystemPageSize:N0} bytes");
            using var identity = WindowsIdentity.GetCurrent();
            Line($"Running as Admin: {new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)}");
        });
        Section("Process", () =>
        {
            using var process = Process.GetCurrentProcess();
            Line($"Process ID: {process.Id}");
            Line($"Process Name: {process.ProcessName}");
            Line($"Start Time: {process.StartTime:yyyy-MM-dd HH:mm:ss}");
            Line($"Threads: {process.Threads.Count}");
            Line($"Handles: {process.HandleCount}");
            Line($"Working Set: {process.WorkingSet64 / (1024.0 * 1024):N2} MB");
            Line($"Private Memory: {process.PrivateMemorySize64 / (1024.0 * 1024):N2} MB");
            Line($"Virtual Memory: {process.VirtualMemorySize64 / (1024.0 * 1024):N2} MB");
            Line($"Peak Working Set: {process.PeakWorkingSet64 / (1024.0 * 1024):N2} MB");
            Line($"GC Memory: {GC.GetTotalMemory(false) / (1024.0 * 1024):N2} MB");
            Line($"GC Max Generation: {GC.MaxGeneration}");
            Line($"Command Line Arguments: {arguments.Count}");
            for (var i = 0; i < arguments.Count && i < 10; i++) Line($"  [{i}]: {MaskPath(arguments[i])}");
        });
        Section("Culture & Locale", () =>
        {
            var culture = CultureInfo.CurrentCulture;
            var ui = CultureInfo.CurrentUICulture;
            Line($"Current Culture: {culture.Name} ({culture.DisplayName})");
            Line($"UI Culture: {ui.Name} ({ui.DisplayName})");
            Line($"Installed UI Culture: {CultureInfo.InstalledUICulture.Name}");
            Line($"Time Zone: {TimeZoneInfo.Local.DisplayName}");
            Line($"UTC Offset: {TimeZoneInfo.Local.BaseUtcOffset}");
            Line($"DST Active: {TimeZoneInfo.Local.IsDaylightSavingTime(DateTime.Now)}");
        });
        // GSServer's heading, though these pages are not WPF's: the log tools look for it.
        Section("WPF Environment", () =>
        {
            var screens = System.Windows.Forms.Screen.AllScreens;
            if (screens.Length == 0) return;
            var primary = System.Windows.Forms.Screen.PrimaryScreen ?? screens[0];
            var all = System.Windows.Forms.SystemInformation.VirtualScreen;
            var work = primary.WorkingArea;
            Line($"Primary Screen: {primary.Bounds.Width} x {primary.Bounds.Height}");
            Line($"Virtual Screen: {all.Width} x {all.Height}");
            Line($"Work Area: {work.X},{work.Y},{work.Width},{work.Height}");
        });
        Section("Extended Information (WMI)", () =>
        {
            void Query(string what, string query, Action<ManagementBaseObject> take)
            {
                if (started.Elapsed > Allowed)
                {
                    Line($"{what}: skipped, as the queries took too long");
                    return;
                }
                try
                {
                    using var searcher = new ManagementObjectSearcher(query);
                    searcher.Options.Timeout = QueryTimeout;
                    using var results = searcher.Get();
                    foreach (var found in results)
                        using (found)
                            take(found);
                }
                catch (Exception e)
                {
                    Line($"{what}: Failed: {e.Message}");
                }
            }
            static double Gigabytes(object? bytes, double unit) =>
                Convert.ToInt64(bytes, CultureInfo.InvariantCulture) / unit;
            Query("Operating System Details",
                "SELECT Caption, Version, BuildNumber, OSArchitecture, TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem",
                o =>
                {
                    Line($"OS Caption: {o["Caption"]}");
                    Line($"OS Version: {o["Version"]}");
                    Line($"OS Build: {o["BuildNumber"]}");
                    Line($"OS Architecture: {o["OSArchitecture"]}");
                    Line($"Total Visible Memory: {Gigabytes(o["TotalVisibleMemorySize"], 1024.0 * 1024):N2} GB");
                    Line($"Free Physical Memory: {Gigabytes(o["FreePhysicalMemory"], 1024.0 * 1024):N2} GB");
                });
            Query("Computer System", "SELECT TotalPhysicalMemory, Manufacturer, Model FROM Win32_ComputerSystem", o =>
            {
                Line($"Total Physical Memory: {Gigabytes(o["TotalPhysicalMemory"], 1024.0 * 1024 * 1024):N2} GB");
                Line($"Manufacturer: {o["Manufacturer"]}");
                Line($"Model: {o["Model"]}");
            });
            Query("Processor",
                "SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, CurrentClockSpeed FROM Win32_Processor",
                o =>
                {
                    Line($"CPU: {o["Name"]}");
                    Line($"Physical Cores: {o["NumberOfCores"]}");
                    Line($"Logical Processors: {o["NumberOfLogicalProcessors"]}");
                    Line($"Max Clock Speed: {o["MaxClockSpeed"]} MHz");
                    Line($"Current Clock Speed: {o["CurrentClockSpeed"]} MHz");
                });
            Query("Video Controller",
                "SELECT Name, AdapterRAM, DriverVersion, VideoModeDescription FROM Win32_VideoController", o =>
                {
                    Line($"Video Card: {o["Name"]}");
                    if (o["AdapterRAM"] is { } memory) Line($"Video RAM: {Gigabytes(memory, 1024.0 * 1024):N0} MB");
                    Line($"Driver Version: {o["DriverVersion"]}");
                    Line($"Video Mode: {o["VideoModeDescription"]}");
                });
        });
        Section("Paths", () =>
        {
            Line($"Current Directory: {MaskPath(Environment.CurrentDirectory)}");
            Line($"Base Directory: {MaskPath(AppContext.BaseDirectory)}");
            Line($"Temp Path: {MaskPath(Path.GetTempPath())}");
            foreach (var (name, folder) in new[]
                     {
                         ("AppData (Roaming)", Environment.SpecialFolder.ApplicationData),
                         ("AppData (Local)", Environment.SpecialFolder.LocalApplicationData),
                         ("My Documents", Environment.SpecialFolder.MyDocuments),
                         ("Program Files", Environment.SpecialFolder.ProgramFiles),
                         ("Program Files (x86)", Environment.SpecialFolder.ProgramFilesX86)
                     })
                Line($"{name}: {MaskPath(Environment.GetFolderPath(folder))}");
        });
        Section("Drives", () =>
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady) continue;
                    var free = drive.AvailableFreeSpace / (1024.0 * 1024 * 1024);
                    var total = drive.TotalSize / (1024.0 * 1024 * 1024);
                    Line($"{drive.Name} ({drive.DriveType}): {free:N2} GB free / {total:N2} GB total ({free / total * 100:N1}%)");
                }
                catch (IOException e)
                {
                    Line($"{drive.Name}: Error - {e.Message}");
                }
            }
        });
        text.AppendLine("=== END LOG ===");
        return text.ToString();
    }
}
