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

/// <summary>A mount's settings, or the server's, as a JSON file to keep or to carry elsewhere.</summary>
public interface ISettingsFiles
{
    /// <summary>The saved settings of a slot, as a file's text.</summary>
    string ExportSlot(int slot);

    /// <summary>The server's saved settings, as a file's text. The access code is left out.</summary>
    string ExportServer();

    /// <summary>
    /// Replaces a slot's settings with a file's, whichever slot it was written from. Refused while the mount is
    /// connected. A refusal is thrown, with a message fit to show, and nothing is changed.
    /// </summary>
    void ImportSlot(int slot, string json);

    /// <summary>Replaces the server's settings with a file's, keeping the access code. Refused likewise.</summary>
    void ImportServer(string json);
}
