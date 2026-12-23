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
namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>
/// The fit's polar terms are those of the north end of the mount's axis: its equations hold that way in either hemisphere. What is
/// shown or reported speaks of the raised pole (pointing model spec section 2), so south of the equator MA and ME are turned about.
/// </summary>
public static class RaisedPole
{
    /// <summary>The six terms IH, ID, CH, NP, MA and ME as they are to be told at a site in this hemisphere.</summary>
    public static double[] Terms(IReadOnlyList<double> fitted, bool southern)
    {
        var told = fitted.ToArray();
        if (southern) (told[4], told[5]) = (-told[4], -told[5]);
        return told;
    }
}
