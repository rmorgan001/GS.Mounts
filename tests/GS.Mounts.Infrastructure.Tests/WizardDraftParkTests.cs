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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A wizard's draft kept by a version in which a saved park position could be called Default.</summary>
public sealed class WizardDraftParkTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 29, 20, 0, 0, DateTimeKind.Utc);
    private readonly TempDirectory _folder = new();

    public void Dispose() => _folder.Dispose();

    private WizardDrafts Drafts => new(_folder.Path, () => Now);

    private static SlotSettings Slot(string atTheLimit = "Default") => new()
    {
        Slot = 1, DriverId = "Simulator",
        Park = new ParkSettings { Positions = [new("Default", new(10, 20))], Name = "Default" },
        LimitActions = new LimitActionSettings { Meridian = LimitAction.Park, MeridianPark = atTheLimit }
    };

    private static WizardDraft Draft(SlotSettings settings, SlotSettings left) => new(1, 4, Now, settings)
    {
        Left = new Dictionary<string, SlotSettings> { ["Simulator|Polar"] = left }
    };

    [Fact]
    public void A_draft_from_before_is_moved()
    {
        Drafts.Save(Draft(Slot(), Slot()));

        var draft = Drafts.Get(1).ShouldNotBeNull();

        draft.Step.ShouldBe(4);
        foreach (var slot in new[] { draft.Settings, draft.Left["Simulator|Polar"] })
        {
            slot.Park.Positions.ShouldBe([new("Default1", new(10, 20))]);
            slot.Park.Name.ShouldBe("Default1");
            slot.LimitActions.MeridianPark.ShouldBe("Default1");
        }
    }

    // Such a limit names no position, and would be taken to name the built-in one.
    [Fact]
    public void A_draft_whose_limit_spells_its_saved_Default_otherwise_is_started_over()
    {
        Drafts.Save(Draft(Slot("default"), Slot()));
        (Drafts.Get(1) is null).ShouldBeTrue("the draft was taken up");

        Drafts.Save(Draft(Slot(), Slot("default")));
        (Drafts.Get(1) is null).ShouldBeTrue("the draft was taken up with what was left in it");
    }

    [Fact]
    public void What_a_draft_leaves_null_is_left()
    {
        Drafts.Save(Draft(Slot(), Slot()));
        var file = Path.Combine(_folder.Path, "wizard-draft-1.json");
        var draft = JsonNode.Parse(File.ReadAllText(file))!;

        draft["left"]!["Simulator|Polar"] = null;
        File.WriteAllText(file, draft.ToJsonString());
        Drafts.Get(1).ShouldNotBeNull().Left["Simulator|Polar"].ShouldBeNull();

        draft["left"] = null;
        File.WriteAllText(file, draft.ToJsonString());
        var read = Drafts.Get(1).ShouldNotBeNull();
        read.Left.ShouldBeNull();
        read.Settings.Park.Name.ShouldBe("Default1");
    }
}
