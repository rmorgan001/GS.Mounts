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
using System.Runtime.CompilerServices;

namespace GS.Mounts.Abstractions.Monitoring;

/// <summary>Where everything is logged. Calls never block and never write on the caller's thread.</summary>
public interface IMonitor
{
    /// <summary>False if such an entry would be thrown away, so the caller need not build its message.</summary>
    bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type);

    /// <summary>Logs an entry.</summary>
    void Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
        [CallerMemberName] string method = "");

    /// <summary>Records a guide pulse for the chart.</summary>
    void Pulse(PulseEntry pulse);

    /// <summary>Writes lines to a slot's chart log, as they are.</summary>
    /// <param name="slot">Slot number.</param>
    /// <param name="chart">Plot or Pulses, which names the file.</param>
    /// <param name="lines">Complete lines of the chart log.</param>
    void Chart(int slot, string chart, IReadOnlyList<string> lines) { }
}
