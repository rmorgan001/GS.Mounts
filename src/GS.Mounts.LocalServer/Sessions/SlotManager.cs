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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>The six sessions. They share nothing that one slot could hold up another with.</summary>
public sealed class SlotManager : IDisposable
{
    private readonly MountSession[] _sessions;

    public SlotManager(SessionServices services) => _sessions =
    [
        .. Enumerable.Range(1, SlotSettings.SlotCount).Select(slot => new MountSession(slot, services))
    ];

    public IReadOnlyList<MountSession> Sessions => _sessions;

    /// <summary>The session of a slot, numbered from 1.</summary>
    public MountSession this[int slot] => slot is >= 1 and <= SlotSettings.SlotCount
        ? _sessions[slot - 1]
        : throw new ArgumentOutOfRangeException(nameof(slot), slot, $"Slots are numbered 1 to {SlotSettings.SlotCount}");

    /// <summary>A guide pulse is being carried out on some slot.</summary>
    public bool AnyPulseActive => _sessions.Any(session => session.IsPulseGuiding);

    /// <summary>STOP ALL: every slot at once, so that none waits for another.</summary>
    public void EmergencyStopAll() => Parallel.ForEach(_sessions, session => session.EmergencyStop());

    public void Dispose() => Parallel.ForEach(_sessions, session => session.Dispose());
}
