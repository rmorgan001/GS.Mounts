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
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The history and compare views' refits (spec section 12.2).</summary>
public sealed class PointingHistoryTests
{
    private const double Arc = PointingModelEquations.ArcsecPerRadian;
    private static readonly PointingFitSettings Settings = new();

    // Exact measurements of a mount with the given terms: a spread over both sides of the pole and declinations.
    private static List<MeasurementRecord> Frame(Guid frame, double[] terms, DateTimeOffset start, int n = 16)
    {
        var records = new List<MeasurementRecord>();
        for (var i = 0; i < n; i++)
        {
            var hour = (-4 + 8.0 * i / (n - 1)) * Math.PI / 12;
            var dec = (i % 2 == 0 ? 15 + 4 * i : 70 - 3 * i) * Math.PI / 180;
            var (rx, ry) = PointingModelEquations.Rows(hour, dec);
            double Dot(double[] row) => Enumerable.Range(0, 6).Sum(k => row[k] * terms[k]);
            records.Add(new MeasurementRecord
            {
                Id = Guid.NewGuid(), FrameId = frame, Utc = start.AddMinutes(i), HourAngle = hour, Declination = dec,
                DeltaHourAngle = Dot(rx) / Arc / Math.Cos(dec), DeltaDeclination = Dot(ry) / Arc, UncertaintyArcsec = 10,
                Client = new EquatorialCoordinates(5, 20), Topocentric = new EquatorialCoordinates(5, 20), Inclusion = Inclusion.Included,
            });
        }

        return records;
    }

    private static PointingMeasurement Measure(MeasurementRecord r) =>
        new(r.HourAngle, r.Declination, r.DeltaHourAngle, r.DeltaDeclination, r.UncertaintyArcsec);

    [Fact]
    public void Each_frame_is_fitted_on_its_own_measurements_oldest_first()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var start = DateTimeOffset.UnixEpoch;
        var records = Frame(b, [10, 20, 30, 40, 50, 60], start.AddHours(5)).Concat(Frame(a, [100, 200, 300, 400, 500, 600], start)).ToList();

        var frames = PointingHistory.Frames(records, b, start, Settings, Measure);

        frames.Select(f => (f.Number, f.Current, f.FrameId)).ToArray().ShouldBe([(1, false, a), (2, true, b)]);
        frames[0].Fit!.Terms[0].ShouldBe(100, 1);
        frames[0].Fit!.Terms[5].ShouldBe(600, 1);
        frames[1].Fit!.Terms[4].ShouldBe(50, 1);
        frames.Select(f => f.Included).ShouldBe([16, 16]);
    }

    // A series with none in use still has its row: that is where it is deleted.
    [Fact]
    public void Measurements_that_are_not_in_use_do_not_count_and_their_frame_still_has_its_row()
    {
        var (a, b, c, d) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var records = Frame(a, [1, 2, 3, 4, 5, 6], DateTimeOffset.UnixEpoch);
        records[0] = records[0] with { Inclusion = Inclusion.User };
        records.AddRange(Frame(b, [1, 2, 3, 4, 5, 6], DateTimeOffset.UnixEpoch.AddHours(1), 3).Select(r => r with { Inclusion = Inclusion.Gross }));
        records.AddRange(Frame(d, [1, 2, 3, 4, 5, 6], DateTimeOffset.UnixEpoch.AddHours(2), 3).Select(r => r with { Inclusion = Inclusion.Superseded }));

        var frames = PointingHistory.Frames(records, c, DateTimeOffset.UnixEpoch.AddDays(1), Settings, Measure);

        frames.Select(f => (f.FrameId, f.Included, f.Syncs)).ToArray().ShouldBe([(a, 15, 16), (b, 0, 3), (c, 0, 0)]);
        (frames[1].Fit, frames[2].Fit).ShouldBe((null, null));
        PointingHistory.Frames(records, a, DateTimeOffset.UnixEpoch, Settings, Measure).Select(f => f.FrameId).ShouldBe([a, b]);
    }

    [Fact]
    public void The_steps_end_at_all_the_measurements_and_hold_exact_terms_once_fitted()
    {
        var data = Frame(Guid.NewGuid(), [10, 20, 30, 40, 50, 60], DateTimeOffset.UnixEpoch).Select(Measure).ToList();

        var steps = PointingHistory.Steps(data, Settings);

        steps.ShouldNotBeEmpty();
        steps[^1].Count.ShouldBe(16);
        steps.Select(s => s.Count).ShouldBe(steps.Select(s => s.Count).Order().Distinct());
        steps[^1].Terms[2].ShouldBe(30, 1);
        steps.ShouldAllBe(s => s.Terms.Length == 6 && s.Errors.Length == 6);
    }

    [Fact]
    public void A_long_frame_is_thinned_to_at_most_the_steps_that_can_be_drawn()
    {
        var data = Frame(Guid.NewGuid(), [10, 20, 30, 40, 50, 60], DateTimeOffset.UnixEpoch, 100).Select(Measure).ToList();

        var steps = PointingHistory.Steps(data, Settings);

        steps.Count.ShouldBeLessThanOrEqualTo(PointingHistory.MaxSteps);
        steps[^1].Count.ShouldBe(100);
    }

    [Fact]
    public void With_too_few_measurements_there_is_no_history()
    {
        PointingHistory.Steps([], Settings).ShouldBeEmpty();
        PointingHistory.Steps(Frame(Guid.NewGuid(), [1, 2, 3, 4, 5, 6], DateTimeOffset.UnixEpoch, 3).Select(Measure).ToList(), Settings).ShouldBeEmpty();
    }
}
