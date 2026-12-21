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
namespace GS.Mounts.PointingModel.Models;

/// <summary>The status the engine itself can decide from one fit (spec section 6.5). The rest need history and live in the service.</summary>
public enum FitStatus
{
    /// <summary>Even the four-term set {IH, ID, MA, ME} is not supported by the data yet.</summary>
    Collecting,

    /// <summary>The data support at least {IH, ID, MA, ME}, with at least 5 measurements and 4 degrees of freedom.</summary>
    Fitted,
}
