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
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>Importing a settings file: chosen, then confirmed.</summary>
/// <param name="files">The files.</param>
/// <param name="slot">The mount's slot, or null for the server's settings.</param>
public sealed class SettingsFileViewModel(ISettingsFiles files, int? slot)
{
    private string _content = "";

    /// <summary>The name of the file waiting to be confirmed, or null.</summary>
    public string? Waiting { get; private set; }

    /// <summary>The last file chosen has replaced the settings.</summary>
    public bool Imported { get; private set; }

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

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public void ClearImported() => Imported = false;

    /// <summary>Holds a file until it is confirmed.</summary>
    public void Choose(string name, string content) =>
        (Waiting, _content, Imported, ErrorMessage) = (name, content, false, null);

    /// <summary>Reports a file that could not be taken from the browser.</summary>
    public void Refuse(string reason) => (Waiting, Imported, ErrorMessage) = (null, false, reason);

    public void Cancel() => (Waiting, _content) = (null, "");

    /// <summary>Imports the file waiting, once. False if there was none or, with a message, if it was refused.</summary>
    public bool Confirm()
    {
        if (Waiting is null) return false;
        var content = _content;
        Cancel();
        try
        {
            if (slot is { } number) files.ImportSlot(number, content);
            else files.ImportServer(content);
            (Imported, ErrorMessage) = (true, null);
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the file, the message is for the person importing it.
            ErrorMessage = e.Message;
            return false;
        }
    }
}
