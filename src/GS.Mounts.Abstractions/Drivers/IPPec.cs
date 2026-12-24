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
namespace GS.Mounts.Abstractions.Drivers;

/// <summary>A driver whose mount may have pPEC: periodic error correction trained and kept in the controller.</summary>
public interface IPPec
{
    /// <summary>The connected mount has it.</summary>
    bool CanPPec { get; }

    /// <summary>The correction is on.</summary>
    bool PPecOn { get; }

    /// <summary>The mount is training, as far as it has last been heard.</summary>
    bool PPecTraining { get; }

    /// <summary>Switches the correction.</summary>
    void SetPPec(bool on);

    /// <summary>Starts or stops training.</summary>
    void SetPPecTraining(bool on);

    /// <summary>Asks the mount whether it is still training.</summary>
    bool ReadPPecTraining();

    /// <summary>
    /// Called before a program switches the correction or a training on through the driver's own API, which does not
    /// pass the server's rules by itself: it throws when that is not allowed now. Set by whoever holds the connection.
    /// </summary>
    Action? ClientSwitchingOn { get; set; }
}
