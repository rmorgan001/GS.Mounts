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

/// <summary>What is asked before a mount is connected.</summary>
public static class ConnectQuestion
{
    /// <summary>With the home warning on, where the mount stands; otherwise only whether to connect.</summary>
    public static string Key(PanelChoices? choices) =>
        choices?.HomeWarning != true ? "ConfirmConnect" : choices.ParkedOnReturn ? "ConnectAskPark" : "ConnectAsk";
}
