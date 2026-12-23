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
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The import dialog on a mount's setup page: where from, what to take, apply.</summary>
public sealed class GsImportViewModelTests
{
    private sealed class Preview(ImportSource source, params ImportGroup[] groups) : IImportPreview
    {
        public int Slot => 1;
        public ImportSource Source => source;
        public IReadOnlyList<ImportGroupPreview> Groups { get; } =
            [.. groups.Select(g => new ImportGroupPreview(g, [new ImportChange("Field", "was", "is")], null))];
        public ImportReport Report { get; } = new([], [], []);
    }

    private sealed class Fake : IGsServerImport
    {
        public int Finds;
        public IReadOnlyList<ImportSource> Others { get; set; } =
            [new ImportSource("GS Mount 2", "", DateTime.UtcNow, 2)];
        public List<ImportGroup> Applied { get; } = [];
        public Exception? Refuse { get; set; }

        public IReadOnlyList<ImportSource> Find() { Finds++; return []; }
        public IImportPreview Preview(int slot, ImportSource source) => new Preview(source, ImportGroup.Site);
        public IImportPreview PreviewContent(int slot, string name, string content) =>
            new Preview(new ImportSource(name, "1.0", DateTime.UtcNow), ImportGroup.Site);
        public IReadOnlyList<ImportSource> Mounts(int slot) => Others;
        public IImportPreview PreviewMount(int slot, ImportSource source) => new Preview(
            source, ImportGroup.Site, ImportGroup.Guiding, ImportGroup.Connection, ImportGroup.Limits);
        public IImportPreview PreviewFile(int slot, string name, string content) => Refuse is { } e
            ? throw e
            : new Preview(new ImportSource(name, "", DateTime.UtcNow), ImportGroup.Connection, ImportGroup.Limits);
        public (SlotSettings Settings, IReadOnlyList<ImportGroup> Groups, ImportReport Report) Fill(
            SlotSettings draft, ImportSource source) => (draft, [], new ImportReport([], [], []));
        public void Apply(IImportPreview preview, IReadOnlyCollection<ImportGroup> groups) => Applied.AddRange(groups);
        public int Undone;
        public void Undo(IImportPreview preview) =>
            Undone = Refuse is { } e ? throw e : Undone + 1;
    }

    private readonly Fake _import = new();

    private GsImportViewModel? _view;

    private GsImportViewModel View => _view ??= new GsImportViewModel(_import, 1);

    [Fact]
    public void Applying_with_nothing_ticked_imports_nothing_and_does_not_say_it_has()
    {
        View.Start();
        View.FromMount(_import.Others[0]);
        foreach (var group in View.Preview!.Groups) View.Choose(group.Group, false);

        View.AnyChosen.ShouldBeFalse();
        View.Apply().ShouldBeFalse();
        View.Applied.ShouldBeFalse();
    }

    [Fact]
    public void An_import_can_be_undone_once()
    {
        View.Start();
        View.FromMount(_import.Others[0]);
        View.CanUndo.ShouldBeFalse();
        View.Apply();
        View.CanUndo.ShouldBeTrue();

        View.Undo().ShouldBeTrue();

        _import.Undone.ShouldBe(1);
        (View.Applied, View.Undone, View.CanUndo).ShouldBe((false, true, false));
    }

    [Fact]
    public void A_refused_undo_says_why_and_is_still_offered()
    {
        View.Start();
        View.FromMount(_import.Others[0]);
        View.Apply();
        _import.Refuse = new SettingsException("changed since");

        View.Undo().ShouldBeFalse();

        View.ErrorMessage.ShouldBe("changed since");
        View.CanUndo.ShouldBeTrue();
    }

    [Fact]
    public void Opening_asks_where_from_and_searches_for_nothing()
    {
        View.Start();

        View.Open.ShouldBeTrue();
        View.Preview.ShouldBeNull();
        View.Mounts.Select(m => m.Slot).ShouldBe([2]);
        _import.Finds.ShouldBe(0);
    }

    [Fact]
    public void Choosing_GSServer_searches_as_the_button_always_did()
    {
        View.Start();

        View.FromGsServer();

        _import.Finds.ShouldBe(1);
        View.NothingFound.ShouldBeTrue();
    }

    [Fact]
    public void Another_mount_is_previewed_with_everything_ticked_but_its_connection()
    {
        View.Start();

        View.FromMount(View.Mounts.Single());

        View.Preview.ShouldNotBeNull();
        View.IsChosen(ImportGroup.Guiding).ShouldBeTrue();
        View.IsChosen(ImportGroup.Limits).ShouldBeTrue();
        View.IsChosen(ImportGroup.Connection).ShouldBeFalse();
    }

    [Fact]
    public void A_file_is_previewed_with_everything_ticked()
    {
        View.Start();

        View.ReadMountFile("gs-mount-2-settings.json", "{}");

        View.Preview!.Source.Path.ShouldBe("gs-mount-2-settings.json");
        View.IsChosen(ImportGroup.Connection).ShouldBeTrue();
        View.IsChosen(ImportGroup.Limits).ShouldBeTrue();
    }

    [Fact]
    public void A_file_that_is_refused_says_why_and_shows_nothing()
    {
        _import.Refuse = new SettingsException("The file is not a GS Mounts settings file");
        View.Start();

        View.ReadMountFile("odd.json", "x");

        View.Preview.ShouldBeNull();
        View.ErrorMessage.ShouldBe("The file is not a GS Mounts settings file");
    }

    [Fact]
    public void Only_the_ticked_groups_are_applied()
    {
        View.Start();
        View.FromMount(View.Mounts.Single());
        View.Choose(ImportGroup.Site, false);
        View.Choose(ImportGroup.Connection, true);

        View.Apply().ShouldBeTrue();

        _import.Applied.ShouldBe([ImportGroup.Guiding, ImportGroup.Connection, ImportGroup.Limits], ignoreOrder: true);
        View.Applied.ShouldBeTrue();
    }

    [Fact]
    public void Going_back_returns_to_the_choice_of_where_from()
    {
        View.Start();
        View.FromMount(View.Mounts.Single());

        View.Back();

        View.Open.ShouldBeTrue();
        View.Preview.ShouldBeNull();
        View.Mounts.Count.ShouldBe(1);
    }

    [Fact]
    public void No_other_mount_set_up_leaves_the_list_empty()
    {
        _import.Others = [];

        View.Start();

        View.Mounts.ShouldBeEmpty();
    }
}
