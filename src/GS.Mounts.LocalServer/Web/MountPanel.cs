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
using GS.Mounts.Abstractions;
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

    private const int LongestParkName = 64;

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
            slot.MoveRates, slot.GuidePulses, slot.Park);
    }

    public void Connect() => session.Connect(Client);

    public void Disconnect() => session.Disconnect(Client);

    public void ChoosePark(string? name)
    {
        // A change takes effect between motions, so a park under way would still go to the old place.
        if (session.ActiveOrNull?.Layer.Slewing == true)
            throw new SettingsException("Choose the park position when the mount is not slewing");
        Change(park =>
        {
            if (name is not null) Existing(park, name);
            return park with { Name = name };
        });
    }

    public void SaveParkPosition(string? previous, ParkPosition park)
    {
        var name = park.Name?.Trim() ?? "";
        if (name.Length is 0 or > LongestParkName)
            throw new SettingsException($"A park position needs a name of 1 to {LongestParkName} characters");
        var (one, two) = (park.Position.Axis1Degrees, park.Position.Axis2Degrees);
        if (!(Math.Abs(one) <= 360 && Math.Abs(two) <= 360))
            throw new SettingsException("The axis angles must be within 360 degrees");
        // A German mount's travel has no such bounds; a fork or altazimuth mount's does.
        if (session.ActiveOrNull is { } mount && mount.Options.Geometry.Mode != AlignmentMode.GermanPolar
            && !new AxisGeometry(mount.Options.Geometry).IsWithinAxisLimits(park.Position))
            throw new SettingsException("The position is outside the mount's axis travel");
        var saved = park with { Name = name };
        Change(settings =>
        {
            if (previous is not null) Existing(settings, previous);
            if (settings.Positions.Any(p => p.Name != previous && Same(p.Name, name)))
                throw new SettingsException($"There is already a park position called {name}");
            IReadOnlyList<ParkPosition> positions = previous is null
                ? [.. settings.Positions, saved]
                : [.. settings.Positions.Select(p => p.Name == previous ? saved : p)];
            return settings with
            {
                Positions = positions,
                Name = previous is not null && settings.Name == previous ? name : settings.Name
            };
        });
    }

    public void DeleteParkPosition(string name) => Change(park =>
    {
        Existing(park, name);
        return park with
        {
            Positions = [.. park.Positions.Where(p => p.Name != name)],
            Name = park.Name == name ? null : park.Name
        };
    });

    // The settings refuse a change to the position a parked mount stands at; one being parked at is refused here,
    // or the mount would arrive at the old place and be saved as parked at the new.
    private void Change(Func<ParkSettings, ParkSettings> change) => settings.UpdateSlot(session.Slot, slot =>
    {
        var changed = change(slot.Park);
        ParkGuard.RequireStill(session, slot.Park, changed);
        return slot with { Park = changed };
    });

    private static void Existing(ParkSettings park, string name)
    {
        if (park.Positions.All(p => p.Name != name))
            throw new SettingsException($"There is no park position called {name}");
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public bool WouldFlip(EquatorialCoordinates target) =>
        session.ActiveOrNull is { } mount && mount.Options.Geometry.Mode == AlignmentMode.GermanPolar
        && mount.Layer.DestinationSideOfPier(target) != mount.Layer.SideOfPier;

    public void SetTracking(bool on) => Command(layer => layer.Tracking = on);

    public void SetTrackingRate(TrackingRate rate) => Command(layer => layer.TrackingRate = rate);

    public void Slew(EquatorialCoordinates target) => Command(layer => _ = layer.SlewToCoordinatesAsync(target));

    public void Sync(EquatorialCoordinates position) => Command(layer => layer.SyncToCoordinates(position));

    public void MoveAxis(Axis axis, double degreesPerSecond) =>
        Command(layer => layer.MoveAxis(axis, degreesPerSecond));

    public void Abort()
    {
        session.NoteStop();
        Command(layer => layer.AbortSlew());
    }

    public void EmergencyStop() => session.EmergencyStop();

    public long Stops => session.Stops;

    public void Park() => Command(layer => _ = layer.Park());

    public void Unpark() => Command(layer => layer.Unpark());

    public void SetPark()
    {
        if (session.ActiveOrNull?.Layer.AtPark == true)
            throw new SettingsException($"Unpark {SlotLabel.ChooserName(session.Slot)} to change its park position");
        Command(layer => layer.SetPark());
    }

    public void FindHome() => Command(layer => _ = layer.FindHome());

    public void AutoHome() => Command(layer => _ = layer.AutoHome());

    public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond) =>
        Command(layer => layer.PulseGuide(direction, milliseconds, degreesPerSecond));

    private void Command(Action<PointingLayer> command) => session.Command(command);
}
