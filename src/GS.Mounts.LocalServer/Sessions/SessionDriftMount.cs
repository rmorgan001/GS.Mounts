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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A slot's mount, as the drift alignment sees it. Every slew goes through the session's commands.</summary>
internal sealed class SessionDriftMount(MountSession session, Func<double, double> horizon) : IDriftMount
{
    /// <inheritdoc />
    public DriftMountInfo? Info()
    {
        if (session.ActiveOrNull is not { } mount) return null;
        // The last position polled: the mount is asked nothing.
        var at = mount.State.Current;
        return new DriftMountInfo(
            mount.Options.Geometry.Mode != AlignmentMode.AltAz, mount.Options.Site.LatitudeDegrees,
            mount.Layer.SiderealTimeHours, mount.Layer.Tracking, mount.Layer.Slewing,
            at?.SideOfPier ?? PierSide.Unknown, at?.RaDec,
            // As the ASCOM driver answers Slewing: true until the first poll after the slew.
            at is null ? null : at.Slew != SlewState.None);
    }

    /// <inheritdoc />
    public string? Problem(EquatorialCoordinates target) =>
        session.ActiveOrNull is { } mount
            ? mount.Layer.PreviewSlew(target, GotoSide.Normal).Problem
            : "No mount is connected";

    /// <inheritdoc />
    public double? MinutesAhead(EquatorialCoordinates target) =>
        session.ActiveOrNull is { } mount
            ? session.PreviewSlew(() => mount.Layer.PreviewSlew(target, GotoSide.Normal)).MinutesAhead
            : null;

    /// <inheritdoc />
    public Task SlewTo(EquatorialCoordinates target)
    {
        using var _ = Caller.Named(Caller.Drift);
        // Counterweight down, whatever the mount's GoTo side setting: the whole of the western limit lies ahead.
        return session.Command(layer => layer.SlewToCoordinatesAsync(target, GotoSide.Normal));
    }

    /// <inheritdoc />
    public void AbortSlew()
    {
        if (session.ActiveOrNull is not null) session.Command(layer => layer.AbortSlew());
    }

    /// <inheritdoc />
    public double HorizonAltitude(double azimuthDegrees) => horizon(azimuthDegrees);
}
