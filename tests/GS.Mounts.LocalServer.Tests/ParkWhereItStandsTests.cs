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
using System.Collections.Concurrent;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Voice;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The next connection takes the mount to be at the angles of the saved park position. So what is saved with "parked"
/// must be the place the mount parked at, whatever was chosen or edited between the asking and the park. The mount
/// stands at the place already, so its park is over at once.
/// </summary>
public sealed class ParkWhereItStandsTests : IDisposable
{
    // Half a degree past the western limit, for the limit to ask for the park.
    private static readonly AxisPosition Here = new(200.5, 160);
    private readonly SessionHarness _h = new(true, new KeptParkFactory(new SimulatorDriverFactory()));

    public void Dispose() => _h.Dispose();

    [Fact]
    public void Another_position_chosen_as_the_park_begins_does_not_become_the_place_it_is_parked_at()
    {
        var layer = Standing();
        // Heard after the server's own handler, which has saved the name by then.
        layer.ParkingAtLimit += (_, _) => Change(park => park with { Name = "Third" });

        layer.Tracking = true;

        SessionHarness.Until(() => layer.AtPark, "the mount to park");
        SessionHarness.Until(() => Saved.AtPark, "the park to be saved");
        Saved.Name.ShouldBe("Here");

        _h.Session().Disconnect(1);
        _h.Session().Connect(1);

        var mount = _h.Session().Mount;
        mount.Layer.AtPark.ShouldBeTrue();
        var at = mount.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(Here.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(Here.Axis2Degrees, 0.01);
    }

    [Fact]
    public void A_mount_parked_where_no_saved_position_is_any_more_is_not_saved_as_parked_and_that_is_said()
    {
        var layer = Standing();
        layer.ParkingAtNamed += (_, _) => Change(park => park with
        {
            Positions = [.. park.Positions.Select(p => p.Name == "Here" ? p with { Position = new(100, 50) } : p)]
        });

        _ = _h.Session().Command(it => it.ParkAt(Here, "Here"));

        // Saved or told of before the park ends.
        SessionHarness.Until(() => layer.AtPark, "the mount to park");
        Saved.AtPark.ShouldBeFalse();
        _h.Alerts!.All().ShouldContain(a => a.Key == AlertCatalog.ParkNotSaved(1) && !a.Resolved
            && a.Message.StartsWith("The mount is parked where no saved park position is", StringComparison.Ordinal));
    }

    // Edited once the mount is slewing, the position is taken up by the layer when the park is over. The settings and the
    // layer's park position then agree on Here, and the mount does not stand there.
    [Fact]
    public void A_mount_parked_where_no_saved_position_is_any_more_is_said_to_be_parked_and_no_place_is_named()
    {
        var layer = Standing();
        _h.Settings.UpdateSlot(1, s => s with { Voice = true });
        var speaker = new Speaker();
        var voice = new VoiceAnnouncer(_h.Settings, speaker, _h.Monitor);
        AxisPosition elsewhere = new(100, 50);
        // Told by the thread that begins the park, which cannot end before this has returned.
        layer.Noted += (_, note) =>
        {
            if (note.Method != "SlewMount") return;
            Change(park => park with
            {
                Positions = [.. park.Positions.Select(p => p.Name == "Here" ? p with { Position = elsewhere } : p)]
            });
        };
        // The first state seen is no news: the mount is not parked in it.
        voice.Watch(_h.Slots);

        _ = _h.Session().Command(it => it.ParkAt(Here, "Here"));
        SessionHarness.Until(() => layer.AtPark && layer.ParkPosition == elsewhere, "the new angles to be taken up");

        SessionHarness.Until(() =>
        {
            voice.Watch(_h.Slots);
            return speaker.Said.Any(s => s.StartsWith("1, parked", StringComparison.Ordinal));
        }, "the park to be said");
        speaker.Said.Single(s => s.StartsWith("1, parked", StringComparison.Ordinal)).ShouldBe("1, parked");
    }

    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();
        public IReadOnlyList<string> Voices() => [];
        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    private ParkSettings Saved => _h.Settings.GetSlot(1).Park;

    private void Change(Func<ParkSettings, ParkSettings> change) =>
        _h.Settings.UpdateSlot(1, s => s with { Park = change(s.Park) });

    private Core.Pointing.PointingLayer Standing()
    {
        _h.Configure(1, s => s with
        {
            DriverId = "Kept",
            LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = "Here" },
            Park = new ParkSettings
            {
                Positions =
                [
                    new ParkPosition("Old", new AxisPosition(90, 60)), new ParkPosition("Here", Here),
                    new ParkPosition("Third", new AxisPosition(80, 40))
                ],
                Name = "Old"
            }
        });
        _h.Session().Connect(1);
        var layer = _h.Session().Mount.Layer;
        layer.ReSyncToPark(Here);
        return layer;
    }
}
