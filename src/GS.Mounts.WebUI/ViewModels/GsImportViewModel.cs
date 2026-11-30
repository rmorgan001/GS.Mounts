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

/// <summary>Import from GSServer on a slot's setup page: find a file, preview it, apply chosen groups.</summary>
public sealed class GsImportViewModel(IGsServerImport import, int slot) : ObservableObject
{
    private readonly HashSet<ImportGroup> _chosen = [];

    /// <summary>The import has been asked for.</summary>
    public bool Open { get; private set; }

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

    public bool IsChosen(ImportGroup group) => _chosen.Contains(group);

    /// <summary>A group's fields as importing the groups now chosen would leave them.</summary>
    public IReadOnlyList<ImportChange> ChangesOf(ImportGroupPreview group) =>
        group.WithoutSite is { } alone && !IsChosen(ImportGroup.Site) ? alone : group.Changes;

    public void Choose(ImportGroup group, bool chosen)
    {
        if (chosen) _chosen.Add(group);
        else _chosen.Remove(group);
    }

    public void Start() => Try(() =>
    {
        Close();
        Open = true;
        var found = import.Find();
        NothingFound = found.Count == 0;
        Sources = found.Count > 1 ? found : [];
        if (found.Count == 1) Show(import.Preview(slot, found[0]));
    });

    public void Pick(ImportSource source) => Try(() => Show(import.Preview(slot, source)));

    public void Read(string name, string content) => Try(() => Show(import.PreviewContent(slot, name, content)));

    /// <summary>Reports a file that could not be taken from the browser.</summary>
    public void Refuse(string reason) => ErrorMessage = reason;

    /// <summary>Saves the chosen groups. True if the slot has changed.</summary>
    public bool Apply()
    {
        Try(() =>
        {
            import.Apply(Preview!, _chosen);
            Applied = true;
        });
        return Applied;
    }

    public void Close()
    {
        (Open, Sources, NothingFound, Preview, ErrorMessage, Applied) = (false, [], false, null, null, false);
        _chosen.Clear();
    }

    private void Show(IImportPreview preview)
    {
        Preview = preview;
        Applied = false;
        _chosen.Clear();
        foreach (var group in preview.Groups.Where(g => g.Blocked is null)) _chosen.Add(group.Group);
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
