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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

public sealed class WizardDraftsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wizard").FullName;
    private DateTime _now = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(_folder, true);

    private WizardDrafts Drafts => new(_folder, () => _now);

    private WizardDraft Draft => new(3, 2, _now, new SlotSettings { Slot = 3, DriverId = "Simulator" })
    {
        HomeConfirmed = true, Imported = [ImportGroup.Limits]
    };

    [Fact]
    public void A_saved_draft_comes_back()
    {
        Drafts.Save(Draft);

        var back = Drafts.Get(3).ShouldNotBeNull();

        (back.Slot, back.Step, back.HomeConfirmed, back.Settings.DriverId).ShouldBe((3, 2, true, "Simulator"));
        back.Imported.ShouldBe([ImportGroup.Limits]);
        Drafts.Get(4).ShouldBeNull();
    }

    [Theory]
    [InlineData(6 * 24 * 60, true)]
    [InlineData(7 * 24 * 60 + 1, false)]
    public void A_draft_over_seven_days_old_is_not_offered(int minutesLater, bool offered)
    {
        Drafts.Save(Draft);
        _now = _now.AddMinutes(minutesLater);

        (Drafts.Get(3) is not null).ShouldBe(offered);
    }

    [Theory]
    [InlineData("{\"slot\":")]
    [InlineData("null")]
    [InlineData("{}")]
    public void A_damaged_draft_is_ignored(string text)
    {
        File.WriteAllText(Path.Combine(_folder, "wizard-draft-3.json"), text);

        Drafts.Get(3).ShouldBeNull();
    }

    [Fact]
    public void Delete_removes_it()
    {
        Drafts.Save(Draft);

        Drafts.Delete(3);
        Drafts.Delete(3);

        Drafts.Get(3).ShouldBeNull();
    }
}
