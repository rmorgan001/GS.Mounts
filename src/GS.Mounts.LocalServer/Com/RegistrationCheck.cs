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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Ui;
using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Com;

/// <summary>The classes root as one kind of program sees it.</summary>
/// <param name="Name">"64-bit" or "32-bit".</param>
/// <param name="Root">Where its classes are looked up.</param>
public sealed record ClassesView(string Name, RegistryKey Root);

/// <summary>
/// Compares what Windows and the ASCOM Profile have recorded with what <see cref="ComRegistration"/> would write
/// for the running program. Only reads.
/// </summary>
/// <param name="exePath">The running program.</param>
/// <param name="profile">The ASCOM Profile.</param>
/// <param name="views">Opens the classes roots to look in; Windows' own if not given.</param>
/// <param name="machineWide">Whether a ProgId is registered for all users.</param>
/// <param name="disposeViews">The roots opened are this check's to close.</param>
public sealed class RegistrationCheck(
    string exePath, IAscomProfile profile, Func<IReadOnlyList<ClassesView>>? views = null,
    Func<string, bool>? machineWide = null, bool disposeViews = true)
{
    private const string TelescopeCategory = "{5F2A3C41-7FBC-41A3-A04C-31CA94D06407}";
    private const string NotRegistered = "Not registered with Windows";

    /// <summary>Looks and reports.</summary>
    public RegistrationReport Run()
    {
        var looked = (views ?? Windows)();
        try
        {
            var problems = new List<string>();
            var unreadable = false;
            var entries = ComClasses.All.Select(served =>
            {
                var id = served.Type.GUID.ToString("B").ToUpperInvariant();
                var found = looked.Select(view => (view.Name, Problems: Compare(view.Root, served, id))).ToList();
                // Missing from every view is said once; a difference is said for the views that have it.
                var wrong = found.All(f => f.Problems is null)
                    ? [NotRegistered]
                    : found.SelectMany(f => (f.Problems ?? [NotRegistered]).Select(p => (View: f.Name, Problem: p)))
                        .GroupBy(p => p.Problem)
                        .Select(g => g.Count() == looked.Count
                            ? g.Key
                            : $"{string.Join(", ", g.Select(p => p.View))}: {g.Key}")
                        .ToList();
                // What follows concerns the Chooser alone.
                var windowsAgrees = wrong.Count == 0;
                string? chooser = null;
                if (served.IsTelescope && !unreadable)
                {
                    try
                    {
                        var shown = chooser = profile.Description(served.ProgId);
                        var expected = SlotLabel.ChooserName(served.Slot);
                        if (shown is null) wrong.Add("It is not in the ASCOM Chooser");
                        else if (shown != expected) wrong.Add($"The ASCOM Chooser calls it \"{shown}\"");
                    }
                    catch (Exception e)
                    {
                        unreadable = true;
                        problems.Add($"The ASCOM Profile: {e.Message}");
                    }
                }
                var name = served.IsTelescope ? SlotLabel.ChooserName(served.Slot) : $"Mount API {served.Slot}";
                var records = looked.Select(view => Record(view, served, id)).ToList();
                return new RegistrationEntry(name, served.ProgId, id, wrong, windowsAgrees, chooser, records);
            }).ToList();

            var registered = entries.Any(e => !e.Problems.Contains(NotRegistered));
            if (registered && looked.Any(view => !ApplicationAgrees(view.Root)))
                problems.Add("The server's shared application entry (AppID) is missing or differs");
            var everyone = ComClasses.All.All(c => (machineWide ?? ForAllUsers)(c.ProgId));
            var note = registered && !everyone
                ? "Registered for this user only: applications run as administrator will not see the drivers"
                : null;
            return new RegistrationReport(exePath, entries, problems, note);
        }
        finally
        {
            if (disposeViews)
                foreach (var view in looked) view.Root.Dispose();
        }
    }

    // What is there, whether or not it is right.
    private static WindowsRecord Record(ClassesView view, ComClass served, string id)
    {
        using var type = view.Root.OpenSubKey($@"CLSID\{id}");
        using var category = type?.OpenSubKey($@"Implemented Categories\{TelescopeCategory}");
        return new WindowsRecord(
            view.Name, Value(view.Root, $@"{served.ProgId}\CLSID"), type?.GetValue(null) as string,
            type is null ? null : Value(type, "LocalServer32")?.Trim('"'), type?.GetValue("AppId") as string,
            served.IsTelescope ? category is not null : null);
    }

    // Null if Windows knows neither the ProgId nor the class.
    private List<string>? Compare(RegistryKey root, ComClass served, string id)
    {
        var named = Value(root, $@"{served.ProgId}\CLSID");
        using var type = root.OpenSubKey($@"CLSID\{id}");
        if (named is null && type is null) return null;

        var wrong = new List<string>();
        if (!Same(named, id))
            wrong.Add(named is null ? "The ProgId is not registered" : $"The ProgId leads to {named}");
        if (type is null)
        {
            wrong.Add($"The class {id} is not registered");
            return wrong;
        }
        if (!Same(type.GetValue(null) as string, served.ProgId) || !Same(Value(type, "ProgId"), served.ProgId))
            wrong.Add($"The class is named {type.GetValue(null) ?? "nothing"}");
        if (!Same(type.GetValue("AppId") as string, ComIds.AppId)) wrong.Add("The class has another AppId");
        var program = Value(type, "LocalServer32");
        if (!Same(program?.Trim('"'), exePath))
            wrong.Add(program is null ? "No program is registered" : $"It starts {program.Trim('"')}");
        if (served.IsTelescope)
        {
            using var category = type.OpenSubKey($@"Implemented Categories\{TelescopeCategory}");
            if (category is null) wrong.Add("It is not marked as an ASCOM telescope");
        }
        return wrong;
    }

    private static bool ApplicationAgrees(RegistryKey root)
    {
        using var application = root.OpenSubKey($@"APPID\{ComIds.AppId}");
        return application is not null
               && Same(Value(root, @"APPID\GS.Mounts.LocalServer.exe", "AppID"), ComIds.AppId);
    }

    private static string? Value(RegistryKey root, string key, string? name = null)
    {
        using var sub = root.OpenSubKey(key);
        return sub?.GetValue(name) as string;
    }

    private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // The merged classes root, which is what programs not run as administrator are served from.
    private static IReadOnlyList<ClassesView> Windows() =>
    [
        new("64-bit", RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64)),
        new("32-bit", RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry32))
    ];

    private static bool ForAllUsers(string progId)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey($@"SOFTWARE\Classes\{progId}");
        return key is not null;
    }
}
