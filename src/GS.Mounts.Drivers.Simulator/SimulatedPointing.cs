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

/// <summary>One simulated sync as the pointing model sees it: where the target is in mechanical coordinates and how far the mount's reading is from it.</summary>
/// <param name="HourAngle">Target mechanical hour angle hₘ (radians).</param>
/// <param name="Declination">Target mechanical declination δₘ (radians); beyond 90° on the flipped side.</param>
/// <param name="DeltaHourAngle">Δh = hₘ(reading) − hₘ(target), wrapped (radians).</param>
/// <param name="DeltaDeclination">Δδ = δₘ(reading) − δₘ(target) (radians).</param>
public readonly record struct SimulatedMeasurement(double HourAngle, double Declination, double DeltaHourAngle, double DeltaDeclination);

/// <summary>
/// Exact vector geometry of a mount with pointing errors (pointing model spec section 15), for a northern or southern site.
/// Frame: X to the meridian at the equator, Y to the west, Z to the true pole. The mount's pole is the true pole rotated by a real
/// rotation matrix; the declination axis is tilted by the non-perpendicularity and the optical axis by the cone error; the index errors
/// are encoder offsets; then flexure and refraction displace the direction towards the horizon. Nothing here uses the fitter's equations.
/// </summary>
public static class SimulatedPointing
{
    private const double Arcsec = Math.PI / 180 / 3600;

    /// <summary>The true geometric sky position (h, δ) of what the telescope sees when the mount reads (hRead, decRead).</summary>
    public static (double Hour, double Dec) TrueSky(SimulatedPointingErrors e, double latitude, double hRead, double decRead)
    {
        var thetaH = hRead - e.IndexHourAngleArcseconds * Arcsec;
        var thetaD = decRead - e.IndexDeclinationArcseconds * Arcsec;
        var np = e.NonPerpendicularArcseconds * Arcsec;
        var ch = e.ConeArcseconds * Arcsec;

        // In the mount frame (Z' is the mount pole): u the equator point at the hour angle, w the declination axis, tilted towards the pole by NP.
        V3 z = new(0, 0, 1);
        V3 u = new(Math.Cos(thetaH), Math.Sin(thetaH), 0);
        var w0 = Cross(z, u);
        var w = Add(Scale(w0, Math.Cos(np)), Scale(z, Math.Sin(np)));
        var o1 = Add(Scale(u, Math.Cos(thetaD)), Scale(Cross(u, w), Math.Sin(thetaD)));
        var optical = Add(Scale(o1, Math.Cos(ch)), Scale(w, -Math.Sin(ch)));

        // Into the sky frame: the mount frame is the sky frame rotated by theta about (MA, ME, 0), which takes the true pole to (ME, -MA, 1).
        var ma = e.PolarAzimuthArcseconds * Arcsec;
        var me = e.PolarElevationArcseconds * Arcsec;
        var theta = Math.Sqrt(ma * ma + me * me);
        var v = theta == 0 ? optical : Rotate(optical, new V3(ma / theta, me / theta, 0), theta);

        // Displacements towards the horizon: the telescope sags, and the star is lower than it looks.
        var zenith = new V3(Math.Cos(latitude), 0, Math.Sin(latitude));
        if (e.FlexureArcseconds != 0) v = Lower(v, zenith, e.FlexureArcseconds * Arcsec * Math.Cos(Altitude(v, zenith)));
        if (e.RefractionArcseconds != 0)
        {
            var zd = Math.PI / 2 - Altitude(v, zenith);
            if (zd < 85 * Math.PI / 180) v = Lower(v, zenith, e.RefractionArcseconds * Arcsec * Math.Tan(zd));
        }

        return (Math.Atan2(v.Y, v.X), Math.Asin(Math.Clamp(v.Z, -1, 1)));
    }

    /// <summary>
    /// What the mount reads when the telescope really points at a sky position: the inverse of <see cref="TrueSky"/>, found by iteration
    /// (the map is close to the identity). Reading beyond 90° declination is the flipped side. Not defined within about 10° of the pole.
    /// </summary>
    public static (double Hour, double Dec) Reading(SimulatedPointingErrors e, double latitude, double hTrue, double decTrue, bool flipped)
    {
        var sign = flipped ? -1.0 : 1.0;
        var h = flipped ? hTrue + Math.PI : hTrue;
        var d = flipped ? Math.PI - decTrue : decTrue;
        for (var i = 0; i < 200; i++)
        {
            var (ht, dt) = TrueSky(e, latitude, h, d);
            var dh = Wrap(ht - hTrue);
            var dd = dt - decTrue;
            if (Math.Abs(dh) < 1e-14 && Math.Abs(dd) < 1e-14) break;
            h -= dh;
            d -= sign * dd;
        }

        return (Wrap(h), d);
    }

    /// <summary>The error the pointing model would see for a sync on a target: reading minus target, in mechanical coordinates.</summary>
    public static SimulatedMeasurement Measure(SimulatedPointingErrors e, double latitude, double hTrue, double decTrue, bool flipped)
    {
        var (hRead, dRead) = Reading(e, latitude, hTrue, decTrue, flipped);
        var hTarget = Wrap(flipped ? hTrue + Math.PI : hTrue);
        var dTarget = flipped ? Math.PI - decTrue : decTrue;
        return new SimulatedMeasurement(hTarget, dTarget, Wrap(hRead - hTarget), dRead - dTarget);
    }

    private static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));

    private static double Altitude(V3 v, V3 zenith) => Math.Asin(Math.Clamp(Dot(v, zenith), -1, 1));

    // Moves a direction down the vertical circle by an angle.
    private static V3 Lower(V3 v, V3 zenith, double angle)
    {
        var up = Sub(zenith, Scale(v, Dot(zenith, v)));
        var length = Math.Sqrt(Dot(up, up));
        if (length < 1e-12) return v;

        var down = Scale(up, -1 / length);
        return Normalise(Add(Scale(v, Math.Cos(angle)), Scale(down, Math.Sin(angle))));
    }

    private static V3 Rotate(V3 v, V3 k, double angle) =>
        Add(Add(Scale(v, Math.Cos(angle)), Scale(Cross(k, v), Math.Sin(angle))), Scale(k, Dot(k, v) * (1 - Math.Cos(angle))));

    private readonly record struct V3(double X, double Y, double Z);

    private static V3 Add(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    private static V3 Sub(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    private static V3 Scale(V3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    private static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    private static V3 Normalise(V3 a) => Scale(a, 1 / Math.Sqrt(Dot(a, a)));
}
