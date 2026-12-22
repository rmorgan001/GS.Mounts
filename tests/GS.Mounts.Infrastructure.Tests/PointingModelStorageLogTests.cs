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
using GS.Mounts.Infrastructure.PointingModel;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the log says when the pointing model's files cannot be written (docs/specs/pointing-model.md, section 12.5).</summary>
public sealed class PointingModelStorageLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pm-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (File.Exists(_folder)) File.Delete(_folder);
        else if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void A_run_of_failed_writes_is_logged_once_and_so_is_the_recovery()
    {
        // A file where the folder should be: nothing can be written inside it.
        File.WriteAllText(_folder, "");
        var storage = new PointingModelStorage(_folder);
        var lines = new List<string>();
        storage.Report += lines.Add;
        var record = new MeasurementRecord { Id = Guid.NewGuid(), FrameId = Guid.NewGuid() };

        storage.Append(record).ShouldBeFalse();
        storage.Append(record).ShouldBeFalse();
        lines.Single().ShouldStartWith("file|write|failed|error=");

        File.Delete(_folder);
        storage.Append(record).ShouldBeTrue();
        storage.Append(record).ShouldBeTrue();
        lines.Count.ShouldBe(2);
        lines[1].ShouldBe("file|write|recovered|after=2");
    }
}
