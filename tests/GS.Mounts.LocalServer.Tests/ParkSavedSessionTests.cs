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
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A park or unpark that cannot be written down.</summary>
public sealed class ParkSavedSessionTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task An_unpark_that_cannot_be_saved_is_said_loudly_and_cleared_by_a_later_save()
    {
        var session = _h.Session();
        session.Connect(1);
        await session.Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(60));
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the park to be saved");
        var key = AlertCatalog.ParkNotSaved(1);

        // Held for longer than a save waits.
        using (new FileStream(_h.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            session.Command(layer => layer.Unpark());
            SessionHarness.Until(() => _h.Alerts!.All().Any(a => a.Key == key && !a.Resolved), "the alert");
        }
        _h.Settings.GetSlot(1).Park.AtPark.ShouldBeTrue();

        await session.Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(60));
        session.Command(layer => layer.Unpark());

        SessionHarness.Until(() => _h.Alerts!.All().All(a => a.Key != key || a.Resolved), "the alert to clear");
        _h.Settings.GetSlot(1).Park.AtPark.ShouldBeFalse();
    }

    [Fact]
    public async Task A_park_elsewhere_after_an_unpark_that_was_not_saved_is_saved_under_its_own_name()
    {
        var other = new AxisPosition(80, 40);
        _h.Configure(1, s => s with
        {
            Park = s.Park with { Positions = [new ParkPosition("Other", other)], TrackAfterUnpark = false }
        });
        var session = _h.Session();
        session.Connect(1);
        await session.Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(60));
        _h.Settings.GetSlot(1).Park.AtPark.ShouldBeTrue();
        // Held for longer than a save waits. The unpark has tried to save by the time it returns.
        using (new FileStream(_h.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            session.Command(layer => layer.Unpark());
        _h.Settings.GetSlot(1).Park.AtPark.ShouldBeTrue("the unpark is not saved");

        await session.Command(layer => layer.ParkAt(other, "Other")).WaitAsync(TimeSpan.FromSeconds(60));

        var saved = _h.Settings.GetSlot(1).Park;
        (saved.AtPark, saved.Name).ShouldBe((true, "Other"));
    }
}
