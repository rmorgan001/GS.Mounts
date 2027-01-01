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
using System.Text.Json.Nodes;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the review of 2027-01-01 found in what is written to, and taken from, the user's files.</summary>
public sealed class SettingsMergeTests
{
    // The file keeps fields this build does not know, but a button taken off an action is to go from it: left there
    // it was bound again at the next start.
    [Fact]
    public void A_gamepad_button_taken_away_goes_from_the_file_and_an_unknown_field_stays()
    {
        var file = JsonNode.Parse("""{"later":1,"gamepadButtons":{"Up":"Hat Up","Stop":"Button 1"}}""");
        var now = JsonNode.Parse("""{"gamepadButtons":{"Stop":"Hat Up"}}""");

        var merged = SettingsJson.Merge(file, now)!.AsObject();

        merged["later"]!.GetValue<int>().ShouldBe(1);
        merged["gamepadButtons"]!.AsObject().Select(p => p.Key).ShouldBe(["Stop"]);
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void A_measurement_from_outside_needs_an_uncertainty_above_nothing(double arcsec, bool sound) =>
        PointingModelStorage.Sound(new MeasurementRecord
        {
            Id = Guid.NewGuid(), FrameId = Guid.NewGuid(), RawCounts = [1, 2], RawDegrees = [1, 2],
            UncertaintyArcsec = arcsec
        }).ShouldBe(sound);
}
