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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A slot's health thresholds and the schema that holds them (docs/specs/mount-health.md).</summary>
public sealed class HealthSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-health-" + Guid.NewGuid().ToString("N"));

    public HealthSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Saved => Path.Combine(_folder, "settings.json");

    private SettingsService Open(string content)
    {
        File.WriteAllText(Saved, content);
        return new SettingsService(_folder);
    }

    [Fact]
    public void The_defaults_are_those_of_the_specification()
    {
        var health = new SlotSettings { Slot = 1 }.Health;

        health.FreshnessAmberIntervals.ShouldBe(2);
        health.FreshnessRedSeconds.ShouldBeNull();
        (health.PollRateAmberPercent, health.PollRateRedPercent).ShouldBe((80, 50));
        (health.RoundTripAmberFactor, health.RoundTripRedFactor).ShouldBe((2, 5));
        (health.LinkErrorsAmber, health.LinkErrorsRed).ShouldBe((1, 5));
        (health.PulseLatencyAmberPolls, health.PulseLatencyRedPolls).ShouldBe((1, 3));
        (health.PulseAccuracyAmberMs, health.PulseAccuracyRedMs).ShouldBe((2, 10));
        health.LimitAmberDegrees.ShouldBe(5);
    }

    [Fact]
    public void A_version_2_file_gains_empty_thresholds_and_keeps_the_rest()
    {
        var settings = Open("""
            { "schemaVersion": 2, "server": { "kestrelPort": 6000 },
              "slots": [ { "slot": 1, "displayName": "EQ6" } ] }
            """);

        settings.GetSlot(1).DisplayName.ShouldBe("EQ6");
        settings.GetSlot(1).Health.ShouldBe(new HealthSettings());
        settings.Server.KestrelPort.ShouldBe(6000);
        var written = JsonNode.Parse(File.ReadAllText(Saved))!;
        written["schemaVersion"]!.GetValue<int>().ShouldBe(3);
        written["slots"]![0]!["health"].ShouldBeOfType<JsonObject>();
    }

    [Fact]
    public void A_hand_edited_object_with_some_values_takes_defaults_for_the_rest()
    {
        var settings = Open("""
            { "schemaVersion": 3, "slots": [ { "slot": 1, "health": { "linkErrorsRed": 9 } } ] }
            """);

        settings.GetSlot(1).Health.ShouldBe(new HealthSettings { LinkErrorsRed = 9 });
    }

    [Fact]
    public void A_bad_pair_is_reset_without_the_other_thresholds()
    {
        var settings = Open("""
            { "schemaVersion": 3, "slots": [ { "slot": 1, "health": {
              "linkErrorsRed": 9, "pollRateRedPercent": 90, "roundTripAmberFactor": 100,
              "freshnessRedSeconds": -1, "limitAmberDegrees": 0 } } ] }
            """);

        settings.GetSlot(1).Health.ShouldBe(new HealthSettings { LinkErrorsRed = 9 });
    }

    private static string[] Problems(HealthSettings? health) =>
    [
        .. SettingsValidator.Check(new SlotSettings { Slot = 1, Health = health! }).Select(p => p.Path)
            .Where(p => p.StartsWith("health", StringComparison.Ordinal))
    ];

    [Fact]
    public void The_defaults_are_valid() => Problems(new HealthSettings()).ShouldBeEmpty();

    public static TheoryData<HealthSettings> NotWorse { get; } = new()
    {
        new HealthSettings { PollRateRedPercent = 80 },
        new HealthSettings { RoundTripRedFactor = 2 },
        new HealthSettings { LinkErrorsRed = 0.5 },
        new HealthSettings { PulseLatencyRedPolls = 1 },
        new HealthSettings { PulseAccuracyRedMs = 1 }
    };

    [Theory]
    [MemberData(nameof(NotWorse))]
    public void Red_must_be_worse_than_amber(HealthSettings health) => Problems(health).ShouldHaveSingleItem();

    public static TheoryData<HealthSettings> Unusable { get; } = new()
    {
        new HealthSettings { FreshnessAmberIntervals = 0 },
        new HealthSettings { FreshnessRedSeconds = 0 },
        new HealthSettings { FreshnessRedSeconds = double.NaN },
        new HealthSettings { LinkErrorsAmber = -1 },
        new HealthSettings { LimitAmberDegrees = double.PositiveInfinity },
        new HealthSettings { PulseAccuracyRedMs = double.NaN }
    };

    [Theory]
    [MemberData(nameof(Unusable))]
    public void A_value_that_is_not_a_positive_number_is_refused(HealthSettings health) =>
        Problems(health).ShouldNotBeEmpty();

    [Fact]
    public void Missing_thresholds_are_a_problem() => Problems(null).ShouldBe(["health"]);
}
