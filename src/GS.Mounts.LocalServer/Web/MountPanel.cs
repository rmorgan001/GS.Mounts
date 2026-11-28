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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>One slot's dashboard. All browsers share one place among the slot's clients.</summary>
public sealed class MountPanel(MountSession session, ISettingsService settings, PulseHistory pulses) : IMountPanel
{
    /// <summary>The interface's client id; COM instance ids count up from one.</summary>
    public const long Client = -1;

    public MountPanelState Read()
    {
        var slot = settings.GetSlot(session.Slot);
        var mount = session.ActiveOrNull;
        MountSnapshot? snapshot = null;
        var stale = false;
        if (mount is not null)
        {
            try
            {
                snapshot = mount.State.Read();
            }
            catch (PositionStaleException)
            {
                stale = true;
                // The flags still hold; before the first poll there is nothing at all.
                try
                {
                    snapshot = mount.State.Current;
                }
                catch (PositionStaleException)
                {
                }
            }
        }
        return new MountPanelState(
            session.Slot, slot.DisplayName, mount is not null, session.IsConnected(Client), session.ClientCount,
            slot.ControlMode, snapshot, stale, mount?.Layer.LastError?.Message, mount?.Driver.Capabilities.Mount,
            mount?.Options.Geometry.Mode, mount?.Link.Statistics, pulses.Of(session.Slot), session.SiteChangedBy,
            slot.MoveRates, slot.GuidePulses);
    }

    public void Connect() => session.Connect(Client);

    public void Disconnect() => session.Disconnect(Client);

    public void EmergencyStop() => session.EmergencyStop();

    public bool WouldFlip(EquatorialCoordinates target) =>
        session.ActiveOrNull is { } mount && mount.Options.Geometry.Mode == AlignmentMode.GermanPolar
        && mount.Layer.DestinationSideOfPier(target) != mount.Layer.SideOfPier;

    public void SetTracking(bool on) => Command(layer => layer.Tracking = on);

    public void SetTrackingRate(TrackingRate rate) => Command(layer => layer.TrackingRate = rate);

    public void Slew(EquatorialCoordinates target) => Command(layer => _ = layer.SlewToCoordinatesAsync(target));

    public void Sync(EquatorialCoordinates position) => Command(layer => layer.SyncToCoordinates(position));

    public void MoveAxis(Axis axis, double degreesPerSecond) =>
        Command(layer => layer.MoveAxis(axis, degreesPerSecond));

    public void Abort() => Command(layer => layer.AbortSlew());

    public void Park() => Command(layer => _ = layer.Park());

    public void Unpark() => Command(layer => layer.Unpark());

    public void SetPark() => Command(layer => layer.SetPark());

    public void FindHome() => Command(layer => _ = layer.FindHome());

    public void AutoHome() => Command(layer => _ = layer.AutoHome());

    public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond) =>
        Command(layer => layer.PulseGuide(direction, milliseconds, degreesPerSecond));

    private void Command(Action<PointingLayer> command) => session.Command(command);
}
