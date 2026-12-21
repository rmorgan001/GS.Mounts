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
namespace GS.Mounts.Drivers.Simulator;

/// <summary>
/// The pointing errors a simulated mount has (pointing model spec section 15). Each is a real physical fault of the mount, built from
/// vector geometry in <see cref="SimulatedPointing"/> and not from the model's own equations, so a wrong sign in the fitter cannot
/// agree with a wrong sign here. All are off (zero) by default and can change while running.
/// </summary>
public sealed class SimulatedPointingErrors
{
    /// <summary>Index error in hour angle, arcseconds: the hour-angle encoder reads this much more westerly than the axis really is.</summary>
    public double IndexHourAngleArcseconds { get; set; }

    /// <summary>Index error in declination, arcseconds: the declination encoder reads this much more northerly than the axis really is.</summary>
    public double IndexDeclinationArcseconds { get; set; }

    /// <summary>Cone error, arcseconds: the optical axis is tilted from square to the declination axis. CH &gt; 0 tilts it towards the east side (normal orientation).</summary>
    public double ConeArcseconds { get; set; }

    /// <summary>Non-perpendicularity, arcseconds: the declination axis is tilted from square to the hour-angle axis. NP &gt; 0 tilts its west end (normal orientation) towards the pole.</summary>
    public double NonPerpendicularArcseconds { get; set; }

    /// <summary>Polar azimuth error, arcseconds: the mount's pole is this far east of the true pole (negative: west).</summary>
    public double PolarAzimuthArcseconds { get; set; }

    /// <summary>Polar elevation error, arcseconds: the mount's pole is this far above the true pole (negative: below).</summary>
    public double PolarElevationArcseconds { get; set; }

    /// <summary>A flexure-like sag, arcseconds at the horizon: the telescope points this much (times the cosine of its altitude) below where the mount thinks.</summary>
    public double FlexureArcseconds { get; set; }

    /// <summary>
    /// Refraction, arcseconds at 45° altitude (about 57 for ordinary air): the sky is lifted towards the zenith by this times the tangent
    /// of the zenith distance, so a star's geometric position is below where the telescope sees it. 0 is no atmosphere.
    /// </summary>
    public double RefractionArcseconds { get; set; }
}
