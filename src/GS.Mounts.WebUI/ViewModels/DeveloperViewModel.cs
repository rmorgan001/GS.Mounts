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

/// <summary>
/// What the Developer card of Server Settings does. A choice of data or of simulation is kept for the next start:
/// nothing restarts.
/// </summary>
/// <param name="support">Where the choices are kept.</param>
/// <param name="words">The page's words for a key.</param>
/// <param name="failed">Tells why something asked for was not done.</param>
public sealed class DeveloperViewModel(ISupport support, Func<string, string> words, Action<string> failed)
{
    /// <summary>The support data folder as typed.</summary>
    public string Folder { get; set; } = "";

    public void Show(bool on) => Try(() => support.ShowDeveloperOptions = on);

    /// <summary>Takes up a folder, typed or one used before, and empties the box once it is taken.</summary>
    public void Use(string folder) => Try(() =>
    {
        switch (support.UseSupportFolder(folder))
        {
            case FolderProblem.NoSettings:
                failed(words("DeveloperNoSettings"));
                break;
            case FolderProblem.OwnFolder:
                failed(words("DeveloperOwnFolder"));
                break;
            default:
                Folder = "";
                break;
        }
    });

    public void SimulateAll(bool on) => Try(() => support.SetSimulateAll(on));

    public void OwnData() => Try(support.UseOwnData);

    private void Try(Action change)
    {
        try
        {
            change();
        }
        catch (Exception e)
        {
            // Whatever refused it, the message is for the person who asked.
            failed(e.Message);
        }
    }
}
