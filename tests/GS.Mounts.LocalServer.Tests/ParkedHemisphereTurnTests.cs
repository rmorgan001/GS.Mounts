using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The simulator as a mount that is still parked when it is connected to again, as a Sky-Watcher is.</summary>
internal sealed class KeptParkFactory(SimulatorDriverFactory simulator) : IMountDriverFactory
{
    public string DriverId => "Kept";

    public bool UsesPort => false;

    public IDriverSettingsDescriptor Settings => simulator.Settings;

    public void Validate(SlotSettings slot) => simulator.Validate(slot);

    public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter) =>
        simulator.Create(slot, clock, waiter);
}

/// <summary>
/// A parked mount whose site has crossed the equator has not moved: it is taken to stand where it was parked, and its
/// positions are turned when it is unparked, once, and only said to be turned when they were saved so.
/// </summary>
public sealed class ParkedHemisphereTurnTests : IDisposable
{
    private static readonly AxisPosition Made = new(20, 35);
    private static readonly AxisPosition Turned = new(160, 35);

    private readonly SessionHarness _h;
    private readonly KeptParkFactory _kept;

    public ParkedHemisphereTurnTests()
    {
        var simulator = new SimulatorDriverFactory();
        _kept = new KeptParkFactory(simulator);
        _h = new SessionHarness(true, _kept);
    }

    public void Dispose() => _h.Dispose();

    private void Parked(string driver) => _h.Configure(1, s => s with
    {
        DriverId = driver,
        Site = SlotSite.Of(new CustomSite { LatitudeDeg = -48, LongitudeDeg = 1 }),
        Park = s.Park with
        {
            Positions = [new ParkPosition("Roof", Made)], Name = "Roof", South = false, AtPark = true,
            TrackAfterUnpark = false
        }
    });

    private AxisPosition Roof => _h.Settings.GetSlot(1).Park.Positions.Single().Position;

    private IEnumerable<string> Said => _h.Alerts!.All()
        .Where(a => a.Key == AlertCatalog.SiteHemisphere(1)).Select(a => a.Message);

    private bool SaidTurned => Said.Any(m => m.Contains("were turned", StringComparison.Ordinal));

    private void ShouldStandAt(AxisPosition where)
    {
        var at = _h.Session().ActiveOrNull!.State.ReadFreshPosition();
        at.Axis1Degrees.ShouldBe(where.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(where.Axis2Degrees, 0.01);
    }

    private void Unpark()
    {
        _h.Session().Command(layer => layer.Unpark());
        SessionHarness.Until(() => !_h.Settings.GetSlot(1).Park.AtPark, "the unpark to be saved");
    }

    [Fact]
    public void A_mount_connected_parked_stands_where_it_was_parked_and_is_not_said_to_be_turned()
    {
        Parked("Kept");

        _h.Session().Connect(1);

        var mount = _h.Session().ActiveOrNull!;
        mount.Layer.AtPark.ShouldBeTrue();
        ShouldStandAt(Made);
        mount.Layer.Options.ParkPosition.ShouldBe(Made);
        var saved = _h.Settings.GetSlot(1);
        saved.Park.AtPark.ShouldBeTrue();
        saved.Park.South.ShouldBe(false);
        Roof.ShouldBe(Made);
        SaidTurned.ShouldBeFalse();
        Said.ShouldContain(m => m.Contains("when the mount is unparked", StringComparison.Ordinal));
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.Contains("Error saving the slot", StringComparison.Ordinal));
    }

    [Fact]
    public void Unparking_turns_the_positions_without_moving_where_the_mount_is_taken_to_be()
    {
        Parked("Kept");
        _h.Session().Connect(1);

        Unpark();

        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.South == true, "the turn to be saved");
        Roof.ShouldBe(Turned);
        SaidTurned.ShouldBeTrue();
        var mount = _h.Session().ActiveOrNull!;
        SessionHarness.Until(() => mount.Layer.Options.ParkPosition == Turned, "the mount to take up the turned park");
        ShouldStandAt(Made);
    }

    [Fact]
    public void A_mount_left_parked_is_still_where_it_was_at_the_next_connection()
    {
        Parked("Kept");
        _h.Session().Connect(1);
        _h.Session().Disconnect(1);

        _h.Session().Connect(1);

        ShouldStandAt(Made);
        Roof.ShouldBe(Made);
        SaidTurned.ShouldBeFalse();
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.Contains("Error saving the slot", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Once_turned_they_are_not_turned_again_by_a_connection_or_a_restart()
    {
        Parked("Kept");
        _h.Session().Connect(1);
        Unpark();
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.South == true, "the turn to be saved");
        var mount = _h.Session().ActiveOrNull!;
        SessionHarness.Until(() => mount.Layer.Options.ParkPosition == Turned, "the mount to take up the turned park");
        await _h.Session().Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(120));
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the park to be saved");
        ShouldStandAt(Turned);
        _h.Session().Disconnect(1);
        var told = Told;

        // Parked again, at the turned position.
        _h.Session().Connect(1);

        ShouldStandAt(Turned);
        Roof.ShouldBe(Turned);
        _h.Session().ActiveOrNull!.Layer.Options.ParkPosition.ShouldBe(Turned);
        Told.ShouldBe(told);
        _h.Session().Disconnect(1);

        // The server started again on the same file.
        var folder = Path.GetDirectoryName(_h.SettingsFile)!;
        var again = ServerData.Open(new DataLocation(folder, Path.Combine(folder, "logs"), null, null),
            [new SimulatorDriverFactory(), _kept]);
        var reloaded = again.Settings.GetSlot(1);
        reloaded.Park.South.ShouldBe(true);
        reloaded.Park.Positions.Single().Position.ShouldBe(Turned);
        HemisphereTurn.Follow(reloaded, -48, mirrored: false).Park.Positions.Single().Position.ShouldBe(Turned);
    }

    private (double Axis1, double Axis2)? Swing() =>
        ParkQuestion.Swing(new MountPanel(_h.Session(), _h.Settings, new PulseHistory()).Read());

    [Fact]
    public async Task Until_the_mount_is_parked_the_question_says_how_far_the_turned_position_is()
    {
        Parked("Kept");
        _h.Session().Connect(1);
        Swing().ShouldBeNull();

        Unpark();
        (double Axis1, double Axis2)? swing = null;
        SessionHarness.Until(() => (swing = Swing()) is not null, "the question to say how far the mount goes");
        swing!.Value.Axis1.ShouldBe(140, 0.1);
        swing.Value.Axis2.ShouldBe(0, 0.1);

        var mount = _h.Session().ActiveOrNull!;
        SessionHarness.Until(() => mount.Layer.Options.ParkPosition == Turned, "the mount to take up the turned park");
        await _h.Session().Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(120));
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park is { AtPark: true, Turned: false },
            "the park to end it");
    }

    [Fact]
    public void Turned_back_by_the_right_site_the_question_has_nothing_to_say()
    {
        Parked("Kept");
        _h.Session().Connect(1);
        Unpark();
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.Turned, "the turn to be saved");
        _h.Session().Disconnect(1);

        _h.Settings.UpdateSlot(1, s => s with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = 48, LongitudeDeg = 1 })
        });
        _h.Session().Connect(1);

        SessionHarness.Until(() => !_h.Settings.GetSlot(1).Park.Turned, "the positions to be turned back");
        Roof.ShouldBe(Made);
    }

    // How many times the hemisphere has been spoken of.
    private int Told => _h.Alerts!.All().Where(a => a.Key == AlertCatalog.SiteHemisphere(1)).Sum(a => a.Count);

    // The simulator is switched on afresh at home, so the record of its being parked is dropped before the turn.
    [Fact]
    public void A_mount_that_starts_at_home_is_turned_at_connecting_though_it_was_left_parked()
    {
        Parked("Simulator");

        _h.Session().Connect(1);

        var saved = _h.Settings.GetSlot(1);
        saved.Park.AtPark.ShouldBeFalse();
        saved.Park.South.ShouldBe(true);
        Roof.ShouldBe(Turned);
        _h.Session().ActiveOrNull!.Layer.Options.ParkPosition.ShouldBe(Turned);
        SaidTurned.ShouldBeTrue();
        _h.Monitor.Entries.ShouldNotContain(e => e.Message.Contains("Error saving the slot", StringComparison.Ordinal));
    }

    [Fact]
    public void A_turn_that_cannot_be_saved_is_not_said_to_have_been_made()
    {
        _h.Configure(1, s => s with
        {
            Site = SlotSite.Of(new CustomSite { LatitudeDeg = -48, LongitudeDeg = 1 }),
            Park = s.Park with { Positions = [new ParkPosition("Roof", Made)], Name = "Roof", South = false }
        });

        // Held for longer than a save waits.
        using (new FileStream(_h.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            _h.Session().Connect(1);

        Roof.ShouldBe(Made);
        _h.Settings.GetSlot(1).Park.South.ShouldBe(false);
        _h.Session().ActiveOrNull!.Layer.Options.ParkPosition.ShouldBe(Made);
        SaidTurned.ShouldBeFalse();
        Said.ShouldContain(m => m.Contains("could not be saved", StringComparison.Ordinal));
    }
}
