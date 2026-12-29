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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Support;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>Support packages, for the settings page and the tray.</summary>
/// <param name="snapshots">Null when none are taken.</param>
/// <param name="logFolder">The logs a package takes.</param>
/// <param name="supportPath">The override in use, or null.</param>
/// <param name="simulatingAll">Every mount is simulated.</param>
/// <param name="openFolder">Shows a folder in Explorer.</param>
/// <param name="choices">The developer's choices.</param>
public sealed class SupportTools(
    SnapshotService? snapshots, string logFolder, string? supportPath, bool simulatingAll,
    Action<string> openFolder, SupportChoices choices) : ISupport
{
    // What this start was asked for: a later choice that differs from it waits for a restart.
    private readonly OverrideRequest _atStart = Asked(choices);

    private static OverrideRequest Asked(SupportChoices choices) => choices.Requested ?? new OverrideRequest("", false);

    public bool ShowDeveloperOptions
    {
        get => choices.ShowDeveloperOptions;
        set => choices.ShowDeveloperOptions = value;
    }

    public IReadOnlyList<string> RecentSupportFolders => choices.Recent;

    public string? NextSupportFolder => Asked(choices).Path is { Length: > 0 } path ? path : null;

    public bool NextSimulatingAll => Asked(choices).SimulateAll;

    public bool RestartNeeded => Asked(choices) != _atStart;

    public FolderProblem? UseSupportFolder(string folder) => choices.Use(folder);

    public void SetSimulateAll(bool on) => choices.SetSimulateAll(on);

    public void UseOwnData() => choices.UseOwnData();

    public string? SupportDataPath => supportPath;

    public bool SimulatingAll => simulatingAll;

    public bool CanCopy => snapshots is not null;

    public string CreatePackage()
    {
        var service = Required();
        var path = service.Package(logFolder);
        openFolder(service.Root);
        return path;
    }

    private SnapshotService Required() => snapshots ?? throw new InvalidOperationException(
        "Support packages are not made while using support data or simulating all mounts");
}
