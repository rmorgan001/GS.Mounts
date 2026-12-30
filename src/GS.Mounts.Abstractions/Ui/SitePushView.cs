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
using GS.Mounts.Abstractions.Sites;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>A site that a program gave the mount, as its pages show it.</summary>
/// <param name="Client">The program's client, as notices name it: "ASCOM client 3".</param>
/// <param name="Name">The name the site was given: "Site (12-29 16-42-05)".</param>
/// <param name="LinkedTo">The saved site it matched, once the mount is linked to that; otherwise null.</param>
/// <param name="Warnings">What looks wrong about it: nothing until it has been looked at.</param>
/// <param name="GoBackTo">
/// The name of the saved site that <see cref="IMountPanel.GoBackToSavedSite"/> links the mount to, or null if there is
/// none to go back to, and so no button.
/// </param>
/// <param name="Bar">Why going back is refused now; <see cref="SiteGoBackBar.None"/> without a button too.</param>
/// <param name="Message">
/// What the alert of it says, to the letter, in English: the notice on the page is about that alert, takes its colour,
/// and marks it read when closed.
/// </param>
public sealed record SitePushView(
    string Client, string Name, string? LinkedTo, SiteWarnings Warnings, string? GoBackTo, SiteGoBackBar Bar,
    string Message);

/// <summary>Why the mount cannot go back to its saved site now. Of several, the first is given.</summary>
public enum SiteGoBackBar
{
    /// <summary>It can.</summary>
    None,

    /// <summary>The mount is slewing.</summary>
    Slewing,

    /// <summary>The mount is parked, or was left parked and is not connected.</summary>
    Parked,

    /// <summary>A drift alignment is running.</summary>
    DriftAlignment
}
