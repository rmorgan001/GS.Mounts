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
namespace GS.Mounts.Abstractions.Ui;

/// <summary>Why a folder cannot be used as support data.</summary>
public enum FolderProblem
{
    /// <summary>It holds no settings.json, or is not named by its full path.</summary>
    NoSettings,

    /// <summary>It is the server's own data folder, or inside it.</summary>
    OwnFolder
}

/// <summary>Help for support: packages to send, and what a developer's run is using.</summary>
public interface ISupport
{
    /// <summary>The support data folder in use, or null.</summary>
    string? SupportDataPath { get; }

    /// <summary>Every mount is simulated and no file is changed.</summary>
    bool SimulatingAll { get; }

    /// <summary>
    /// The developer's tools show on the settings page. Setting it may throw if it cannot be saved.
    /// </summary>
    bool ShowDeveloperOptions { get; set; }

    /// <summary>The support folders last used, newest first.</summary>
    IReadOnlyList<string> RecentSupportFolders { get; }

    /// <summary>The support folder the next start is asked to use, or null for the usual data.</summary>
    string? NextSupportFolder { get; }

    /// <summary>The next start is asked to simulate every mount.</summary>
    bool NextSimulatingAll { get; }

    /// <summary>A choice made since this start waits for the server to be restarted.</summary>
    bool RestartNeeded { get; }

    /// <summary>
    /// Takes up a support folder from the next start, typed or pasted, perhaps in quotes. Returns why it cannot be
    /// used, or null once taken. Throws if the choice cannot be saved.
    /// </summary>
    FolderProblem? UseSupportFolder(string folder);

    /// <summary>Every mount is simulated from the next start, or not. Throws if the choice cannot be saved.</summary>
    void SetSimulateAll(bool on);

    /// <summary>The usual data and mounts from the next start. Throws if the choice cannot be saved.</summary>
    void UseOwnData();

    /// <summary>Copies can be made, and so packages.</summary>
    bool CanCopy { get; }

    /// <summary>
    /// Copies the settings, zips the copy with the recent logs, opens the folder it is in, and returns the zip's path.
    /// Failures are thrown, with a message fit to show.
    /// </summary>
    string CreatePackage();
}
