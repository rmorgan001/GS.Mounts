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

/// <summary>Help for support: copies of the settings, and what a developer's run is using.</summary>
public interface ISupport
{
    /// <summary>The support data folder in use, or null.</summary>
    string? SupportDataPath { get; }

    /// <summary>Every mount is simulated and no file is changed.</summary>
    bool SimulatingAll { get; }

    /// <summary>The tray's Support menu shows the developer entries. Setting it may throw if it cannot be saved.</summary>
    bool ShowDeveloperOptions { get; set; }

    /// <summary>Copies can be made.</summary>
    bool CanCopy { get; }

    /// <summary>Writes a support copy now and returns its folder. Failures are thrown, with a message fit to show.</summary>
    string CreateCopy();

    /// <summary>
    /// Zips the newest copy with the recent logs, opens the folder it is in, and returns the zip's path. Failures are
    /// thrown, with a message fit to show.
    /// </summary>
    string CreatePackage();
}
