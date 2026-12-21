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

/// <summary>The six terms of the pointing model, in the order every vector and matrix of the engine uses (spec section 5).</summary>
public enum PointingTerm
{
    /// <summary>Index error in hour angle: IH &gt; 0 means the mount's hour angle reads more westerly than the sky.</summary>
    IH = 0,

    /// <summary>Index error in declination: ID &gt; 0 means the mount's declination reads more northerly.</summary>
    ID = 1,

    /// <summary>Cone (collimation) error.</summary>
    CH = 2,

    /// <summary>Non-perpendicularity of the hour-angle and declination axes.</summary>
    NP = 3,

    /// <summary>Polar axis in azimuth: MA &gt; 0 means the mount's pole is east of the true pole.</summary>
    MA = 4,

    /// <summary>Polar axis in elevation: ME &gt; 0 means the mount's pole is above the true pole.</summary>
    ME = 5,
}
