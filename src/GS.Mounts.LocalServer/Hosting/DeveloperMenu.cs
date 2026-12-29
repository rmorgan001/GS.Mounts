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
namespace GS.Mounts.LocalServer.Hosting;

/// <summary>What the developer's entry of the tray's Support menu, the way back, works from.</summary>
/// <param name="Choices">The developer's choices.</param>
/// <param name="Overridden">This run is using, or was refused, an override.</param>
public sealed record DeveloperMenu(SupportChoices Choices, bool Overridden);
