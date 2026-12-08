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

/// <summary>
/// A simulated mount whose worm is not perfect: what a guide camera would see of its right ascension, for trying
/// periodic error correction without a sky.
/// </summary>
public interface ISimulatedPeriodicError
{
    /// <summary>The simulated worm's error is switched on.</summary>
    bool HasPeriodicError { get; }

    /// <summary>
    /// How far ahead of its motor position the right ascension axis really is, in arcseconds, west positive, at a worm
    /// phase in [0, 1).
    /// </summary>
    double PeriodicErrorArcseconds(double wormPhase);
}
