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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The mount's site is not changed under a running stage of the drift alignment, whoever writes it: the real sessions
/// and mounts, and a stage that waits for a PHD2 that never answers.
/// </summary>
public sealed class DriftSiteTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: false, phd: true);
    private readonly ServerLifetime _lifetime;
    private int _reached;

    public DriftSiteTests()
    {
        // PHD2 is never reached for on this computer. The stage waits for its connection until it is stopped, and so
        // is running for as long as the test wants it to be.
        _h.Phd = async (_, token) =>
        {
            Interlocked.Increment(ref _reached);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new PhdException("PHD2 did not answer");
        };
        _lifetime = new(_h.Clock, false, () => false, () => null, () => { });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        return telescope;
    }

    // A stage of the first mount's drift alignment, waiting for PHD2.
    private MountSession Running()
    {
        var session = _h.Session();
        session.Connect(1);
        session.Command(layer => layer.Tracking = true);
        session.Drift.Start(DriftStage.Azimuth).ShouldBeTrue();
        SessionHarness.Until(() => Volatile.Read(ref _reached) == 1, "the stage to reach for PHD2");
        session.DriftRunning.ShouldBeTrue(session.Drift.Read().Detail);
        return session;
    }

    // A saved site belongs to every mount linked to it, so its edit is not refused: it waits, for this mount only.
    [Fact]
    public void A_linked_site_edited_while_a_stage_runs_reaches_that_mount_when_the_stage_ends_and_others_at_once()
    {
        var id = _h.Sites.Create(new SiteInput("Garden", 48, 11, 500)).Id;
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(id) });
        _h.Configure(2, s => s with { Site = SlotSite.LinkedTo(id) });
        var session = Running();
        _h.Slots[2].Connect(1);

        _h.Sites.Update(id, new SiteInput("Garden", 49, 12, 510));

        // A site reaches a mount as it is saved, on the thread that saves it: had it reached this one, it would show.
        session.Mount.Options.Site.ShouldBe(new ObservingSite(48, 11, 500));
        _h.Slots[2].Mount.Options.Site.ShouldBe(new ObservingSite(49, 12, 510));
        // Nor is it let in by another save, of something else, while the stage runs.
        _h.Settings.UpdateSlot(1, s => s with { PositionJumpAllowanceDegrees = s.PositionJumpAllowanceDegrees + 1 });
        session.Mount.Options.Site.ShouldBe(new ObservingSite(48, 11, 500));
        session.DriftRunning.ShouldBeTrue("the stage ran throughout");

        session.Drift.Stop();

        var edited = new ObservingSite(49, 12, 510);
        SessionHarness.Until(() => session.Mount.Options.Site == edited, "the site to reach the mount");
    }

    // Programs often write the site as they connect.
    [Fact]
    public void An_ASCOM_program_writing_another_site_while_a_stage_runs_is_refused_and_the_same_site_is_not()
    {
        var telescope = Telescope();
        var session = Running();
        var site = _h.Settings.GetSlot(1).Site;

        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLatitude = 10)
            .Message.ShouldContain("drift alignment");
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLongitude = 10);
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteElevation = 10);
        Should.NotThrow(() => telescope.SiteLatitude = telescope.SiteLatitude);

        _h.Settings.GetSlot(1).Site.ShouldBe(site);
        session.Mount.Options.Site.LatitudeDegrees.ShouldBe(51.5);
        session.DriftRunning.ShouldBeTrue("the stage ran throughout");
        session.Drift.Stop();
        SessionHarness.Until(() => !session.DriftRunning, "the stage to end");
        telescope.SiteLatitude = 10;
        telescope.SiteLatitude.ShouldBe(10);
    }
}
