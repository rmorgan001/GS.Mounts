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
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// Import on a slot's setup page: choose where from (GSServer, another mount or a file), preview it, apply the
/// groups chosen.
/// </summary>
public sealed class GsImportViewModel(IGsServerImport import, int slot) : ObservableObject
{
    private readonly HashSet<ImportGroup> _chosen = [];

    /// <summary>The import has been asked for.</summary>
    public bool Open { get; private set; }

    /// <summary>The other mounts that are set up, to copy from.</summary>
    public IReadOnlyList<ImportSource> Mounts { get; private set; } = [];

    /// <summary>GSServer is being looked for.</summary>
    public bool GsServer { get; private set; }

    /// <summary>The installations to choose between, when there is more than one.</summary>
    public IReadOnlyList<ImportSource> Sources { get; private set; } = [];

    /// <summary>No settings file was found.</summary>
    public bool NothingFound { get; private set; }

    public IImportPreview? Preview { get; private set; }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            _error = value;
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    private string? _error;

    /// <summary>The groups have been saved.</summary>
    public bool Applied { get; private set; }

    /// <summary>The import has been undone.</summary>
    public bool Undone { get; private set; }

    /// <summary>What was applied can still be put back.</summary>
    public bool CanUndo => Applied;

    /// <summary>Something is ticked to import.</summary>
    public bool AnyChosen => _chosen.Count > 0;

    public bool IsChosen(ImportGroup group) => _chosen.Contains(group);

    /// <summary>A group's fields as importing the groups now chosen would leave them.</summary>
    public IReadOnlyList<ImportChange> ChangesOf(ImportGroupPreview group) =>
        group.WithoutSite is { } alone && !IsChosen(ImportGroup.Site) ? alone : group.Changes;

    public void Choose(ImportGroup group, bool chosen)
    {
        if (chosen) _chosen.Add(group);
        else _chosen.Remove(group);
    }

    /// <summary>Opens the choice of where to import from.</summary>
    public void Start() => Try(() =>
    {
        Close();
        Open = true;
        Mounts = import.Mounts(slot);
    });

    /// <summary>Back to the choice of where to import from.</summary>
    public void Back() => Start();

    /// <summary>Looks for GSServer's settings.</summary>
    public void FromGsServer() => Try(() =>
    {
        Preview = null;
        GsServer = true;
        var found = import.Find();
        NothingFound = found.Count == 0;
        Sources = found.Count > 1 ? found : [];
        if (found.Count == 1) Show(import.Preview(slot, found[0]));
    });

    public void Pick(ImportSource source) => Try(() => Show(import.Preview(slot, source)));

    public void Read(string name, string content) => Try(() => Show(import.PreviewContent(slot, name, content)));

    /// <summary>Previews another mount's settings. Its connection is not ticked: the two mounts would share one, and only one can connect.</summary>
    public void FromMount(ImportSource source) =>
        Try(() => Show(import.PreviewMount(slot, source), without: ImportGroup.Connection));

    /// <summary>Previews a file that a mount's settings were exported to.</summary>
    public void ReadMountFile(string name, string content) =>
        Try(() => Show(import.PreviewFile(slot, name, content)));

    /// <summary>Reports a file that could not be taken from the browser.</summary>
    public void Refuse(string reason) => ErrorMessage = reason;

    /// <summary>Saves the chosen groups. True if the slot has changed.</summary>
    public bool Apply()
    {
        if (!AnyChosen) return false;
        Try(() =>
        {
            import.Apply(Preview!, _chosen);
            (Applied, Undone) = (true, false);
        });
        return Applied;
    }

    /// <summary>Puts back what was applied. True if the slot has changed.</summary>
    public bool Undo()
    {
        if (!CanUndo) return false;
        Try(() =>
        {
            import.Undo(Preview!);
            (Applied, Undone) = (false, true);
        });
        return Undone;
    }

    public void Close()
    {
        (Open, Sources, Mounts, GsServer, NothingFound, Preview, ErrorMessage, Applied, Undone) =
            (false, [], [], false, false, null, null, false, false);
        _chosen.Clear();
    }

    private void Show(IImportPreview preview, ImportGroup? without = null)
    {
        Preview = preview;
        (Applied, Undone) = (false, false);
        _chosen.Clear();
        foreach (var group in preview.Groups.Where(g => g.Blocked is null && g.Group != without))
            _chosen.Add(group.Group);
    }

    private void Try(Action action)
    {
        ErrorMessage = null;
        try
        {
            action();
        }
        catch (Exception e)
        {
            // Whatever went wrong, the message is for the person importing.
            ErrorMessage = e.Message;
        }
    }
}
