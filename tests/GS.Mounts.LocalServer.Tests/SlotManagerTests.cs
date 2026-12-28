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
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Six independent slots (spec section 2).</summary>
public sealed class SlotManagerTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void There_are_six_slots()
    {
        _h.Slots.Sessions.Select(s => s.Slot).ShouldBe([1, 2, 3, 4, 5, 6]);
        Should.Throw<ArgumentOutOfRangeException>(() => _h.Slots[0]);
        Should.Throw<ArgumentOutOfRangeException>(() => _h.Slots[7]);
    }

    [Fact]
    public void Six_simulated_mounts_run_independently()
    {
        for (var slot = 1; slot <= 6; slot++)
        {
            _h.Configure(slot);
            _h.Slots[slot].Connect(1);
        }

        _h.Slots[2].Command(layer => layer.Tracking = true);

        foreach (var session in _h.Slots.Sessions)
            session.Mount.State.Read().Tracking.ShouldBe(session.Slot == 2);
    }

    [Fact]
    public void Stop_all_stops_every_connected_mount()
    {
        _h.Configure(2);
        foreach (var slot in new[] { 1, 2 })
        {
            _h.Slots[slot].Connect(1);
            _h.Slots[slot].Command(layer => layer.MoveAxis(Axis.Axis1, 1));
        }

        _h.Slots.EmergencyStopAll();

        foreach (var slot in new[] { 1, 2 })
            _h.Slots[slot].Mount.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void It_is_known_when_a_slot_is_guiding()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.Tracking = true);
        _h.Slots.AnyPulseActive.ShouldBeFalse();

        // As long a pulse as there is, so that it is still running when asked about, however long this computer takes.
        _h.Slots[1].Command(layer => layer.PulseGuide(GuideDirection.North, 30_000));

        _h.Slots.AnyPulseActive.ShouldBeTrue();
    }

    [Fact]
    public void Closing_the_manager_closes_every_mount()
    {
        _h.Slots[1].Connect(1);

        _h.Slots.Dispose();

        _h.Slots[1].IsOpen.ShouldBeFalse();
        Should.Throw<ObjectDisposedException>(() => _h.Slots[1].Connect(1));
    }
}
