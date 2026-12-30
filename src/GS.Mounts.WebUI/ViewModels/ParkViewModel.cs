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
using System.Globalization;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A park position as typed.</summary>
public sealed class ParkEditor
{
    /// <summary>The name it was saved under, or null for a new one.</summary>
    public string? Original { get; init; }

    public string Name { get; set; } = "";

    /// <summary>Degrees.</summary>
    public string Axis1 { get; set; } = "";

    public string Axis2 { get; set; } = "";
}

/// <summary>A mount's named park positions. Each change is saved as it is made.</summary>
public sealed class ParkViewModel(IMountPanel panel)
{
    public IReadOnlyList<ParkPosition> Positions => panel.Read().Parking?.Positions ?? [];

    /// <summary>The position being added or edited, or null.</summary>
    public ParkEditor? Edit { get; private set; }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    /// <summary>Why the last change was refused, or null.</summary>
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

    public void Add()
    {
        ErrorMessage = null;
        Edit = new ParkEditor();
    }

    /// <summary>Edits a saved position.</summary>
    public void Open(string name)
    {
        if (Positions.FirstOrDefault(p => p.Name == name) is not { } park) return;
        ErrorMessage = null;
        Edit = new ParkEditor
        {
            Original = name,
            Name = name,
            Axis1 = park.Position.Axis1Degrees.ToString(CultureInfo.CurrentCulture),
            Axis2 = park.Position.Axis2Degrees.ToString(CultureInfo.CurrentCulture)
        };
    }

    /// <summary>Puts where the mount is now into the position being edited.</summary>
    public void UseCurrent() => Try(() =>
    {
        if (Edit is not { } edit) return;
        var state = panel.Read();
        var now = state.Snapshot ?? throw new InvalidOperationException("The mount is not connected");
        if (state.Stale) throw new InvalidOperationException("The mount's position is out of date");
        edit.Axis1 = Math.Round(now.Axis1.Degrees, 4).ToString(CultureInfo.CurrentCulture);
        edit.Axis2 = Math.Round(now.Axis2.Degrees, 4).ToString(CultureInfo.CurrentCulture);
    });

    /// <summary>Saves the position being edited, and closes it if that is accepted.</summary>
    public void Save()
    {
        if (Edit is not { } edit) return;
        if (Try(() => panel.SaveParkPosition(edit.Original, new ParkPosition(edit.Name,
                new AxisPosition(Number(edit.Axis1, "Axis 1"), Number(edit.Axis2, "Axis 2"))))))
            Edit = null;
    }

    public void Cancel() => Edit = null;

    public void Delete(string name) => Try(() => panel.DeleteParkPosition(name));

    /// <summary>
    /// Saves where the mount is now as the chosen position. With Default chosen, which never changes, it is saved as a
    /// new numbered position ("Default1" and so on), and that one is chosen. False when it is refused.
    /// </summary>
    /// <param name="shown">
    /// The position the page shows as chosen, which may not be saved yet: it is chosen first, or the one written over
    /// would be another. Null goes by the saved choice.
    /// </param>
    public bool SetHere(string? shown = null) => Try(() =>
    {
        var state = panel.Read();
        // A choice is not saved by a button that then fails: with no position to read or the command switched off, the
        // command alone is given, to be refused with its reason.
        var ready = state is { Snapshot: not null, Stale: false, Capabilities.CanSetPark: true };
        if (ready && shown is not null && state.Parking is { } saved && shown != DefaultPark.NameOf(saved))
            panel.ChoosePark(shown);
        panel.SetPark();
    });

    private static double Number(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            ? value
            : throw new FormatException($"{name} must be a number");

    private bool Try(Action action)
    {
        try
        {
            action();
            ErrorMessage = null;
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the change, the message is for the person who made it.
            ErrorMessage = e.Message;
            return false;
        }
    }
}
